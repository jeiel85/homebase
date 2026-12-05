package io.github.jeiel85.homebase.folder

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Build
import android.os.PersistableBundle
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import io.github.jeiel85.homebase.MainActivity
import io.github.jeiel85.homebase.R
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.ClipCrypto
import io.github.jeiel85.homebase.net.ClipPush
import io.github.jeiel85.homebase.net.FolderNotice
import io.github.jeiel85.homebase.net.FolderProtocol
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.net.NetworkProbe
import io.github.jeiel85.homebase.push.PushNotifier
import io.github.jeiel85.homebase.push.RecentPushIds
import io.github.jeiel85.homebase.share.FileShare
import io.github.jeiel85.homebase.share.UploadJobs
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import java.util.concurrent.TimeUnit

/**
 * When kept PC folders are checked (DECISIONS M-82, docs/FOLDER_TO_PHONE.md §4.3), all with the platform JobScheduler:
 * every hour; when the app opens; on [지금 받기]; on the PC's `folder` push; and once a Wi-Fi connection has held for
 * [WifiWakeGuard.SETTLE_MS], unless a check started within [WifiWakeGuard.MIN_GAP_MS].
 */
internal object FolderScheduler {
    private const val TAG = "HomebaseFolder"
    private const val JOB_PERIODIC = 0x0e_000001
    private const val JOB_WIFI = 0x0e_000002
    private const val JOB_NOW = 0x0e_000003
    private const val JOB_MORE = 0x0e_000004
    private const val JOB_REARM = 0x0e_000005
    private const val JOB_REARM_IDLE = 0x0e_000006
    private const val REARM_DELAY_MS = 60_000L

    /** How often a phone that stays on Wi-Fi looks again whether it left, for want of mobile data to tell it (#143). */
    private val REARM_IDLE_MS = TimeUnit.MINUTES.toMillis(30)
    private val PERIOD_MILLIS = TimeUnit.HOURS.toMillis(1)
    private val FLEX_MILLIS = TimeUnit.MINUTES.toMillis(15)

    const val EXTRA_PC_ID = "io.github.jeiel85.homebase.FOLDER_PC_ID"
    const val EXTRA_USER = "io.github.jeiel85.homebase.FOLDER_USER"

    private fun active(context: Context): List<KeptFolder> = FolderStore(context).all().filter { it.treeUri != null && it.offered }

    /**
     * The hourly check and the Wi-Fi wake, kept in step with the folders: on while one has a place to go, off otherwise.
     * Called when the app opens, after a folder's settings change, and from each run.
     */
    fun sync(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        val folders = active(context)
        if (folders.isEmpty()) {
            scheduler.cancel(JOB_PERIODIC)
            scheduler.cancel(JOB_WIFI)
            scheduler.cancel(JOB_REARM)
            scheduler.cancel(JOB_REARM_IDLE)
            WifiWake.unregister(context)
            return
        }
        val network = if (folders.all { it.wifiOnly }) JobInfo.NETWORK_TYPE_UNMETERED else JobInfo.NETWORK_TYPE_ANY
        val existing = scheduler.getPendingJob(JOB_PERIODIC)
        // Rescheduling a periodic job restarts its period: only when its network condition has to change.
        if (existing == null || existing.networkType != network) {
            scheduler.schedule(
                JobInfo.Builder(JOB_PERIODIC, ComponentName(context, FolderJobService::class.java))
                    .setRequiredNetworkType(network)
                    .setPeriodic(PERIOD_MILLIS, FLEX_MILLIS)
                    .setPersisted(true)
                    .build(),
            )
        }
        WifiWake.arm(context)
    }

    /**
     * A check now ([pcId]'s folders, or all). [userInitiated]: the user's [지금 받기] — on Android 14+ a user-initiated
     * data transfer job, which runs until done; it can only be scheduled while a screen of this app is in front.
     */
    fun runNow(context: Context, pcId: String? = null, userInitiated: Boolean = false): Boolean {
        if (active(context).isEmpty()) return false
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return false
        val extras = PersistableBundle().apply {
            pcId?.let { putString(EXTRA_PC_ID, it) }
            putBoolean(EXTRA_USER, userInitiated)
        }
        fun build(asUser: Boolean) = JobInfo.Builder(JOB_NOW, ComponentName(context, FolderJobService::class.java))
            .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
            .setExtras(extras)
            .apply { if (asUser && Build.VERSION.SDK_INT >= 34) setUserInitiated(true) }
            .build()
        return try {
            scheduler.schedule(build(userInitiated && Build.VERSION.SDK_INT >= 34)) == JobScheduler.RESULT_SUCCESS
        } catch (e: Exception) {
            Log.w(TAG, "user-initiated folder job refused (${e.javaClass.simpleName}); scheduling a normal one")
            try {
                scheduler.schedule(build(false)) == JobScheduler.RESULT_SUCCESS
            } catch (_: Exception) {
                false
            }
        }
    }

