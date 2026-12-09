package io.github.jeiel85.homebase.mesh

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ForwardRulesTest {
    private val droidify = "com.looker.droidify"
    private val kakao = "com.kakao.talk"

    @Test
    fun `a phone that never chose gets every default, busy apps included`() {
        val excluded = ForwardRules.excluded(stored = null, version = 1)
        assertTrue(droidify in excluded)
        assertTrue("com.android.systemui" in excluded)
        assertTrue("com.x8bit.bitwarden" in excluded)
        // Messengers are what forwarding is for: they stay on and warn only when busy.
        assertFalse(kakao in excluded)
    }

    @Test
    fun `a choice made under the first defaults gains the busy apps once and keeps the rest`() {
        val stored = setOf("com.x8bit.bitwarden", "com.example.muted")
        val upgraded = ForwardRules.excluded(stored, version = 1)
        assertEquals(stored + ForwardRules.BUSY, upgraded)
    }

    @Test
    fun `a busy app turned back on under the current defaults stays on`() {
        val stored = ForwardRules.DEFAULT_EXCLUDED - droidify
        assertEquals(stored, ForwardRules.excluded(stored, ForwardRules.DEFAULTS_VERSION))
    }

    @Test
    fun `a default busy app or one past the daily mark warns`() {
        assertTrue(ForwardRules.isBusy(droidify, perDay = 0))
        assertTrue(ForwardRules.isBusy(kakao, perDay = ForwardRules.BUSY_PER_DAY))
        assertFalse(ForwardRules.isBusy(kakao, perDay = ForwardRules.BUSY_PER_DAY - 1))
    }

    @Test
    fun `counts carry today over to the day before and forget older days`() {
        var rate = AppRate.first(100)
        repeat(59) { rate = rate.bump(100) }
        assertEquals(AppRate(100, 60, 0), rate)
        assertEquals(60, rate.perDay(100))

        rate = rate.bump(101) // the next day: yesterday's 60 still counts
        assertEquals(AppRate(101, 1, 60), rate)
        assertEquals(60, rate.perDay(101))
        assertEquals(1, rate.perDay(102)) // a day later only the last day counted
        assertEquals(0, rate.perDay(103))

        assertEquals(AppRate(105, 1, 0), rate.bump(105)) // a gap starts over
    }

    @Test
    fun `a clock set back starts the count over`() {
        assertEquals(AppRate(99, 1, 0), AppRate(100, 30, 10).bump(99))
        assertEquals(0, AppRate(100, 30, 10).perDay(99))
    }
}
