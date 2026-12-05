package io.github.jeiel85.homebase.folder

import org.junit.Assert.assertEquals
import org.junit.Test

/** #148: the index of dated photo copies keeps the newest entries. */
class DatedCopiesTest {
    @Test
    fun trimming_drops_the_oldest_first() {
        val map = LinkedHashMap<String, String>()
        (1..5).forEach { map["d$it"] = "p$it" }
        DatedCopies.trim(map, 3)
        assertEquals(listOf("d3", "d4", "d5"), map.keys.toList())
        DatedCopies.trim(map, 10)
        assertEquals(3, map.size)
    }
}
