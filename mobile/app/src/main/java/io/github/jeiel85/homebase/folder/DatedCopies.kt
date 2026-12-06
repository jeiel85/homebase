package io.github.jeiel85.homebase.folder

import android.content.Context
import android.util.Log
import org.json.JSONObject
import java.io.File

/**
 * Photos this phone dated (DECISIONS M-84): the SHA-256 of each dated copy → the SHA-256 of the PC's file it was made
 * from (#148). A dated copy differs from the PC's bytes, so when a folder is picked again — its records start empty — the
 * copy already there no longer matches the PC's hash and the photo was fetched again only to be found the same after
 * dating it. With this, a copy whose hash is known here is taken over before anything is fetched.
 *
 * Exact, not a guess: only copies this phone wrote are known, by their whole hash. The dated bytes can't be made again
 * from the PC's hash alone (ExifInterface rewrites the EXIF block), so nothing short of a record like this tells them
 * apart without fetching. Kept in `files/folder-dated.json`, outside `files/folders/` (one file per kept folder there),
 * at most [MAX] entries, the oldest dropped first; losing it only means fetching such a photo again.
 */
internal class DatedCopies(context: Context) {
    private val file = File(context.applicationContext.filesDir, "folder-dated.json")

    fun isEmpty(): Boolean = synchronized(LOCK) { load().isEmpty() }

    /** The PC file's hash [datedSha] was made from, or null when this phone didn't date it. */
    fun originalOf(datedSha: String): String? = synchronized(LOCK) { load()[datedSha] }

    fun remember(datedSha: String, pcSha: String) = synchronized(LOCK) {
        if (datedSha == pcSha) return@synchronized
        val map = load()
        if (map[datedSha] == pcSha) return@synchronized
        map.remove(datedSha)
        map[datedSha] = pcSha
        trim(map, MAX)
        save(map)
    }

    private fun load(): LinkedHashMap<String, String> {
        cache?.let { return it }
        val map = LinkedHashMap<String, String>()
        try {
            if (file.isFile) {
                val o = JSONObject(file.readText(Charsets.UTF_8))
                for (k in o.keys()) map[k] = o.getString(k)
            }
        } catch (e: Exception) {
            Log.w(TAG, "dated photo index unreadable, starting empty: ${e.javaClass.simpleName}")
        }
        cache = map
        return map
    }

    private fun save(map: Map<String, String>) {
        try {
            val tmp = File(file.parentFile, file.name + ".tmp")
            tmp.writeText(JSONObject(map as Map<*, *>).toString(), Charsets.UTF_8)
            if (!tmp.renameTo(file)) {
                file.delete()
                tmp.renameTo(file)
            }
        } catch (e: Exception) {
            Log.w(TAG, "dated photo index not saved: ${e.javaClass.simpleName}")
        }
    }

    companion object {
        private const val TAG = "HomebaseFolder"
        private val LOCK = Any()
        private var cache: LinkedHashMap<String, String>? = null

        /** About 2.6 MB at most: two 64-character hashes an entry. */
        const val MAX = 20_000

        /** Drops the oldest entries of [map] (insertion order) beyond [max]. */
        internal fun trim(map: LinkedHashMap<String, String>, max: Int) {
            val over = map.size - max
            if (over <= 0) return
            val keys = map.keys.iterator()
            repeat(over) {
                keys.next()
                keys.remove()
            }
        }
    }
}
