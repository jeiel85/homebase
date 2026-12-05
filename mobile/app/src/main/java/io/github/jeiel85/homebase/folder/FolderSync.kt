package io.github.jeiel85.homebase.folder

import android.content.Context
import android.net.Uri
import android.util.Log
import io.github.jeiel85.homebase.clip.ClipShare
import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.ClipEnvelope
import io.github.jeiel85.homebase.net.Endpoint
import io.github.jeiel85.homebase.net.FileSendProtocol
import io.github.jeiel85.homebase.net.FolderEntry
import io.github.jeiel85.homebase.net.FolderErrors
import io.github.jeiel85.homebase.net.FolderFileRef
import io.github.jeiel85.homebase.net.FolderListing
import io.github.jeiel85.homebase.net.FolderPage
import io.github.jeiel85.homebase.net.FolderPaths
import io.github.jeiel85.homebase.net.FolderProtocol
import io.github.jeiel85.homebase.net.FolderPullRequest
import io.github.jeiel85.homebase.net.FolderPullResult
import io.github.jeiel85.homebase.net.FolderSummary
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.net.TransferAnswer
import io.github.jeiel85.homebase.net.TransferCrypto
import io.github.jeiel85.homebase.net.TransferErrors
import io.github.jeiel85.homebase.net.TransferOffer
import io.github.jeiel85.homebase.net.TransferProtocol
import io.github.jeiel85.homebase.net.UnauthorizedException
import io.github.jeiel85.homebase.share.FileShare
import io.github.jeiel85.homebase.share.Uploader
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.security.MessageDigest
import kotlin.coroutines.coroutineContext

/** What a PC answered for the folders it offers this phone. */
sealed interface FolderOffer {
    /** [key]: the clipboard key the answer opened with, for the folders' own calls. */
    data class Folders(val folders: List<FolderSummary>, val key: ByteArray) : FolderOffer
    /** The PC's Homebase predates folders (404). */
    data object Unsupported : FolderOffer
    /**
     * [unreachable]: no path answered (PC off or asleep). [noUser]: the PC answered that nobody is signed in — its folders
     * are unknown for now, not withdrawn.
     */
    data class Failed(val reason: String, val unreachable: Boolean = false, val noUser: Boolean = false) : FolderOffer
}

/** One folder's whole listing as last read. */
data class FolderScan(val entries: List<FolderEntry>, val skipped: Int, val partial: Boolean = false) {
    val bytes: Long get() = entries.sumOf { it.size }
}

/**
 * Keeps PC folders on this phone (DECISIONS M-82, docs/FOLDER_TO_PHONE.md §4.3–4.5): for each folder with a place to go,
 * reads the PC's listing, compares it with what this phone wrote ([FolderPlan]), and fetches what is new or changed in
 * pulls of at most 20 files / 4 GiB, one at a time, written under a temporary name until its hash matches. A run stops
 * before [deadline] and says whether work is left; the pull under way is kept and goes on next time.
 */
