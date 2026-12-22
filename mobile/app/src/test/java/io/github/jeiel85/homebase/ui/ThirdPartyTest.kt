package io.github.jeiel85.homebase.ui

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/** The license list in Settings names every library in build.gradle.kts, and none that is gone (#58). */
class ThirdPartyTest {
    private val shipped: Map<String, Boolean> = Regex("""^\s*"?(\w*[iI]mplementation)"?\((?:platform\()?"([\w.\-]+):""", RegexOption.MULTILINE)
        .findAll(File("build.gradle.kts").readText())
        .filter { !it.groupValues[1].startsWith("test") }
        .associate { it.groupValues[2] to (it.groupValues[1] == "playImplementation") }

    @Test
    fun every_dependency_is_listed() {
        assertTrue(shipped.size >= 8)
        val listed = THIRD_PARTY.flatMap { t -> t.groups.map { it to t.playOnly } }.toMap()
        for ((group, playOnly) in shipped) assertEquals(group, playOnly, listed[group])
    }

    @Test
    fun nothing_is_listed_that_no_longer_ships() {
        // Come along with the ones named in the build file.
        val transitive = setOf("org.jetbrains.kotlin", "org.jetbrains.kotlinx", "com.squareup.okio", "androidx.compose")
        for (t in THIRD_PARTY) assertTrue(t.name, t.groups.any { it in shipped || it in transitive })
    }
}
