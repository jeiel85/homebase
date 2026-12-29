package io.github.jeiel85.homebase.mesh

import android.app.ActivityManager
import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.WifiInfo
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.os.PowerManager
import android.os.StatFs
import android.os.SystemClock
import android.os.storage.StorageManager
import android.provider.Settings
import android.util.Log
import io.github.jeiel85.homebase.BuildConfig
import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.DeviceEntry
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.DeviceStatus
import io.github.jeiel85.homebase.net.DevicesResponse
import io.github.jeiel85.homebase.net.GroupAlias
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.net.PresenceReport
import io.github.jeiel85.homebase.net.RouteSelector
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.net.Inet4Address
import java.util.concurrent.ConcurrentHashMap

/** What `BATTERY_PROPERTY_CURRENT_NOW` counts in on this phone: µA by the docs, mA on some. */
internal enum class CurrentUnit { UNKNOWN, MICRO, MILLI }

/**
 * Tells every paired PC this phone's state and keeps what they answer: the devices paired with
 * each PC (DECISIONS M-27). The PC list screen shows the union under its PCs, in the one "내 기기" list (M-90).
 */
object MeshSync {
    private const val TAG = "HomebaseMesh"

    /** How long a PC's answer is trusted for "online": the PC's own window (DeviceStatusBoard.OnlineWindow). */
    const val FRESH_MS = 2 * 60_000L

    /** A PC's device list and when this phone received it (System.currentTimeMillis). */
    data class HubView(val response: DevicesResponse, val receivedAt: Long)

    private val _hubs = MutableStateFlow<Map<String, HubView>>(emptyMap())

    /** pcId → that PC's last device list. */
    val hubs: StateFlow<Map<String, HubView>> = _hubs

    /**
     * This phone's own state, as far as Android tells it without extra permissions (DECISIONS M-27, M-46).
     * Each extra reading is best effort: one that fails is left out, never the whole report.
     */
    suspend fun report(context: Context): PresenceReport = withContext(Dispatchers.IO) { read(context, sdCardInTime(context)) }

