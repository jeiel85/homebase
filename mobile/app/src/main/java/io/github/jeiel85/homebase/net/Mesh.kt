package io.github.jeiel85.homebase.net

import org.json.JSONArray
import org.json.JSONObject

/*
 * Devices sharing state and notifications through a hub PC (DECISIONS M-27, M-28).
 * Wire shapes: docs/mobile-protocol/presence.v1.json, devices.v1.json, device-notification.v1.json.
 */

object DeviceKind {
    const val PHONE = "phone"
    const val PC = "pc"
}

/**
 * One device's last report; every field may be missing. The fields after [uptimeSec] are what a phone
 * adds to its report since v0.34.0 (DECISIONS M-46) — a PC also sends [os] — and the hub passes them on
 * in its device list; the detail of a device reached through a PC shows them (M-89).
 */
data class DeviceStatus(
    val appVersion: String? = null,
    val battery: Int? = null,
    val charging: Boolean? = null,
    val network: String? = null,
    val cpuPct: Double? = null,
    val memUsedBytes: Long? = null,
    val memTotalBytes: Long? = null,
    val uptimeSec: Long? = null,
    val os: String? = null,
    val storageUsedBytes: Long? = null,
    val storageTotalBytes: Long? = null,
    val batteryTempC: Double? = null,
    val batteryHealth: String? = null,
    val plug: String? = null,
    val chargeFullSec: Long? = null,
    val powerSave: Boolean? = null,
    val thermal: String? = null,
    val signal: Int? = null,
    val linkMbps: Int? = null,
    val forwarding: Boolean? = null,
    val dnd: Boolean? = null,
    /** An inserted SD card (v0.68.0, DECISIONS M-88); missing without one or from an older app. */
    val sdUsedBytes: Long? = null,
    val sdTotalBytes: Long? = null,
    /**
     * Watts into the battery (positive, charging) or out of it (negative) (v0.72.0, DECISIONS M-97). A laptop PC
     * also reports [battery], [charging] (on AC power) and [plug] `ac` with it.
     */
    val batteryW: Double? = null,
) {
    companion object {
        fun parse(o: JSONObject?): DeviceStatus? = o?.let {
            DeviceStatus(
                appVersion = it.optStringOrNull("appVersion"),
                battery = it.optIntOrNull("battery"),
                charging = it.optBooleanOrNull("charging"),
                network = it.optStringOrNull("network"),
                cpuPct = it.optDoubleOrNull("cpuPct"),
                memUsedBytes = it.optLongOrNull("memUsedBytes"),
                memTotalBytes = it.optLongOrNull("memTotalBytes"),
                uptimeSec = it.optLongOrNull("uptimeSec"),
                os = it.optStringOrNull("os"),
                storageUsedBytes = it.optLongOrNull("storageUsedBytes"),
                storageTotalBytes = it.optLongOrNull("storageTotalBytes"),
                batteryTempC = it.optDoubleOrNull("batteryTempC"),
                batteryHealth = it.optStringOrNull("batteryHealth"),
                plug = it.optStringOrNull("plug"),
                chargeFullSec = it.optLongOrNull("chargeFullSec"),
                powerSave = it.optBooleanOrNull("powerSave"),
                thermal = it.optStringOrNull("thermal"),
                signal = it.optIntOrNull("signal"),
                linkMbps = it.optIntOrNull("linkMbps"),
                forwarding = it.optBooleanOrNull("forwarding"),
                dnd = it.optBooleanOrNull("dnd"),
                sdUsedBytes = it.optLongOrNull("sdUsedBytes"),
                sdTotalBytes = it.optLongOrNull("sdTotalBytes"),
                batteryW = it.optDoubleOrNull("batteryW"),
            )
        }
    }
}

/** [pcId]: a linked PC's own id (hub v0.38.0+, DECISIONS M-51), so the group's alias for it is found by key. */
data class DeviceEntry(
    val deviceId: String,
    val name: String,
    val kind: String,
    val model: String?,
    val lastSeenAt: String?,
    val online: Boolean,
    val status: DeviceStatus?,
    val pcId: String? = null,
)

data class HubEntry(val pcId: String, val pcName: String, val agentVersion: String, val status: DeviceStatus?)

/** `POST /api/v1/presence` and `GET /api/v1/devices`. */
data class DevicesResponse(val hub: HubEntry, val devices: List<DeviceEntry>) {
    companion object {
        fun parse(json: String): DevicesResponse {
            val o = JSONObject(json)
            val schema = o.optInt("schema")
            if (schema != SCHEMA) throw ProtocolException("Unsupported devices schema $schema")
            val h = o.getJSONObject("hub")
            return DevicesResponse(
                HubEntry(h.optString("pcId"), h.optString("pcName"), h.optString("agentVersion"), DeviceStatus.parse(h.optJSONObject("status"))),
                o.optJSONArray("devices").objects().map {
                    DeviceEntry(
                        deviceId = it.optString("deviceId"),
                        name = it.optString("name"),
                        kind = if (it.optString("kind") == DeviceKind.PC) DeviceKind.PC else DeviceKind.PHONE,
                        model = it.optStringOrNull("model"),
                        lastSeenAt = it.optStringOrNull("lastSeenAt"),
                        online = it.optBoolean("online"),
                        status = DeviceStatus.parse(it.optJSONObject("status")),
                        pcId = it.optStringOrNull("pcId"),
                    )
                },
            )
        }
    }
}

