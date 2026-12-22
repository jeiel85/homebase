package io.github.jeiel85.homebase.push

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

/** `categories.v1.json` (#58): each kind of notification the PC sends has exactly one switch here (the PC's test reads the same file). */
class NotificationCategoriesGoldenTest {
    private val fixture = JSONObject(File("../../docs/mobile-protocol/categories.v1.json").readText(Charsets.UTF_8))
    private fun JSONArray.strings() = (0 until length()).map { getString(it) }

    @Test
    fun switches_cover_what_the_pc_sends() =
        assertEquals(fixture.getJSONArray("categories").strings().sorted(), NotificationGroups.ALL.flatMap { it.categories }.sorted())
}
