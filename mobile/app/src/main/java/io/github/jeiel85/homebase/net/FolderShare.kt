package io.github.jeiel85.homebase.net

import org.json.JSONObject

/**
 * PC folders kept on this phone, one way (DECISIONS M-82, docs/FOLDER_TO_PHONE.md), mirroring
 * `LocalOpsBot.Core.Mobile.FolderShare` (fixtures `folder-listing.v1.json`, `folder-page.v1.json`, `folder-pull.v1.json`,
 * `folder-pulled.v1.json`, `push-folder.v1.json`). The phone asks; the PC never pushes files:
 * 1. `GET /api/v1/folder` — the folders the PC offers this phone ([FolderListing]);
 * 2. `GET /api/v1/folder/list?id=&cursor=` — a page of one folder's files ([FolderPage]);
 * 3. `POST /api/v1/folder/pull` ([FolderPullRequest]) — up to 20 files as an M-65 transfer ([FolderPullResult]), then
 *    `offer`/`fetch`/`received` as for files a PC sends (`offer` answers 409 `preparing` while the PC writes them).
 * Every body is a [ClipEnvelope] under the clipboard key agreed with that PC (M-62).
 */
object FolderProtocol {
    const val PATH = "/api/v1/folder"
    const val LIST_PATH = "/api/v1/folder/list"
    const val PULL_PATH = "/api/v1/folder/pull"

    const val PUSH_KIND = "folder"

    /** Listed in `features` of `POST /api/v1/push`: the PC offers folders only to phones that keep them. */
    const val FEATURE = "folder"

    const val MAX_DEPTH = 16
    const val MAX_LABEL_CHARS = 80
}

/** Error codes of the folder routes (and the transfer's `preparing`). */
object FolderErrors {
    const val NO_USER_SESSION = "no_user_session"
    const val UNKNOWN_FOLDER = "unknown_folder"
    const val SCAN_CHANGED = "scan_changed"
    const val UNAVAILABLE = "folder_unavailable"
    const val TOO_MANY = "too_many_files"
    const val INVALID = "invalid_request"
    const val TIMEOUT = "tray_timeout"
    const val PREPARING = "preparing"
}

/** One folder the PC offers this phone. */
data class FolderSummary(val id: String, val label: String)

/** `GET /api/v1/folder`, opened. */
data class FolderListing(val folders: List<FolderSummary>) {
    companion object {
        fun open(clipKey: ByteArray, envelope: ClipEnvelope): FolderListing? {
            val o = FolderMessages.open(clipKey, envelope) ?: return null
            return try {
                FolderListing(
                    o.getJSONArray("folders").objects().mapNotNull { f ->
                        val id = f.getString("id")
                        val label = f.optString("label").trim().take(FolderProtocol.MAX_LABEL_CHARS).ifEmpty { "폴더" }
                        if (ClipProtocol.isValidId(id)) FolderSummary(id, label) else null
                    },
                )
            } catch (_: Exception) {
                null
            }
        }
    }
}

/** One file: [path] is the folder it is in, relative to the offered folder ("" = the folder itself); [mtime] Unix ms. */
/**
 * One file of a PC folder. [wait]: it is there but can't be sent now (written moments ago, or in use) — not fetched this
 * time, and never taken for deleted.
 */
data class FolderEntry(val path: String, val name: String, val size: Long, val mtime: Long, val wait: Boolean = false) {
    /** Where it is, as one key: "path/name", or "name" at the top. */
    val key: String get() = FolderPaths.key(path, name)
}

/**
 * One page of a folder's files; [next] is the following page's cursor, null on the last. [partial] (first page): part of
 * the folder couldn't be read on the PC, so a file missing here may still be there — nothing is deleted on such a listing.
 */
data class FolderPage(
    val id: String,
    val scannedAt: Long,
    val entries: List<FolderEntry>,
    val next: String?,
    val skipped: Int,
    val partial: Boolean = false,
) {
    companion object {
        /**
         * The page in [envelope] for folder [folderId]; null when it doesn't open or is not that folder's. Entries whose
         * path or name this phone would not write are left out (the PC checks the same rules).
         */
        fun open(clipKey: ByteArray, envelope: ClipEnvelope, folderId: String): FolderPage? {
            val o = FolderMessages.open(clipKey, envelope) ?: return null
            return try {
                if (o.getString("id") != folderId) return null
                FolderPage(
                    id = folderId,
                    scannedAt = o.optLong("scannedAt"),
                    entries = o.getJSONArray("entries").objects().mapNotNull { e ->
                        val entry = FolderEntry(e.getString("path"), e.getString("name"), e.getLong("size"), e.optLong("mtime"),
                            wait = e.optBoolean("wait", false))
                        entry.takeIf {
                            FolderPaths.segments(it.path) != null && FolderPaths.isValidName(it.name) &&
                                it.size in 0..TransferProtocol.MAX_FILE_BYTES
                        }
                    },
                    next = if (o.isNull("next")) null else o.optString("next").ifEmpty { null }?.takeIf(::isCursor),
                    skipped = o.optInt("skipped"),
                    partial = o.optBoolean("partial", false),
                )
            } catch (_: Exception) {
                null
            }
        }

        /** A cursor goes into the URL as it is: the PC sends digits and `-` only. */
        fun isCursor(text: String): Boolean = text.length in 1..64 && text.all { it.isDigit() || it == '-' }
    }
}