/**
 * What this phone reports about itself (`POST /api/v1/presence`). The fields after [network] came with
 * v0.34.0 (DECISIONS M-46): the PC's device page shows them; the PC drops a value out of range.
 */
data class PresenceReport(
    val appVersion: String,
    val battery: Int?,
    val charging: Boolean?,
    val network: String?,
    val memUsedBytes: Long? = null,
    val memTotalBytes: Long? = null,
    val uptimeSec: Long? = null,
    val os: String? = null,
    val storageUsedBytes: Long? = null,
    val storageTotalBytes: Long? = null,
    val batteryTempC: Double? = null,
    val batteryHealth: String? = null,
    /** `ac`, `usb`, `wireless` or `dock` while plugged in. */
    val plug: String? = null,
    /** Seconds until full while charging, when Android estimates it. */
    val chargeFullSec: Long? = null,
    val powerSave: Boolean? = null,
    /** `none` … `shutdown` (PowerManager thermal status, Android 10+). */
    val thermal: String? = null,
    /** Wi-Fi or mobile signal, 0–4 bars. */
    val signal: Int? = null,
    /** Wi-Fi link speed. */
    val linkMbps: Int? = null,
    /** This phone forwards its notifications to the PCs (on and allowed). */
    val forwarding: Boolean? = null,
    /** Do Not Disturb is on. */
    val dnd: Boolean? = null,
    /** An inserted SD card's used and total space (v0.68.0, DECISIONS M-88); left out without one. */
    val sdUsedBytes: Long? = null,
    val sdTotalBytes: Long? = null,
    /**
     * Where this phone's adb can be reached for screen control from a PC (DECISIONS M-93): its Wi-Fi/Ethernet IPv4
     * and its Tailscale address. The PC keeps them to itself; they never go on to other devices.
     */
    val lanIpv4: String? = null,
    val tailnetIpv4: String? = null,
    /** USB debugging (adb) is on in the developer options. */
    val adbEnabled: Boolean? = null,
    /** Watts into the battery (positive, charging) or out of it (negative) (DECISIONS M-97). */
    val batteryW: Double? = null,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("schema", SCHEMA)
        .put("kind", DeviceKind.PHONE)
        .put("appVersion", appVersion)
        .apply {
            battery?.let { put("battery", it) }
            charging?.let { put("charging", it) }
            network?.let { put("network", it) }
            memUsedBytes?.let { put("memUsedBytes", it) }
            memTotalBytes?.let { put("memTotalBytes", it) }
            uptimeSec?.let { put("uptimeSec", it) }
            os?.let { put("os", it) }
            storageUsedBytes?.let { put("storageUsedBytes", it) }
            storageTotalBytes?.let { put("storageTotalBytes", it) }
            batteryTempC?.let { put("batteryTempC", it) }
            batteryHealth?.let { put("batteryHealth", it) }
            plug?.let { put("plug", it) }
            chargeFullSec?.let { put("chargeFullSec", it) }
            powerSave?.let { put("powerSave", it) }
            thermal?.let { put("thermal", it) }
            signal?.let { put("signal", it) }
            linkMbps?.let { put("linkMbps", it) }
            forwarding?.let { put("forwarding", it) }
            dnd?.let { put("dnd", it) }
            sdUsedBytes?.let { put("sdUsedBytes", it) }
            sdTotalBytes?.let { put("sdTotalBytes", it) }
            lanIpv4?.let { put("lanIpv4", it) }
            tailnetIpv4?.let { put("tailnetIpv4", it) }
            adbEnabled?.let { put("adbEnabled", it) }
            batteryW?.let { put("batteryW", it) }
        }

    /** The same state as a PC would relay it to another device, for this phone's own card (DECISIONS M-112). */
    fun toStatus() = DeviceStatus(
        appVersion = appVersion,
        battery = battery,
        charging = charging,
        network = network,
        memUsedBytes = memUsedBytes,
        memTotalBytes = memTotalBytes,
        uptimeSec = uptimeSec,
        os = os,
        storageUsedBytes = storageUsedBytes,
        storageTotalBytes = storageTotalBytes,
        batteryTempC = batteryTempC,
        batteryHealth = batteryHealth,
        plug = plug,
        chargeFullSec = chargeFullSec,
        powerSave = powerSave,
        thermal = thermal,
        signal = signal,
        linkMbps = linkMbps,
        forwarding = forwarding,
        dnd = dnd,
        sdUsedBytes = sdUsedBytes,
        sdTotalBytes = sdTotalBytes,
        batteryW = batteryW,
    )

    /**
     * What makes a report worth sending before [MeshSync.RESEND_MS] has passed: the state a person
     * notices, an SD card put in or taken out included. Memory, storage, uptime and temperature move all the time and
     * ride along once a minute.
     */
    fun noticeable(): List<Any?> =
        listOf(battery, charging, network, plug, powerSave, thermal, forwarding, dnd, signal, lanIpv4, tailnetIpv4, adbEnabled, sdTotalBytes)
}

