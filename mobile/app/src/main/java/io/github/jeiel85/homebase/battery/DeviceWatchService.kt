package io.github.jeiel85.homebase.battery

import android.annotation.SuppressLint
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.os.BatteryManager
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import android.util.Log
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.net.NetworkProbe
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Keeps batteries live while the pinned notification is on, like the 배터리 모아 app (DECISIONS M-117): tells the PCs as soon as this
 * phone's level or charger changes, and takes the other devices' values from their answers — when the screen turns on and
 * every minute while it stays on. With the screen off nobody reads the notification, so only this phone's changes go out.
 * Reports are single requests as elsewhere (M-27); no connection is held, so no PC counts as being watched (M-13).
 */
class DeviceWatchService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val wake = Channel<Unit>(Channel.CONFLATED)
    private var battery: Pair<Int, Boolean>? = null
    @Volatile private var lastRound = 0L

    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == Intent.ACTION_SCREEN_ON) {
                if (SystemClock.elapsedRealtime() - lastRound >= SCREEN_ON_GAP_MS) wake.trySend(Unit)
                return
            }
            // Sent many times a minute, for the temperature and voltage too.
            val now = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) to (intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0)
            val before = battery
            battery = now
            if (before != null && before != now) wake.trySend(Unit)
        }
    }

    // Lint looks for the type in the channel's own manifest (src/github, src/play) only; this service, with its type, is in src/main.
    @SuppressLint("ForegroundServiceType")
    override fun onCreate() {
        super.onCreate()
        try {
            ServiceCompat.startForeground(
                this, BatteryNotifier.ID, BatteryNotifier.current(this),
                ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE,
            )
        } catch (e: IllegalStateException) {
            // Android restarted the service in the background, where it may not come up; the report job carries on.
            Log.w(TAG, "not allowed to run now", e)
            stopSelf()
            return
        }
        running = this
        val filter = IntentFilter(Intent.ACTION_BATTERY_CHANGED).apply { addAction(Intent.ACTION_SCREEN_ON) }
        ContextCompat.registerReceiver(this, receiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
        scope.launch { rounds() }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // Turned off between the request to start and now.
        if (!BatteryNotifier.enabled(this)) stopSelf()
        return START_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        if (running === this) {
            running = null
            unregisterReceiver(receiver)
        }
        scope.cancel()
        super.onDestroy()
    }

    private suspend fun rounds() {
        val store = PcStore(this)
        val api = HomebaseApi(networks = NetworkProbe(this)::current)
        val power = getSystemService(PowerManager::class.java)
        while (true) {
            if (store.all().isEmpty()) return stopSelf()
            lastRound = SystemClock.elapsedRealtime()
            MeshSync.reportAll(this, api, store)
            BatteryNotifier.refresh(this, always = false)
            withTimeoutOrNull(if (power?.isInteractive != false) ROUND_MS else SCREEN_OFF_MS) { wake.receive() }
        }
    }

    companion object {
        private const val TAG = "HomebaseWatch"

        /** Inside [MeshSync.FRESH_MS], so a PC that answers every round stays in the notification. */
        private const val ROUND_MS = 60_000L
        private const val SCREEN_OFF_MS = 15 * 60_000L
        private const val SCREEN_ON_GAP_MS = 10_000L

        @Volatile private var running: DeviceWatchService? = null

        /** Starts or stops the service to match the setting. */
        fun apply(context: Context) {
            val app = context.applicationContext
            if (!BatteryNotifier.enabled(app) || PcStore(app).all().isEmpty()) {
                // Not stopService: that crashes the app when the service was asked for but hasn't come up yet.
                running?.stopSelf()
                return
            }
            if (running != null) return
            try {
                ContextCompat.startForegroundService(app, Intent(app, DeviceWatchService::class.java))
            } catch (e: IllegalStateException) {
                // Android 12+ refuses this in the background; opening the app or a restart of the phone starts it.
                Log.i(TAG, "not started from the background: ${e.message}")
            }
        }
    }
}

/** After a restart of the phone or an update of the app, both of which end the service. */
class DeviceWatchReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED || intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) DeviceWatchService.apply(context)
    }
}
