package io.github.jeiel85.homebase.mesh

import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.net.DeviceEntry
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.DeviceStatus
import io.github.jeiel85.homebase.net.DevicesResponse
import io.github.jeiel85.homebase.net.GroupAlias
import io.github.jeiel85.homebase.net.HubEntry
import io.github.jeiel85.homebase.net.PresenceReport
import io.github.jeiel85.homebase.ui.DeviceLine
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.OffsetDateTime

class MeshSyncTest {
    private fun pc(id: String, name: String, deviceId: String) = PcEntry(id, name, emptyList(), deviceId, "token")

    private fun dev(id: String, name: String, kind: String = DeviceKind.PHONE, online: Boolean = true, seen: String? = null) =
        DeviceEntry(id, name, kind, null, seen, online, null)

    private val now = 10_000_000L

    private fun hub(name: String, vararg devices: DeviceEntry, receivedAt: Long = now) =
        MeshSync.HubView(DevicesResponse(HubEntry("x", name, "0.22.0", null), devices.toList()), receivedAt)

    @Test
    fun this_phone_and_pcs_already_in_the_list_are_left_out() {
        val mine = listOf(pc("A", "HOME-PC", "meOnA"), pc("B", "WORK-PC", "meOnB"))
        val hubs = mapOf(
            "A" to hub("HOME-PC", dev("meOnA", "My phone"), dev("b-on-a", "WORK-PC", DeviceKind.PC), dev("tab", "Galaxy Tab")),
            "B" to hub("WORK-PC", dev("meOnB", "My phone"), dev("laptop", "LAPTOP", DeviceKind.PC, online = false)),
        )

        val others = MeshSync.otherDevices(hubs, mine, now)

        // PCs first, then phones; the linked laptop is new to this phone, WORK-PC is already a card.
        assertEquals(listOf("LAPTOP", "Galaxy Tab"), others.map { it.entry.name })
        assertEquals(listOf("WORK-PC"), others[0].via)
    }

    @Test
    fun the_via_name_is_the_alias_given_on_this_phone() {
        val mine = listOf(pc("A", "DESKTOP-V0JCEPJ", "me1").copy(alias = "집 데스크톱"), pc("B", "WORK-PC", "me2"))
        val hubs = mapOf(
            "A" to hub("DESKTOP-V0JCEPJ", dev("tab", "Galaxy Tab")),
            "B" to hub("WORK-PC-RENAMED", dev("laptop", "LAPTOP", DeviceKind.PC)),
        )

        val others = MeshSync.otherDevices(hubs, mine, now)

        assertEquals(listOf("집 데스크톱"), others.single { it.entry.name == "Galaxy Tab" }.via)
        // Without an alias the PC's current name wins over the one stored at pairing.
        assertEquals(listOf("WORK-PC-RENAMED"), others.single { it.entry.name == "LAPTOP" }.via)
    }

    @Test
    fun devices_show_under_the_alias_the_group_gave_them() {
        val mine = listOf(pc("A", "HOME-PC", "me1"))
        val tab = DeviceEntry("tab", "Lenovo Legion Tab", DeviceKind.PHONE, "Lenovo TB320FC", null, true, null)
        val laptop = DeviceEntry("lap", "LAPTOP", DeviceKind.PC, null, null, true, null, pcId = "pc-lap")
        val other = dev("s23", "Galaxy S23")
        val hubs = mapOf("A" to hub("HOME-PC", tab, laptop, other))
        val aliases = listOf(
            // Named on a PC's dashboard (DECISIONS M-95): the key the tray uses for a phone.
            GroupAlias("phone-name:lenovo legion tab|lenovo tb320fc", "Lenovo Legion Tab", "Y700", 2),
            GroupAlias("pc:pc-lap", "LAPTOP", "작업용 노트북", 1),
        ).associateBy { it.key }

        val others = MeshSync.otherDevices(hubs, mine, now, aliases)

        assertEquals(listOf("작업용 노트북", "Galaxy S23", "Y700"), others.map { it.name })
        // The reported name stays the device's identity: the key that keeps the open sheet is unchanged.
        assertEquals("phone|Lenovo Legion Tab|Lenovo TB320FC", others.single { it.name == "Y700" }.key)
    }

