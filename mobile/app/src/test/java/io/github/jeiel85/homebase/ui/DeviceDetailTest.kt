package io.github.jeiel85.homebase.ui

import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.DeviceEntry
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.DevicesResponse
import io.github.jeiel85.homebase.net.DeviceStatus
import io.github.jeiel85.homebase.ui.DeviceDetail.Fact
import io.github.jeiel85.homebase.ui.DeviceDetail.Tone
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.time.OffsetDateTime

class DeviceDetailTest {
    private val now = OffsetDateTime.parse("2026-11-14T09:30:00+00:00")

    private fun fixture(name: String) = File("../../docs/mobile-protocol/$name").readText(Charsets.UTF_8)

    private fun phone(status: DeviceStatus?, online: Boolean = true) =
        MeshSync.OtherDevice(
            DeviceEntry("p1", "용은의 S24", DeviceKind.PHONE, "samsung SM-S921N", "2026-11-14T09:25:00+00:00", online, status),
            listOf("LOQ-WIN11", "ASUS-EXPERTBOOK"),
        )

    @Test
    fun the_hub_list_carries_a_phones_full_report() {
        val s = DevicesResponse.parse(fixture("devices.v1.json")).devices.single { it.name == "Galaxy S24" }.status!!
        assertEquals("Android 15", s.os)
        assertEquals(143_881_404_416, s.storageUsedBytes)
        assertEquals(255_550_554_112, s.storageTotalBytes)
        assertEquals(31.5, s.batteryTempC!!, 0.001)
        assertEquals("good", s.batteryHealth)
        assertEquals("usb", s.plug)
        assertEquals(2_100L, s.chargeFullSec)
        assertEquals(false, s.powerSave)
        assertEquals("none", s.thermal)
        assertEquals(4, s.signal)
        assertEquals(866, s.linkMbps)
        assertEquals(true, s.forwarding)
        assertEquals(41_875_931_136, s.sdUsedBytes)
        assertEquals(127_865_454_592, s.sdTotalBytes)
        assertEquals(18.4, s.batteryW!!, 0.001)
    }

    @Test
    fun a_charging_phone_shows_its_battery_condition_meters_and_settings() {
        val m = DeviceDetail.model(
            phone(
                DeviceStatus(
                    appVersion = "0.67.0", battery = 95, charging = true, network = "wifi",
                    memUsedBytes = 6L shl 30, memTotalBytes = 8L shl 30, uptimeSec = 90_000,
                    os = "Android 16", storageUsedBytes = 128L shl 30, storageTotalBytes = 256L shl 30,
                    batteryTempC = 41.0, batteryHealth = "good", plug = "ac", chargeFullSec = 3_900,
                    powerSave = true, thermal = "moderate", signal = 2, linkMbps = 433, forwarding = true, dnd = false,
                    sdUsedBytes = 16L shl 30, sdTotalBytes = 64L shl 30, batteryW = 21.04,
                ),
            ),
            now,
        )

        assertEquals(DeviceDetail.Headline("배터리", "95%", "충전 중", true), m.headline)
        assertEquals(
            listOf(
                Fact("배터리 온도", "41°C", Tone.WARN),
                Fact("배터리 상태", "양호"),
                Fact("충전 방식", "충전기"),
                Fact("충전 전력", "21.0 W"),
                Fact("완충까지", "1시간 5분"),
                Fact("가동 시간", "1일 1시간"),
                Fact("발열", "뜨거움", Tone.WARN),
            ),
            m.vitals,
        )
        assertEquals(listOf("메모리" to 75.0, "저장공간" to 50.0, "SD 카드" to 25.0), m.meters.map { it.label to it.pct })
        assertEquals("6.0 GB / 8.0 GB", m.meters[0].value)
        assertEquals(
            listOf(
                Fact("네트워크", "Wi-Fi · 433 Mbps"),
                Fact("신호", "2/4", Tone.WARN),
                Fact("시스템", "Android 16"),
                Fact("모델", "samsung SM-S921N"),
                Fact("절전 모드", "켜짐", Tone.WARN),
                Fact("방해 금지", "꺼짐"),
                Fact("알림 전달", "휴대폰 알림을 PC로 보냄"),
                Fact("앱 버전", "v0.67.0"),
            ),
            m.info,
        )
        assertEquals(listOf(Fact("거쳐 온 PC", "LOQ-WIN11, ASUS-EXPERTBOOK"), Fact("마지막 보고", "5분 전")), m.connection)
        assertEquals(DeviceDetail.PHONE_NOTE, m.note)
    }

    @Test
    fun charger_and_time_to_full_only_while_charging() {
        val m = DeviceDetail.model(phone(DeviceStatus(battery = 40, charging = false, plug = "usb", chargeFullSec = 600, os = "Android 15")), now)
        assertEquals("배터리 사용", m.headline!!.state)
        assertTrue(m.vitals.none { it.label == "충전 방식" || it.label == "완충까지" })
    }