/** A notification this phone forwards to a PC (`POST /api/v1/notifications`). */
data class DeviceNotification(
    val id: String,
    val app: String,
    val title: String,
    val body: String?,
    /** ISO-8601 instant. */
    val ts: String,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("schema", SCHEMA)
        .put("id", id)
        .put("app", app.take(MAX_APP))
        .put("title", title.take(MAX_TITLE))
        .apply { body?.let { put("body", it.take(MAX_BODY)) } }
        .put("ts", ts)

    companion object {
        // Same limits as the PC (DeviceNotification.Validate).
        const val MAX_APP = 64
        const val MAX_TITLE = 200
        const val MAX_BODY = 1000
    }
}

/**
 * What the PC knows about an AI coding session beyond its title (DECISIONS M-46). Every field is
 * optional: each comes from a file Claude Code or Codex writes for itself, and a PC older than
 * v0.34.0 sends none of it.
 */
data class AgentInfo(
    /** [BUSY], [WAITING] or [IDLE]; null when the PC cannot tell. */
    val status: String? = null,
    val waitingFor: String? = null,
    val statusSince: String? = null,
    val model: String? = null,
    val effort: String? = null,
    val contextTokens: Long? = null,
    val contextWindow: Long? = null,
    val totalTokens: Long? = null,
    val lastTool: String? = null,
    val mode: String? = null,
    val prNumber: Int? = null,
    /** The session on claude.ai (Remote Control): open it to type to the session. */
    val remoteUrl: String? = null,
    val sessionId: String? = null,
) {
    /** Context in use as a share of the window, when both are known. */
    val contextShare: Float?
        get() = if (contextTokens != null && contextWindow != null && contextWindow > 0) {
            (contextTokens.toFloat() / contextWindow).coerceIn(0f, 1f)
        } else {
            null
        }

    companion object {
        const val BUSY = "busy"
        const val WAITING = "waiting"
        const val IDLE = "idle"

        fun parse(o: JSONObject?): AgentInfo? = o?.let {
            AgentInfo(
                status = it.optStringOrNull("status"),
                waitingFor = it.optStringOrNull("waitingFor"),
                statusSince = it.optStringOrNull("statusSince"),
                model = it.optStringOrNull("model"),
                effort = it.optStringOrNull("effort"),
                contextTokens = it.optLongOrNull("contextTokens"),
                contextWindow = it.optLongOrNull("contextWindow"),
                totalTokens = it.optLongOrNull("totalTokens"),
                lastTool = it.optStringOrNull("lastTool"),
                mode = it.optStringOrNull("mode"),
                prNumber = it.optIntOrNull("prNumber"),
                remoteUrl = it.optStringOrNull("remoteUrl")?.takeIf { url -> url.startsWith("https://claude.ai/") },
                sessionId = it.optStringOrNull("sessionId"),
            )
        }
    }
}

/** One entry of the work tab (DECISIONS M-26). [agent] is set for AI sessions by PCs from v0.34.0 (M-46). */
data class WorkItem(
    val kind: String,
    val app: String,
    val title: String,
    val detail: String?,
    val lastActivity: String?,
    val foreground: Boolean,
    val agent: AgentInfo? = null,
) {
    companion object {
        const val AGENT = "agent"
        const val BROWSER = "browser"
        const val DOCUMENT = "document"
        const val EDITOR = "editor"

        fun parseList(arr: JSONArray?): List<WorkItem>? = arr?.objects()?.map {
            WorkItem(
                kind = it.optString("kind"),
                app = it.optString("app"),
                title = it.optString("title"),
                detail = it.optStringOrNull("detail"),
                lastActivity = it.optStringOrNull("lastActivity"),
                foreground = it.optBoolean("foreground"),
                agent = AgentInfo.parse(it.optJSONObject("agent")),
            )
        }
    }
}

internal fun JSONObject.optStringOrNull(key: String): String? =
    if (has(key) && !isNull(key)) optString(key).ifBlank { null } else null

internal fun JSONObject.optIntOrNull(key: String): Int? = if (has(key) && !isNull(key)) optInt(key) else null

internal fun JSONObject.optLongOrNull(key: String): Long? = if (has(key) && !isNull(key)) optLong(key) else null

internal fun JSONObject.optDoubleOrNull(key: String): Double? =
    if (has(key) && !isNull(key)) optDouble(key).takeUnless { it.isNaN() } else null

internal fun JSONObject.optBooleanOrNull(key: String): Boolean? = if (has(key) && !isNull(key)) optBoolean(key) else null