    /** Work left after a run: another one soon, on any network (each folder checks its own Wi-Fi setting). */
    fun more(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        scheduler.schedule(
            JobInfo.Builder(JOB_MORE, ComponentName(context, FolderJobService::class.java))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                .setMinimumLatency(5_000L)
                .build(),
        )
    }

    fun isPeriodic(jobId: Int) = jobId == JOB_PERIODIC

    fun isWifiWake(jobId: Int) = jobId == JOB_WIFI

    fun isRearm(jobId: Int) = jobId == JOB_REARM || jobId == JOB_REARM_IDLE

    /**
     * Arms [WifiWake] again once the phone is off Wi-Fi: a job that waits for mobile data as the phone's network (it never
     * runs while Wi-Fi is the phone's network). It does no network work; it only registers the callback.
     *
     * A tablet with Wi-Fi only, or a phone with no SIM or mobile data off, never has mobile data as its network, so that
     * job never ran and the wake stayed off until the app was opened away from Wi-Fi (#143). A second job, with no network
     * condition, looks every [REARM_IDLE_MS]: off Wi-Fi it arms the wake, on Wi-Fi it asks to look again. Whichever runs
     * first; each run of [WifiWake.arm] cancels both or schedules both again.
     */
    fun rearmLater(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        if (active(context).isEmpty()) return
        scheduler.schedule(
            JobInfo.Builder(JOB_REARM, ComponentName(context, FolderJobService::class.java))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_CELLULAR)
                // At most once a minute whatever the networks do (a Wi-Fi up but not the phone's network could otherwise
                // fire the callback again at once).
                .setMinimumLatency(REARM_DELAY_MS)
                .setPersisted(true)
                .build(),
        )
        scheduler.schedule(
            JobInfo.Builder(JOB_REARM_IDLE, ComponentName(context, FolderJobService::class.java))
                .setMinimumLatency(REARM_IDLE_MS)
                .setPersisted(true)
                .build(),
        )
    }

    fun cancelRearm(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        scheduler.cancel(JOB_REARM)
        scheduler.cancel(JOB_REARM_IDLE)
    }

    /**
     * A Wi-Fi connection came up: a check [WifiWakeGuard.SETTLE_MS] later, while it is still on Wi-Fi. Scheduling the same
     * id again replaces the waiting one, so a connection that keeps dropping and coming back keeps pushing it later.
     */
    fun wifiWake(context: Context) {
        val store = FolderStore(context)
        if (!WifiWakeGuard.mayWake(System.currentTimeMillis(), store.lastCheckStart())) return
        if (active(context).isEmpty()) return
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        store.markWifiWakeAsked()
        scheduler.schedule(
            JobInfo.Builder(JOB_WIFI, ComponentName(context, FolderJobService::class.java))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_UNMETERED)
                .setMinimumLatency(WifiWakeGuard.SETTLE_MS)
                .build(),
        )
    }
}

/**
 * Wakes the app when a Wi-Fi network comes up, without a running service: the system sends
 * [FolderWakeReceiver] a broadcast through a registered PendingIntent. Such a callback is **one-shot**: once the system has
 * delivered it, it releases the request a few seconds later (checked on an emulator, API 36: register 01:13:31, release
 * 01:13:39). And registering while already on Wi-Fi delivers it at once. So it is armed only while the phone is off Wi-Fi;
 * on Wi-Fi a job that waits for mobile data ([FolderScheduler.rearmLater]) arms it when the phone leaves — or, with no
 * mobile data, a look every half hour. A reboot drops the request: the app's start and every run arm it again.
 */
internal object WifiWake {
    /** Registers the callback when the phone is off Wi-Fi now, else leaves that to the re-arm job. */
    fun arm(context: Context) {
        if (onWifi(context)) {
            FolderScheduler.rearmLater(context)
        } else {
            register(context)
            FolderScheduler.cancelRearm(context)
        }
    }

