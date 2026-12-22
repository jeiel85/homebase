package io.github.jeiel85.homebase.mesh

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** #170: the seen apps and their day counts are counted in memory and written now and then, not per notification. */
class AppTallyTest {
    private val droidify = "com.looker.droidify"
    private val kakao = "com.kakao.talk"
    private val minute = 60_000L

    @Test
    fun `the first count writes, then only a new app, a new day or five minutes do`() {
        val t = AppTally(emptyList(), emptyMap())
        assertTrue(t.record(droidify, "Droid-ify", today = 100, nowMs = 0))
        t.written(0)

        // The same app again and again: counted, not written.
        repeat(500) { assertFalse(t.record(droidify, "Droid-ify", today = 100, nowMs = minute)) }
        assertTrue(t.dirty)
        assertEquals(501, t.rates.getValue(droidify).today)

        // An app the list hasn't seen: written, so it shows in settings even if the process dies.
        assertTrue(t.record(kakao, "카카오톡", today = 100, nowMs = 2 * minute))
        t.written(2 * minute)
        assertFalse(t.dirty)
        assertEquals(listOf(kakao, droidify), t.seen.map { it.first })

        assertFalse(t.record(droidify, "Droid-ify", today = 100, nowMs = 3 * minute)) // reorders, not new
        assertTrue(t.record(droidify, "Droid-ify", today = 100, nowMs = 2 * minute + AppTally.FLUSH_EVERY_MS))
        t.written(2 * minute + AppTally.FLUSH_EVERY_MS)

        // A new day rolls the counts over: written at once.
        assertTrue(t.record(kakao, "카카오톡", today = 101, nowMs = 8 * minute))
        assertEquals(AppRate(101, 1, 1), t.rates.getValue(kakao))
    }

    @Test
    fun `counts outlive the seen list and a clock that went back writes`() {
        val seen = (1..AppTally.MAX_SEEN).map { "app$it" to "App $it" }
        val t = AppTally(seen, seen.associate { it.first to AppRate(100, 3, 0) })
        t.written(10 * minute)

        assertTrue(t.record("new.app", "New", today = 100, nowMs = 11 * minute))
        assertEquals(AppTally.MAX_SEEN, t.seen.size)
        assertFalse(t.seen.any { it.first == "app${AppTally.MAX_SEEN}" })
        assertEquals(3, t.rates.getValue("app${AppTally.MAX_SEEN}").today) // off the list, its count kept (#170)
        t.written(11 * minute)

        assertTrue(t.record("app1", "App 1", today = 100, nowMs = minute)) // elapsedRealtime never goes back; if it does, write
    }

    @Test
    fun `past the limit the apps quiet the longest lose their counts`() {
        val old = (1..AppTally.MAX_RATES).associate { "app$it" to AppRate(100L - it, 3, 0) }
        val t = AppTally(listOf("app${AppTally.MAX_RATES}" to "Listed"), old)

        t.record("new.app", "New", today = 100, nowMs = 0)

        assertEquals(AppTally.MAX_RATES, t.rates.size)
        assertTrue("app${AppTally.MAX_RATES}" in t.rates) // the oldest, but in the list
        assertFalse("app${AppTally.MAX_RATES - 1}" in t.rates)
        assertTrue("app1" in t.rates)
    }
}