    @Test
    fun a_phone_on_battery_shows_what_it_draws_and_a_zero_reading_shows_nothing() {
        val drawing = DeviceDetail.model(phone(DeviceStatus(battery = 60, charging = false, batteryW = -3.25)), now)
        assertTrue(Fact("소비 전력", "3.3 W") in drawing.vitals)
        val full = DeviceDetail.model(phone(DeviceStatus(battery = 100, charging = true, batteryW = 0.0)), now)
        assertTrue(full.vitals.none { it.label == "충전 전력" || it.label == "소비 전력" })
    }

    @Test
    fun a_laptop_shows_its_battery() {
        val pc = MeshSync.OtherDevice(
            DeviceEntry(
                "d2", "LAPTOP", DeviceKind.PC, "Windows", "2026-11-14T09:29:30+00:00", true,
                DeviceStatus(cpuPct = 9.0, uptimeSec = 3_600, battery = 64, charging = true, plug = "ac", batteryW = 45.2),
            ),
            listOf("DESKTOP-V0JCEPJ"),
        )
        assertEquals(listOf(Fact("가동 시간", "1시간 0분"), Fact("배터리", "64% · 충전 45.2 W")), DeviceDetail.model(pc, now).vitals)
        assertEquals("100% · 전원 연결", Fmt.pcBattery(100, true, 0.0))
        assertEquals("71% · 소비 12.3 W", Fmt.pcBattery(71, false, -12.3))
        assertEquals("배터리 사용", Fmt.pcBattery(null, false, null))
        assertEquals("120 W", Fmt.watts(120.4))
    }

    @Test
    fun a_phone_on_an_old_app_says_how_to_see_more() {
        val m = DeviceDetail.model(phone(DeviceStatus(battery = 50, network = "cellular")), now)
        assertEquals(DeviceDetail.OLD_APP_NOTE, m.note)
        assertEquals(Fact("네트워크", "모바일 데이터"), m.info.first())
        assertTrue(m.meters.isEmpty())
    }

    @Test
    fun no_report_yet_leaves_only_the_connection() {
        val m = DeviceDetail.model(phone(null, online = false), now)
        assertNull(m.headline)
        assertTrue(m.vitals.isEmpty() && m.meters.isEmpty() && m.info.isEmpty())
        assertEquals(2, m.connection.size)
    }

    @Test
    fun a_pc_shows_cpu_memory_and_how_it_becomes_a_card() {
        val pc = MeshSync.OtherDevice(
            DeviceEntry(
                "d1", "DESKTOP-5BP128L", DeviceKind.PC, "Windows", "2026-11-14T09:29:30+00:00", true,
                DeviceStatus(appVersion = "0.67.0", cpuPct = 14.2, memUsedBytes = 8L shl 30, memTotalBytes = 16L shl 30, uptimeSec = 21_600, os = "Windows 11 Pro"),
            ),
            listOf("DESKTOP-V0JCEPJ"),
        )
        val m = DeviceDetail.model(pc, now)
        assertEquals(DeviceDetail.Headline("CPU", "14%", null, true), m.headline)
        assertEquals(listOf(Fact("가동 시간", "6시간 0분")), m.vitals)
        assertEquals(listOf("메모리" to 50.0), m.meters.map { it.label to it.pct })
        assertEquals(listOf(Fact("시스템", "Windows 11 Pro"), Fact("종류", "Windows"), Fact("Agent 버전", "v0.67.0")), m.info)
        assertEquals(Fact("마지막 보고", "방금"), m.connection[1])
        assertEquals(DeviceDetail.PC_NOTE, m.note)
    }

    @Test
    fun this_device_names_its_pcs_and_has_no_last_report() {
        val s = DeviceStatus(battery = 99, charging = true, network = "wifi", os = "Android 16")
        val m = DeviceDetail.model(phone(s).copy(self = true), now)
        assertEquals(listOf(Fact("연결한 PC", "LOQ-WIN11, ASUS-EXPERTBOOK")), m.connection)
        assertEquals(DeviceDetail.SELF_NOTE, m.note)
        assertEquals("99%", m.headline?.value)
    }

    @Test
    fun wording_of_the_small_formats() {
        // Same as the tray's Fmt.Duration / Fmt.Temp / Fmt.Gb.
        assertEquals("1분", DeviceDetail.duration(1))
        assertEquals("35분", DeviceDetail.duration(35 * 60))
        assertEquals("59분", DeviceDetail.duration(3_590))
        assertEquals("2시간 0분", DeviceDetail.duration(7_200))
        assertEquals("31°C", DeviceDetail.temp(31.4))
        assertEquals("7.5 GB", DeviceDetail.gb(8_053_063_680))
        assertEquals("134 GB", DeviceDetail.gb(143_881_404_416))
        assertEquals("과열", DeviceDetail.health("overheat"))
        assertEquals("성능 제한 중", DeviceDetail.thermal("severe"))
        assertEquals("위험", DeviceDetail.thermal("shutdown"))
        assertEquals("연결 없음", DeviceDetail.network(null))
    }
}
