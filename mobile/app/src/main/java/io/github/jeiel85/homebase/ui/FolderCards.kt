package io.github.jeiel85.homebase.ui

import android.content.Context
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.folder.FolderOffer
import io.github.jeiel85.homebase.folder.FolderScheduler
import io.github.jeiel85.homebase.folder.FolderStatus
import io.github.jeiel85.homebase.folder.FolderStore
import io.github.jeiel85.homebase.folder.FolderSync
import io.github.jeiel85.homebase.folder.KeptFolder
import io.github.jeiel85.homebase.folder.SafTree
import io.github.jeiel85.homebase.clip.ClipShare
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.share.FileShare
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val CHECKED_AT = DateTimeFormatter.ofPattern("M월 d일 HH:mm")

/** Before a folder is picked: how much is coming and how much room the phone has. */
private data class PickInfo(val folder: KeptFolder, val files: Int?, val bytes: Long?, val free: Long, val problem: String?)

/**
 * "폴더 받기" on a PC's screen (DECISIONS M-82, docs/FOLDER_TO_PHONE.md §4.3): one card per folder the PC offers this
 * phone — where it goes, how it stands, [지금 받기], [그만 받기] and its conditions. Nothing is received until the user
 * picks a folder for it.
 */
@Composable
internal fun FolderSection(pc: PcEntry, api: HomebaseApi, modifier: Modifier = Modifier) {
    val context = LocalContext.current
    val store = remember { FolderStore(context) }
    val changes by FolderStore.changes.collectAsState()
    var kept by remember(pc.pcId) { mutableStateOf(emptyList<KeptFolder>()) }
    var unsupported by remember(pc.pcId) { mutableStateOf(false) }
    var pickInfo by remember { mutableStateOf<PickInfo?>(null) }
    var stopping by remember { mutableStateOf<KeptFolder?>(null) }
    var preparing by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()

    // The folders on offer: added as cards (nothing comes until a place is picked), and a folder the PC no longer
    // offers is marked so. Asked each time the screen shows; the PC's Agent answers this without its tray.
    LaunchedEffect(pc.pcId) {
        when (val offer = FolderSync.offered(context, api, pc)) {
            is FolderOffer.Folders -> withContext(Dispatchers.IO) {
                val ids = offer.folders.map { it.id }.toSet()
                offer.folders.forEach { f ->
                    store.update(pc.pcId, f.id, created = { KeptFolder(pc.pcId, f.id, f.label) }) { it.copy(label = f.label, offered = true) }
                }
                store.forPc(pc.pcId).filter { it.folderId !in ids && it.offered }.forEach { f ->
                    store.update(pc.pcId, f.folderId) { it.copy(offered = false, status = FolderStatus.GONE, pending = null) }
                }
            }
            FolderOffer.Unsupported -> unsupported = true
            is FolderOffer.Failed -> Unit
        }
    }
    LaunchedEffect(pc.pcId, changes) { kept = withContext(Dispatchers.IO) { store.forPc(pc.pcId) } }

    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri: Uri? ->
        val folder = pickInfo?.folder
        pickInfo = null
        if (uri == null || folder == null) return@rememberLauncherForActivityResult
        choose(context, store, folder, uri)
    }

    val visible = kept.filter { it.offered || it.treeUri != null || it.received > 0 }
    if (visible.isEmpty() || unsupported) return
    val hb = Hb.colors
    Column(modifier.fillMaxWidth().padding(horizontal = 12.dp)) {
        SectionLabel("폴더 받기", Modifier.padding(horizontal = 2.dp))
        visible.forEachIndexed { i, folder ->
            FolderCard(
                folder,
                preparing = preparing == folder.key,
                onPick = {
                    preparing = folder.key
                    scope.launch {
                        pickInfo = pickInfoFor(context, api, pc, folder)
                        preparing = null
                    }
                },
                onNow = { FolderScheduler.runNow(context, pc.pcId, userInitiated = true) },
                onStop = { stopping = folder },
                onOption = { change ->
                    store.update(folder.pcId, folder.folderId, change = change)
                    FolderScheduler.sync(context)
                },
                modifier = Modifier.padding(top = if (i > 0) 10.dp else 0.dp),
            )
        }
    }

    pickInfo?.let { info ->
        AlertDialog(
            onDismissRequest = { pickInfo = null },
            title = { Text("'${info.folder.label}'을(를) 받을 곳") },
            text = {
                Column {
                    val what = when {
                        info.files != null && info.bytes != null -> "파일 ${info.files}개 · ${FileShare.bytes(info.bytes)}"
                        else -> info.problem ?: "크기를 알 수 없습니다"
                    }
                    Text(what, style = MaterialTheme.typography.bodyMedium, color = hb.ink)
                    if (info.free >= 0) Text("휴대폰 여유 공간 ${FileShare.bytes(info.free)}", style = MaterialTheme.typography.bodyMedium, color = hb.ink)
                    if (info.bytes != null && info.free in 0 until info.bytes) {
                        Text("공간이 모자랍니다. 들어가는 만큼만 받습니다.", style = MaterialTheme.typography.bodySmall, color = hb.danger)
                    }
                    Spacer(Modifier.padding(top = 8.dp))
                    Text(
                        "고른 폴더 아래에 PC 폴더의 하위 폴더가 그대로 만들어집니다. 다운로드 폴더 자체는 고를 수 없으니 그 안에 새 폴더를 만들어 고르세요.",
                        style = MaterialTheme.typography.bodySmall,
                        color = hb.inkSoft,
                    )
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    val start = info.folder.treeUri?.let(Uri::parse)
                    try {
                        picker.launch(start)
                    } catch (_: Exception) {
                        pickInfo = null
                    }
                }) { Text("폴더 고르기") }
            },
            dismissButton = { TextButton(onClick = { pickInfo = null }) { Text("취소") } },
        )
    }

    stopping?.let { folder ->
        AlertDialog(
            onDismissRequest = { stopping = null },
            title = { Text("'${folder.label}' 그만 받기") },
            text = { Text("이미 받은 파일은 휴대폰에 그대로 둡니다. 다시 받으려면 받을 곳을 다시 고르세요.") },
            confirmButton = {
                TextButton(onClick = {
                    stopping = null
                    stop(context, store, folder)
                }) { Text("그만 받기") }
            },
            dismissButton = { TextButton(onClick = { stopping = null }) { Text("취소") } },
        )
    }
}

