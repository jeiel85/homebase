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
 * What the pinned notification shows (DECISIONS M-113, M-114): per paired PC when it last answered and the batteries it knew, so a device keeps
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
    private fun name(r: BatteryReading, myPcs: List<PcEntry>, aliases: Map<String, GroupAlias>): String =
        myPcs.firstOrNull { GroupAlias.pcKey(it.pcId) == r.key }?.displayName
            ?: GroupAliases.resolve(aliases, r.key, r.kind, r.name)
            ?: r.name

    /** What the notification says: its title, and the text folded and unfolded. */
    data class Text(val title: String, val folded: String, val unfolded: String)

    /**
     * The PCs connected now, as in KDE Connect's own pinned notification, with the other devices' batteries (DECISIONS M-114,
     * M-115). Connected: paired PCs that answered within [MeshSync.FRESH_MS]; one that didn't is left out altogether, its
     * battery too. Folded, connected PCs without a battery, then the batteries — "데스크톱 · 태블릿 18% · S24 95% ⚡", an old
     * value with its time. Unfolded, a line a device: the connected PCs, then the others and when they reported.
     */
    fun text(board: Map<String, PcBatteries>, myPcs: List<PcEntry>, aliases: Map<String, GroupAlias>, now: Long, zone: ZoneId): Text {
        val connected = myPcs.filter { pc -> board[pc.pcId]?.let { now - it.receivedAt in -MeshSync.FRESH_MS..MeshSync.FRESH_MS } == true }
        val gone = (myPcs - connected.toSet()).map { GroupAlias.pcKey(it.pcId) }
        val devices = devices(board, now).filter { it.key !in gone }
        val pcKeys = connected.map { GroupAlias.pcKey(it.pcId) }
        val pcLines = connected.zip(pcKeys) { pc, key ->
            val battery = devices.firstOrNull { it.key == key }
            "${if (battery != null) level(pc.displayName, battery) else pc.displayName} · 연결됨"
        }
        val otherLines = devices.filter { it.key !in pcKeys }.map { "${level(name(it, myPcs, aliases), it)} · ${time(it.at, now, zone)} 보고" }
        val plain = connected.filter { pc -> devices.none { it.key == GroupAlias.pcKey(pc.pcId) } }.map { it.displayName }
        val batteries = devices.map { level(name(it, myPcs, aliases), it) + if (now - it.at > OLD_MS) " (${time(it.at, now, zone)})" else "" }
        val folded = (plain + batteries).joinToString(" · ").ifEmpty { "PC ${myPcs.size}대 중 0대 연결됨" }
        return Text(
            title = if (connected.isEmpty()) "연결된 PC 없음" else "연결된 기기",
            folded = folded,
            unfolded = (pcLines + otherLines).joinToString("\n").ifEmpty { folded },
        )
    }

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
