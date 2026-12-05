package io.github.jeiel85.homebase.folder

import org.junit.Assert.assertEquals
import org.junit.Test

/** A kept folder survives its JSON form (the pull under way included), so a stopped run goes on where it was. */
class FolderStoreTest {
    @Test
    fun a_kept_folder_round_trips() {
        val folder = KeptFolder(
            pcId = "6f1c0d2e9b8a4c7d", folderId = "3a4b5c6d7e8f90a1b2c3d4e5f6a7b8c9", label = "업무 자료",
            treeUri = "content://com.android.externalstorage.documents/tree/primary%3ADownload%2FPC",
            wifiOnly = false, lanOnly = true, deleteMissing = true,
            records = mapOf("2026/a.txt" to FolderRecord(10, 100, "a (2).txt", 10, 500)),
            pending = PendingPull(
                "0c1d2e3f405162738495a6b7c8d9eafb",
                listOf(PendingFile("2026", "b.txt", 5, 7, FetchMode.BESIDE)),
                startedAt = 42,
                done = setOf(0),
            ),
            status = FolderStatus.RECEIVING, detail = "x", lastCheckAt = 9, remaining = 3, remainingBytes = 30, conflicts = 1,
            removedHere = 5, skipped = 2, pcFiles = 4, pcBytes = 40, offered = true, photoPass = 0, photoPassAfter = "2026/a.txt",
        )
        assertEquals(folder, FolderStore.fromJson(FolderStore.toJson(folder)))
        val bare = KeptFolder("p", "f", "l")
        assertEquals(bare, FolderStore.fromJson(FolderStore.toJson(bare)))
    }

    @Test
    fun a_folder_stored_before_photos_were_dated_is_looked_over_once() {
        // v0.65.0 wrote no photoPass: its copies may be undated.
        val old = FolderStore.toJson(KeptFolder("p", "f", "l")).apply {
            remove("photoPass")
            remove("photoPassAfter")
            remove("removedHere")
        }
        val read = FolderStore.fromJson(old)
        assertEquals(0, read.photoPass)
        assertEquals(null, read.photoPassAfter)
        // One made now starts done: what it fetches is dated as it is written.
        assertEquals(PhotoDates.PASS, KeptFolder("p", "f", "l").photoPass)
        // Stored before removedHere was kept (#143): none until the next check counts them.
        assertEquals(0, FolderStore.fromJson(old).removedHere)
    }
}