    @Test
    fun a_phone_paired_with_two_pcs_shows_once_with_its_freshest_state() {
        val mine = listOf(pc("A", "HOME-PC", "me1"), pc("B", "WORK-PC", "me2"))
        val hubs = mapOf(
            "A" to hub("HOME-PC", dev("t1", "Galaxy Tab", online = false, seen = "2026-11-14T08:00:00+00:00")),
            "B" to hub("WORK-PC", dev("t2", "Galaxy Tab", online = true, seen = "2026-11-14T09:00:00+00:00")),
        )

        val only = MeshSync.otherDevices(hubs, mine, now).single()

        assertTrue(only.entry.online)
        assertEquals("t2", only.entry.deviceId)
        assertEquals(listOf("HOME-PC", "WORK-PC"), only.via)
    }

    @Test
    fun a_copy_that_still_holds_a_report_wins_over_a_later_empty_one() {
        // PC A restarted: it still knows when the phone was last seen, but no longer its report.
        val mine = listOf(pc("A", "HOME-PC", "me1"), pc("B", "WORK-PC", "me2"))
        val reported = DeviceEntry("t2", "Galaxy Tab", DeviceKind.PHONE, null, "2026-11-14T09:50:05+00:00", false, DeviceStatus(battery = 80))
        val hubs = mapOf(
            "A" to hub("HOME-PC", dev("t1", "Galaxy Tab", online = false, seen = "2026-11-14T09:50:10+00:00")),
            "B" to hub("WORK-PC", reported),
        )

        val only = MeshSync.otherDevices(hubs, mine, now).single()

        assertEquals("t2", only.entry.deviceId)
        assertEquals(80, only.entry.status!!.battery)
    }

    @Test
    fun online_from_a_pc_that_went_quiet_expires() {
        val mine = listOf(pc("A", "HOME-PC", "me1"))
        val hubs = mapOf("A" to hub("HOME-PC", dev("t1", "Galaxy Tab", online = true), receivedAt = now - MeshSync.FRESH_MS - 1))

        assertFalse(MeshSync.otherDevices(hubs, mine, now).single().entry.online)
        assertTrue(MeshSync.otherDevices(hubs, mine, now - 2).single().entry.online)
    }

    @Test
    fun a_relayed_push_seen_from_a_second_pc_is_dropped() {
        val (first, kept) = io.github.jeiel85.homebase.push.RecentPushIds.firstSighting(emptyList(), "n1", now)
        assertTrue(first)
        assertFalse(io.github.jeiel85.homebase.push.RecentPushIds.firstSighting(kept, "n1", now + 1_000).first)
        assertTrue(io.github.jeiel85.homebase.push.RecentPushIds.firstSighting(kept, "n2", now + 1_000).first)
        val later = now + io.github.jeiel85.homebase.push.RecentPushIds.WINDOW_MS + 1
        assertTrue(io.github.jeiel85.homebase.push.RecentPushIds.firstSighting(kept, "n1", later).first)
    }

