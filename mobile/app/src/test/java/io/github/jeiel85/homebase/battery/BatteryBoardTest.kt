package io.github.jeiel85.homebase.battery

import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.mesh.GroupAliases
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.DeviceEntry
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.DeviceStatus
import io.github.jeiel85.homebase.net.DevicesResponse
import io.github.jeiel85.homebase.net.GroupAlias
import io.github.jeiel85.homebase.net.HubEntry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant
import java.time.ZoneId

class BatteryBoardTest {
    private val zone = ZoneId.of("Asia/Seoul")
    private val now = Instant.parse("2026-12-25T05:30:00Z").toEpochMilli() // 14:30 in Seoul
    private val min = 60_000L

    private fun pc(id: String, deviceId: String) = PcEntry(id, "$id-NAME", emptyList(), deviceId, "token")

    private fun dev(id: String, name: String, battery: Int?, ageMin: Long, charging: Boolean = false, kind: String = DeviceKind.PHONE, pcId: String? = null) =
        DeviceEntry(id, name, kind, "M", Instant.ofEpochMilli(now - ageMin * min).toString(), false, DeviceStatus(battery = battery, charging = charging), pcId)

    private fun hub(pcId: String, battery: Int?, vararg devices: DeviceEntry, at: Long = now) =
        MeshSync.HubView(DevicesResponse(HubEntry(pcId, "$pcId-NAME", "0.76.0", DeviceStatus(battery = battery, charging = battery != null)), devices.toList()), at)

    private fun levels(board: Map<String, PcBatteries>, at: Long = now) = BatteryBoard.devices(board, at).map { it.name to it.level }

    @Test
    fun devices_with_a_battery_are_listed_emptiest_first_without_this_phone() {
        val board = BatteryBoard.update(
            emptyMap(),
            mapOf("A" to hub("A", 80, dev("me", "My phone", 5, 0), dev("s", "S24", 95, 17), dev("t", "Tab", 18, 3), dev("d", "DESKTOP", null, 0, kind = DeviceKind.PC, pcId = "D"))),
            listOf(pc("A", "me")),
        )
        assertEquals(listOf("Tab" to 18, "A-NAME" to 80, "S24" to 95), levels(board))
    }

    @Test
    fun a_device_two_pcs_know_shows_once_at_its_latest_value() {
        val mine = listOf(pc("A", "meA"), pc("B", "meB"))
        val board = BatteryBoard.update(
            emptyMap(),
            mapOf(
                // A's copy of the laptop B is older than what B says of itself.
                "A" to hub("A", null, dev("x", "S24", 60, 40), dev("b", "B-NAME", 70, 5, kind = DeviceKind.PC, pcId = "B")),
                "B" to hub("B", 68, dev("y", "S24", 55, 10)),
            ),
            mine,
        )
        assertEquals(listOf("S24" to 55, "B-NAME" to 68), levels(board))
    }

