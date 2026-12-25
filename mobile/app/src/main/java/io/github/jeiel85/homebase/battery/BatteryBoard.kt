package io.github.jeiel85.homebase.battery

import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.mesh.GroupAliases
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.GroupAlias
import org.json.JSONArray
import org.json.JSONObject
import java.time.OffsetDateTime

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
 * What the pinned notification shows (DECISIONS M-113, M-114, M-117): per paired PC when it last answered and the batteries it knew, so a device keeps
 * its last value while its PC sleeps and goes once that PC answers without it. Pure; [BatteryNotifier] stores and shows it.
 */
internal object BatteryBoard {
    /** An older value says nothing about the device any more. */
    const val KEEP_MS = 24 * 3_600_000L

    /** A phone without the notification reports about every 30 minutes; past this its value is marked as the last known one. */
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

    /** The PC's own battery and those of the devices it lists, this phone left out: it is read on the spot. */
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
     * The notification of the user's 배터리 모아 app, word for word (DECISIONS M-117): "내 기기 3대" over "태블릿 18% · S24 95% ⚡", the
     * emptiest first, this phone ([self]) too; unfolded, a line a device. After the batteries come the connected PCs without
     * one, by name (M-114). Connected: paired PCs that answered within [MeshSync.FRESH_MS]; one that didn't is left out
     * altogether, its battery too.
     */
    fun text(board: Map<String, PcBatteries>, myPcs: List<PcEntry>, aliases: Map<String, GroupAlias>, self: BatteryReading?, now: Long): Text {
        val connected = myPcs.filter { pc -> board[pc.pcId]?.let { now - it.receivedAt in -MeshSync.FRESH_MS..MeshSync.FRESH_MS } == true }
        val gone = (myPcs - connected.toSet()).map { GroupAlias.pcKey(it.pcId) }
        val others = devices(board, now).filter { it.key !in gone }.map { it.copy(name = name(it, myPcs, aliases)) }
        val batteries = (others + listOfNotNull(self)).sortedWith(compareBy({ it.level }, { it.name })).map {
            "${it.name} ${it.level}%" + (if (it.charging) " ⚡" else "") + if (now - it.at > OLD_MS) " (마지막 확인)" else ""
        }
        val plain = connected.filter { pc -> others.none { it.key == GroupAlias.pcKey(pc.pcId) } }.map { it.displayName }
        val lines = batteries + plain
        return Text(
            title = if (lines.size <= (if (self == null) 0 else 1)) "다른 기기를 기다리고 있어요" else "내 기기 ${lines.size}대",
            folded = lines.joinToString(" · "),
            unfolded = lines.joinToString("\n"),
        )
    }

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
