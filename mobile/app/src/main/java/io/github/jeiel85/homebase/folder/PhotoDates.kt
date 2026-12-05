package io.github.jeiel85.homebase.folder

import android.content.Context
import android.media.MediaScannerConnection
import android.os.Environment
import android.util.Log
import androidx.exifinterface.media.ExifInterface
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.withTimeoutOrNull
import java.io.File
import java.io.IOException
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException

/**
 * Photos kept from a PC folder show on the phone under the day they were taken (DECISIONS M-84).
 *
 * Android's media scanner takes a photo's date from its EXIF `DateTimeOriginal` only when it can tell the time zone: from
 * `OffsetTimeOriginal`, or from the GPS time, or from the file's own time when that is within a day of it. A copy written
 * here has today's time, so a photo with neither tag gets no date and Google Photos files it under today. Such a JPEG's
 * copy gets `OffsetTimeOriginal` — the phone's zone at that moment — and nothing else changes; the PC's file never does.
 */
object PhotoDates {
    /**
     * The look over copies written before this: a kept folder stored without it (v0.65.0 and older) has 0 and gets it once
     * ([KeptFolder.photoPass]); one made since writes its photos dated and starts at this.
     */
    const val PASS = 1

    private val EXIF_TIME: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy:MM:dd HH:mm:ss")

    /** JPEG by its name: the only kind whose copy gets the zone written in. */
    fun isJpeg(name: String): Boolean = name.substringAfterLast('.', "").lowercase().let { it == "jpg" || it == "jpeg" }

    /**
     * The `OffsetTimeOriginal` ("+09:00") to add to a photo with these EXIF values; null when it needs none (it has one,
     * or a GPS date and time the scanner reads the zone from) or can't have one (no readable `DateTimeOriginal`).
     */
    fun missingOffset(dateTimeOriginal: String?, offsetTimeOriginal: String?, gpsDate: String?, gpsTime: String?, zone: ZoneId): String? {
        if (!offsetTimeOriginal.isNullOrBlank()) return null
        if (!gpsDate.isNullOrBlank() && !gpsTime.isNullOrBlank()) return null
        val taken = try {
            LocalDateTime.parse(dateTimeOriginal?.trim()?.trimEnd('\u0000') ?: return null, EXIF_TIME)
        } catch (_: DateTimeParseException) {
            return null
        }
        return offsetText(zone.rules.getOffset(taken).totalSeconds)
    }

    /** "+09:00", "-03:30", "+00:00" (EXIF has no "Z"). */
    fun offsetText(totalSeconds: Int): String {
        val sign = if (totalSeconds < 0) '-' else '+'
        val minutes = Math.abs(totalSeconds) / 60
        return "%c%02d:%02d".format(sign, minutes / 60, minutes % 60)
    }

    /**
     * The local file path of an external storage document ("primary:Download/a.jpg" → "/storage/emulated/0/Download/a.jpg",
     * "1A2B-3C4D:Photos/a.jpg" → "/storage/1A2B-3C4D/Photos/a.jpg"); null for any other provider, which the media scanner
     * doesn't see anyway.
     */
    fun localPath(authority: String?, documentId: String, primaryRoot: String): String? {
        if (authority != EXTERNAL_STORAGE) return null
        val colon = documentId.indexOf(':')
        if (colon <= 0) return null
        val volume = documentId.substring(0, colon)
        val rel = documentId.substring(colon + 1)
        val root = when {
            volume == "primary" -> primaryRoot
            Regex("[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}").matches(volume) -> "/storage/$volume"
            else -> return null
        }
        return if (rel.isEmpty()) root else "$root/$rel"
    }

    private const val EXTERNAL_STORAGE = "com.android.externalstorage.documents"
}

/** The phone side of [PhotoDates]: reads and writes EXIF in the picked folder and asks the media scanner to look again. */
internal class PhotoFiles(context: Context) {
    private val app = context.applicationContext

    /** The zone [doc] lacks, when it is a JPEG that needs one; null otherwise or when it can't be read. */
    fun missingOffset(tree: SafTree, doc: SafDoc): String? {
        if (!PhotoDates.isJpeg(doc.name.removeSuffix(".hbpart"))) return null
        return try {
            tree.openRead(doc.id).use { input ->
                val exif = ExifInterface(input)
                PhotoDates.missingOffset(
                    exif.getAttribute(ExifInterface.TAG_DATETIME_ORIGINAL),
                    exif.getAttribute(ExifInterface.TAG_OFFSET_TIME_ORIGINAL),
                    exif.getAttribute(ExifInterface.TAG_GPS_DATESTAMP),
                    exif.getAttribute(ExifInterface.TAG_GPS_TIMESTAMP),
                    ZoneId.systemDefault(),
                )
            }
        } catch (e: Exception) {
            Log.i(TAG, "exif unreadable: ${e.javaClass.simpleName}")
            null
        }
    }

