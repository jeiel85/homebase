package io.github.jeiel85.homebase.folder

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.ZoneId

/**
 * Which kept photos get the phone's zone written in (DECISIONS M-84): only those Android's media scanner would leave
 * without a date — no OffsetTimeOriginal and no GPS date and time.
 */
class PhotoDatesTest {
    private val seoul = ZoneId.of("Asia/Seoul")

    @Test
    fun a_photo_with_neither_zone_nor_gps_time_gets_the_phones_zone() {
        // A Galaxy photo from the kindergarten app: DateTimeOriginal only.
        assertEquals("+09:00", PhotoDates.missingOffset("2026:04:01 10:41:12", null, null, null, seoul))
    }

    @Test
    fun a_photo_the_scanner_can_date_by_itself_is_left_alone() {
        assertNull(PhotoDates.missingOffset("2025:10:20 09:50:43", "+09:00", null, null, seoul))
        assertNull(PhotoDates.missingOffset("2025:10:20 09:50:43", null, "2025:10:20", "00:50:43", seoul))
    }

    @Test
    fun a_photo_without_a_readable_date_is_left_alone() {
        assertNull(PhotoDates.missingOffset(null, null, null, null, seoul))
        assertNull(PhotoDates.missingOffset("    :  :     :  :  ", null, null, null, seoul))
        assertNull(PhotoDates.missingOffset("0000:00:00 00:00:00", null, null, null, seoul))
    }

    @Test
    fun only_a_gps_date_with_its_time_counts() {
        assertEquals("+09:00", PhotoDates.missingOffset("2025:10:20 09:50:43", null, "2025:10:20", null, seoul))
    }

    @Test
    fun the_zone_is_the_one_in_force_when_the_photo_was_taken() {
        val newYork = ZoneId.of("America/New_York")
        assertEquals("-04:00", PhotoDates.missingOffset("2026:07:01 12:00:00", null, null, null, newYork))
        assertEquals("-05:00", PhotoDates.missingOffset("2026:01:15 12:00:00", null, null, null, newYork))
        assertEquals("+00:00", PhotoDates.missingOffset("2026:01:15 12:00:00", "", null, null, ZoneId.of("UTC")))
        assertEquals("+05:30", PhotoDates.offsetText(5 * 3600 + 30 * 60))
        assertEquals("-03:30", PhotoDates.offsetText(-(3 * 3600 + 30 * 60)))
    }

    @Test
    fun only_jpegs_are_dated() {
        assertTrue(PhotoDates.isJpeg("2026-04-01_박결의_알림장_04.jpg"))
        assertTrue(PhotoDates.isJpeg("A.JPEG"))
        assertFalse(PhotoDates.isJpeg("report.txt"))
        assertFalse(PhotoDates.isJpeg("clip.mp4"))
        assertFalse(PhotoDates.isJpeg("jpg"))
    }

    @Test
    fun the_scanner_is_given_the_files_path_on_the_phones_storage() {
        val ext = "com.android.externalstorage.documents"
        val root = "/storage/emulated/0"
        assertEquals("/storage/emulated/0/Pictures/키즈노트/a.jpg", PhotoDates.localPath(ext, "primary:Pictures/키즈노트/a.jpg", root))
        assertEquals("/storage/1A2B-3C4D/DCIM/a.jpg", PhotoDates.localPath(ext, "1A2B-3C4D:DCIM/a.jpg", root))
        assertNull(PhotoDates.localPath(ext, "home:a.jpg", root))
        assertNull(PhotoDates.localPath("com.google.android.apps.docs.storage", "primary:a.jpg", root))
    }
}