@Composable
private fun FolderCard(
    folder: KeptFolder,
    preparing: Boolean,
    onPick: () -> Unit,
    onNow: () -> Unit,
    onStop: () -> Unit,
    onOption: ((KeptFolder) -> KeptFolder) -> Unit,
    modifier: Modifier = Modifier,
) {
    val hb = Hb.colors
    val context = LocalContext.current
    val small = MaterialTheme.typography.bodySmall
    val lost = folder.treeUri != null && !SafTree.granted(context, folder.treeUri)
    val status = when {
        !folder.offered -> FolderStatus.GONE
        folder.treeUri == null -> FolderStatus.NO_DESTINATION
        lost -> FolderStatus.NO_PERMISSION
        else -> folder.status
    }
    Plate(modifier, rail = status == FolderStatus.RECEIVING) {
        Column(Modifier.fillMaxWidth().padding(12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(folder.label, style = MaterialTheme.typography.titleSmall, color = hb.ink, modifier = Modifier.weight(1f))
                Tag(
                    status.label,
                    background = when (status) {
                        FolderStatus.UP_TO_DATE -> hb.ledOn
                        FolderStatus.RECEIVING -> hb.accent
                        FolderStatus.NO_DESTINATION -> hb.hairline
                        else -> hb.danger
                    },
                    foreground = if (status == FolderStatus.NO_DESTINATION) hb.ink else Brand.Carbon,
                )
            }
            Text(
                SafTree.shown(folder.treeUri)?.let { "휴대폰: $it" } ?: "받을 곳을 아직 고르지 않았습니다",
                style = small,
                color = hb.inkSoft,
                modifier = Modifier.padding(top = 4.dp),
            )
            if (folder.treeUri != null) {
                val counts = buildString {
                    append("받은 파일 ${folder.received}개")
                    if (folder.remaining > 0) append(" · 남은 파일 ${folder.remaining}개 (${FileShare.bytes(folder.remainingBytes)})")
                }
                Text(counts, style = small, color = hb.ink, modifier = Modifier.padding(top = 2.dp))
                folder.lastCheckAt?.let {
                    Text("마지막 확인 ${CHECKED_AT.format(Instant.ofEpochMilli(it).atZone(ZoneId.systemDefault()))}", style = small, color = hb.inkSoft)
                }
            }
            if (folder.conflicts > 0) {
                Text("휴대폰에서 고친 파일 ${folder.conflicts}개는 그대로 두고, PC 버전을 '(PC)'를 붙여 옆에 두었습니다", style = small, color = hb.inkSoft)
            }
            // Why a file the PC has isn't coming (#143): the user removed it here, and the PC hasn't changed it since.
            if (folder.treeUri != null && folder.removedHere > 0) {
                Text("휴대폰에서 지운 파일 ${folder.removedHere}개는 다시 받지 않습니다 — PC에서 그 파일이 바뀌면 다시 받습니다", style = small, color = hb.inkSoft)
            }
            if (folder.skipped > 0) Text("2GB가 넘는 파일 ${folder.skipped}개는 받지 않습니다", style = small, color = hb.inkSoft)
            val detail = if (lost) "받을 폴더에 쓸 권한이 없어졌습니다. 다시 고르세요." else folder.detail
            if (detail != null && status != FolderStatus.UP_TO_DATE) Text(detail, style = small, color = hb.inkSoft, modifier = Modifier.padding(top = 2.dp))

            if (folder.offered) {
                Spacer(Modifier.padding(top = 10.dp))
                when {
                    folder.treeUri == null -> SignalButton(if (preparing) "크기 확인 중…" else "받을 곳 고르기", onPick, enabled = !preparing)
                    else -> Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (lost) {
                            QuietButton(if (preparing) "확인 중…" else "다시 고르기", onPick, Modifier.weight(1f), enabled = !preparing)
                        } else {
                            QuietButton("지금 받기", onNow, Modifier.weight(1f))
                        }
                        QuietButton("그만 받기", onStop, Modifier.weight(1f))
                    }
                }
                if (folder.treeUri != null) {
                    SettingsSwitchRow(
                        "Wi-Fi에서만",
                        "모바일 데이터에서는 받지 않고 Wi-Fi를 기다립니다",
                        folder.wifiOnly,
                        { on -> onOption { it.copy(wifiOnly = on) } },
                    )
                    SettingsSwitchRow(
                        "LAN·Tailscale에서만",
                        "Cloudflare 경로로는 받지 않습니다(느리고 데이터가 많이 듭니다)",
                        folder.lanOnly,
                        { on -> onOption { it.copy(lanOnly = on) } },
                    )
                    SettingsSwitchRow(
                        "PC에서 지운 파일 지우기",
                        "이 기능이 받았고 휴대폰에서 손대지 않은 파일만 지웁니다",
                        folder.deleteMissing,
                        { on -> onOption { it.copy(deleteMissing = on) } },
                    )
                }
            } else if (folder.treeUri != null) {
                Spacer(Modifier.padding(top = 10.dp))
                Row {
                    Spacer(Modifier.width(0.dp).weight(1f))
                    TextButton(onClick = onStop) { Text("목록에서 빼기") }
                }
            }
        }
    }
}