    /** This phone's battery level and whether a charger is in, read now; null when Android doesn't say. */
    fun ownBattery(context: Context): Pair<Int, Boolean>? {
        val battery = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) ?: return null
        val level = percent(battery) ?: return null
        return level to (battery.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0)
    }

    private fun percent(battery: Intent): Int? {
        val level = battery.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = battery.getIntExtra(BatteryManager.EXTRA_SCALE, -1)
        return if (level >= 0 && scale > 0) (level * 100 / scale).coerceIn(0, 100) else null
    }

    private fun read(context: Context, sd: Pair<Long, Long>?): PresenceReport {
        val battery = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val plugged = battery?.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) ?: 0
        val temp = battery?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Int.MIN_VALUE) ?: Int.MIN_VALUE
        val caps = activeCaps(context)
        val mem = safe { memory(context) }
        val storage = safe { storage() }
        val addresses = safe { addresses(context) }
        val power = context.getSystemService(PowerManager::class.java)
        return PresenceReport(
            appVersion = BuildConfig.VERSION_NAME,
            battery = battery?.let(::percent),
            charging = if (battery != null) plugged != 0 else null,
            network = caps?.let { network(it) },
            memUsedBytes = mem?.first,
            memTotalBytes = mem?.second,
            uptimeSec = SystemClock.elapsedRealtime() / 1000,
            os = "Android ${Build.VERSION.RELEASE}",
            storageUsedBytes = storage?.first,
            storageTotalBytes = storage?.second,
            // Tenths of a degree; some phones report 0 when they have no sensor.
            batteryTempC = if (temp != Int.MIN_VALUE && temp != 0) temp / 10.0 else null,
            batteryHealth = battery?.getIntExtra(BatteryManager.EXTRA_HEALTH, 0)?.let { health(it) },
            plug = plug(plugged),
            chargeFullSec = if (plugged != 0) safe { chargeFullSec(context) } else null,
            batteryW = battery?.let { b -> safe { batteryW(context, b) } },
            powerSave = power?.let { safe { it.isPowerSaveMode } },
            thermal = power?.let { safe { thermal(it) } },
            signal = caps?.let { safe { signal(it) } },
            linkMbps = caps?.let { safe { linkMbps(it) } },
            forwarding = MeshPrefs(context).forwardEnabled() && NotificationForwarder.hasAccess(context),
            dnd = safe { dnd(context) },
            sdUsedBytes = sd?.first,
            sdTotalBytes = sd?.second,
            lanIpv4 = addresses?.first,
            tailnetIpv4 = addresses?.second,
            adbEnabled = safe { Settings.Global.getInt(context.contentResolver, Settings.Global.ADB_ENABLED, 0) == 1 },
        )
    }

    /**
     * This phone's Wi-Fi/Ethernet IPv4 and its Tailscale address (DECISIONS M-93), for a PC's screen control over adb.
     * The same networks [io.github.jeiel85.homebase.net.NetworkProbe] reads; mobile data has no address a PC can reach.
     */
    private fun addresses(context: Context): Pair<String?, String?> {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return null to null
        var lan: String? = null
        var tailnet: String? = null
        @Suppress("DEPRECATION") // allNetworks is the only synchronous snapshot of every network.
        for (network in cm.allNetworks) {
            val caps = cm.getNetworkCapabilities(network) ?: continue
            val links = cm.getLinkProperties(network)?.linkAddresses ?: continue
            val vpn = caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
            val local = caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)
            for (la in links) {
                val a = la.address as? Inet4Address ?: continue
                val b = a.address
                val ip = ((b[0].toInt() and 0xFF) shl 24) or ((b[1].toInt() and 0xFF) shl 16) or
                    ((b[2].toInt() and 0xFF) shl 8) or (b[3].toInt() and 0xFF)
                if (vpn) {
                    if (tailnet == null && RouteSelector.isTailnet(ip)) tailnet = a.hostAddress
                } else if (local && lan == null) {
                    lan = a.hostAddress
                }
            }
        }
        return lan to tailnet
    }

    private inline fun <T> safe(block: () -> T?): T? = try {
        block()
    } catch (e: Exception) {
        null
    }

    private fun activeCaps(context: Context): NetworkCapabilities? {
        val cm = context.getSystemService(ConnectivityManager::class.java) ?: return null
        return cm.getNetworkCapabilities(cm.activeNetwork)
    }

    private fun network(caps: NetworkCapabilities): String? = when {
        caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) -> "wifi"
        caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> "cellular"
        caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> "ethernet"
        else -> null
    }

    /** Used and total RAM. */
    private fun memory(context: Context): Pair<Long, Long>? {
        val am = context.getSystemService(ActivityManager::class.java) ?: return null
        val info = ActivityManager.MemoryInfo().also { am.getMemoryInfo(it) }
        return if (info.totalMem > 0) (info.totalMem - info.availMem).coerceAtLeast(0) to info.totalMem else null
    }

    /** Used and total space of the data partition (where apps and photos live). */
    private fun storage(): Pair<Long, Long>? {
        val fs = StatFs(Environment.getDataDirectory().path)
        val total = fs.totalBytes
        return if (total > 0) (total - fs.availableBytes).coerceAtLeast(0) to total else null
    }

    /**
     * Used and total space of an inserted SD card (DECISIONS M-88): the first removable volume that is mounted.
     * The app's own folder on each volume is the one path Android lets an app measure there without a
     * storage permission; an SD card adopted as internal storage is part of the data partition and not listed.
     */
    private fun sdCard(context: Context): Pair<Long, Long>? {
        val dirs = context.getExternalFilesDirs(null).toList()
        val storageManager = context.getSystemService(StorageManager::class.java)
        val i = pickSdCard(
            dirs.map { dir ->
                dir?.let {
                    Volume(
                        removable = safe { Environment.isExternalStorageRemovable(it) } == true,
                        mounted = safe { Environment.getExternalStorageState(it) } == Environment.MEDIA_MOUNTED,
                        usb = isUsbDrive(safe { storageManager?.getStorageVolume(it)?.getDescription(context) }),
                    )
                }
            },
        ) ?: return null
        val fs = StatFs(dirs[i]!!.path)
        val total = fs.totalBytes
        return if (total > 0) (total - fs.availableBytes).coerceAtLeast(0) to total else null
    }

    /** How long a report waits for the SD card (#162): a worn or failing card can take many seconds to answer. */
    private const val SD_WAIT_MS = 2_000L
    private val sdScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var sdReading: Deferred<Pair<Long, Long>?>? = null

    /**
     * [sdCard] within [SD_WAIT_MS], else null: that report goes without it. A read that hangs can't be stopped, so it is
     * left running and the next report waits on the same one instead of blocking another thread.
     */
    private suspend fun sdCardInTime(context: Context): Pair<Long, Long>? {
        val app = context.applicationContext
        val reading = synchronized(sdScope) {
            sdReading?.takeIf { it.isActive } ?: sdScope.async { safe { sdCard(app) } }.also { sdReading = it }
        }
        return withTimeoutOrNull(SD_WAIT_MS) { reading.await() }
    }

    /** One of the app's external folders as Android describes its volume (null in the list: a volume not available). */
    internal data class Volume(val removable: Boolean, val mounted: Boolean, val usb: Boolean = false)

    /**
     * Whether a volume is a USB drive rather than an SD card. Android has no public flag for it; its own name for the
     * volume says so ("USB drive", "SanDisk USB 드라이브"), with "USB" spelled the same in every language.
     */
    internal fun isUsbDrive(description: String?): Boolean = description?.contains("USB", ignoreCase = true) == true

    /**
     * Which of `getExternalFilesDirs`' folders is the SD card (#162): never the first (the phone's own shared storage),
     * then the first that is removable, mounted and not a USB drive. Null when none is.
     */
    internal fun pickSdCard(volumes: List<Volume?>): Int? =
        volumes.withIndex().drop(1).firstOrNull { (_, v) -> v != null && v.removable && v.mounted && !v.usb }?.index

    internal fun health(code: Int): String? = when (code) {
        BatteryManager.BATTERY_HEALTH_GOOD -> "good"
        BatteryManager.BATTERY_HEALTH_OVERHEAT -> "overheat"
        BatteryManager.BATTERY_HEALTH_DEAD -> "dead"
        BatteryManager.BATTERY_HEALTH_OVER_VOLTAGE -> "over_voltage"
        BatteryManager.BATTERY_HEALTH_COLD -> "cold"
        BatteryManager.BATTERY_HEALTH_UNSPECIFIED_FAILURE -> "failure"
        else -> null
    }

    internal fun plug(plugged: Int): String? = when (plugged) {
        BatteryManager.BATTERY_PLUGGED_AC -> "ac"
        BatteryManager.BATTERY_PLUGGED_USB -> "usb"
        BatteryManager.BATTERY_PLUGGED_WIRELESS -> "wireless"
        8 -> "dock" // BATTERY_PLUGGED_DOCK, API 33
        else -> null
    }

    /**
     * Watts into the battery (positive, charging) or out of it (negative), from the current and voltage
     * Android reports (DECISIONS M-97). What the battery takes, not what the charger is rated for.
     */
    private fun batteryW(context: Context, battery: Intent): Double? {
        val bm = context.getSystemService(BatteryManager::class.java) ?: return null
        val current = bm.getIntProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW)
        val status = battery.getIntExtra(BatteryManager.EXTRA_STATUS, -1)
        val prefs = MeshPrefs(context)
        val known = prefs.currentUnit()
        val unit = learnUnit(known, current, status)
        if (unit != known) prefs.setCurrentUnit(unit)
        return batteryWatts(current, battery.getIntExtra(BatteryManager.EXTRA_VOLTAGE, -1), status, unit)
    }

    /**
     * What a reading says about the unit this phone reports current in (#172), given what was [known]. 100 000 and up
     * can only be µA (as mA it would be 100 A), and that settles it for good. While charging, 100 to 9 999 is taken
     * as mA (as µA that is under 10 mA, no charging) unless µA was ever seen: such a phone at the very end of a charge.
     */
    internal fun learnUnit(known: CurrentUnit, current: Int, status: Int): CurrentUnit {
        if (current == Int.MIN_VALUE || known == CurrentUnit.MICRO) return known
        val magnitude = kotlin.math.abs(current.toLong())
        return when {
            magnitude >= 100_000 -> CurrentUnit.MICRO
            status == BatteryManager.BATTERY_STATUS_CHARGING && magnitude in 100 until 10_000 -> CurrentUnit.MILLI
            else -> known
        }
    }

    /** More than any phone battery takes: a misread unit, left out. */
    internal const val MAX_PHONE_W = 200.0

    /**
     * [current] as `BATTERY_PROPERTY_CURRENT_NOW` gives it, [voltage] as `EXTRA_VOLTAGE`, [status] as `EXTRA_STATUS`.
     * Phones differ in what they put there, so the units and the sign are worked out rather than trusted:
     * - current is µA by the docs, but some phones give mA: while charging, a magnitude under 10 000 is read as mA
     *   (10 mA in µA is no charging at all). On battery the same small figure could be either — an idle phone's few
     *   mA in µA, or a busy one's hundreds of mA — so it is left out rather than guessed, unless [unit] is known by
     *   now ([learnUnit]);
     * - voltage is mV by the docs, but some give V or µV;
     * - the sign follows the charging status, since phones disagree on which way current is positive.
     * Null when the phone does not say (unsupported, 0, full or unknown status) or the result is implausible.
     */
    internal fun batteryWatts(current: Int, voltage: Int, status: Int, unit: CurrentUnit = CurrentUnit.UNKNOWN): Double? {
        if (current == Int.MIN_VALUE || current == 0 || voltage <= 0) return null
        // Plugged in but held (a charge limit such as Samsung's 85 % protection), full or unknown: nothing to show.
        val sign = when (status) {
            BatteryManager.BATTERY_STATUS_CHARGING -> 1
            BatteryManager.BATTERY_STATUS_DISCHARGING -> -1
            else -> return null
        }
        val magnitude = kotlin.math.abs(current.toLong())
        val amps = when {
            unit == CurrentUnit.MICRO -> magnitude / 1_000_000.0
            unit == CurrentUnit.MILLI -> magnitude / 1_000.0
            magnitude >= 10_000 -> magnitude / 1_000_000.0
            sign > 0 -> magnitude / 1_000.0
            else -> return null
        }
        val volts = when {
            voltage < 100 -> voltage.toDouble()
            voltage > 100_000 -> voltage / 1_000_000.0
            else -> voltage / 1_000.0
        }
        val watts = amps * volts
        if (watts > MAX_PHONE_W) return null
        return sign * Math.round(watts * 10) / 10.0
    }

    private fun chargeFullSec(context: Context): Long? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.P) return null
        val bm = context.getSystemService(BatteryManager::class.java) ?: return null
        val ms = bm.computeChargeTimeRemaining()
        return if (ms > 0) ms / 1000 else null
    }

    private fun thermal(power: PowerManager): String? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return null
        return when (power.currentThermalStatus) {
            PowerManager.THERMAL_STATUS_NONE -> "none"
            PowerManager.THERMAL_STATUS_LIGHT -> "light"
            PowerManager.THERMAL_STATUS_MODERATE -> "moderate"
            PowerManager.THERMAL_STATUS_SEVERE -> "severe"
            PowerManager.THERMAL_STATUS_CRITICAL -> "critical"
            PowerManager.THERMAL_STATUS_EMERGENCY -> "emergency"
            PowerManager.THERMAL_STATUS_SHUTDOWN -> "shutdown"
            else -> null
        }
    }

    /** 0–4 bars from the signal strength Android attaches to the active network (no location permission). */
    private fun signal(caps: NetworkCapabilities): Int? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return null
        return signalBars(caps.signalStrength, caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI))
    }

    /** Bars for an RSSI-like dBm value; Wi-Fi and mobile networks use different scales. */
    internal fun signalBars(dbm: Int, wifi: Boolean): Int? {
        if (dbm == Int.MIN_VALUE || dbm >= 0) return null // NetworkCapabilities.SIGNAL_STRENGTH_UNSPECIFIED
        val steps = if (wifi) intArrayOf(-88, -77, -66, -55) else intArrayOf(-115, -105, -95, -85)
        return steps.count { dbm >= it }
    }

    private fun linkMbps(caps: NetworkCapabilities): Int? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return null
        val wifi = caps.transportInfo as? WifiInfo ?: return null
        return wifi.linkSpeed.takeIf { it > 0 }
    }

    private fun dnd(context: Context): Boolean? {
        val nm = context.getSystemService(NotificationManager::class.java) ?: return null
        return nm.currentInterruptionFilter.let { it != NotificationManager.INTERRUPTION_FILTER_ALL && it != NotificationManager.INTERRUPTION_FILTER_UNKNOWN }
    }

    /**
     * How often the PC list's poll (every 15 s) re-sends an unchanged state to a PC. Inside the PC's
     * online window (2 min) and this phone's [FRESH_MS], so neither side sees the other go stale.
     */
    const val RESEND_MS = 60_000L

    /** What was last reported to a PC, and when (elapsedRealtime). */
    private class Sent(val report: PresenceReport, val atElapsed: Long)

    private val lastSent = ConcurrentHashMap<String, Sent>()

    /**
     * For the PC list's poll: reports to [pc] only when this phone's state changed since the last report
     * to it, [RESEND_MS] has passed, or [force] (pull to refresh) — the same battery and network every
     * 15 s tells the PC nothing new.
     */
    suspend fun reportIfDue(context: Context, api: HomebaseApi, pc: PcEntry, force: Boolean = false) {
        val report = report(context)
        val last = lastSent[pc.pcId]
        if (force || presenceDue(last?.report, last?.atElapsed, report, SystemClock.elapsedRealtime())) send(api, pc, report)
    }

    /**
     * Whether [report] should go to a PC that last got [last] at [lastAt]: new, noticeably changed
     * ([PresenceReport.noticeable]), or [RESEND_MS] old. Memory, uptime and the like change on every
     * poll and would otherwise send a report every 15 s.
     */
    fun presenceDue(last: PresenceReport?, lastAt: Long?, report: PresenceReport, now: Long): Boolean =
        last == null || lastAt == null || report.noticeable() != last.noticeable() || now - lastAt >= RESEND_MS || now < lastAt

    /** Reports to one PC; failures are quiet (the PC list already shows reachability). */
    private suspend fun send(api: HomebaseApi, pc: PcEntry, report: PresenceReport) {
        val generation = generationOf(pc.pcId)
        try {
            val devices = api.presence(pc, report)
            // Also a PC too old for presence (null): asking it again every 15 s would not change that.
            if (!stillKnown(pc.pcId, generation)) return
            lastSent[pc.pcId] = Sent(report, SystemClock.elapsedRealtime())
            if (devices != null) keep(pc.pcId, generation, devices)
        } catch (e: Exception) {
            Log.i(TAG, "presence to ${pc.name} skipped: ${e.message}")
        }
    }

    suspend fun reportAll(context: Context, api: HomebaseApi, store: PcStore) = coroutineScope {
        val report = report(context)
        store.all().map { async { send(api, it, report) } }.awaitAll()
    }

    /**
     * Bumped by [forget] (#163): a report already on its way when the user deleted the PC must not put the PC's
     * device list back — the empty list would show that PC's devices with no PC above them.
     */
    private val generations = ConcurrentHashMap<String, Long>()

    internal fun generationOf(pcId: String): Long = generations[pcId] ?: 0L

    private fun stillKnown(pcId: String, generation: Long) = generationOf(pcId) == generation

    /** Stores [devices] as [pcId]'s list unless the PC was forgotten since [generation] was read; true when stored. */
    internal fun keep(pcId: String, generation: Long, devices: DevicesResponse): Boolean {
        var stored = false
        _hubs.update {
            stored = stillKnown(pcId, generation)
            if (stored) it + (pcId to HubView(devices, System.currentTimeMillis())) else it
        }
        return stored
    }

    fun forget(pcId: String) {
        generations.merge(pcId, 1L, Long::plus)
        _hubs.update { it - pcId }
        lastSent.remove(pcId)
    }

    /**
     * A device seen through one or more PCs. [via] names the PC(s) that listed it; [name] is what to show —
     * the group's alias for it (DECISIONS M-95), else the name it reports. With [self] it is this phone itself
     * ([thisDevice]) and [via] names the PCs it is paired with.
     */
    data class OtherDevice(
        val entry: DeviceEntry,
        val via: List<String>,
        val name: String = entry.name,
        val self: Boolean = false,
    ) {
        /** The same device whichever PC listed it (each PC knows it under its own deviceId). */
        val key: String get() = if (self) SELF_KEY else keyOf(entry)
    }

    private const val SELF_KEY = "self"

    private fun keyOf(d: DeviceEntry) = "${d.kind}|${d.name}|${d.model ?: ""}"

    /**
     * Which of two PCs' copies of one device to show: the online one, then one that still holds a report
     * (a hub that restarted keeps the device's last-seen time but not its report — the detail would be
     * empty), then the most recently seen (ISO-8601 instants compare as strings only within one offset;
     * the PC always writes +00:00).
     */
    private fun fresher(d: DeviceEntry, prev: DeviceEntry): Boolean = when {
        d.online != prev.online -> d.online
        (d.status != null) != (prev.status != null) -> d.status != null
        else -> (d.lastSeenAt ?: "") > (prev.lastSeenAt ?: "")
    }

    /**
     * Every device the PCs know, without this phone itself and without the PCs already in the list
     * (they have their own cards). A device listed by two PCs (a phone paired with both) shows once,
     * with its freshest state. "Online" from a PC answer older than [FRESH_MS] (that PC is out of
     * reach now) is not trusted: nobody can vouch for the device any more. Each shows under the group's
     * alias for it from [aliases] ([GroupAliases], DECISIONS M-95) — what the PCs' dashboards show.
     */
    fun otherDevices(
        hubs: Map<String, HubView>,
        myPcs: List<PcEntry>,
        now: Long = System.currentTimeMillis(),
        aliases: Map<String, GroupAlias> = emptyMap(),
    ): List<OtherDevice> {
        val myDeviceIds = myPcs.map { it.deviceId }.toSet()
        val myPcNames = myPcs.map { it.name.lowercase() }.toSet() + hubs.values.map { it.response.hub.pcName.lowercase() }
        val merged = LinkedHashMap<String, OtherDevice>()
        for ((pcId, view) in hubs) {
            val response = view.response
            val stale = now - view.receivedAt > FRESH_MS
            val mine = myPcs.firstOrNull { it.pcId == pcId }
            // The user's alias first; else the PC's current name (it may have been renamed since pairing).
            val hubName = mine?.shownName(response.hub.pcName) ?: response.hub.pcName.ifBlank { "PC" }
            for (listed in response.devices) {
                val d = if (stale && listed.online) listed.copy(online = false) else listed
                if (d.deviceId in myDeviceIds) continue
                if (d.kind == DeviceKind.PC && d.name.lowercase() in myPcNames) continue
                val key = keyOf(d)
                val prev = merged[key]
                merged[key] = when {
                    prev == null -> OtherDevice(d, listOf(hubName))
                    fresher(d, prev.entry) -> OtherDevice(d, prev.via + hubName)
                    else -> prev.copy(via = prev.via + hubName)
                }
            }
        }
        return merged.values
            .map { it.copy(name = shownName(it.entry, aliases)) }
            .sortedWith(compareBy({ it.entry.kind != DeviceKind.PC }, { !it.entry.online }, { it.name }))
    }

    /**
     * This phone as an entry of its own device list (DECISIONS M-112): [status] is read here, not relayed. It goes by
     * the name the PCs know it under — the one given at pairing, which its alias is filed under — or by
     * [deviceName] and [model], what pairing sends, until a PC has answered.
     */
    fun thisDevice(
        status: DeviceStatus?,
        hubs: Map<String, HubView>,
        myPcs: List<PcEntry>,
        deviceName: String,
        model: String,
        aliases: Map<String, GroupAlias> = emptyMap(),
    ): OtherDevice {
        // In the order of the PC list, not of who answered first, so the name doesn't depend on that.
        val known = myPcs.firstNotNullOfOrNull { pc -> hubs[pc.pcId]?.response?.devices?.firstOrNull { it.deviceId == pc.deviceId } }
        val entry = DeviceEntry(
            deviceId = known?.deviceId.orEmpty(),
            name = known?.name?.ifBlank { null } ?: deviceName,
            kind = DeviceKind.PHONE,
            model = known?.model ?: model,
            lastSeenAt = null,
            online = true,
            status = status,
        )
        return OtherDevice(entry, myPcs.map { it.displayName }, shownName(entry, aliases), self = true)
    }

    /** The group's alias for [d] (by its group key — `pc:<pcId>`, or a phone's name and model), else its name. */
    internal fun shownName(d: DeviceEntry, aliases: Map<String, GroupAlias>): String {
        if (aliases.isEmpty()) return d.name
        val key = if (d.kind == DeviceKind.PC) d.pcId?.let(GroupAlias::pcKey) else GroupAliases.phoneKey(d.name, d.model)
        return GroupAliases.resolve(aliases, key, d.kind, d.name) ?: d.name
    }
}
