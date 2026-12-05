package io.github.jeiel85.homebase.push

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** #141: a delete's "되돌리기" outlives the screen that showed it, for a while. */
class RecentDeleteTest {
    private fun entry(id: String) = HistoryEntry(
        id = id, pcId = "pc1", pcName = "HOME-PC", category = "windows-toast", source = "KakaoTalk",
        title = "제목 $id", body = "본문", count = 1, sentAt = 1L, receivedAt = 2L, shown = true,
    )

    @Test
    fun a_delete_is_offered_again_within_the_window_and_then_forgotten() {
        val gone = listOf(entry("a"), entry("b"))
        RecentDelete.record(gone, now = 1_000L)
        assertEquals(gone, RecentDelete.pending(1_000L + 30_000L))
        assertNull(RecentDelete.pending(1_000L + RecentDelete.WINDOW_MS + 1))
        // Forgotten for good, not only too late.
        assertNull(RecentDelete.pending(1_000L))
    }

    @Test
    fun a_settled_offer_is_not_made_again_but_a_newer_delete_stays() {
        val first = listOf(entry("a"))
        val second = listOf(entry("b"))
        RecentDelete.record(first, now = 5_000L)
        RecentDelete.record(second, now = 6_000L)
        // The first snackbar was pushed aside by the second delete: settling it leaves the second offered.
        RecentDelete.settled(first)
        assertEquals(second, RecentDelete.pending(7_000L))
        RecentDelete.settled(second)
        assertNull(RecentDelete.pending(7_000L))
    }
}
