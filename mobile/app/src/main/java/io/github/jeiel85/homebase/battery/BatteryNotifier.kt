package io.github.jeiel85.homebase.battery

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import io.github.jeiel85.homebase.MainActivity
import io.github.jeiel85.homebase.R
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.mesh.GroupAliases
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.mesh.PresenceScheduler
import io.github.jeiel85.homebase.push.PushNotifier
import io.github.jeiel85.homebase.push.PushRegistrar
import kotlinx.coroutines.launch
import java.time.ZoneId

/**
 * The pinned "연결된 기기" notification: the PCs connected now and the other devices' batteries (DECISIONS M-114, after the
 * battery overview brought over from the user's 배터리 모아 app, M-113). It shows what the PCs answer to this phone's own reports — every 15 minutes in the background while it is on, and whenever the list is
 * open — so there is no foreground service and no connection held for it. Off until the user turns it on.
 */
object BatteryNotifier {
    private const val PREFS = "homebase.battery"
    private const val KEY_ENABLED = "enabled"
    private const val KEY_BOARD = "board"
    private const val CHANNEL_ID = "hb.battery"
    private const val ID = 0x0f_0001

    fun enabled(context: Context): Boolean = prefs(context).getBoolean(KEY_ENABLED, false)

    /** Shows it with what is known now and asks the PCs again in a few seconds, or takes it away. */
    fun setEnabled(context: Context, on: Boolean) {
        val app = context.applicationContext
        prefs(app).edit().putBoolean(KEY_ENABLED, on).apply()
        // Follows the setting as it is by then, so two quick taps can't end the wrong way round.
        PushRegistrar.scope.launch {
            PresenceScheduler.sync(app)
            if (enabled(app)) {
                refresh(app)
                PresenceScheduler.soon(app)
            } else {
                clear(app)
            }
        }
    }

    @Synchronized
    private fun clear(context: Context) {
        prefs(context).edit().remove(KEY_BOARD).apply()
        NotificationManagerCompat.from(context).cancel(ID)
    }

    /** Redraws it from the PCs' latest answers; called after each round of reports and when a PC is deleted. Off the main thread. */
    @Synchronized
    fun refresh(context: Context) {
        if (!enabled(context)) return
        val pcs = PcStore(context).all()
        if (pcs.isEmpty()) return clear(context)
        val prefs = prefs(context)
        val before = BatteryBoard.parse(prefs.getString(KEY_BOARD, null))
        val board = BatteryBoard.update(before, MeshSync.hubs.value, pcs)
        if (board != before) prefs.edit().putString(KEY_BOARD, BatteryBoard.toJson(board)).apply()
        if (!ensureChannel(context)) return
        GroupAliases.ensureLoaded(context)
        val now = System.currentTimeMillis()
        val text = BatteryBoard.text(board, pcs, GroupAliases.state.value, now, ZoneId.systemDefault())
        try {
            NotificationManagerCompat.from(context).notify(ID, build(context, text, board.values.maxOfOrNull { it.receivedAt }))
        } catch (_: SecurityException) {
            // Notification permission withdrawn meanwhile; the settings row says so.
        }
    }

    private fun build(context: Context, text: BatteryBoard.Text, answeredAt: Long?): Notification {
        val builder = NotificationCompat.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(text.title)
            .setContentText(text.folded)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text.unfolded))
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(
                PendingIntent.getActivity(
                    context, ID,
                    Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                    PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
                ),
            )
        // Android counts up from this by itself, so a phone cut off from its PCs shows how old the picture is.
        return if (answeredAt == null) builder.setShowWhen(false).build() else builder.setShowWhen(true).setWhen(answeredAt).build()
    }

    /** False when notifications are off for the app or this channel. */
    private fun ensureChannel(context: Context): Boolean {
        if (!PushNotifier.canNotify(context)) return false
        val nm = context.getSystemService(NotificationManager::class.java) ?: return false
        // Again for an existing channel: it had another name in v0.77.0. What the user chose for it stays.
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, "연결된 기기", NotificationManager.IMPORTANCE_LOW).apply {
                description = "연결한 PC와 다른 기기의 배터리를 알림창에 계속 보여 줍니다"
                setShowBadge(false)
                enableVibration(false)
                setSound(null, null)
            },
        )
        return nm.getNotificationChannel(CHANNEL_ID)?.importance != NotificationManager.IMPORTANCE_NONE
    }

    private fun prefs(context: Context) = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
}
