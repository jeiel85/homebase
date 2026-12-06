package io.github.jeiel85.homebase.folder

import android.content.Context
import android.util.Log
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Where a kept folder stands, as its card shows it. */
enum class FolderStatus(val label: String) {
    NO_DESTINATION("받을 곳을 고르세요"),
    UP_TO_DATE("최신"),
    RECEIVING("받는 중"),
    PC_OFF("PC 꺼짐"),
    WAIT_WIFI("Wi-Fi 기다림"),
    NO_SPACE("공간 부족"),
    NO_PERMISSION("권한 잃음"),
    NO_USER("PC 로그인 필요"),
    GONE("PC가 더 이상 보내지 않음"),
    FAILED("받지 못함"),
}

/** A file of the pull under way: what the listing said, and how it is to be written. */
data class PendingFile(val path: String, val name: String, val size: Long, val mtime: Long, val mode: FetchMode)

/**
 * The one pull in flight for a folder; [transfer] is null until the PC named it. [done]: indexes of [files] already
 * written, so a stopped run goes on with the next one.
 */
data class PendingPull(val transfer: String?, val files: List<PendingFile>, val startedAt: Long, val done: Set<Int> = emptySet())

/**
 * One PC folder kept on this phone (DECISIONS M-82): its settings, where it goes, what was written, and how the last
 * check went.
 */
data class KeptFolder(
    val pcId: String,
    val folderId: String,
    val label: String,
    val treeUri: String? = null,
    val wifiOnly: Boolean = true,
    val lanOnly: Boolean = true,
    val deleteMissing: Boolean = false,
    val records: Map<String, FolderRecord> = emptyMap(),
    val pending: PendingPull? = null,
    val status: FolderStatus = FolderStatus.NO_DESTINATION,
    val detail: String? = null,
    val lastCheckAt: Long? = null,
    val remaining: Int = 0,
    val remainingBytes: Long = 0,
    /** '(PC)' copies written beside a copy changed here — counted when written, not when planned (#143). */
    val conflicts: Int = 0,
    /** Files removed from the phone the PC hasn't changed since, left removed: from the last check (#143). */
    val removedHere: Int = 0,
    val skipped: Int = 0,
    val pcFiles: Int? = null,
    val pcBytes: Long? = null,
    /** The PC offered it at the last look; a folder the PC stopped offering keeps what it wrote but fetches nothing. */
    val offered: Boolean = true,
    /**
     * [PhotoDates.PASS] once the copies written before photos were dated have been looked over (DECISIONS M-84);
     * [photoPassAfter]: the last record key a stopped look got to.
     */
    val photoPass: Int = PhotoDates.PASS,
    val photoPassAfter: String? = null,
) {
    val key: String get() = FolderStore.key(pcId, folderId)
    val received: Int get() = records.size
}

/**
 * Kept folders, one JSON file each under `files/folders/` (a folder of many files makes a record too big for shared
 * preferences), written whole through a temporary file. [changes] ticks on every write so a screen showing them reloads.
 */
class FolderStore(context: Context) {
    private val app = context.applicationContext
    private val dir = File(app.filesDir, "folders")

    fun all(): List<KeptFolder> = synchronized(LOCK) {
        dir.listFiles { f -> f.name.endsWith(".json") }.orEmpty().mapNotNull(::read).sortedBy { it.label }
    }

    fun forPc(pcId: String): List<KeptFolder> = all().filter { it.pcId == pcId }

    fun get(pcId: String, folderId: String): KeptFolder? = synchronized(LOCK) { read(file(pcId, folderId)) }

    /** Applies [change] to the stored folder (or [created] when there is none) and stores the result. */
    fun update(pcId: String, folderId: String, created: () -> KeptFolder? = { null }, change: (KeptFolder) -> KeptFolder): KeptFolder? =
        synchronized(LOCK) {
            val current = read(file(pcId, folderId)) ?: created() ?: return null
            val next = change(current)
            write(next)
            next
        }

    fun remove(pcId: String, folderId: String) = synchronized(LOCK) {
        file(pcId, folderId).delete()
        bump()
    }

    fun removePc(pcId: String) = synchronized(LOCK) {
        dir.listFiles { f -> f.name.startsWith("${safe(pcId)}_") }.orEmpty().forEach { it.delete() }
        bump()
    }

    /** When a check last started (successful or not), for the Wi-Fi wake guard. */
    fun lastCheckStart(): Long? = prefs().getLong(KEY_LAST_START, -1L).takeIf { it >= 0 }

    fun markCheckStart(now: Long = System.currentTimeMillis()) = prefs().edit().putLong(KEY_LAST_START, now).apply()

    /** When the waiting Wi-Fi wake was asked for (each new connection asks again), for [WifiWakeGuard.stillDue]. */
    fun wifiWakeAskedAt(): Long? = prefs().getLong(KEY_WAKE_ASKED, -1L).takeIf { it >= 0 }

    fun markWifiWakeAsked(now: Long = System.currentTimeMillis()) = prefs().edit().putLong(KEY_WAKE_ASKED, now).apply()

    /** A pull a stopped run left (it goes on whatever started the run). */
    fun anyPending(): Boolean = all().any { it.pending != null }

    private fun prefs() = app.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    private fun file(pcId: String, folderId: String) = File(dir, "${safe(pcId)}_${safe(folderId)}.json")

    private fun read(f: File): KeptFolder? = try {
        if (f.isFile) fromJson(JSONObject(f.readText(Charsets.UTF_8))) else null
    } catch (e: Exception) {
        Log.w(TAG, "unreadable kept folder ${f.name}: ${e.javaClass.simpleName}")
        null
    }