    @Test
    fun the_sd_card_is_the_first_removable_mounted_volume_after_the_phones_own() {
        val sd = MeshSync.Volume(removable = true, mounted = true)
        val ejected = MeshSync.Volume(removable = true, mounted = false)
        val fixed = MeshSync.Volume(removable = false, mounted = true)
        // The first folder is always the phone's own storage, even when Android calls it removable.
        assertNull(MeshSync.pickSdCard(listOf(sd)))
        assertNull(MeshSync.pickSdCard(emptyList()))
        assertEquals(3, MeshSync.pickSdCard(listOf(fixed, null, ejected, sd, sd)))
        assertNull(MeshSync.pickSdCard(listOf(fixed, fixed, ejected, null)))
        // #162: a USB drive is removable too; with a card behind it the card is meant, alone it is no SD card.
        val usb = sd.copy(usb = MeshSync.isUsbDrive("SanDisk USB 드라이브"))
        assertEquals(2, MeshSync.pickSdCard(listOf(fixed, usb, sd)))
        assertNull(MeshSync.pickSdCard(listOf(fixed, usb)))
        assertFalse(MeshSync.isUsbDrive("SanDisk SD 카드"))
        assertFalse(MeshSync.isUsbDrive(null))
    }

    @Test
    fun a_report_that_ends_after_its_pc_was_forgotten_does_not_bring_it_back() {
        // #163: the empty list showed that PC's devices with no PC above them.
        val pcId = "pc-forget-race"
        val list = DevicesResponse(HubEntry(pcId, "HOME-PC", "0.72.0", null), emptyList())
        val started = MeshSync.generationOf(pcId)
        MeshSync.forget(pcId)

        assertFalse(MeshSync.keep(pcId, started, list))
        assertFalse(pcId in MeshSync.hubs.value)

        // A report that starts after it is stored as usual (paired again).
        assertTrue(MeshSync.keep(pcId, MeshSync.generationOf(pcId), list))
        assertTrue(pcId in MeshSync.hubs.value)
        MeshSync.forget(pcId)
    }

    @Test
    fun battery_watts_work_out_units_and_sign() {
        val charging = android.os.BatteryManager.BATTERY_STATUS_CHARGING
        val discharging = android.os.BatteryManager.BATTERY_STATUS_DISCHARGING
        // µA and mV, as the docs say: 2.5 A × 4.2 V.
        assertEquals(10.5, MeshSync.batteryWatts(2_500_000, 4_200, charging)!!, 0.001)
        // Some phones count the other way: the status decides the sign.
        assertEquals(10.5, MeshSync.batteryWatts(-2_500_000, 4_200, charging)!!, 0.001)
        assertEquals(-2.1, MeshSync.batteryWatts(500_000, 4_200, discharging)!!, 0.001)
        // mA instead of µA, V or µV instead of mV.
        assertEquals(10.5, MeshSync.batteryWatts(2_500, 4_200, charging)!!, 0.001)
        assertEquals(10.0, MeshSync.batteryWatts(2_500_000, 4, charging)!!, 0.001)
        assertEquals(10.5, MeshSync.batteryWatts(2_500_000, 4_200_000, charging)!!, 0.001)
        // On battery a small figure may be mA or a few µA: left out. A battery held at its charge limit: left out.
        assertNull(MeshSync.batteryWatts(-5_000, 4_200, discharging))
        assertNull(MeshSync.batteryWatts(-5_000, 4_200, android.os.BatteryManager.BATTERY_STATUS_NOT_CHARGING))
        // Not reported, a full battery, or a reading no phone gives.
        assertNull(MeshSync.batteryWatts(Int.MIN_VALUE, 4_200, charging))
        assertNull(MeshSync.batteryWatts(0, 4_200, charging))
        assertNull(MeshSync.batteryWatts(2_500_000, 4_200, android.os.BatteryManager.BATTERY_STATUS_FULL))
        assertNull(MeshSync.batteryWatts(2_500_000, -1, charging))
        assertNull(MeshSync.batteryWatts(60_000_000, 4_200, charging))
    }

