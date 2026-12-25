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

class BatteryBoardTest {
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

    private fun me(level: Int, charging: Boolean = false) = BatteryReading("self", "", DeviceKind.PHONE, "내 폰", level, charging, now)

    private fun text(
        board: Map<String, PcBatteries>, mine: List<PcEntry>, aliases: Map<String, GroupAlias> = emptyMap(),
        self: BatteryReading? = me(82), at: Long = now,
    ) = BatteryBoard.text(board, mine, aliases, self?.copy(at = at), at)

    @Test
    fun it_reads_like_battery_moa_with_this_phone_and_without_a_pc_that_stopped_answering() {
        // A desktop, a laptop that stopped answering an hour and a half ago, one never heard from, and one that answers;
        // the desktop also knows two phones, one of them quiet for an hour and a half.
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
        assertEquals("내 기기 5대", text.title)
        assertEquals("태블릿 18% (마지막 확인) · D-NAME 40% ⚡ · 내 폰 82% · S24 95% ⚡ · 데스크톱", text.folded)
        assertEquals("태블릿 18% (마지막 확인)\nD-NAME 40% ⚡\n내 폰 82%\nS24 95% ⚡\n데스크톱", text.unfolded)
    }

    @Test
    fun a_pc_counts_as_connected_for_two_minutes_after_its_answer() {
        val mine = listOf(pc("A", "me"), pc("B", "me"))
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null), "B" to hub("B", 64)), mine)
        assertEquals("B-NAME 64% ⚡ · 내 폰 82% · A-NAME", text(board, mine).folded)
        assertEquals("B-NAME 64% ⚡ · 내 폰 82% · A-NAME", text(board, mine, at = now + 2 * min).folded)
        val gone = text(board, mine, at = now + 3 * min)
        assertEquals("다른 기기를 기다리고 있어요", gone.title)
        assertEquals("내 폰 82%", gone.folded)
        assertEquals("내 폰 82%", gone.unfolded)
    }

    @Test
    fun a_phone_whose_own_battery_cannot_be_read_still_lists_the_others() {
        val mine = listOf(pc("A", "me"))
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", null)), mine)
        assertEquals("내 기기 1대", text(board, mine, self = null).title)
        assertEquals("A-NAME", text(board, mine, self = null).folded)
        assertEquals("다른 기기를 기다리고 있어요", text(emptyMap(), mine, self = null).title)
    }

    @Test
    fun what_is_stored_reads_back_and_damage_reads_as_empty() {
        val board = BatteryBoard.update(emptyMap(), mapOf("A" to hub("A", 80, dev("s", "S24", 95, 17, charging = true))), listOf(pc("A", "me")))
        assertEquals(board, BatteryBoard.parse(BatteryBoard.toJson(board)))
        assertTrue(BatteryBoard.parse("{\"A\":{}}").isEmpty())
        assertTrue(BatteryBoard.parse(null).isEmpty())
    }
}