    @Test
    fun a_sleeping_pc_keeps_its_last_values_for_a_day_and_an_answer_without_a_device_drops_it() {
        val mine = listOf(pc("A", "me"))
        val first = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null, dev("s", "S24", 50, 0), dev("t", "Tab", 40, 0))), mine)
        val asleep = BatteryBoard.update(first, emptyMap(), mine)
        assertEquals(first, asleep)
        assertEquals(2, BatteryBoard.devices(asleep, now + 23 * 60 * min).size)
        assertTrue(BatteryBoard.devices(asleep, now + 25 * 60 * min).isEmpty())

        val gone = BatteryBoard.update(first, mapOf("A" to hub("A", null, dev("s", "S24", 49, 0))), mine)
        assertEquals(listOf("S24" to 49), levels(gone))
        assertTrue(BatteryBoard.update(first, emptyMap(), emptyList()).isEmpty())
    }

    @Test
    fun a_restarted_pc_that_lost_the_report_keeps_the_last_value() {
        val mine = listOf(pc("A", "me"))
        val laptop = dev("l", "LAPTOP", 70, 0, kind = DeviceKind.PC, pcId = "L")
        val first = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null, dev("s", "S24", 50, 0), laptop)), mine)
        // Without a report the PC doesn't know a linked PC's pcId either.
        val restarted = hub("A", null, dev("s", "S24", null, 0).copy(status = null), laptop.copy(status = null, pcId = null))
        val kept = BatteryBoard.update(first, mapOf("A" to restarted), mine)
        assertEquals(listOf("S24" to 50, "LAPTOP" to 70), levels(kept))
        assertEquals("pc:L", BatteryBoard.devices(kept, now).last().key)
    }

    private fun text(board: Map<String, PcBatteries>, mine: List<PcEntry>, aliases: Map<String, GroupAlias> = emptyMap(), at: Long = now) =
        BatteryBoard.text(board, mine, aliases, at, zone)

    @Test
    fun the_connected_pcs_come_first_and_a_pc_that_stopped_answering_is_left_out() {
        // A desktop, a laptop that stopped answering an hour and a half ago, one never heard from, and one that answers;
        // the desktop also knows two phones.
        val mine = listOf(pc("A", "me").copy(alias = "데스크톱"), pc("B", "me"), pc("C", "me"), pc("D", "me"))
        val key = GroupAliases.phoneKey("SM-X910", "M")
        val aliases = mapOf(key to GroupAlias(key, name = "SM-X910", alias = "태블릿", atMillis = 1L))
        val board = BatteryBoard.update(
            emptyMap(),
            mapOf(
                "A" to hub("A", null, dev("t", "SM-X910", 18, 90), dev("s", "S24", 95, 17, charging = true)),
                "B" to hub("B", 64, at = now - 90 * min),
                "D" to hub("D", 40),
            ),
            mine,
        )
        val text = text(board, mine, aliases)
        assertEquals("연결된 기기", text.title)
        assertEquals("데스크톱 · 태블릿 18% (13:00) · D-NAME 40% ⚡ · S24 95% ⚡", text.folded)
        assertEquals("데스크톱 · 연결됨\nD-NAME 40% ⚡ · 연결됨\n태블릿 18% · 13:00 보고\nS24 95% ⚡ · 14:13 보고", text.unfolded)
    }

    @Test
    fun a_pc_counts_as_connected_for_two_minutes_after_its_answer() {
        val mine = listOf(pc("A", "me"), pc("B", "me"))
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null), "B" to hub("B", 64)), mine)
        assertEquals("A-NAME · B-NAME 64% ⚡", text(board, mine).folded)
        assertEquals("A-NAME · B-NAME 64% ⚡", text(board, mine, at = now + 2 * min).folded)
        val gone = text(board, mine, at = now + 3 * min)
        assertEquals("연결된 PC 없음", gone.title)
        assertEquals("PC 2대 중 0대 연결됨", gone.folded)
        assertEquals("PC 2대 중 0대 연결됨", gone.unfolded)
    }

    @Test
    fun without_any_battery_the_folded_text_is_the_pcs_names() {
        val mine = listOf(pc("A", "me"), pc("B", "me"))
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null)), mine)
        assertEquals("A-NAME", text(board, mine).folded)
        // A value from yesterday is given with its date.
        val old = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null, dev("s", "S24", 50, 15 * 60))), mine)
        assertEquals("A-NAME · S24 50% (12.24 23:30)", text(old, mine).folded)
    }

    @Test
    fun what_is_stored_reads_back_and_damage_reads_as_empty() {
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", 80, dev("s", "S24", 95, 17, charging = true))), listOf(pc("A", "me")))
        assertEquals(board, BatteryBoard.parse(BatteryBoard.toJson(board)))
        assertTrue(BatteryBoard.parse("{\"A\":{}}").isEmpty())
        assertTrue(BatteryBoard.parse(null).isEmpty())
    }
}