    @Test
    fun a_phone_that_counts_in_mA_shows_its_watts_on_battery_once_that_is_known() {
        val charging = android.os.BatteryManager.BATTERY_STATUS_CHARGING
        val discharging = android.os.BatteryManager.BATTERY_STATUS_DISCHARGING
        // #172: on battery 500 says nothing by itself; a charge seen before tells it is mA.
        assertEquals(CurrentUnit.UNKNOWN, MeshSync.learnUnit(CurrentUnit.UNKNOWN, -500, discharging))
        val unit = MeshSync.learnUnit(CurrentUnit.UNKNOWN, 2_500, charging)
        assertEquals(CurrentUnit.MILLI, unit)
        assertEquals(-2.1, MeshSync.batteryWatts(-500, 4_200, discharging, unit)!!, 0.001)
        assertEquals(46.2, MeshSync.batteryWatts(11_000, 4_200, charging, unit)!!, 0.001) // a 45 W charger

        // One reading only µA can give corrects it and stays, also for the trickle at the end of a charge.
        val micro = MeshSync.learnUnit(unit, -300_000, discharging)
        assertEquals(CurrentUnit.MICRO, micro)
        assertEquals(CurrentUnit.MICRO, MeshSync.learnUnit(micro, 5_000, charging))
        assertEquals(0.0, MeshSync.batteryWatts(5_000, 4_200, charging, micro)!!, 0.001)
        assertEquals(CurrentUnit.UNKNOWN, MeshSync.learnUnit(CurrentUnit.UNKNOWN, Int.MIN_VALUE, charging))
    }

    @Test
    fun device_lines_read_naturally() {
        // The app version is on the card's second line (M-112), see below.
        assertEquals("배터리 76% (충전 중) · Wi-Fi",
            DeviceLine.status(DeviceStatus("0.22.0", battery = 76, charging = true, network = "wifi"), DeviceKind.PHONE))
        assertEquals("배터리 76% (충전 중 18.4 W) · Wi-Fi",
            DeviceLine.status(DeviceStatus(battery = 76, charging = true, network = "wifi", batteryW = 18.4), DeviceKind.PHONE))
        assertEquals("CPU 9% · ⚡ 45.2 W",
            DeviceLine.status(DeviceStatus(cpuPct = 9.0, battery = 64, charging = true, batteryW = 45.2), DeviceKind.PC))
        assertEquals("CPU 8% · RAM 50% · 가동 1일 2시간",
            DeviceLine.status(DeviceStatus(cpuPct = 8.4, memUsedBytes = 8, memTotalBytes = 16, uptimeSec = 93_600), DeviceKind.PC))
        assertEquals("아직 보고 없음", DeviceLine.status(null, DeviceKind.PC))
        val now = OffsetDateTime.parse("2026-11-14T10:00:00+00:00")
        fun seen(online: Boolean, at: String?, kind: String = DeviceKind.PHONE) =
            DeviceLine.seen(MeshSync.OtherDevice(dev("d", "D", kind, online, at), listOf("HOME-PC")), now)
        assertEquals("온라인", seen(true, null))
        // The tray says "just now" up to 45 seconds; the two must read the same (#163).
        assertEquals("방금 보고", seen(false, "2026-11-14T09:59:16+00:00"))
        assertEquals("1분 전 보고", seen(false, "2026-11-14T09:59:15+00:00"))
        assertEquals("15분 전 보고", seen(false, "2026-11-14T09:45:00+00:00"))
        assertEquals("2일 전 보고", seen(false, "2026-11-12T09:00:00+00:00"))
        // A PC reports all day, so silence means off; a phone that never reported is only unknown (M-112).
        assertEquals("오프라인", seen(false, null, DeviceKind.PC))
        assertNull(seen(false, null))
    }

