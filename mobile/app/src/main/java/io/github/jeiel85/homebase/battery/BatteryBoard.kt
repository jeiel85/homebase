package io.github.jeiel85.homebase.battery

import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.mesh.GroupAliases
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.GroupAlias
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/**
 * One device's battery as it last reported it, at [at] (epoch ms). [key] is its group key, the same whichever PC listed it;
 * [deviceId] is what the PC that listed it calls it (the PC's own battery: empty).
 */
internal data class BatteryReading(
    val key: String,
    val deviceId: String,
    val kind: String,
    val name: String,
    val level: Int,
    val charging: Boolean,
    val at: Long,
)

/** What one PC last answered: when, and the batteries it knew. */
internal data class PcBatteries(val receivedAt: Long, val readings: List<BatteryReading>)

/**
 * The batteries behind the pinned notification (DECISIONS M-113): per paired PC what it last answered, so a device keeps
 * its last value while its PC sleeps and goes once that PC answers without it. Pure; [BatteryNotifier] stores and shows it.
 */
internal object BatteryBoard {
    /** An older value says nothing about the device any more. */
    const val KEEP_MS = 24 * 3_600_000L

    /** Phones report every 15 to 30 minutes; past this a value shows its time in the folded notification too. */
    const val OLD_MS = 3_600_000L

    /** [board] with the answers in [hubs] (this process's, so never older) taken in, and without PCs no longer in [myPcs]. */
    fun update(
        board: Map<String, PcBatteries>,
        hubs: Map<String, MeshSync.HubView>,
        myPcs: List<PcEntry>,
    ): Map<String, PcBatteries> {
        val next = LinkedHashMap<String, PcBatteries>()
        for (pc in myPcs) {
            val old = board[pc.pcId]
            val view = hubs[pc.pcId]
            (if (view != null) read(pc, view, old) else old)?.let { next[pc.pcId] = it }
        }
        return next
    }

    /** The PC's own battery and those of the devices it lists, this phone left out: its own is in the status bar. */
    private fun read(pc: PcEntry, view: MeshSync.HubView, old: PcBatteries?): PcBatteries {
        val readings = mutableListOf<BatteryReading>()
        val hub = view.response.hub
        hub.status?.let { s ->
            s.battery?.let {
                readings += BatteryReading(GroupAlias.pcKey(pc.pcId), "", DeviceKind.PC, hub.pcName.ifBlank { pc.name }, it, s.charging == true, view.receivedAt)
            }
        }
        for (d in view.response.devices) {
            if (d.deviceId == pc.deviceId) continue
            val status = d.status
            if (status == null) {
                // A PC that restarted lists its devices without their reports until the next ones come — a linked PC without
                // its pcId too, so its key can't be told; the PC's own id for the device stays the same.
                old?.readings?.firstOrNull { it.deviceId == d.deviceId }?.let { readings += it }
                continue
            }
            val key = if (d.kind == DeviceKind.PC) GroupAlias.pcKey(d.pcId ?: d.name) else GroupAliases.phoneKey(d.name, d.model)
            val level = status.battery ?: continue
            val at = d.lastSeenAt?.let { runCatching { OffsetDateTime.parse(it).toInstant().toEpochMilli() }.getOrNull() } ?: continue
            // The time is the PC's clock, which may run ahead of this phone's.
            readings += BatteryReading(key, d.deviceId, d.kind, d.name, level, status.charging == true, at.coerceAtMost(view.receivedAt))
        }
        return PcBatteries(view.receivedAt, readings)
    }

    /** Every device once, at its latest value, the emptiest first; values older than [KEEP_MS] are left out. */
    fun devices(board: Map<String, PcBatteries>, now: Long): List<BatteryReading> =
        board.values.flatMap { it.readings }
            .groupBy { it.key }
            .map { (_, same) -> same.maxBy { it.at } }
            .filter { now - it.at <= KEEP_MS }
            .sortedWith(compareBy({ it.level }, { it.name }))

    /** The name shown everywhere else: this phone's alias for a paired PC, else the group's (M-95), else its own. */
    fun name(r: BatteryReading, myPcs: List<PcEntry>, aliases: Map<String, GroupAlias>): String =
        myPcs.firstOrNull { GroupAlias.pcKey(it.pcId) == r.key }?.shownName(r.name)
            ?: GroupAliases.resolve(aliases, r.key, r.kind, r.name)
            ?: r.name

    /** Folded: "태블릿 18% · S24 95% ⚡", an old value with its time. */
    fun summary(devices: List<Pair<String, BatteryReading>>, now: Long, zone: ZoneId): String =
        devices.joinToString(" · ") { (name, r) -> level(name, r) + if (now - r.at > OLD_MS) " (${time(r.at, now, zone)})" else "" }

    /** Unfolded: a line a device, each with the time of its report. */
    fun lines(devices: List<Pair<String, BatteryReading>>, now: Long, zone: ZoneId): String =
        devices.joinToString("\n") { (name, r) -> "${level(name, r)} · ${time(r.at, now, zone)} 보고" }

    private fun level(name: String, r: BatteryReading) = "$name ${r.level}%" + if (r.charging) " ⚡" else ""

    /** A clock time, not "5분 전": nothing redraws the notification as the minutes pass. */
    private fun time(at: Long, now: Long, zone: ZoneId): String {
        val t = Instant.ofEpochMilli(at).atZone(zone)
        val today = t.toLocalDate() == Instant.ofEpochMilli(now).atZone(zone).toLocalDate()
        return (if (today) CLOCK else DATE_CLOCK).format(t)
    }

    private val CLOCK = DateTimeFormatter.ofPattern("HH:mm")
    private val DATE_CLOCK = DateTimeFormatter.ofPattern("MM.dd HH:mm")

    fun toJson(board: Map<String, PcBatteries>): String = JSONObject().apply {
        board.forEach { (pcId, b) ->
            val readings = JSONArray()
            b.readings.forEach {
                readings.put(
                    JSONObject().put("key", it.key).put("deviceId", it.deviceId).put("kind", it.kind).put("name", it.name)
                        .put("level", it.level).put("charging", it.charging).put("at", it.at),
                )
            }
            put(pcId, JSONObject().put("receivedAt", b.receivedAt).put("readings", readings))
        }
    }.toString()

    /** Empty when nothing was stored or it can't be read: the next answer fills it again. */
    fun parse(json: String?): Map<String, PcBatteries> {
        if (json.isNullOrBlank()) return emptyMap()
        return try {
            val o = JSONObject(json)
            o.keys().asSequence().associateWith { pcId ->
                val b = o.getJSONObject(pcId)
                val a = b.getJSONArray("readings")
                PcBatteries(
                    b.getLong("receivedAt"),
                    (0 until a.length()).map { i ->
                        a.getJSONObject(i).let {
                            BatteryReading(
                                it.getString("key"), it.getString("deviceId"), it.getString("kind"), it.getString("name"),
                                it.getInt("level"), it.getBoolean("charging"), it.getLong("at"),
                            )
                        }
                    },
                )
            }
        } catch (_: org.json.JSONException) {
            emptyMap()
        }
    }
}
