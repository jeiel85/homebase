package io.github.jeiel85.homebase.folder

import io.github.jeiel85.homebase.net.FolderEntry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** DECISIONS M-82, docs/FOLDER_TO_PHONE.md §4.3–4.5: what a check fetches, deletes and leaves alone. */
class FolderPlanTest {

    private fun entry(key: String, size: Long = 10, mtime: Long = 100) =
        FolderEntry(key.substringBeforeLast('/', ""), key.substringAfterLast('/'), size, mtime)

    private fun record(name: String, pcSize: Long = 10, pcMtime: Long = 100, phoneSize: Long = 10, phoneMtime: Long = 500) =
        FolderRecord(pcSize, pcMtime, name, phoneSize, phoneMtime)

    /** The phone's files by "path/name". */
    private fun phone(files: Map<String, PhoneFile>): (String, String) -> PhoneFile? =
        { path, name -> files[if (path.isEmpty()) name else "$path/$name"] }

    @Test
    fun a_new_file_is_fetched() {
        val plan = FolderPlan.make(listOf(entry("a/new.txt")), emptyMap(), phone(emptyMap()), deleteMissing = false)
        assertEquals(listOf(Fetch(entry("a/new.txt"), FetchMode.NEW)), plan.fetches)
        assertEquals(0, plan.upToDate)
    }

    @Test
    fun a_file_nobody_changed_is_left_alone() {
        val plan = FolderPlan.make(
            listOf(entry("a/same.txt")),
            mapOf("a/same.txt" to record("same.txt")),
            phone(mapOf("a/same.txt" to PhoneFile(10, 500))),
            deleteMissing = false,
        )
        assertTrue(plan.fetches.isEmpty())
        assertEquals(1, plan.upToDate)
    }

    @Test
    fun a_file_only_the_pc_changed_replaces_the_phone_copy() {
        val plan = FolderPlan.make(
            listOf(entry("doc.txt", size = 12, mtime = 200)),
            mapOf("doc.txt" to record("doc.txt")),
            phone(mapOf("doc.txt" to PhoneFile(10, 500))),
            deleteMissing = false,
        )
        assertEquals(FetchMode.REPLACE, plan.fetches.single().mode)
        assertEquals(0, plan.conflicts)
    }

    @Test
    fun a_file_both_changed_goes_beside_and_counts_as_a_conflict() {
        val plan = FolderPlan.make(
            listOf(entry("doc.txt", size = 12, mtime = 200)),
            mapOf("doc.txt" to record("doc.txt")),
            phone(mapOf("doc.txt" to PhoneFile(11, 900))), // edited on the phone
            deleteMissing = false,
        )
        assertEquals(FetchMode.BESIDE, plan.fetches.single().mode)
        assertEquals(1, plan.conflicts)
    }

    @Test
    fun a_file_edited_only_on_the_phone_is_not_overwritten() {
        val plan = FolderPlan.make(
            listOf(entry("doc.txt")),
            mapOf("doc.txt" to record("doc.txt")),
            phone(mapOf("doc.txt" to PhoneFile(11, 900))),
            deleteMissing = false,
        )
        assertTrue(plan.fetches.isEmpty())
    }

    @Test
    fun a_copy_the_user_removed_from_the_phone_stays_removed_until_the_pc_changes_it() {
        // Like a receive-only folder: a deletion here is the user's choice, not something to undo every hour.
        val records = mapOf("doc.txt" to record("doc.txt"))
        val kept = FolderPlan.make(listOf(entry("doc.txt")), records, phone(emptyMap()), deleteMissing = false)
        assertTrue(kept.fetches.isEmpty())
        assertEquals(1, kept.removedHere)

        val changed = FolderPlan.make(listOf(entry("doc.txt", size = 12)), records, phone(emptyMap()), deleteMissing = false)
        assertEquals(FetchMode.NEW, changed.fetches.single().mode)
        assertEquals(0, changed.removedHere)
    }

    @Test
    fun the_record_follows_the_name_the_file_got_here() {
        // Saved as "doc (2).txt" because the phone had a file of its own called "doc.txt".
        val plan = FolderPlan.make(
            listOf(entry("doc.txt")),
            mapOf("doc.txt" to record("doc (2).txt")),
            phone(mapOf("doc (2).txt" to PhoneFile(10, 500), "doc.txt" to PhoneFile(99, 1))),
            deleteMissing = false,
        )
        assertTrue(plan.fetches.isEmpty())
    }