    /**
     * [source]'s bytes with `OffsetTimeOriginal` = [offset], written over [target] (which may be [source] itself). Made in
     * this app's cache first and checked there, so nothing is written unless the result reads back with the same
     * `DateTimeOriginal`. False when it couldn't be made (nothing was written then); throws when writing [target] failed
     * part way — [target] is then broken and must be thrown away.
     */
    fun writeWithOffset(tree: SafTree, source: SafDoc, target: SafDoc, offset: String): Boolean {
        // A name of its own per call: two folder checks running at once must not write over each other's copy (#148).
        // Failing to make it (cache full) is "couldn't be made", like the steps below: [target] is untouched then.
        val work = try {
            File.createTempFile("photo-date-", ".jpg", app.cacheDir)
        } catch (e: IOException) {
            Log.i(TAG, "no cache file for the date: ${e.javaClass.simpleName}")
            return false
        }
        try {
            val original = try {
                tree.openRead(source.id).use { input -> work.outputStream().use { input.copyTo(it) } }
                val exif = ExifInterface(work)
                val taken = exif.getAttribute(ExifInterface.TAG_DATETIME_ORIGINAL)
                exif.setAttribute(ExifInterface.TAG_OFFSET_TIME_ORIGINAL, offset)
                exif.saveAttributes()
                val check = ExifInterface(work)
                if (check.getAttribute(ExifInterface.TAG_DATETIME_ORIGINAL) != taken ||
                    check.getAttribute(ExifInterface.TAG_OFFSET_TIME_ORIGINAL) != offset || work.length() == 0L
                ) return false
                true
            } catch (e: Exception) {
                Log.i(TAG, "exif not written: ${e.javaClass.simpleName}")
                false
            }
            if (!original) return false
            tree.openWrite(target.id).use { out -> work.inputStream().use { it.copyTo(out) } }
            val written = tree.query(target.id) ?: throw IOException("photo copy is gone")
            if (written.size != work.length()) throw IOException("photo copy is short")
            return true
        } finally {
            work.delete()
        }
    }

    /** The local path of [doc] for the media scanner; null when the picked folder isn't on the phone's own storage. */
    fun localPath(tree: SafTree, doc: SafDoc): String? =
        PhotoDates.localPath(tree.treeUri.authority, doc.id, Environment.getExternalStorageDirectory().absolutePath)

    /**
     * Asks the media scanner to read [paths] again — a file renamed into place keeps what the scanner saw under its
     * temporary name (no date), until something scans it. Waits for the answer, at most [TIMEOUT_MS].
     */
    suspend fun scan(paths: List<String>) {
        if (paths.isEmpty()) return
        request(paths)
        awaitRequested()
    }

    /** Scans asked for with [request] and not yet waited for: their count of files and when each set is answered. */
    private val requested = mutableListOf<CompletableDeferred<Unit>>()
    private var requestedFiles = 0

    /**
     * Asks for [paths] to be scanned without waiting (#148): the scanner reads them on its own thread while the next file
     * is fetched. [awaitRequested] waits for all of them — before the run can end, since on Android 10+ the scan is done
     * in this app's process.
     */
    fun request(paths: List<String>) {
        if (paths.isEmpty()) return
        val done = CompletableDeferred<Unit>()
        synchronized(this) {
            requested += done
            requestedFiles += paths.size
        }
        var left = paths.size
        MediaScannerConnection.scanFile(app, paths.toTypedArray(), null) { _, _ ->
            synchronized(this@PhotoFiles) {
                left--
                if (left == 0) done.complete(Unit)
            }
        }
    }

    /** Waits for every [request] so far, at most [TIMEOUT_MS] and a little more per file. */
    suspend fun awaitRequested() {
        val (all, files) = synchronized(this) {
            val taken = requested.toList() to requestedFiles
            requested.clear()
            requestedFiles = 0
            taken
        }
        if (all.isEmpty()) return
        withTimeoutOrNull(TIMEOUT_MS + files * 200L) { all.awaitAll() }
    }

    companion object {
        private const val TAG = "HomebaseFolder"
        private const val TIMEOUT_MS = 10_000L
    }
}
