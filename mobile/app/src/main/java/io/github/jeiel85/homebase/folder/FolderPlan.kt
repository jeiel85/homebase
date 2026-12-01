package io.github.jeiel85.homebase.folder

import io.github.jeiel85.homebase.net.FolderEntry
import io.github.jeiel85.homebase.net.TransferProtocol

/**
 * What this phone wrote for one file of a PC folder (DECISIONS M-82): the PC's size and time when it was fetched, and the
 * name it got here (it may be "이름 (2).ext" or "이름 (PC).ext") with the size and time the phone gave it right after
 * writing — so a copy the user changed since is told apart from one only the PC changed.
 */
data class FolderRecord(
    val pcSize: Long,
    val pcMtime: Long,
    val phoneName: String,
    val phoneSize: Long,
    val phoneMtime: Long,
)

/** A file as it is on the phone now. */
data class PhoneFile(val size: Long, val mtime: Long)

/** How a file is written. */
enum class FetchMode {
    /**
     * Not here yet, or removed from the phone and changed on the PC since: under its own name, "(2)" when a file the
     * phone had takes it.
     */
    NEW,

    /** Only the PC changed it: the phone's copy is replaced. */
    REPLACE,

    /** Both changed it: the PC's copy goes beside the phone's as "이름 (PC).ext"; the phone's stays. */
    BESIDE,
}

data class Fetch(val entry: FolderEntry, val mode: FetchMode)

/**
 * One check's work: what to fetch, which of this feature's copies to delete, and how many conflicts. [removedHere]: files
 * the user removed from the phone that the PC hasn't changed since — left removed (like a receive-only folder's local
 * deletion), and fetched again only when the PC's copy changes.
 */
data class FolderPlan(
    val fetches: List<Fetch>,
    val deletes: List<String>,
    val conflicts: Int,
    val upToDate: Int,
    val removedHere: Int = 0,
) {
    val remaining: Int get() = fetches.size
    val remainingBytes: Long get() = fetches.sumOf { it.entry.size }

    companion object {
        /**
         * Compares the PC's [entries] with what this phone wrote ([records], by [FolderEntry.key]) and what is on the phone
         * now ([phone], by the key of the record's phone name: `path/phoneName`; null when it is not there).
         * [deleteMissing]: files gone from the PC are deleted here too — only copies this feature wrote that nobody changed,
         * and only on a [listingComplete] listing. An entry the PC marks [FolderEntry.wait] is neither fetched nor deleted.
         */
        fun make(
            entries: List<FolderEntry>,
            records: Map<String, FolderRecord>,
            phone: (path: String, phoneName: String) -> PhoneFile?,
            deleteMissing: Boolean,
            listingComplete: Boolean = true,
        ): FolderPlan {
            val fetches = mutableListOf<Fetch>()
            var conflicts = 0
            var same = 0
            var removed = 0
            val seen = HashSet<String>(entries.size * 2)
            for (e in entries) {
                val key = e.key
                if (!seen.add(key)) continue
                // There, but not ready on the PC (just written, or in use): next time.
                if (e.wait) continue
                val record = records[key]
                if (record == null) {
                    fetches += Fetch(e, FetchMode.NEW)
                    continue
                }
                val now = phone(e.path, record.phoneName)
                val pcChanged = record.pcSize != e.size || record.pcMtime != e.mtime
                when {
                    now == null && !pcChanged -> removed++
                    now == null -> fetches += Fetch(e, FetchMode.NEW)
                    !pcChanged -> same++
                    untouched(record, now) -> fetches += Fetch(e, FetchMode.REPLACE)
                    else -> {
                        conflicts++
                        fetches += Fetch(e, FetchMode.BESIDE)
                    }
                }
            }
            val deletes = if (!deleteMissing || !listingComplete) {
                emptyList()
            } else {
                records.filterKeys { it !in seen }.mapNotNull { (key, record) ->
                    val path = key.substringBeforeLast('/', "")
                    val now = phone(path, record.phoneName) ?: return@mapNotNull null
                    key.takeIf { untouched(record, now) }
                }
            }
            return FolderPlan(fetches, deletes, conflicts, same, removed)
        }

        /** The phone's copy is as this feature left it. */
        fun untouched(record: FolderRecord, now: PhoneFile): Boolean = now.size == record.phoneSize && now.mtime == record.phoneMtime

        /**
         * [fetches] in pulls of at most [maxFiles] files and [maxBytes] together, in order. (Every file fits one pull: the
         * PC doesn't list files larger than one transfer may carry.)
         */
        fun batches(
            fetches: List<Fetch>,
            maxFiles: Int = TransferProtocol.MAX_FILES,
            maxBytes: Long = TransferProtocol.MAX_TRANSFER_BYTES,
        ): List<List<Fetch>> {
            val out = mutableListOf<List<Fetch>>()
            var current = mutableListOf<Fetch>()
            var bytes = 0L
            for (f in fetches) {
                if (current.isNotEmpty() && (current.size >= maxFiles || bytes + f.entry.size > maxBytes)) {
                    out += current
                    current = mutableListOf()
                    bytes = 0L
                }
                current += f
                bytes += f.entry.size
            }
            if (current.isNotEmpty()) out += current
            return out
        }
    }
}

/** Names a file gets on the phone. */
object FolderNames {
    /** "회의록.docx" → "회의록 (PC).docx"; a name with no extension gets the tag at its end. */
    fun tagged(name: String, tag: String): String {
        val dot = name.lastIndexOf('.')
        return if (dot > 0) "${name.substring(0, dot)} ($tag)${name.substring(dot)}" else "$name ($tag)"
    }

    /** [name], or "이름 (2).ext", "(3)", … — the first that [taken] says is free. */
    fun free(name: String, taken: (String) -> Boolean): String {
        if (!taken(name)) return name
        var n = 2
        while (true) {
            val candidate = tagged(name, n.toString())
            if (!taken(candidate)) return candidate
            n++
        }
    }

    /** The temporary name a file is written under until its hash matches. */
    fun partial(name: String): String = ".$name.hbpart"

    fun isPartial(name: String): Boolean = name.startsWith(".") && name.endsWith(".hbpart")
}

/**
 * When a Wi-Fi connection may start a check by itself (docs/FOLDER_TO_PHONE.md §4.3): not within [MIN_GAP_MS] of the
 * last check's start, whether it worked or not. The check itself runs [SETTLE_MS] after the last connection, so a
 * connection that keeps dropping starts nothing until it settles.
 */
object WifiWakeGuard {
    const val SETTLE_MS = 5 * 60_000L
    const val MIN_GAP_MS = 30 * 60_000L

    fun mayWake(nowMillis: Long, lastCheckStart: Long?): Boolean =
        lastCheckStart == null || nowMillis - lastCheckStart >= MIN_GAP_MS || nowMillis < lastCheckStart

    /**
     * Whether a Wi-Fi wake asked for at [askedAt] still has a check to do when it runs: not when another check started
     * since (the app opened, [지금 받기], the hourly one — or registering the callback, which reports the Wi-Fi the phone is
     * already on) — unless a pull was cut off ([pending]), which goes on regardless.
     */
    fun stillDue(askedAt: Long?, lastCheckStart: Long?, pending: Boolean): Boolean =
        pending || askedAt == null || lastCheckStart == null || lastCheckStart < askedAt
}