/** The folder's size from the PC's listing, and the phone's free space, for the question before picking. */
private suspend fun pickInfoFor(context: Context, api: HomebaseApi, pc: PcEntry, folder: KeptFolder): PickInfo {
    val free = withContext(Dispatchers.IO) { SafTree.freeBytes(context) }
    return try {
        val key = ClipShare.keyFor(context, api, pc, stale = null)
            ?: return PickInfo(folder, null, null, free, "PC와 맞춘 암호 키가 없어 크기를 알 수 없습니다")
        val scan = FolderSync.scan(api, pc, key, folder)
        PickInfo(folder, scan.entries.size, scan.bytes, free, null)
    } catch (e: Exception) {
        PickInfo(folder, null, null, free, "${pc.displayName}에서 크기를 알아 오지 못했습니다")
    }
}

/** The user picked [uri] for [folder]: the grant is kept, the old one given back, and the first check starts. */
private fun choose(context: Context, store: FolderStore, folder: KeptFolder, uri: Uri) {
    try {
        SafTree.keep(context, uri)
    } catch (_: SecurityException) {
        return
    }
    val old = folder.treeUri
    val moved = old != null && old != uri.toString()
    store.update(folder.pcId, folder.folderId) {
        // Another folder: what was written to the old one says nothing about this one (a file missing here is not one
        // the user removed). Files already here are taken over when their content is the PC's.
        if (moved) {
            it.copy(treeUri = uri.toString(), records = emptyMap(), conflicts = 0, removedHere = 0, status = FolderStatus.RECEIVING, detail = null, pending = null)
        } else {
            it.copy(treeUri = uri.toString(), status = FolderStatus.RECEIVING, detail = null, pending = null)
        }
    }
    if (old != null && old != uri.toString() && store.all().none { it.treeUri == old }) SafTree.release(context, old)
    FolderScheduler.sync(context)
    FolderScheduler.runNow(context, folder.pcId, userInitiated = true)
}

/** [그만 받기]: what was received stays; nothing more comes, and the folder is forgotten here. */
private fun stop(context: Context, store: FolderStore, folder: KeptFolder) {
    val old = folder.treeUri
    if (folder.offered) {
        store.update(folder.pcId, folder.folderId) {
            it.copy(treeUri = null, records = emptyMap(), pending = null, status = FolderStatus.NO_DESTINATION, detail = null,
                remaining = 0, remainingBytes = 0, conflicts = 0, removedHere = 0)
        }
    } else {
        store.remove(folder.pcId, folder.folderId)
    }
    if (old != null && store.all().none { it.treeUri == old }) SafTree.release(context, old)
    FolderScheduler.sync(context)
}