    /**
     * Whether the phone's network is Wi-Fi. Told by the transport, not by "not metered": some mobile data is reported as
     * not metered (the emulator's is), and the callback must not fire — and re-arm — on it.
     */
    private fun onWifi(context: Context): Boolean {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return false
        val caps = cm.getNetworkCapabilities(cm.activeNetwork ?: return false) ?: return false
        return caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
    }

    private const val REQUEST_CODE = 0x0e01

    private fun intent(context: Context, flags: Int): PendingIntent? = PendingIntent.getBroadcast(
        context,
        REQUEST_CODE,
        Intent(context, FolderWakeReceiver::class.java).setAction(FolderWakeReceiver.ACTION),
        // The system adds the network to the intent, so it has to be mutable; it is explicit (this app's receiver).
        flags or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0),
    )

    private fun register(context: Context) {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return
        val pending = intent(context, PendingIntent.FLAG_UPDATE_CURRENT) ?: return
        // A Wi-Fi that reaches the internet; whether it is metered is the folder's own "Wi-Fi에서만" (the check's job).
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
            .build()
        try {
            cm.registerNetworkCallback(request, pending)
        } catch (e: Exception) {
            Log.w("HomebaseFolder", "Wi-Fi wake not registered: ${e.javaClass.simpleName}")
        }
    }

    fun unregister(context: Context) {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return
        val pending = intent(context, PendingIntent.FLAG_NO_CREATE) ?: return
        try {
            cm.unregisterNetworkCallback(pending)
        } catch (_: Exception) {
        }
        pending.cancel()
    }
}

/** A Wi-Fi network came up ([WifiWake]): only schedules the settled check; never touches the network itself. */
class FolderWakeReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != ACTION) return
        val app = context.applicationContext
        FolderScheduler.wifiWake(app)
        // The system drops this callback now that it has fired: arm it again once the phone leaves Wi-Fi.
        FolderScheduler.rearmLater(app)
    }

    companion object {
        const val ACTION = "io.github.jeiel85.homebase.action.FOLDER_WIFI"
    }
}

/**
 * Runs [FolderSync]. A normal job stops before Android's 10-minute limit and leaves the rest to a follow-up job; the
 * user's [지금 받기] on Android 14+ runs as a user-initiated job until done. One run at a time.
 */
class FolderJobService : JobService() {
    private var work: Job? = null

    override fun onStartJob(params: JobParameters): Boolean {
        val app = applicationContext
        if (FolderScheduler.isRearm(params.jobId)) {
            WifiWake.arm(app)
            return false
        }
        // A Wi-Fi wake that another check overtook has nothing to do (docs/FOLDER_TO_PHONE.md §4.3).
        if (FolderScheduler.isWifiWake(params.jobId)) {
            val store = FolderStore(app)
            if (!WifiWakeGuard.stillDue(store.wifiWakeAskedAt(), store.lastCheckStart(), store.anyPending())) {
                Log.i("HomebaseFolder", "Wi-Fi wake skipped: a check already ran since it was asked for")
                return false
            }
        }
        if (!running.tryLock()) return false
        val userJob = Build.VERSION.SDK_INT >= 34 && params.isUserInitiatedJob
        if (userJob) setNotification(params, FolderNotifier.PROGRESS_ID, FolderNotifier.checking(app), JOB_END_NOTIFICATION_POLICY_REMOVE)
        val pcId = params.extras.getString(FolderScheduler.EXTRA_PC_ID)
        work = UploadJobs.scope.launch {
            var more = false
            try {
                FolderStore(app).markCheckStart()
                FolderScheduler.sync(app)
                val deadline = System.currentTimeMillis() + if (userJob) USER_RUN_MS else NORMAL_RUN_MS
                var shown = 0L
                more = FolderSync(app, HomebaseApi(networks = NetworkProbe(app)::current), deadline) { folder, got, total ->
                    val now = System.currentTimeMillis()
                    if (now - shown >= 1_000L || got >= total) {
                        shown = now
                        FolderNotifier.progress(app, folder, got, total)
                    }
                }.run(pcId)
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                Log.w("HomebaseFolder", "folder check failed: ${e.javaClass.simpleName}: ${e.message}")
            } finally {
                FolderNotifier.cancelProgress(app)
                running.unlock()
            }
            jobFinished(params, false)
            if (more) FolderScheduler.more(app)
        }
        return true
    }

    /**
     * Android stops the job (its time is up, or the network went): the pull under way is kept. A one-off check runs again
     * later; the hourly one simply comes round again.
     */
    override fun onStopJob(params: JobParameters): Boolean {
        work?.cancel()
        return !FolderScheduler.isPeriodic(params.jobId)
    }

