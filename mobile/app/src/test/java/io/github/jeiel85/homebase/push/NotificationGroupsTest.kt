package io.github.jeiel85.homebase.push

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class NotificationGroupsTest {
    @Test
    fun introduced_pcs_are_named_with_the_way_out() {
        assertEquals(null, NotificationGroups.introducedNote(emptyList()))
        val note = NotificationGroups.introducedNote(listOf("거실", "WORK-PC"))!!
        assertTrue(note, "거실, WORK-PC" in note && "QR" in note)
    }

    /** The `category` values in docs/MOBILE_PROTOCOL.md, minus the Tray test. */
    private val protocolCategories = setOf(
        "windows-toast", "process_watch", "service_watch", "http_monitor", "port_monitor", "event_log", "advisor", "boot",
        "device-notification", "agent-waiting", "agent-done", "agent-approval",
    )

    @Test
    fun every_protocol_category_is_in_exactly_one_group() {
        val all = NotificationGroups.ALL.flatMap { it.categories }
        assertEquals(all.size, all.toSet().size)
        assertEquals(protocolCategories, all.toSet())
    }

    @Test
    fun app_notifications_preset_mutes_everything_but_this_pcs_and_other_devices_notifications() {
        assertEquals(protocolCategories - "windows-toast" - "device-notification", NotificationGroups.ALL_BUT_TOASTS)
    }

    @Test
    fun muted_categories_drop_but_the_test_always_passes() {
        val muted = setOf("event_log", "test")
        assertTrue(NotificationGroups.isMuted("event_log", muted))
        assertFalse(NotificationGroups.isMuted("boot", muted))
        assertFalse(NotificationGroups.isMuted("test", muted))
    }

    private val charged = PushMessage(
        "id", "pc", "PC", NotificationGroups.DEVICE, "info",
        "태블릿 · 배터리 모아: S24 충전이 93%까지 됐어요", "이제 충전기를 빼도 돼요.",
        "태블릿 · 배터리 모아", 1, "2026-12-25T22:00:00+09:00",
    )

    @Test
    fun charge_reminders_follow_the_local_switch_for_app_label_or_package() {
        assertTrue(NotificationGroups.muteChargeReminder(charged, enabled = false))
        assertFalse(NotificationGroups.muteChargeReminder(charged, enabled = true))
        val fallback = charged.copy(source = "태블릿 · com.jeiel85.batterymoa")
        assertTrue(NotificationGroups.muteChargeReminder(fallback, enabled = false))
    }

    @Test
    fun low_battery_and_unrelated_messages_still_arrive() {
        val low = charged.copy(title = "태블릿 · 배터리 모아: S24 배터리가 15% 남았어요", body = "충전기를 꽂아 주세요.")
        assertFalse(NotificationGroups.muteChargeReminder(low, enabled = false))
        assertFalse(NotificationGroups.muteChargeReminder(charged.copy(source = "태블릿 · 메신저"), enabled = false))
        assertFalse(NotificationGroups.muteChargeReminder(charged.copy(category = NotificationGroups.TEST), enabled = false))
        assertFalse(NotificationGroups.muteChargeReminder(charged.copy(body = null), enabled = false))
    }

    @Test
    fun only_complete_bundles_of_charge_reminders_are_muted() {
        val line = "S24 충전이 93%까지 됐어요: 이제 충전기를 빼도 돼요."
        val bundle = charged.copy(title = "태블릿 · 배터리 모아: 알림 2건", count = 2, body = "$line\n$line")
        assertTrue(NotificationGroups.muteChargeReminder(bundle, enabled = false))
        assertFalse(NotificationGroups.muteChargeReminder(bundle.copy(count = 3), enabled = false))
        val mixed = bundle.copy(body = "$line\n노트북 배터리가 15% 남았어요: 충전기를 꽂아 주세요.")
        assertFalse(NotificationGroups.muteChargeReminder(mixed, enabled = false))
    }
}