/** One file of a pull, as the listing named it. */
data class FolderFileRef(val path: String, val name: String)

/** The body of `POST /api/v1/folder/pull`, sealed under the folder's id. */
data class FolderPullRequest(val id: String, val files: List<FolderFileRef>) {
    /**
     * The inner JSON exactly as the PC writes it (`schema`, `id`, `files: [{path, name}]`, UTF-8, only `"`, `\` and
     * control characters escaped) — org.json would write `/` as `\/`.
     */
    fun toJsonText(): String = buildString {
        append("{\"schema\":").append(SCHEMA).append(",\"id\":")
        FolderMessages.quote(this, id)
        append(",\"files\":[")
        files.forEachIndexed { i, f ->
            if (i > 0) append(',')
            append("{\"path\":")
            FolderMessages.quote(this, f.path)
            append(",\"name\":")
            FolderMessages.quote(this, f.name)
            append('}')
        }
        append("]}")
    }

    fun seal(clipKey: ByteArray, nonce: ByteArray? = null): ClipEnvelope {
        val (n, data) = ClipCrypto.seal(clipKey, toJsonText().toByteArray(Charsets.UTF_8), nonce)
        return ClipEnvelope(id, n, data)
    }
}

/** The answer to a pull: the M-65 transfer to fetch. */
data class FolderPullResult(val transfer: String) {
    companion object {
        fun open(clipKey: ByteArray, envelope: ClipEnvelope): FolderPullResult? {
            val o = FolderMessages.open(clipKey, envelope) ?: return null
            val transfer = o.optString("transfer")
            return if (ClipProtocol.isValidId(transfer) && envelope.id == transfer) FolderPullResult(transfer) else null
        }
    }
}

/** What the `folder` push says: look at this folder now. */
data class FolderNotice(val id: String, val label: String) {
    companion object {
        fun open(clipKey: ByteArray, push: ClipPush): FolderNotice? {
            if (!ClipProtocol.isValidId(push.id)) return null
            val plain = ClipCrypto.open(clipKey, push.nonce, push.data) ?: return null
            return try {
                val o = JSONObject(plain.toString(Charsets.UTF_8))
                if (o.optInt("schema") != SCHEMA || o.getString("id") != push.id) {
                    null
                } else {
                    FolderNotice(push.id, o.optString("label").trim().take(FolderProtocol.MAX_LABEL_CHARS).ifEmpty { "폴더" })
                }
            } catch (_: Exception) {
                null
            }
        }
    }
}

internal object FolderMessages {
    /** The sealed JSON object of [envelope], or null when it doesn't open or isn't of this schema. */
    fun open(clipKey: ByteArray, envelope: ClipEnvelope): JSONObject? {
        if (!ClipProtocol.isValidId(envelope.id)) return null
        val plain = ClipCrypto.open(clipKey, envelope.nonce, envelope.data) ?: return null
        return try {
            JSONObject(plain.toString(Charsets.UTF_8)).takeIf { it.optInt("schema") == SCHEMA }
        } catch (_: Exception) {
            null
        }
    }

    fun quote(out: StringBuilder, s: String) {
        out.append('"')
        for (c in s) {
            when {
                c == '"' -> out.append("\\\"")
                c == '\\' -> out.append("\\\\")
                c == '\n' -> out.append("\\n")
                c == '\r' -> out.append("\\r")
                c == '\t' -> out.append("\\t")
                c < ' ' -> out.append("\\u").append(c.code.toString(16).uppercase().padStart(4, '0'))
                else -> out.append(c)
            }
        }
        out.append('"')
    }
}

/**
 * Paths and names from a PC, checked again before anything is written under the folder the user picked: a path is
 * folder names joined by `/` — none empty, `.`, `..`, or holding `\`, `:` or a control character — at most
 * [FolderProtocol.MAX_DEPTH] deep.
 */
object FolderPaths {
    fun isValidName(name: String?): Boolean =
        name != null && name.length in 1..255 && name != "." && name != ".." &&
            name.none { it == '/' || it == '\\' || it == ':' || Character.isISOControl(it) } &&
            name.trim().isNotEmpty()

    /** The folder names of [path] ("" = none), or null when it is not a path this phone writes. */
    fun segments(path: String?): List<String>? {
        if (path == null) return null
        if (path.isEmpty()) return emptyList()
        if (path.length > 4096) return null
        val parts = path.split('/')
        return if (parts.size <= FolderProtocol.MAX_DEPTH && parts.all(::isValidName)) parts else null
    }

    fun key(path: String, name: String): String = if (path.isEmpty()) name else "$path/$name"
}