internal class FolderSync(
    private val context: Context,
    private val api: HomebaseApi,
    private val deadline: Long,
    private val onProgress: (folder: KeptFolder, got: Long, total: Long) -> Unit = { _, _, _ -> },
) {
    private val store = FolderStore(context)
    private val pcs = PcStore(context)
    private val photos = PhotoFiles(context)
    private val dated = DatedCopies(context)

    private class Gone : Exception()
    private class Corrupt : Exception()
    private class Stop(val status: FolderStatus, val detail: String? = null) : Exception()

    /** Every kept folder that has a place to go (or only [onlyPc]'s); true when work is left for another run. */
    suspend fun run(onlyPc: String? = null): Boolean {
        var more = false
        val byPc = store.all().filter { it.treeUri != null && (onlyPc == null || it.pcId == onlyPc) }.groupBy { it.pcId }
        for ((pcId, folders) in byPc) {
            coroutineContext.ensureActive()
            val pc = pcs.get(pcId)
            if (pc == null) {
                store.removePc(pcId)
                continue
            }
            if (runPc(pc, folders)) more = true
        }
        // Scans a pull asked for and didn't wait for (it stopped part way): before the job can end.
        photos.awaitRequested()
        return more
    }

    private suspend fun runPc(pc: PcEntry, folders: List<KeptFolder>): Boolean {
        val lanOnly = folders.all { it.lanOnly }
        val key: ByteArray
        when (val offer = offered(context, api, pc, allowCloudflare = !lanOnly)) {
            is FolderOffer.Folders -> {
                key = offer.key
                val ids = offer.folders.associateBy { it.id }
                for (f in folders) {
                    val now = ids[f.folderId]
                    store.update(f.pcId, f.folderId) {
                        if (now == null) it.copy(offered = false, status = FolderStatus.GONE, detail = null, pending = null)
                        else it.copy(offered = true, label = now.label)
                    }
                }
            }
            FolderOffer.Unsupported -> {
                folders.forEach { mark(it, FolderStatus.FAILED, "${pc.displayName}의 Homebase를 업데이트하세요") }
                return false
            }
            is FolderOffer.Failed -> {
                val status = when {
                    offer.unreachable -> FolderStatus.PC_OFF
                    offer.noUser -> FolderStatus.NO_USER
                    else -> FolderStatus.FAILED
                }
                folders.forEach { mark(it, status, offer.reason) }
                return false
            }
        }
        var more = false
        for (f in folders) {
            val current = store.get(f.pcId, f.folderId) ?: continue
            if (!current.offered || current.treeUri == null) continue
            if (System.currentTimeMillis() > deadline - MIN_TIME_LEFT_MS) return true
            if (runFolder(pc, key, current)) more = true
        }
        return more
    }

    /** True when work is left. */
    private suspend fun runFolder(pc: PcEntry, key: ByteArray, start: KeptFolder): Boolean {
        if (!SafTree.granted(context, start.treeUri)) {
            mark(start, FolderStatus.NO_PERMISSION, "받을 폴더에 쓸 권한이 없어졌습니다. 다시 고르세요.")
            return false
        }
        if (start.wifiOnly && FileShare.isMetered(context)) {
            mark(start, FolderStatus.WAIT_WIFI, null)
            return false
        }
        val tree = SafTree(context, Uri.parse(start.treeUri))
        try {
            // The pull a stopped run left first: the PC may still hold its files. Still unfinished (the PC is still
            // preparing it, or time ran out): stop here, so no second pull of the same files piles up on the PC
            // (Codex review on #142).
            val cutOff = store.get(start.pcId, start.folderId)?.pending
            if (cutOff != null && !pull(pc, key, tree, cutOff)) return true

            val folder = store.get(start.pcId, start.folderId) ?: return false
            val scan = scan(api, pc, key, folder)
            val plan = FolderPlan.make(scan.entries, folder.records, { path, name ->
                tree.file(path, name)?.let { PhoneFile(it.size, it.mtime) }
            }, folder.deleteMissing, listingComplete = !scan.partial)
            if (plan.deletes.isNotEmpty()) delete(folder, tree, plan.deletes)
            store.update(folder.pcId, folder.folderId) {
                it.copy(
                    lastCheckAt = System.currentTimeMillis(),
                    pcFiles = scan.entries.size, pcBytes = scan.bytes, skipped = scan.skipped,
                    // Conflicts are counted as their '(PC)' copies are written (in [pull]): a pull cut off and planned
                    // again would count the same ones twice (#143).
                    remaining = plan.remaining, remainingBytes = plan.remainingBytes, removedHere = plan.removedHere,
                    status = if (plan.remaining == 0) FolderStatus.UP_TO_DATE else FolderStatus.RECEIVING, detail = null,
                )
            }
            var left = plan.remaining
            var leftBytes = plan.remainingBytes
            for (batch in FolderPlan.batches(plan.fetches)) {
                coroutineContext.ensureActive()
                if (System.currentTimeMillis() > deadline - MIN_TIME_LEFT_MS) return true
                val bytes = batch.sumOf { it.entry.size }
                val free = SafTree.freeBytes(context)
                if (free in 0 until bytes + SPACE_MARGIN_BYTES) throw Stop(FolderStatus.NO_SPACE, "휴대폰 여유 공간 ${FileShare.bytes(free)}")
                val pending = PendingPull(
                    transfer = null,
                    files = batch.map { PendingFile(it.entry.path, it.entry.name, it.entry.size, it.entry.mtime, it.mode) },
                    startedAt = System.currentTimeMillis(),
                )
                store.update(folder.pcId, folder.folderId) { it.copy(pending = pending) }
                if (!pull(pc, key, tree, pending)) return true
                left -= batch.size
                leftBytes -= bytes
                store.update(folder.pcId, folder.folderId) { it.copy(remaining = left, remainingBytes = leftBytes) }
            }
            val written = store.get(folder.pcId, folder.folderId) ?: return false
            if (written.photoPass < PhotoDates.PASS && redatePhotos(tree, written)) return true
            store.update(folder.pcId, folder.folderId) {
                it.copy(status = FolderStatus.UP_TO_DATE, detail = null, remaining = 0, remainingBytes = 0, lastCheckAt = System.currentTimeMillis())
            }
            return false
        } catch (s: Stop) {
            mark(start, s.status, s.detail)
            return false
        } catch (_: UnauthorizedException) {
            mark(start, FolderStatus.FAILED, "${pc.displayName}에서 이 휴대폰의 연결이 해제되었습니다. 다시 페어링하세요.")
            return false
        } catch (e: IOException) {
            Log.i(TAG, "folder ${start.folderId.take(8)}: ${e.message}")
            mark(start, FolderStatus.PC_OFF, "${pc.displayName}에 닿지 않습니다")
            return false
        } catch (e: SecurityException) {
            mark(start, FolderStatus.NO_PERMISSION, "받을 폴더에 쓸 권한이 없어졌습니다. 다시 고르세요.")
            return false
        }
    }

    private fun mark(folder: KeptFolder, status: FolderStatus, detail: String?) {
        store.update(folder.pcId, folder.folderId) { it.copy(status = status, detail = detail, lastCheckAt = System.currentTimeMillis()) }
    }

    private fun delete(folder: KeptFolder, tree: SafTree, keys: List<String>) {
        val gone = mutableListOf<String>()
        for (k in keys) {
            val record = folder.records[k] ?: continue
            val path = k.substringBeforeLast('/', "")
            val dirId = tree.dirId(path, create = false) ?: continue
            val doc = tree.file(path, record.phoneName) ?: continue
            if (tree.delete(dirId, doc)) gone += k
        }
        if (gone.isNotEmpty()) store.update(folder.pcId, folder.folderId) { it.copy(records = it.records - gone.toSet()) }
    }

    /**
     * One pull: asked of the PC unless it has a transfer already, then fetched file by file. False when it has to go on
     * in a later run (the PC is still writing the files, or the run's time is up); the pull stays stored then.
     */
    private suspend fun pull(pc: PcEntry, clipKey: ByteArray, tree: SafTree, start: PendingPull): Boolean {
        val folderStart = currentFolder(pc.pcId, start) ?: return true
        var via: Endpoint? = null
        val allowCloudflare = !folderStart.lanOnly
        var pending = start
        if (pending.transfer == null) {
            val body = FolderPullRequest(folderStart.folderId, pending.files.map { FolderFileRef(it.path, it.name) })
                .seal(clipKey).toJson().toString().toRequestBody(JSON)
            val answer = api.transfer(pc, FolderProtocol.PULL_PATH, Request.Builder().post(body), allowCloudflare = allowCloudflare, slow = true)
            via = answer.via
            if (!answer.ok) {
                clearPending(folderStart)
                // The folder changed since it was listed: listed again in the next run.
                if (answer.error == FolderErrors.SCAN_CHANGED) return false
                throw stopFor(answer, pc)
            }
            val transfer = ClipEnvelope.parse(answer.body ?: "")?.let { FolderPullResult.open(clipKey, it) }?.transfer
                ?: run {
                    clearPending(folderStart)
                    throw Stop(FolderStatus.FAILED, "${pc.displayName}의 답을 열지 못했습니다")
                }
            pending = pending.copy(transfer = transfer)
            store.update(folderStart.pcId, folderStart.folderId) { it.copy(pending = pending) }
        }
        val transfer = pending.transfer!!
        val offer = try {
            waitOffer(pc, clipKey, transfer, allowCloudflare) { via = it } ?: return false
        } catch (_: Gone) {
            clearPending(folderStart)
            return true
        }
        if (offer.files.size != pending.files.size) {
            clearPending(folderStart)
            throw Stop(FolderStatus.FAILED, "${pc.displayName}이(가) 다른 파일을 보냈습니다")
        }
        val transferKey = TransferCrypto.transferKey(clipKey, transfer)
        val total = offer.totalBytes
        var got = pending.done.sumOf { offer.files[it].size }
        try {
            for ((i, file) in pending.files.withIndex()) {
                if (i in pending.done) continue
                coroutineContext.ensureActive()
                if (System.currentTimeMillis() > deadline - MIN_TIME_LEFT_MS) {
                    photos.awaitRequested()
                    return false
                }
                val offered = offer.files[i]
                val folder = currentFolder(pc.pcId, start) ?: return true
                val placed = writeOne(pc, tree, folder, file, offered, transfer, transferKey, i, allowCloudflare, { via }, { via = it }) {
                    onProgress(folder, got + it, total)
                }
                got += offered.size
                pending = pending.copy(done = pending.done + i)
                val key = FolderPaths.key(file.path, file.name)
                store.update(folder.pcId, folder.folderId) {
                    it.copy(
                        pending = pending,
                        records = if (placed == null) it.records else it.records + (key to placed.record),
                        conflicts = if (placed?.beside == true) it.conflicts + 1 else it.conflicts,
                    )
                }
            }
        } catch (_: Gone) {
            photos.awaitRequested()
            clearPending(folderStart)
            return true
        } catch (_: Corrupt) {
            photos.awaitRequested()
            clearPending(folderStart)
            throw Stop(FolderStatus.FAILED, "받은 파일이 손상되었습니다. 다음 확인 때 다시 받습니다.")
        }
        // The pull's files are in place: wait once for their scans (at most 20 files).
        photos.awaitRequested()
        try {
            api.transfer(pc, "${FileSendProtocol.RECEIVED_PATH}?id=$transfer", Request.Builder().post("{\"schema\":1}".toRequestBody(JSON)),
                prefer = via, allowCloudflare = allowCloudflare)
        } catch (_: IOException) {
        }
        clearPending(folderStart)
        return true
    }

    private fun currentFolder(pcId: String, pending: PendingPull): KeptFolder? =
        store.forPc(pcId).firstOrNull { it.pending?.startedAt == pending.startedAt }

    private fun clearPending(folder: KeptFolder) {
        store.update(folder.pcId, folder.folderId) { it.copy(pending = null) }
    }

    /**
     * Writes file [i] of the transfer: adopts a copy already here with the same content, or fetches it under a temporary
     * name, checks its hash, and gives it its name. The record to keep, and whether it went beside a copy changed here;
     * null when its folder can't be made here.
     */
    private suspend fun writeOne(
        pc: PcEntry,
        tree: SafTree,
        folder: KeptFolder,
        file: PendingFile,
        offered: io.github.jeiel85.homebase.net.OfferFile,
        transfer: String,
        transferKey: ByteArray,
        i: Int,
        allowCloudflare: Boolean,
        via: () -> Endpoint?,
        setVia: (Endpoint?) -> Unit,
        progress: (Long) -> Unit,
    ): Placed? {
        val dirId = tree.dirId(file.path, create = true) ?: return null
        val key = FolderPaths.key(file.path, file.name)
        val record = folder.records[key]

        // A copy that is already here — the folder picked again, or a file the user put there — is kept when it matches.
        if (record == null && file.mode == FetchMode.NEW) {
            tree.file(file.path, file.name)?.let { existing ->
                val sameSize = existing.size == offered.size
                // A photo this phone dated from this very file: its bytes are no longer the PC's (#148).
                val maybeDated = PhotoDates.isJpeg(file.name) && !dated.isEmpty()
                val sha = if (sameSize || maybeDated) sha256(tree, existing.id) else null
                if (sameSize && sha == offered.sha256) {
                    // Dated and scanned like a fetched copy: it may be one an older version wrote (Codex review on #147).
                    val kept = photos.missingOffset(tree, existing)?.let { offset ->
                        swapDated(tree, dirId, file.path, existing, offset)?.also { rememberDated(tree, it, offered.sha256) }
                    } ?: existing
                    scanPlaced(tree, kept)
                    return Placed(FolderRecord(offered.size, file.mtime, kept.name, kept.size, kept.mtime), beside = false)
                }
                if (maybeDated && sha != null && dated.originalOf(sha) == offered.sha256) {
                    scanPlaced(tree, existing)
                    return Placed(FolderRecord(offered.size, file.mtime, existing.name, existing.size, existing.mtime), beside = false)
                }
            }
        }

        // Planned as a replacement in an earlier run: the user may have changed the phone's copy since. Then the PC's
        // goes beside it instead — the user's edit is never deleted (Codex review on #142).
        val mode = if (file.mode == FetchMode.REPLACE && record != null &&
            tree.file(file.path, record.phoneName)?.let { FolderPlan.untouched(record, PhoneFile(it.size, it.mtime)) } == false
        ) FetchMode.BESIDE else file.mode
        val finalName = when (mode) {
            FetchMode.NEW -> FolderNames.free(file.name) { tree.taken(file.path, it) }
            FetchMode.REPLACE -> record?.phoneName ?: FolderNames.free(file.name) { tree.taken(file.path, it) }
            FetchMode.BESIDE -> {
                val beside = FolderNames.tagged(file.name, "PC")
                if (record?.phoneName != beside && !tree.taken(file.path, beside)) beside
                else FolderNames.free(beside) { tree.taken(file.path, it) }
            }
        }
        // A file cut off by the end of a run goes on from its last whole chunk: what is there is hashed again first.
        val partialName = FolderNames.partial(finalName)
        val leftover = tree.file(file.path, partialName)
        val resume = leftover != null && leftover.size > 0 && leftover.size < offered.size &&
            leftover.size % TransferProtocol.CHUNK_BYTES == 0L
        if (leftover != null && !resume) tree.delete(dirId, leftover)
        val digest = MessageDigest.getInstance("SHA-256")
        val temp = if (resume) leftover!! else tree.create(dirId, partialName)
        var got = 0L
        if (resume && !hashInto(tree, temp.id, digest)) {
            tree.delete(dirId, temp)
            return writeOne(pc, tree, folder, file, offered, transfer, transferKey, i, allowCloudflare, via, setVia, progress)
        }
        if (resume) got = temp.size
        var bad = false
        try {
            tree.openWrite(temp.id, append = resume).use { out ->
                for (n in got / TransferProtocol.CHUNK_BYTES until TransferProtocol.chunkCount(offered.size)) {
                    coroutineContext.ensureActive()
                    val plain = TransferCrypto.openChunk(transferKey, i, n, fetch(pc, transfer, i, n, allowCloudflare, via(), setVia))
                    if (plain == null || plain.size != TransferProtocol.chunkLength(offered.size, n)) {
                        bad = true
                        throw Corrupt()
                    }
                    digest.update(plain)
                    out.write(plain)
                    got += plain.size
                    progress(got)
                }
            }
            if (Uploader.hex(digest.digest()) != offered.sha256) {
                bad = true
                throw Corrupt()
            }
        } finally {
            // Kept for the next run when cut off; never when it doesn't match.
            if (bad) tree.query(temp.id)?.let { tree.delete(dirId, it) }
        }
        if (datePhoto(tree, dirId, temp)) {
            val datedCopy = tree.query(temp.id)
            val datedSha = datedCopy?.let { sha256(tree, it.id) }
            datedSha?.let { dated.remember(it, offered.sha256) }
            if (record == null && mode == FetchMode.NEW && finalName != file.name && datedCopy != null && datedSha != null) {
                // The folder picked again: a copy here that this phone dated the same way is the same file — kept, not doubled.
                // (Copies dated since #148 are known beforehand and never fetched; this catches ones dated before.)
                val existing = tree.file(file.path, file.name)
                if (existing != null && existing.size == datedCopy.size && sha256(tree, existing.id) == datedSha) {
                    tree.delete(dirId, datedCopy)
                    scanPlaced(tree, existing)
                    return Placed(FolderRecord(offered.size, file.mtime, existing.name, existing.size, existing.mtime), beside = false)
                }
            }
        }
        var name = finalName
        if (mode == FetchMode.REPLACE && record != null) {
            // Checked again right before deleting: a copy changed while this file was fetched is kept, and the PC's goes beside.
            val old = tree.file(file.path, record.phoneName)
            if (old != null && !FolderPlan.untouched(record, PhoneFile(old.size, old.mtime))) {
                name = FolderNames.free(FolderNames.tagged(file.name, "PC")) { tree.taken(file.path, it) }
            } else {
                old?.let { tree.delete(dirId, it) }
            }
        }
        val placed = tree.rename(dirId, tree.query(temp.id) ?: temp, name)
        scanPlaced(tree, placed)
        val beside = mode == FetchMode.BESIDE || name != finalName
        return Placed(FolderRecord(offered.size, file.mtime, placed.name, placed.size, placed.mtime), beside)
    }

    /** What [writeOne] left: the record to keep, and whether it is a '(PC)' copy beside one changed here. */
    private data class Placed(val record: FolderRecord, val beside: Boolean)

    /**
     * Writes the phone's zone into a fetched photo that has none (DECISIONS M-84); true when it did. A copy that couldn't be
     * dated stays as the PC sent it; one broken while writing is thrown away and fetched again next time.
     */
    private fun datePhoto(tree: SafTree, dirId: String, temp: SafDoc): Boolean {
        val doc = tree.query(temp.id) ?: return false
        val offset = photos.missingOffset(tree, doc) ?: return false
        return try {
            photos.writeWithOffset(tree, doc, doc, offset)
        } catch (e: IOException) {
            Log.i(TAG, "photo date not written: ${e.message}")
            tree.query(temp.id)?.let { tree.delete(dirId, it) }
            throw Stop(FolderStatus.FAILED, "받은 사진을 휴대폰에 쓰지 못했습니다. 다음 확인 때 다시 받습니다.")
        }
    }

    /**
     * Once per folder (DECISIONS M-84): the copies written before photos were dated — each JPEG nobody changed that has no
     * zone gets one, and every copy is scanned again. Goes on after the last key a stopped run got to; true when time ran out.
     */
    private suspend fun redatePhotos(tree: SafTree, start: KeptFolder): Boolean {
        val keys = start.records.keys.sorted().let { all -> start.photoPassAfter?.let { after -> all.filter { it > after } } ?: all }
        val toScan = mutableListOf<String>()
        var last: String? = start.photoPassAfter
        suspend fun flush() {
            photos.scan(toScan)
            toScan.clear()
            val at = last
            store.update(start.pcId, start.folderId) { it.copy(photoPassAfter = at) }
        }
        for (key in keys) {
            coroutineContext.ensureActive()
            if (System.currentTimeMillis() > deadline - MIN_TIME_LEFT_MS) {
                flush()
                return true
            }
            val record = start.records.getValue(key)
            val path = key.substringBeforeLast('/', "")
            val dirId = tree.dirId(path, create = false)
            // As it is now, not as the folder was listed earlier in this run: the user may have changed it since (Codex review on #147).
            val doc = dirId?.let { tree.file(path, record.phoneName) }?.let { tree.query(it.id) }
            if (dirId != null && doc != null) {
                var now: SafDoc = doc
                if (FolderPlan.untouched(record, PhoneFile(doc.size, doc.mtime))) {
                    photos.missingOffset(tree, doc)?.let { offset -> redate(tree, start, dirId, key, record, doc, offset)?.let { now = it } }
                }
                photos.localPath(tree, now)?.let { toScan += it }
            }
            last = key
            if (toScan.size >= 50) flush()
        }
        flush()
        store.update(start.pcId, start.folderId) { it.copy(photoPass = PhotoDates.PASS, photoPassAfter = null) }
        return false
    }

    /**
     * [doc] dated with [offset], swapped in under its name; the copy as it is now, or null when it was left as it was. Its
     * record is dropped while the two are swapped, so a run stopped in between fetches the file again (and keeps this copy
     * when it is the same) instead of taking it for one the user removed.
     */
    private fun redate(tree: SafTree, folder: KeptFolder, dirId: String, key: String, record: FolderRecord, doc: SafDoc, offset: String): SafDoc? {
        // Untouched since this phone wrote it, hash-checked then: these are the PC's bytes.
        val pcSha = sha256(tree, doc.id)
        val placed = swapDated(
            tree, dirId, key.substringBeforeLast('/', ""), doc, offset,
            beforeSwap = { store.update(folder.pcId, folder.folderId) { it.copy(records = it.records - key) } },
            undo = { store.update(folder.pcId, folder.folderId) { it.copy(records = it.records + (key to record)) } },
        ) ?: return null
        store.update(folder.pcId, folder.folderId) {
            it.copy(records = it.records + (key to record.copy(phoneName = placed.name, phoneSize = placed.size, phoneMtime = placed.mtime)))
        }
        pcSha?.let { rememberDated(tree, placed, it) }
        return placed
    }

    /** Notes that [copy], dated here, was made from the PC's file with hash [pcSha] ([DatedCopies]). */
    private fun rememberDated(tree: SafTree, copy: SafDoc, pcSha: String) {
        sha256(tree, copy.id)?.let { dated.remember(it, pcSha) }
    }

    /**
     * Makes a copy of [doc] dated with [offset] under a temporary name and swaps it in under [doc]'s name; the copy in place,
     * or null when [doc] was left as it was — it couldn't be dated, or it changed while the copy was made (the user's edit
     * is never overwritten; Codex review on #147). [beforeSwap] runs right before [doc] is deleted, [undo] when that fails.
     */
    private fun swapDated(
        tree: SafTree,
        dirId: String,
        path: String,
        doc: SafDoc,
        offset: String,
        beforeSwap: () -> Unit = {},
        undo: () -> Unit = {},
    ): SafDoc? {
        val partialName = FolderNames.partial(doc.name)
        tree.file(path, partialName)?.let { tree.delete(dirId, it) }
        val temp = tree.create(dirId, partialName)
        val ok = try {
            photos.writeWithOffset(tree, doc, temp, offset)
        } catch (e: IOException) {
            Log.i(TAG, "photo date not written: ${e.message}")
            false
        }
        val now = tree.query(doc.id)
        if (!ok || now == null || now.size != doc.size || now.mtime != doc.mtime) {
            tree.query(temp.id)?.let { tree.delete(dirId, it) }
            return null
        }
        beforeSwap()
        if (!tree.delete(dirId, now)) {
            tree.query(temp.id)?.let { tree.delete(dirId, it) }
            undo()
            return null
        }
        return tree.rename(dirId, tree.query(temp.id) ?: temp, doc.name)
    }

    /**
     * The media scanner reads a file renamed into place again, so a photo shows under the day it was taken. Asked for
     * without waiting: [pull] waits once for the whole pull, so the scans run while the next files are fetched instead
     * of each file waiting for its own (#148).
     */
    private fun scanPlaced(tree: SafTree, doc: SafDoc) {
        photos.localPath(tree, doc)?.let { photos.request(listOf(it)) }
    }

    /** Feeds what [id] holds into [digest]; false when it can't be read. */
    private fun hashInto(tree: SafTree, id: String, digest: MessageDigest): Boolean = try {
        tree.openRead(id).use { input ->
            val buffer = ByteArray(256 * 1024)
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                digest.update(buffer, 0, read)
            }
        }
        true
    } catch (_: Exception) {
        false
    }

    private fun sha256(tree: SafTree, id: String): String? {
        val digest = MessageDigest.getInstance("SHA-256")
        return if (hashInto(tree, id, digest)) Uploader.hex(digest.digest()) else null
    }

    /** The offer once the PC has written every file; null when it is still writing and this run's wait is over. */
    private suspend fun waitOffer(pc: PcEntry, clipKey: ByteArray, transfer: String, allowCloudflare: Boolean, setVia: (Endpoint?) -> Unit): TransferOffer? {
        val until = minOf(System.currentTimeMillis() + PREPARING_WAIT_MS, deadline - MIN_TIME_LEFT_MS)
        var wait = 2_000L
        while (true) {
            val answer = api.transfer(pc, "${FileSendProtocol.OFFER_PATH}?id=$transfer", Request.Builder().get(), allowCloudflare = allowCloudflare)
            setVia(answer.via)
            when {
                answer.ok -> return ClipEnvelope.parse(answer.body ?: "")?.let { TransferOffer.open(clipKey, it) }
                    ?: throw Stop(FolderStatus.FAILED, "${pc.displayName}이(가) 보낸 목록을 열지 못했습니다")
                answer.error == FolderErrors.PREPARING -> {
                    if (System.currentTimeMillis() + wait > until) return null
                    delay(wait)
                    wait = minOf(wait * 2, 10_000L)
                }
                answer.error == TransferErrors.UNKNOWN -> throw Gone()
                answer.code in 500..599 -> throw IOException(answer.message ?: "HTTP ${answer.code}")
                else -> throw Stop(FolderStatus.FAILED, answer.message ?: "HTTP ${answer.code}")
            }
        }
    }

    /** One chunk, again after 2 s while the PC is busy. */
    private suspend fun fetch(pc: PcEntry, transfer: String, f: Int, n: Long, allowCloudflare: Boolean, prefer: Endpoint?, setVia: (Endpoint?) -> Unit): ByteArray {
        val path = "${FileSendProtocol.FETCH_PATH}?id=$transfer&f=$f&n=$n"
        repeat(MAX_BUSY_TRIES) {
            val answer = api.transfer(pc, path, Request.Builder().get(), prefer = prefer, binary = true, allowCloudflare = allowCloudflare)
            setVia(answer.via)
            when {
                answer.ok -> return answer.bytes ?: throw IOException("empty chunk")
                answer.code in 500..599 -> delay(2_000L)
                answer.error == TransferErrors.UNKNOWN -> throw Gone()
                answer.error == TransferErrors.BAD_CHUNK -> throw Corrupt()
                else -> throw IOException("HTTP ${answer.code}: ${answer.message ?: answer.error}")
            }
        }
        throw IOException("PC가 계속 바쁩니다")
    }

    companion object {
        private const val TAG = "HomebaseFolder"
        private val JSON = "application/json; charset=utf-8".toMediaType()
        private const val MIN_TIME_LEFT_MS = 45_000L
        private const val PREPARING_WAIT_MS = 8 * 60_000L
        private const val MAX_BUSY_TRIES = 30
        private const val MAX_SCAN_RESTARTS = 3
        const val SPACE_MARGIN_BYTES = 200L * 1024 * 1024

        /**
         * The folders [pc] offers this phone. The clipboard key is agreed first when there is none (no push needed for
         * that), and once more when the PC no longer holds this phone's (409 `clip_key_needed`, or an answer that doesn't
         * open: the PC was set up again).
         */
        suspend fun offered(context: Context, api: HomebaseApi, pc: PcEntry, allowCloudflare: Boolean = true): FolderOffer {
            var stale: ByteArray? = null
            repeat(2) {
                val answer: TransferAnswer
                val key: ByteArray
                try {
                    key = ClipShare.keyFor(context, api, pc, stale) ?: return FolderOffer.Unsupported
                    answer = api.transfer(pc, FolderProtocol.PATH, Request.Builder().get(), allowCloudflare = allowCloudflare)
                } catch (_: UnauthorizedException) {
                    return FolderOffer.Failed("${pc.displayName}에서 이 휴대폰의 연결이 해제되었습니다")
                } catch (_: IOException) {
                    return FolderOffer.Failed("${pc.displayName}에 닿지 않습니다", unreachable = true)
                }
                when {
                    answer.ok -> {
                        val listing = ClipEnvelope.parse(answer.body ?: "")?.let { FolderListing.open(key, it) }
                        if (listing != null) return FolderOffer.Folders(listing.folders, key)
                        stale = key
                    }
                    answer.code == 404 || answer.code == 405 -> return FolderOffer.Unsupported
                    answer.error == TransferErrors.KEY_NEEDED -> stale = key
                    // Nobody signed in to the PC: what it offers is unknown, not gone — keep every folder as it is.
                    answer.error == FolderErrors.NO_USER_SESSION ->
                        return FolderOffer.Failed("${pc.displayName}에 로그인한 사용자가 없습니다", noUser = true)
                    else -> return FolderOffer.Failed(answer.message ?: "HTTP ${answer.code}")
                }
            }
            return FolderOffer.Failed("${pc.displayName}와(과) 암호 키를 맞추지 못했습니다")
        }

        /**
         * The whole listing of [folder], page by page; from the start again when the PC read the folder anew meanwhile
         * (409 `scan_changed`, at most [MAX_SCAN_RESTARTS] times). Throws [IOException] when the PC can't be reached.
         */
        suspend fun scan(api: HomebaseApi, pc: PcEntry, clipKey: ByteArray, folder: KeptFolder): FolderScan {
            repeat(MAX_SCAN_RESTARTS + 1) {
                val entries = mutableListOf<FolderEntry>()
                var skipped = 0
                var partial = false
                var cursor: String? = null
                var scannedAt: Long? = null
                while (true) {
                    val path = "${FolderProtocol.LIST_PATH}?id=${folder.folderId}" + (cursor?.let { "&cursor=$it" } ?: "")
                    val answer = api.transfer(pc, path, Request.Builder().get(), allowCloudflare = !folder.lanOnly, slow = true)
                    if (answer.error == FolderErrors.SCAN_CHANGED) break
                    if (!answer.ok) throw stopFor(answer, pc)
                    val page = ClipEnvelope.parse(answer.body ?: "")?.let { FolderPage.open(clipKey, it, folder.folderId) }
                        ?: throw Stop(FolderStatus.FAILED, "${pc.displayName}의 파일 목록을 열지 못했습니다")
                    if (scannedAt != null && page.scannedAt != scannedAt) break
                    scannedAt = page.scannedAt
                    entries += page.entries
                    if (cursor == null) {
                        skipped = page.skipped
                        partial = page.partial
                    }
                    cursor = page.next ?: return FolderScan(entries, skipped, partial)
                }
            }
            throw Stop(FolderStatus.FAILED, "${pc.displayName}의 폴더가 계속 바뀌고 있습니다. 잠시 뒤 다시 받습니다.")
        }

        private fun stopFor(answer: TransferAnswer, pc: PcEntry): Exception = when {
            answer.error == FolderErrors.NO_USER_SESSION -> Stop(FolderStatus.NO_USER, "${pc.displayName}에 로그인한 사용자가 없습니다")
            answer.error == FolderErrors.UNKNOWN_FOLDER || answer.code == 410 -> Stop(FolderStatus.GONE, null)
            answer.error == FolderErrors.UNAVAILABLE -> Stop(FolderStatus.FAILED, answer.message ?: "PC에서 폴더를 읽지 못했습니다")
            answer.error == FolderErrors.TOO_MANY -> Stop(FolderStatus.FAILED, "폴더의 파일이 너무 많습니다(10만 개 넘음)")
            answer.error == TransferErrors.NO_SPACE || answer.code == 507 -> Stop(FolderStatus.FAILED, "${pc.displayName}에 임시 공간이 부족합니다")
            answer.error == TransferErrors.KEY_NEEDED -> Stop(FolderStatus.FAILED, "${pc.displayName}와(과) 암호 키를 다시 맞춥니다. 다음 확인 때 이어 받습니다.")
            answer.code == 404 || answer.code == 405 -> Stop(FolderStatus.FAILED, "${pc.displayName}의 Homebase를 업데이트하세요")
            answer.error == FolderErrors.TIMEOUT -> Stop(FolderStatus.FAILED, "${pc.displayName}이(가) 폴더를 읽는 데 오래 걸립니다. 다음 확인 때 다시 받습니다.")
            answer.error == FolderErrors.SCAN_CHANGED -> Stop(FolderStatus.RECEIVING, "폴더가 바뀌어 다음 확인 때 이어 받습니다")
            answer.code in 500..599 -> IOException(answer.message ?: "HTTP ${answer.code}")
            else -> Stop(FolderStatus.FAILED, answer.message ?: "HTTP ${answer.code}")
        }
    }
}