    @Test
    fun files_gone_from_the_pc_stay_unless_deleting_is_on() {
        val records = mapOf("old.txt" to record("old.txt"), "mine.txt" to record("mine.txt"))
        val files = phone(mapOf("old.txt" to PhoneFile(10, 500), "mine.txt" to PhoneFile(20, 900)))
        assertTrue(FolderPlan.make(emptyList(), records, files, deleteMissing = false).deletes.isEmpty())
        // Only what this feature wrote and nobody touched since; "mine.txt" was edited on the phone.
        assertEquals(listOf("old.txt"), FolderPlan.make(emptyList(), records, files, deleteMissing = true).deletes)
    }

    @Test
    fun a_file_listed_twice_is_fetched_once() {
        val plan = FolderPlan.make(listOf(entry("a.txt"), entry("a.txt")), emptyMap(), phone(emptyMap()), deleteMissing = false)
        assertEquals(1, plan.fetches.size)
    }

    @Test
    fun pulls_hold_at_most_20_files_and_4_gib() {
        val small = (1..45).map { Fetch(entry("f$it.txt"), FetchMode.NEW) }
        assertEquals(listOf(20, 20, 5), FolderPlan.batches(small).map { it.size })
        val gib = 1024L * 1024 * 1024
        val big = (1..5).map { Fetch(entry("v$it.mp4", size = 2 * gib), FetchMode.NEW) }
        assertEquals(listOf(2, 2, 1), FolderPlan.batches(big).map { it.size })
        assertTrue(FolderPlan.batches(emptyList()).isEmpty())
    }

    @Test
    fun names_for_conflicts_and_taken_names() {
        assertEquals("회의록 (PC).docx", FolderNames.tagged("회의록.docx", "PC"))
        assertEquals("README (PC)", FolderNames.tagged("README", "PC"))
        assertEquals(".bashrc (PC)", FolderNames.tagged(".bashrc", "PC"))
        val taken = setOf("a.txt", "a (2).txt")
        assertEquals("a (3).txt", FolderNames.free("a.txt") { it in taken })
        assertEquals("b.txt", FolderNames.free("b.txt") { it in taken })
        assertTrue(FolderNames.isPartial(FolderNames.partial("a.txt")))
        assertFalse(FolderNames.isPartial("a.txt"))
    }

    @Test
    fun a_wifi_connection_starts_a_check_at_most_every_30_minutes() {
        val min = 60_000L
        assertTrue(WifiWakeGuard.mayWake(1_000 * min, null))
        assertFalse(WifiWakeGuard.mayWake(1_000 * min, 1_000 * min - 29 * min))
        assertTrue(WifiWakeGuard.mayWake(1_000 * min, 1_000 * min - 30 * min))
        // A clock set back: not held off for good.
        assertTrue(WifiWakeGuard.mayWake(1_000 * min, 2_000 * min))
        assertEquals(5 * min, WifiWakeGuard.SETTLE_MS)
    }

    @Test
    fun a_wifi_wake_overtaken_by_another_check_does_nothing_unless_a_pull_was_cut_off() {
        // Asked at 1000; the app's own check started at 1005: nothing left to do.
        assertFalse(WifiWakeGuard.stillDue(askedAt = 1000, lastCheckStart = 1005, pending = false))
        assertTrue(WifiWakeGuard.stillDue(askedAt = 1000, lastCheckStart = 1005, pending = true))
        // No check since: it runs.
        assertTrue(WifiWakeGuard.stillDue(askedAt = 1000, lastCheckStart = 900, pending = false))
        assertTrue(WifiWakeGuard.stillDue(askedAt = 1000, lastCheckStart = null, pending = false))
    }

    @Test
    fun a_file_the_pc_marks_wait_is_neither_fetched_nor_deleted() {
        // Edited on the PC seconds ago (or in use): listed with wait. Codex review on #142.
        val records = mapOf("doc.txt" to record("doc.txt"))
        val plan = FolderPlan.make(
            listOf(entry("doc.txt", size = 12).copy(wait = true), entry("new.txt").copy(wait = true)),
            records, phone(mapOf("doc.txt" to PhoneFile(10, 500))), deleteMissing = true,
        )
        assertTrue(plan.fetches.isEmpty())
        assertTrue(plan.deletes.isEmpty())
    }

    @Test
    fun a_partial_listing_deletes_nothing() {
        val records = mapOf("sub/gone.txt" to record("gone.txt"))
        val phone = phone(mapOf("sub/gone.txt" to PhoneFile(10, 500)))
        assertEquals(listOf("sub/gone.txt"), FolderPlan.make(emptyList(), records, phone, deleteMissing = true).deletes)
        assertTrue(FolderPlan.make(emptyList(), records, phone, deleteMissing = true, listingComplete = false).deletes.isEmpty())
    }
}