    private fun write(folder: KeptFolder) {
        dir.mkdirs()
        val target = file(folder.pcId, folder.folderId)
        val tmp = File(dir, target.name + ".tmp")
        tmp.writeText(toJson(folder).toString(), Charsets.UTF_8)
        if (!tmp.renameTo(target)) {
            target.delete()
            tmp.renameTo(target)
        }
        bump()
    }

    companion object {
        private const val TAG = "HomebaseFolder"
        private const val PREFS = "homebase.folders"
        private const val KEY_LAST_START = "lastCheckStart"
        private const val KEY_WAKE_ASKED = "wifiWakeAskedAt"
        private val LOCK = Any()
        private val _changes = MutableStateFlow(0L)

        /** Ticks on every write. */
        val changes: StateFlow<Long> get() = _changes

        private fun bump() {
            _changes.value = _changes.value + 1
        }

        fun key(pcId: String, folderId: String) = "$pcId|$folderId"

        private fun safe(s: String) = s.filter { it.isLetterOrDigit() || it == '-' }

        internal fun toJson(f: KeptFolder): JSONObject = JSONObject()
            .put("pcId", f.pcId)
            .put("folderId", f.folderId)
            .put("label", f.label)
            .put("treeUri", f.treeUri ?: JSONObject.NULL)
            .put("wifiOnly", f.wifiOnly)
            .put("lanOnly", f.lanOnly)
            .put("deleteMissing", f.deleteMissing)
            .put("status", f.status.name)
            .put("detail", f.detail ?: JSONObject.NULL)
            .put("lastCheckAt", f.lastCheckAt ?: JSONObject.NULL)
            .put("remaining", f.remaining)
            .put("remainingBytes", f.remainingBytes)
            .put("conflicts", f.conflicts)
            .put("removedHere", f.removedHere)
            .put("skipped", f.skipped)
            .put("pcFiles", f.pcFiles ?: JSONObject.NULL)
            .put("pcBytes", f.pcBytes ?: JSONObject.NULL)
            .put("offered", f.offered)
            .put("photoPass", f.photoPass)
            .put("photoPassAfter", f.photoPassAfter ?: JSONObject.NULL)
            .put("records", JSONObject().apply {
                for ((k, r) in f.records) {
                    put(k, JSONArray().put(r.pcSize).put(r.pcMtime).put(r.phoneName).put(r.phoneSize).put(r.phoneMtime))
                }
            })
            .put("pending", f.pending?.let { p ->
                JSONObject()
                    .put("transfer", p.transfer ?: JSONObject.NULL)
                    .put("startedAt", p.startedAt)
                    .put("done", JSONArray().apply { p.done.sorted().forEach { put(it) } })
                    .put("files", JSONArray().apply {
                        p.files.forEach { pf ->
                            put(JSONObject().put("path", pf.path).put("name", pf.name).put("size", pf.size).put("mtime", pf.mtime)
                                .put("mode", pf.mode.name))
                        }
                    })
            } ?: JSONObject.NULL)

        internal fun fromJson(o: JSONObject): KeptFolder {
            val records = HashMap<String, FolderRecord>()
            o.optJSONObject("records")?.let { r ->
                for (k in r.keys()) {
                    val a = r.getJSONArray(k)
                    records[k] = FolderRecord(a.getLong(0), a.getLong(1), a.getString(2), a.getLong(3), a.getLong(4))
                }
            }
            val pending = o.optJSONObject("pending")?.let { p ->
                val files = p.getJSONArray("files")
                PendingPull(
                    transfer = if (p.isNull("transfer")) null else p.optString("transfer").ifEmpty { null },
                    files = (0 until files.length()).map { i ->
                        val pf = files.getJSONObject(i)
                        PendingFile(pf.getString("path"), pf.getString("name"), pf.getLong("size"), pf.getLong("mtime"),
                            runCatching { FetchMode.valueOf(pf.getString("mode")) }.getOrDefault(FetchMode.NEW))
                    },
                    startedAt = p.optLong("startedAt"),
                    done = p.optJSONArray("done")?.let { d -> (0 until d.length()).map { d.getInt(it) }.toSet() } ?: emptySet(),
                )
            }
            fun optLong(name: String) = if (o.isNull(name) || !o.has(name)) null else o.optLong(name)
            return KeptFolder(
                pcId = o.getString("pcId"),
                folderId = o.getString("folderId"),
                label = o.optString("label", "폴더"),
                treeUri = if (o.isNull("treeUri")) null else o.optString("treeUri").ifEmpty { null },
                wifiOnly = o.optBoolean("wifiOnly", true),
                lanOnly = o.optBoolean("lanOnly", true),
                deleteMissing = o.optBoolean("deleteMissing", false),
                records = records,
                pending = pending,
                status = runCatching { FolderStatus.valueOf(o.optString("status")) }.getOrDefault(FolderStatus.NO_DESTINATION),
                detail = if (o.isNull("detail")) null else o.optString("detail").ifEmpty { null },
                lastCheckAt = optLong("lastCheckAt"),
                remaining = o.optInt("remaining"),
                remainingBytes = o.optLong("remainingBytes"),
                conflicts = o.optInt("conflicts"),
                removedHere = o.optInt("removedHere"),
                skipped = o.optInt("skipped"),
                pcFiles = if (o.isNull("pcFiles") || !o.has("pcFiles")) null else o.optInt("pcFiles"),
                pcBytes = optLong("pcBytes"),
                offered = o.optBoolean("offered", true),
                // Stored before photos were dated: their copies are looked over once.
                photoPass = o.optInt("photoPass", 0),
                photoPassAfter = if (o.isNull("photoPassAfter")) null else o.optString("photoPassAfter").ifEmpty { null },
            )
        }
    }
}
