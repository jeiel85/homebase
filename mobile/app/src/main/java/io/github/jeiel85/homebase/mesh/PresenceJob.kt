package io.github.jeiel85.homebase.mesh

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import io.github.jeiel85.homebase.battery.BatteryNotifier
import io.github.jeiel85.homebase.battery.DeviceWatchService
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.net.NetworkProbe
import io.github.jeiel85.homebase.push.PushRegistrar
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import java.util.concurrent.TimeUnit

/**
 * Tells the paired PCs this phone's state about every 30 minutes, so other devices see its battery
 * and that it is around even when the app is closed (DECISIONS M-27). Platform JobScheduler, like
 * the update check (M-22); Android may stretch the period in Doze — the PCs then show the phone as
 * "seen N minutes ago", which is the truth. While the battery notification is on (M-113) it runs about every 15 minutes,
 * for when Android doesn't let [DeviceWatchService] run (M-117).
 */
class PresenceJobService : JobService() {
    private var work: Job? = null

    override fun onStartJob(params: JobParameters): Boolean {
        val app = applicationContext
        work = PushRegistrar.scope.launch {
            try {
                val api = HomebaseApi(networks = NetworkProbe(app)::current)
                MeshSync.reportAll(app, api, PcStore(app))
                BatteryNotifier.refresh(app)
                DeviceWatchService.apply(app) // in case Android ended it
                // Keep this phone and its PCs in one group (DECISIONS M-47).
                GroupSync.syncIfDue(app, api, PcStore(app))
            } finally {
                jobFinished(params, false)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        work?.cancel()
        return false
    }
}

internal object PresenceScheduler {
    private const val JOB_ID = 0x0b_0002
    private const val SOON_JOB_ID = 0x0b_0003
    private val PERIOD_MILLIS = TimeUnit.MINUTES.toMillis(30)
    private val FLEX_MILLIS = TimeUnit.MINUTES.toMillis(10)

    /** With the battery notification on (M-113): the shortest period Android allows. */
    private val BATTERY_PERIOD_MILLIS = TimeUnit.MINUTES.toMillis(15)
    private val BATTERY_FLEX_MILLIS = TimeUnit.MINUTES.toMillis(5)

    /**
     * Scheduled while at least one PC is paired; cancelled when none is. Called when the app opens and when the battery
     * notification is turned on or off.
     */
    fun sync(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        if (PcStore(context).all().isEmpty()) {
            scheduler.cancel(JOB_ID)
            return
        }
        val battery = BatteryNotifier.enabled(context)
        val period = if (battery) BATTERY_PERIOD_MILLIS else PERIOD_MILLIS
        // Rescheduling an existing periodic job restarts its period; leave it alone (see UpdateCheckScheduler).
        if (scheduler.getPendingJob(JOB_ID)?.intervalMillis == period) return
        scheduler.schedule(
            JobInfo.Builder(JOB_ID, ComponentName(context, PresenceJobService::class.java))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                .setPeriodic(period, if (battery) BATTERY_FLEX_MILLIS else FLEX_MILLIS)
                .setPersisted(true)
                .build(),
        )
    }

    /** One report in a few seconds, app open or not; asked again before it ran, it starts the wait over. */
    fun soon(context: Context) {
        val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
        if (PcStore(context).all().isEmpty()) return
        scheduler.schedule(
            JobInfo.Builder(SOON_JOB_ID, ComponentName(context, PresenceJobService::class.java))
                .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                .setMinimumLatency(TimeUnit.SECONDS.toMillis(5))
                .setOverrideDeadline(TimeUnit.MINUTES.toMillis(5))
                .build(),
        )
    }
}

/**
 * An SD card went in or out (#162): tell the PCs now rather than at the next report, up to 30 minutes away. Android lets
 * a manifest receiver hear these few broadcasts with the app closed. They also come for USB drives, whose report changes
 * nothing.
 */
class SdCardReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action in ACTIONS) PresenceScheduler.soon(context.applicationContext)
    }

    private companion object {
        val ACTIONS = setOf(Intent.ACTION_MEDIA_MOUNTED, Intent.ACTION_MEDIA_UNMOUNTED, Intent.ACTION_MEDIA_REMOVED, Intent.ACTION_MEDIA_BAD_REMOVAL)
    }
}
