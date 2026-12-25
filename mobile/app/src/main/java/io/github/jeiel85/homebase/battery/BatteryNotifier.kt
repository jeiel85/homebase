package io.github.jeiel85.homebase.battery

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import io.github.jeiel85.homebase.MainActivity
import io.github.jeiel85.homebase.R
import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.mesh.GroupAliases
import io.github.jeiel85.homebase.mesh.GroupSync.deviceName
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.mesh.PresenceScheduler
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.push.PushNotifier
import io.github.jeiel85.homebase.push.PushRegistrar
import kotlinx.coroutines.launch

/**
 * The pinned "내 기기 3대" notification: the batteries of the user's devices and the PCs connected now, as in the user's
 * 배터리 모아 app (DECISIONS M-113, M-114, M-117). While it is on, [DeviceWatchService] keeps it and this phone's reports live; where
 * Android doesn't let that service start, the report job redraws it about every 15 minutes. Off until the user turns it on.
 */
object BatteryNotifier {
    private const val PREFS = "homebase.battery"
    private const val KEY_ENABLED = "enabled"
    private const val KEY_BOARD = "board"
    private const val CHANNEL_ID = "hb.battery"
    internal const val ID = 0x0f_0001

    fun enabled(context: Context): Boolean = prefs(context).getBoolean(KEY_ENABLED, false)

    /** Shows it with what is known now and asks the PCs again, or takes it away. */
    fun setEnabled(context: Context, on: Boolean) {
        val app = context.applicationContext
        prefs(app).edit().putBoolean(KEY_ENABLED, on).apply()
        DeviceWatchService.apply(app)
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
        shown = null
        NotificationManagerCompat.from(context).cancel(ID)
    }

    /** What the notification said last, by this process. */
    private var shown: BatteryBoard.Text? = null

    /**
     * Redraws it from the PCs' latest answers; called after each round of reports and when a PC is deleted. Off the main
     * thread. [always] false leaves it alone when it would say the same, so one the user swiped away stays away until then.
     */
    @Synchronized
    fun refresh(context: Context, always: Boolean = true) {
        if (!enabled(context)) return
        val pcs = PcStore(context).all()
        if (pcs.isEmpty()) return clear(context)
        val prefs = prefs(context)
        val before = BatteryBoard.parse(prefs.getString(KEY_BOARD, null))
        val board = BatteryBoard.update(before, MeshSync.hubs.value, pcs)
        if (board != before) prefs.edit().putString(KEY_BOARD, BatteryBoard.toJson(board)).apply()
        val text = text(context, board, pcs)
        if (!always && text == shown) return
        if (!ensureChannel(context)) return
        try {
            NotificationManagerCompat.from(context).notify(ID, build(context, text))
            shown = text
        } catch (_: SecurityException) {
            // Notification permission withdrawn meanwhile; the settings row says so.
        }
    }

    /** The notification as of the last answers, for the service to start with. */
    internal fun current(context: Context): Notification {
        createChannel(context)
        return build(context, text(context, BatteryBoard.parse(prefs(context).getString(KEY_BOARD, null)), PcStore(context).all()))
    }

    private fun text(context: Context, board: Map<String, PcBatteries>, pcs: List<PcEntry>): BatteryBoard.Text {
        GroupAliases.ensureLoaded(context)
        val aliases = GroupAliases.state.value
        val now = System.currentTimeMillis()
        val self = MeshSync.ownBattery(context)?.let { (level, charging) ->
            val name = MeshSync.thisDevice(null, MeshSync.hubs.value, pcs, deviceName(context), "${Build.MANUFACTURER} ${Build.MODEL}", aliases).name
            BatteryReading("self", "", DeviceKind.PHONE, name, level, charging, now)
        }
        return BatteryBoard.text(board, pcs, aliases, self, now)
    }

    private fun build(context: Context, text: BatteryBoard.Text): Notification =
        NotificationCompat.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(text.title)
            .setContentText(text.folded)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text.unfolded))
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setShowWhen(false)
            .setContentIntent(
                PendingIntent.getActivity(
                    context, ID,
                    Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                    PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
                ),
            )
            .build()

    /** False when notifications are off for the app or this channel. */
    private fun ensureChannel(context: Context): Boolean {
        if (!PushNotifier.canNotify(context)) return false
        return createChannel(context) != NotificationManager.IMPORTANCE_NONE
    }

    /** The channel's importance, as the user may have changed it. */
    private fun createChannel(context: Context): Int {
        val nm = context.getSystemService(NotificationManager::class.java) ?: return NotificationManager.IMPORTANCE_NONE
        // Again for an existing channel: it had other names before. What the user chose for it stays.
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, "내 기기", NotificationManager.IMPORTANCE_LOW).apply {
                description = "내 기기의 배터리"
                setShowBadge(false)
                enableVibration(false)
                setSound(null, null)
            },
        )
        return nm.getNotificationChannel(CHANNEL_ID)?.importance ?: NotificationManager.IMPORTANCE_NONE
    }

    private fun prefs(context: Context) = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
}