    private companion object {
        val running = Mutex()
        const val NORMAL_RUN_MS = 9 * 60_000L
        const val USER_RUN_MS = 6 * 60 * 60_000L
    }
}

/** The `folder` push (DECISIONS M-82): look now, or ask for a place to put it first. */
internal object FolderPush {
    fun onPush(context: Context, plain: String) {
        val push = ClipPush.parse(plain, FolderProtocol.PUSH_KIND) ?: return
        val pc = PcStore(context).get(push.pcId) ?: return
        val key = ClipCrypto.decodeKey(pc.clipKey) ?: return
        val notice = FolderNotice.open(key, push) ?: return
        // The id is the folder's (the same every time the PC asks); the nonce tells the pushes apart.
        if (!RecentPushIds(context).firstSighting("folder:${push.nonce}")) return
        val store = FolderStore(context)
        val kept = store.update(pc.pcId, notice.id, created = { KeptFolder(pc.pcId, notice.id, notice.label) }) {
            it.copy(label = notice.label, offered = true)
        }
        if (kept?.treeUri == null) {
            FolderNotifier.askWhere(context, pc.pcId, pc.displayName, notice.label)
        } else {
            FolderScheduler.runNow(context, pc.pcId)
        }
    }
}

/** Notifications of kept folders, in a channel of their own ("폴더 받기"). */
internal object FolderNotifier {
    private const val CHANNEL_ID = "hb.folder"
    const val PROGRESS_ID = 0x0e_0010
    const val ACTION_OPEN_FOLDER = "io.github.jeiel85.homebase.action.OPEN_FOLDER"

    fun checking(context: Context): Notification = builder(context)
        .setContentTitle("PC 폴더 확인 중")
        .setSilent(true)
        .setOngoing(true)
        .build()

    fun progress(context: Context, folder: KeptFolder, got: Long, total: Long) {
        val permille = if (total <= 0) 0 else (got * 1000 / total).toInt().coerceIn(0, 1000)
        post(context, PROGRESS_ID, builder(context)
            .setContentTitle("'${folder.label}' 받는 중")
            .setContentText(FileShare.progress(got, total) + if (folder.remaining > 0) " · 남은 파일 ${folder.remaining}개" else "")
            .setProgress(1000, permille, false)
            .setSilent(true)
            .setOngoing(true)
            .setContentIntent(open(context, folder.pcId))
            .build())
    }

    fun cancelProgress(context: Context) = NotificationManagerCompat.from(context).cancel(PROGRESS_ID)

    /** The PC gave this phone a folder that has no place here yet. */
    fun askWhere(context: Context, pcId: String, pcName: String, label: String) {
        post(context, ("folder-ask:$pcId:$label").hashCode(), builder(context)
            .setContentTitle("${pcName}이(가) 폴더 '$label'을(를) 보내려 합니다")
            .setContentText("받을 곳을 고르세요")
            .setContentIntent(open(context, pcId))
            .setAutoCancel(true)
            .build())
    }

    /** Opens the app on the PC's screen, where the folder's card is. */
    private fun open(context: Context, pcId: String): PendingIntent = PendingIntent.getActivity(
        context,
        ("folder-open:$pcId").hashCode(),
        Intent(context, MainActivity::class.java)
            .setAction(ACTION_OPEN_FOLDER)
            .putExtra(PushNotifier.EXTRA_PC_ID, pcId)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    private fun post(context: Context, id: Int, notification: Notification) {
        if (!ensureChannel(context)) return
        try {
            NotificationManagerCompat.from(context).notify(id, notification)
        } catch (_: SecurityException) {
        }
    }

    private fun builder(context: Context): NotificationCompat.Builder {
        ensureChannel(context)
        return NotificationCompat.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setPriority(NotificationCompat.PRIORITY_DEFAULT)
            // File and folder names can be private.
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
    }

    private fun ensureChannel(context: Context): Boolean {
        val nm = context.getSystemService(NotificationManager::class.java) ?: return false
        val existing = nm.getNotificationChannel(CHANNEL_ID)
        if (existing != null) return existing.importance != NotificationManager.IMPORTANCE_NONE
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, "폴더 받기", NotificationManager.IMPORTANCE_DEFAULT).apply {
                description = "PC 폴더를 휴대폰으로 받을 때"
                setShowBadge(false)
            },
        )
        return true
    }
}