    @Test
    fun the_second_line_of_a_card_says_how_old_the_report_is_and_which_device_it_is() {
        val at = OffsetDateTime.parse("2026-11-14T10:00:00+00:00")
        val s24 = DeviceEntry("p", "S24", DeviceKind.PHONE, "samsung SM-S921N", "2026-11-14T09:43:00+00:00", false, DeviceStatus("0.75.1"))
        val phone = MeshSync.OtherDevice(s24, listOf("HOME-PC"))
        assertEquals("17분 전 보고 · samsung SM-S921N · v0.75.1", DeviceLine.meta(phone, at))
        assertEquals("휴대폰", DeviceLine.tag(phone))

        // A PC this phone has no live view of says so: its card has the same shape as a paired one's.
        val laptop = DeviceEntry("l", "LAPTOP", DeviceKind.PC, "Windows", null, true, DeviceStatus("0.75.1"))
        val pc = MeshSync.OtherDevice(laptop, listOf("HOME-PC", "WORK-PC"))
        assertEquals("온라인 · HOME-PC, WORK-PC 경유 · Windows · Agent v0.75.1", DeviceLine.meta(pc, at))
        assertEquals("PC", DeviceLine.tag(pc))
    }

    @Test
    fun this_phone_is_listed_under_the_name_and_alias_its_pcs_know() {
        val mine = listOf(pc("A", "HOME-PC", "meOnA").copy(alias = "집 PC"), pc("B", "WORK-PC", "meOnB"))
        val status = DeviceStatus("0.75.1", battery = 99, network = "wifi")
        val tab = DeviceEntry("meOnB", "Lenovo 태블릿", DeviceKind.PHONE, "LENOVO TB320FC", null, false, null)
        // Another tablet of the same make on a PC that lists this one under a different id.
        val other = DeviceEntry("else", "Tab", DeviceKind.PHONE, "LENOVO TB320FC", null, true, null)
        val key = GroupAliases.phoneKey("Lenovo 태블릿", "LENOVO TB320FC")
        val aliases = mapOf(key to GroupAlias(key, name = "Lenovo 태블릿", alias = "Y700", atMillis = 1L))

        val me = MeshSync.thisDevice(status, mapOf("B" to hub("WORK-PC", other, tab)), mine, "TB320FC", "LENOVO TB320FC", aliases)

        assertEquals("Y700", me.name)
        assertEquals("Lenovo 태블릿", me.entry.name)
        assertEquals(status, me.entry.status) // read here, not the PC's older copy
        assertTrue(me.self && me.entry.online)
        assertEquals(listOf("집 PC", "WORK-PC"), me.via)
        assertEquals("지금 보고 있는 기기 · LENOVO TB320FC · v0.75.1", DeviceLine.meta(me))
        assertEquals("이 기기", DeviceLine.tag(me))

        // Before any PC answered: what pairing sends.
        assertEquals("TB320FC", MeshSync.thisDevice(null, emptyMap(), mine, "TB320FC", "LENOVO TB320FC").name)
    }

    @Test
    fun this_phones_own_status_is_what_a_pc_would_relay() {
        val report = PresenceReport(
            "0.75.1", 80, true, "wifi", memUsedBytes = 1, memTotalBytes = 2, uptimeSec = 3, os = "Android 16", storageUsedBytes = 4,
            storageTotalBytes = 5, batteryTempC = 31.5, batteryHealth = "good", plug = "usb", chargeFullSec = 6, powerSave = false,
            thermal = "none", signal = 4, linkMbps = 866, forwarding = true, dnd = false, sdUsedBytes = 7, sdTotalBytes = 8,
            lanIpv4 = "192.168.0.2", tailnetIpv4 = "100.64.0.2", adbEnabled = true, batteryW = 18.4,
        )
        assertEquals(DeviceStatus.parse(report.toJson()), report.toStatus())
    }

    @Test
    fun an_unchanged_repost_is_sent_once_a_minute() {
        val t = 1_000_000L
        assertTrue(NotificationForwarder.Recent.firstTime("k", "엄마", "밥", t))
        assertFalse(NotificationForwarder.Recent.firstTime("k", "엄마", "밥", t + 5_000))
        assertTrue(NotificationForwarder.Recent.firstTime("k", "엄마", "밥 먹었니?", t + 6_000)) // text changed
        assertTrue(NotificationForwarder.Recent.firstTime("k", "엄마", "밥", t + 61_000 + 5_000))
    }
}
