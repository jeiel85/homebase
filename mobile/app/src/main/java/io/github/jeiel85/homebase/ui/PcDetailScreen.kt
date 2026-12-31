package io.github.jeiel85.homebase.ui

import android.content.Intent
import android.net.Uri
import android.os.SystemClock
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.jeiel85.homebase.R
import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.data.PcMark
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.AdviceReply
import io.github.jeiel85.homebase.net.AppEntry
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.push.PushRegistrar
import io.github.jeiel85.homebase.net.LiveSnapshot
import io.github.jeiel85.homebase.net.WorkItem
import io.github.jeiel85.homebase.net.AgentInfo
import io.github.jeiel85.homebase.net.LiveState
import io.github.jeiel85.homebase.net.ProcessEntry
import io.github.jeiel85.homebase.net.WindowTitle
import java.time.Duration
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private const val HISTORY = 60

/** GPUs shown on the panel; a third one (rare) is left out. */
private const val MAX_GPUS = 2

/** Window titles an expanded app card lists; the rest are counted in a "창 N개 더" line. */
private const val MAX_WINDOWS = 8

/**
 * One PC, live. The WebSocket is open only while this screen is at least STARTED
 * (`collectAsStateWithLifecycle`), so leaving the screen or turning the display off closes it
 * and the PC stops sampling.
 *
 * Layout: a night panel (CPU and RAM as two buildings, 60 s history, I/O and network
 * traces), then a sticky selector for apps / background processes / work sessions.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun PcDetailScreen(pc: PcEntry, store: PcStore, api: HomebaseApi, onBack: () -> Unit) {
    val context = LocalContext.current
    val flow = remember(pc.pcId) {
        api.live(
            pc,
            onGoodEndpoint = { e ->
                store.rememberGood(pc.pcId, e)
                // Every (re)connect re-tells the PC this phone's push endpoint (a PC may have lost it).
                PushRegistrar.ensureAsync(context, api, store.get(pc.pcId) ?: pc)
            },
            onEndpoints = { list -> store.updateEndpoints(pc.pcId, list) },
            latest = { store.get(pc.pcId) },
        )
    }
    val state by flow.collectAsStateWithLifecycle(initialValue = LiveState.Connecting)
    var last by remember { mutableStateOf<LiveSnapshot?>(null) }
    (state as? LiveState.Live)?.let { last = it.snapshot }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val history = remember(pc.pcId) { History() }
    var appSort by remember { mutableStateOf(AppSortSetting.load(context)) }
    val appOrder = remember(pc.pcId) { AppOrders.apps(pc.pcId) }
    // The PC's local AI advice (DECISIONS M-60, M-61): asked for only on a tap; kept for the app, not this screen.
    val advice = AdviceRequests.state(pc.pcId)
    val askAdvice: () -> Unit = { AdviceRequests.ask(context, api, store, pc.pcId) }
    val processOrder = remember(pc.pcId) { AppOrders.processes(pc.pcId) }
    // Remote commands (DECISIONS M-69): the list is asked for on every (re)connect. "Unreachable" holds from a failed
    // attempt until the next snapshot, so [깨우기] doesn't flicker while each retry is "connecting".
    val connected = state is LiveState.Live
    val retrying = state is LiveState.Retrying
    var unreachable by remember(pc.pcId) { mutableStateOf(false) }
    LaunchedEffect(connected, retrying) {
        if (connected) unreachable = false else if (retrying) unreachable = true
    }
    val commands = rememberCommandPanel(pc, api, connected)

    LaunchedEffect(last?.ts) {
        last?.let {
            history.add(it)
            LastSeen.record(pc.pcId, it)
        }
    }
    // A PC renamed in Windows says so in every snapshot; keep that name for the list, the alias dialog
    // and Android's notification settings (the one from pairing is otherwise kept for good).
    LaunchedEffect(last?.pcName) { last?.pcName?.let { syncReportedName(context, store, pc, it) } }
    val pcName = last?.pcName?.takeIf { it.isNotBlank() } ?: pc.name

    val hb = Hb.colors
    Column(Modifier.fillMaxSize().background(hb.background)) {
        TopBar(
            title = pc.alias ?: pcName,
            onBack = onBack,
            subtitle = pc.alias?.let { pcName },
            status = { LiveStatus(state) },
        )
        when (val s = state) {
            LiveState.Unauthorized -> Notice("이 PC에서 휴대폰 연결이 해제되었습니다. 목록에서 삭제한 뒤 QR로 다시 연결하세요.")
            is LiveState.Incompatible -> Notice(s.reason)
            else -> Unit
        }
        val snapshot = last
        if (snapshot == null) {
            if (state is LiveState.Connecting || state is LiveState.Retrying) Waiting(state)
            // A PC put to sleep (or off) answers nothing; one that listed its MAC addresses can be woken from here.
            if (unreachable && commands.macs.isNotEmpty()) WakeBlock(commands, Modifier.padding(horizontal = 12.dp, vertical = 12.dp))
            // PC folders kept on this phone (M-82) still show how they stand while the PC is off.
            FolderSection(pc, api)
            return@Column
        }
        // Keyed on the snapshot's time (not the whole snapshot, compared field by field on every
        // recomposition), so each second's list is ordered once, and a sort change re-ranks at once.
        val apps = remember(snapshot.ts, appSort) { appOrder.arrange(snapshot.apps, appSort, SystemClock.elapsedRealtime()) }
        // Ordered every second whichever tab is open, so the averages behind it stay current.
        val processes = remember(snapshot.ts) { processOrder.arrangeProcesses(snapshot.processes, SystemClock.elapsedRealtime()) }
        LazyColumn(
            Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = 24.dp),
        ) {
            item(key = "panel") { InstrumentPanel(snapshot, history, pc.mark) }
            item(key = "advice") { AdviceCard(advice, askAdvice) { AdviceRequests.close(pc.pcId) } }
            item(key = "commands") { RemoteCommandCard(commands, unreachable) }
            item(key = "folders") { FolderSection(pc, api) }
            stickyHeader(key = "tabs") {
                TabSelector(
                    tab,
                    listOf(
                        "앱" to if (snapshot.sessionAvailable) snapshot.apps.size.toString() else "—",
                        "프로세스" to snapshot.processes.size.toString(),
                        "작업" to snapshot.workItems.size.toString(),
                    ),
                ) { tab = it }
            }
            when (tab) {
                0 -> appItems(snapshot, apps, appSort) {
                    appSort = it
                    AppSortSetting.save(context, it)
                }
                1 -> processItems(snapshot, processes)
                else -> sessionItems(snapshot)
            }
            item(key = "pad") { Spacer(Modifier.navigationBarsPadding()) }
        }
    }
    // Outside the list, so the question stays up while the card scrolls out of view.
    CommandConfirmDialog(commands, pc.alias ?: pcName)
}

/** Rolling 60-sample buffers for the panel; kept per screen, nothing persisted. */
private class History {
    val cpu = mutableStateListOf<Float>()
    val mem = mutableStateListOf<Float>()
    val io = mutableStateListOf<Float>()
    val rx = mutableStateListOf<Float>()
    val tx = mutableStateListOf<Float>()

    /** Load of the first [MAX_GPUS] GPUs, in the order the PC lists them (main GPU first). */
    val gpu = List(MAX_GPUS) { mutableStateListOf<Float>() }
    val ping = mutableStateListOf<Float>()
    val temp = mutableStateListOf<Float>()

    fun add(s: LiveSnapshot) {
        val sys = s.system
        push(cpu, sys.cpuPct.toFloat())
        push(mem, memPct(s).toFloat())
        push(io, sys.ioBps.toFloat())
        push(rx, sys.netRxBps.toFloat())
        push(tx, sys.netTxBps.toFloat())
        val hw = s.hardware ?: return
        gpu.forEachIndexed { i, list -> hw.gpus.getOrNull(i)?.loadPct?.let { push(list, it.toFloat()) } }
        // A lost ping leaves a gap in time, not a dip to 0 ms; the cell shows the loss as a number.
        hw.ping?.lastMs?.let { push(ping, it.toFloat()) }
        (hw.cpuTempC ?: hw.boardTempC)?.let { push(temp, it.toFloat()) }
    }

    private fun push(list: MutableList<Float>, v: Float) {
        list.add(v)
        while (list.size > HISTORY) list.removeAt(0)
    }
}

private fun memPct(s: LiveSnapshot): Double =
    if (s.system.memTotalBytes > 0) s.system.memUsedBytes * 100.0 / s.system.memTotalBytes else 0.0

/** Status line under the PC name (the slot where the connection route is also shown). */
@Composable
private fun LiveStatus(state: LiveState) {
    val hb = Hb.colors
    Row(verticalAlignment = Alignment.CenterVertically) {
        val (color, pulse) = when (state) {
            is LiveState.Live -> hb.online to true
            LiveState.Connecting -> hb.caution to false
            else -> hb.offline to false
        }
        Led(color, size = 7.dp, pulse = pulse)
        Spacer(Modifier.width(2.dp))
        Text(
            statusLine(state),
            style = HbType.label.copy(fontSize = 13.sp),
            color = hb.inkSoft,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

private fun statusLine(state: LiveState): String = when (state) {
    LiveState.Connecting -> "연결 중…"
    is LiveState.Live -> "실시간 · ${state.endpoint.label} · ${state.endpoint.host}"
    is LiveState.Retrying -> "연결 끊김 — ${state.inSeconds}초 후 다시 시도"
    LiveState.Unauthorized -> "연결 해제됨"
    is LiveState.Incompatible -> "버전 불일치"
}

/** Before the first snapshot: say what is happening and what to check, not just a spinner. */
@Composable
private fun Waiting(state: LiveState) {
    val hb = Hb.colors
    val retrying = state as? LiveState.Retrying
    val noPaths = retrying?.reason == HomebaseApi.NO_PATHS
    Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 12.dp)) {
        Image(
            painterResource(R.drawable.empty_house),
            contentDescription = null,
            modifier = Modifier.widthIn(max = 320.dp).fillMaxWidth().aspectRatio(@@RATIO@@f).align(Alignment.CenterHorizontally),
        )
        Row(verticalAlignment = Alignment.CenterVertically) {
            Led(if (retrying == null) hb.caution else hb.offline, size = 9.dp, pulse = retrying == null)
            Spacer(Modifier.width(6.dp))
            Text(
                if (retrying == null) "PC에 연결하는 중" else "PC에 닿지 않습니다",
                style = HbType.display.copy(fontSize = 22.sp),
                color = hb.ink,
            )
        }
        Spacer(Modifier.height(8.dp))
        Text(
            if (retrying == null) {
                "실시간 연결을 여는 중입니다."
            } else if (noPaths) {
                HomebaseApi.NO_PATHS
            } else {
                "${retrying.inSeconds}초 뒤 자동으로 다시 시도합니다. PC가 켜져 있는지, 휴대폰이 PC와 같은 Wi-Fi에 있는지, 밖이라면 휴대폰과 PC의 Tailscale이 켜져 있는지 확인하세요."
            },
            style = androidx.compose.material3.MaterialTheme.typography.bodyMedium,
            color = hb.ink,
        )
        if (retrying != null && !noPaths && retrying.reason.isNotBlank()) {
            Text(
                retrying.reason,
                style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
                color = hb.inkSoft,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 10.dp),
            )
        }
    }
}

@Composable
private fun Notice(text: String) {
    val hb = Hb.colors
    Row(
        Modifier.fillMaxWidth().padding(12.dp).clip(KeyShape).background(hb.danger.copy(alpha = 0.14f)).padding(14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Led(hb.offline, size = 8.dp)
        Spacer(Modifier.width(8.dp))
        Text(text, style = androidx.compose.material3.MaterialTheme.typography.bodyMedium, color = hb.ink)
    }
}

@Composable
private fun InstrumentPanel(s: LiveSnapshot, h: History, mark: PcMark) {
    val hb = Hb.colors
    val sys = s.system
    val mp = memPct(s)
    NightPanel(Modifier.padding(horizontal = 12.dp).padding(top = 2.dp)) {
        // Two buildings on one street, then what each did in the last minute under it.
        Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 10.dp, top = 18.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Building(sys.cpuPct, "CPU", Fmt.pctShort(sys.cpuPct), null, Roof.Gable, Color(mark.argb), Modifier.weight(1f))
            Building(mp, "RAM", Fmt.pctShort(mp), "${Fmt.gb(sys.memUsedBytes)}\n/ ${Fmt.gb(sys.memTotalBytes)}", Roof.Flat, Lit.WallLeft, Modifier.weight(1f))
        }
        Box(Modifier.fillMaxWidth().height(4.dp).background(Lit.Wall))
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(top = 12.dp, bottom = 18.dp)) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
            Skyline(h.cpu, Modifier.weight(1f), capacity = HISTORY, height = 24.dp)
            Skyline(h.mem, Modifier.weight(1f), capacity = HISTORY, height = 24.dp)
        }
        Text(
            "최근 60초",
            style = HbType.label.copy(fontSize = 11.sp),
            color = hb.onWallSoft,
            modifier = Modifier.align(Alignment.End).padding(top = 4.dp),
        )
        val hw = s.hardware
        hw?.gpus?.take(MAX_GPUS)?.forEachIndexed { i, g ->
            Spacer(Modifier.height(if (i == 0) 12.dp else 8.dp))
            GpuCell(g, h.gpu[i], capacity = HISTORY)
        }
        Spacer(Modifier.height(12.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            RateCell("디스크", sys.ioBps, h.io, Lit.Online, Modifier.weight(1f))
            RateCell("받기 ↓", sys.netRxBps, h.rx, Lit.Sky, Modifier.weight(1f))
            RateCell("보내기 ↑", sys.netTxBps, h.tx, hb.lamp, Modifier.weight(1f))
        }
        val ping = hw?.ping
        val temp = hw?.cpuTempC?.let { "CPU 온도" to it } ?: hw?.boardTempC?.let { "보드 온도" to it }
        if (ping != null || temp != null) {
            Spacer(Modifier.height(10.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                if (ping != null) PingCell(ping, h.ping, capacity = HISTORY, modifier = Modifier.weight(2f))
                if (temp != null) TempCell(temp.first, temp.second, h.temp, capacity = HISTORY, modifier = Modifier.weight(1f))
            }
        }
        if (!hw?.disks.isNullOrEmpty()) {
            Spacer(Modifier.height(12.dp))
            DrivesBlock(hw!!.disks)
        }
        Spacer(Modifier.height(12.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("가동", style = HbType.label, color = hb.onWallSoft)
            Spacer(Modifier.width(8.dp))
            Text(Fmt.uptime(sys.uptimeSec), style = HbType.readout.copy(fontSize = 13.sp), color = hb.onWall)
            if (!s.netPerProcess) {
                Spacer(Modifier.width(10.dp))
                Text("· 앱별 네트워크 없음", style = androidx.compose.material3.MaterialTheme.typography.bodySmall, color = hb.onWallSoft)
            }
        }
        // A laptop's battery (DECISIONS M-97).
        hw?.battery?.let { b ->
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
                Text("배터리", style = HbType.label, color = hb.onWallSoft)
                Spacer(Modifier.width(8.dp))
                Text(Fmt.pcBattery(b.pct, b.plugged, b.powerW), style = HbType.readout.copy(fontSize = 13.sp), color = hb.onWall)
            }
        }
        hw?.cpuName?.let {
            Text(
                it,
                style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                color = hb.onWallSoft,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 4.dp),
            )
        }
        }
    }
}

@Composable
private fun RateCell(label: String, bps: Long, trace: List<Float>, color: Color, modifier: Modifier) {
    val hb = Hb.colors
    Column(
        modifier
            .clip(KeyShape)
            .background(hb.wallRaised)
            .padding(horizontal = 11.dp, vertical = 10.dp)
            .semantics(mergeDescendants = true) { contentDescription = "$label ${Fmt.rate(bps)}" },
    ) {
        Text(label, style = HbType.label, color = hb.onWallSoft, maxLines = 1)
        Text(Fmt.rate(bps), style = HbType.readout.copy(fontSize = 14.sp, letterSpacing = (-0.3).sp), color = hb.onWall, maxLines = 1)
        Spacer(Modifier.height(4.dp))
        RateTrace(trace, color, capacity = HISTORY, height = 26.dp)
    }
}

/** Which list is shown; sticks under the bar while the list scrolls. */
@Composable
private fun TabSelector(selected: Int, tabs: List<Pair<String, String>>, onSelect: (Int) -> Unit) {
    val hb = Hb.colors
    Box(Modifier.fillMaxWidth().background(hb.background).padding(horizontal = 12.dp, vertical = 10.dp)) {
        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(17.dp)).background(hb.field).padding(3.dp)) {
            tabs.forEachIndexed { i, (label, count) ->
                val on = i == selected
                Row(
                    Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp)
                        .clip(KeyShape)
                        .background(if (on) hb.action else Color.Transparent)
                        .clickable(role = Role.Tab) { onSelect(i) }
                        .semantics { this.selected = on }
                        .padding(horizontal = 6.dp),
                    horizontalArrangement = Arrangement.Center,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(label, style = HbType.display.copy(fontSize = 15.sp), color = if (on) hb.onAction else hb.ink, maxLines = 1)
                    Spacer(Modifier.width(5.dp))
                    Text(count, style = HbType.readout.copy(fontSize = 12.5.sp, fontWeight = FontWeight.Bold), color = if (on) hb.onAction.copy(alpha = 0.8f) else hb.inkSoft, maxLines = 1)
                }
            }
        }
    }
}

/** [apps] is [s].apps already in display order ([AppOrder]). */
private fun LazyListScope.appItems(s: LiveSnapshot, apps: List<AppEntry>, sort: AppSort, onSort: (AppSort) -> Unit) {
    if (!s.sessionAvailable) {
        item(key = "noapps") {
            EmptyNote("창 목록을 받을 수 없습니다", "PC에 사용자가 로그인해 있고 Homebase 트레이 앱이 실행 중이어야 합니다. '프로세스'는 계속 볼 수 있습니다.")
        }
        return
    }
    if (apps.isEmpty()) {
        item(key = "noapps") { EmptyNote("열린 창이 없습니다", null) }
        return
    }
    item(key = "asort") { SortBar(sort, onSort) }
    items(apps, key = { "a${it.pid}" }) { AppCard(it, s.system.memTotalBytes) }
}

/** Which order the cards are in, said in words, with the three choices next to it. */
@Composable
private fun SortBar(sort: AppSort, onSort: (AppSort) -> Unit) {
    val hb = Hb.colors
    Column(Modifier.fillMaxWidth().padding(start = 16.dp, end = 12.dp, bottom = 2.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("정렬", style = HbType.label.copy(fontSize = 13.sp), color = hb.inkSoft, modifier = Modifier.padding(end = 6.dp))
            AppSort.entries.forEach { s ->
                val on = s == sort
                // 48 dp touch target around a smaller pill.
                Box(
                    Modifier
                        .heightIn(min = 48.dp)
                        .clickable(role = Role.RadioButton) { onSort(s) }
                        .semantics { this.selected = on }
                        .padding(horizontal = 3.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        s.label,
                        style = HbType.label.copy(fontSize = 13.sp),
                        color = if (on) hb.onAction else hb.ink,
                        maxLines = 1,
                        modifier = Modifier
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (on) hb.action else hb.plate)
                            .padding(horizontal = 12.dp, vertical = 6.dp),
                    )
                }
            }
        }
        Text(
            sort.description,
            style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
            color = hb.inkSoft,
        )
    }
}

/**
 * Collapsed, every card has the same five rows whatever the numbers do: name, one window title,
 * the two bars, and a footer that always holds disk (and network) plus the window / child counts.
 * Rows that came and went with the values (I/O at zero, a second title, the expand hint) made the
 * list jump under the reader every second.
 */
@Composable
private fun AppCard(app: AppEntry, memTotal: Long) {
    val hb = Hb.colors
    var expanded by rememberSaveable(app.pid) { mutableStateOf(false) }
    // Expandable when there is more to show: child processes, or window titles beyond the one shown.
    val canExpand = app.children.isNotEmpty() || app.windows.size > 1
    Plate(
        modifier = Modifier.padding(horizontal = 12.dp, vertical = 5.dp).animateContentSize(),
        // Also while expanded, so a card whose extra windows closed can still be folded.
        onClick = if (canExpand || expanded) ({ expanded = !expanded }) else null,
        onClickLabel = if (expanded) "창·하위 프로세스 접기" else "창·하위 프로세스 펼치기",
        lit = app.foreground,
    ) {
        Column(Modifier.padding(start = 14.dp, end = 14.dp, top = 12.dp, bottom = 12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        app.process,
                        style = HbType.display.copy(fontSize = 17.sp),
                        color = hb.ink,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f, fill = false),
                    )
                    if (app.foreground) {
                        Spacer(Modifier.width(8.dp))
                        Tag("사용 중", hb.lamp, Lit.Dark)
                    }
                }
                Spacer(Modifier.width(8.dp))
                Text(Fmt.pctShort(app.usage.cpuPct), style = HbType.readout.copy(fontSize = 17.sp), color = hb.ink)
            }
            // Collapsed: exactly one title line — the window in use, else the first.
            val titles = if (expanded) app.windows.take(MAX_WINDOWS) else listOfNotNull(app.windows.firstOrNull { it.foreground } ?: app.windows.firstOrNull())
            if (titles.isEmpty()) {
                WindowLine(WindowTitle("", false), expanded)
            } else {
                titles.forEach { WindowLine(it, expanded) }
            }
            // Say what the cut left out, so a browser with many windows doesn't look like it has eight.
            if (expanded && app.windows.size > MAX_WINDOWS) {
                Text(
                    "창 ${app.windows.size - MAX_WINDOWS}개 더",
                    style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                    color = hb.inkSoft,
                    modifier = Modifier.padding(top = 2.dp),
                )
            }
            Spacer(Modifier.height(10.dp))
            UsageBars(app.usage.cpuPct, app.usage.memBytes, memTotal)
            CardFooter(app, canExpand || expanded, expanded)
            if (expanded && app.children.isNotEmpty()) {
                Spacer(Modifier.height(8.dp))
                Box(Modifier.fillMaxWidth().height(1.dp).background(hb.hairline))
                app.children.forEach { ProcessRow(it, memTotal, compact = true) }
            }
        }
    }
}

@Composable
private fun WindowLine(w: WindowTitle, expanded: Boolean) {
    val hb = Hb.colors
    Text(
        w.title.ifBlank { "(제목 없음)" },
        style = androidx.compose.material3.MaterialTheme.typography.bodyMedium,
        fontWeight = if (w.foreground) FontWeight.SemiBold else FontWeight.Normal,
        color = if (w.title.isBlank()) hb.inkSoft else hb.ink,
        maxLines = if (expanded) 3 else 1,
        overflow = TextOverflow.Ellipsis,
        modifier = Modifier.padding(top = 2.dp),
    )
}

/**
 * Disk (and per-app network where the PC measures it) on the left, always shown — "0 B/s" is an
 * answer too, and a line that vanishes at zero resizes the card. Counts and the chevron on the right;
 * the chevron's slot is kept even when there is nothing to expand, for the same reason.
 */
@Composable
private fun CardFooter(app: AppEntry, canExpand: Boolean, expanded: Boolean) {
    val hb = Hb.colors
    val u = app.usage
    val io = buildString {
        append("디스크 ").append(Fmt.rate(u.ioBps))
        if (u.netRxBps != null || u.netTxBps != null) append("  ·  ↓").append(Fmt.rate(u.netRxBps)).append(" ↑").append(Fmt.rate(u.netTxBps))
    }
    val counts = if (app.children.isNotEmpty()) "창 ${app.windows.size} · 하위 ${app.children.size}" else "창 ${app.windows.size}"
    val angle by animateFloatAsState(if (expanded) 180f else 0f, label = "chevron")
    Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(
            io,
            style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
            color = hb.inkSoft,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f),
        )
        Spacer(Modifier.width(8.dp))
        Text(counts, style = HbType.label.copy(fontSize = 12.5.sp), color = hb.inkSoft, maxLines = 1)
        Box(Modifier.size(18.dp)) {
            if (canExpand) {
                Icon(Icons.Filled.KeyboardArrowDown, contentDescription = null, tint = hb.inkSoft, modifier = Modifier.size(18.dp).rotate(angle))
            }
        }
    }
}

/** CPU share and RAM share as two labelled bars — the numbers stay, the bars carry the glance. */
@Composable
private fun UsageBars(cpuPct: Double, memBytes: Long, memTotal: Long) {
    val hb = Hb.colors
    val memShare = if (memTotal > 0) memBytes.toFloat() / memTotal else 0f
    // Lamp yellow is too faint for a thin bar on a white plate; there it is the walls' green.
    val cool = if (hb.dark) hb.lamp else Lit.WallLeft
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
            Text("CPU", style = HbType.label, color = hb.inkSoft, maxLines = 1, softWrap = false, modifier = Modifier.widthIn(min = 34.dp).padding(end = 6.dp))
            ShareBar((cpuPct / 100).toFloat(), if (cpuPct >= 75) hb.load(cpuPct) else cool, Modifier.weight(1f))
        }
        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
            Text("RAM", style = HbType.label, color = hb.inkSoft, maxLines = 1, softWrap = false, modifier = Modifier.widthIn(min = 34.dp).padding(end = 6.dp))
            ShareBar(memShare, cool, Modifier.weight(1f))
            Spacer(Modifier.width(6.dp))
            Text(Fmt.bytes(memBytes), style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium), color = hb.inkSoft, maxLines = 1)
        }
    }
}

/** [processes] is [s].processes already in display order ([AppOrder.arrangeProcesses]). */
private fun LazyListScope.processItems(s: LiveSnapshot, processes: List<ProcessEntry>) {
    item(key = "phead") {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 4.dp)) {
            Text(
                "CPU 사용량 상위 ${processes.size}개 · 창이 없는 백그라운드 프로세스 포함",
                style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                color = Hb.colors.inkSoft,
            )
            Text(
                "최근 CPU 평균이 높은 순 · 비슷하면 자리 유지 · 10초마다 다시 정렬",
                style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                color = Hb.colors.inkSoft,
            )
        }
    }
    item(key = "plist") {
        Plate(Modifier.padding(horizontal = 12.dp, vertical = 5.dp)) {
            Column(Modifier.padding(horizontal = 14.dp, vertical = 6.dp)) {
                processes.forEachIndexed { i, p ->
                    if (i > 0) Box(Modifier.fillMaxWidth().height(1.dp).background(Hb.colors.hairline))
                    ProcessRow(p, s.system.memTotalBytes, compact = false)
                }
            }
        }
    }
}

/** Name + pid on the left, CPU as a bar with its value on the right, RAM underneath. */
@Composable
private fun ProcessRow(p: ProcessEntry, memTotal: Long, compact: Boolean) {
    val hb = Hb.colors
    Column(Modifier.fillMaxWidth().padding(vertical = if (compact) 6.dp else 9.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    p.name,
                    style = androidx.compose.material3.MaterialTheme.typography.bodyMedium.copy(fontWeight = FontWeight.SemiBold),
                    color = hb.ink,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false),
                )
                Spacer(Modifier.width(6.dp))
                Text("${p.pid}", style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium), color = hb.inkSoft)
            }
            Spacer(Modifier.width(8.dp))
            Text(Fmt.pctShort(p.usage.cpuPct), style = HbType.readout.copy(fontSize = 13.sp), color = hb.ink)
        }
        Spacer(Modifier.height(5.dp))
        UsageBars(p.usage.cpuPct, p.usage.memBytes, memTotal)
    }
}

/**
 * The work tab (DECISIONS M-26): AI coding sessions (Claude Code, Codex) with their last activity,
 * then the foreground window and the other editors, documents and browser tabs. A PC older than
 * v0.23.0 sends only Claude sessions, which [LiveSnapshot.workItems] turns into the same list.
 */
private fun LazyListScope.sessionItems(s: LiveSnapshot) {
    val work = s.workItems
    if (work.isEmpty()) {
        item(key = "nosess") {
            EmptyNote(
                "지금 보이는 작업이 없습니다",
                "최근 10분 안의 Claude Code·Codex 세션과 열린 문서(Word·Excel·한글 등), 코드 편집기, 브라우저 탭을 보여 줍니다.",
            )
        }
        return
    }
    // Positional keys: the protocol has no item id, and app + title can repeat (two untitled
    // sessions in one folder), which would crash LazyColumn with a duplicate key.
    itemsIndexed(work, key = { i, _ -> "w$i" }) { _, w ->
        if (w.kind == WorkItem.AGENT) AgentCard(w, s.ts) else WindowCard(w)
    }
}

/** An editor, document or browser window: kind (or "지금 보는 창"), app, title, folder. */
@Composable
private fun WindowCard(w: WorkItem) {
    val hb = Hb.colors
    Plate(Modifier.padding(horizontal = 12.dp, vertical = 5.dp), lit = w.foreground) {
        Column(Modifier.padding(14.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Led(if (w.foreground) hb.online else hb.idle, size = 7.dp, pulse = w.foreground)
                Text(
                    if (w.foreground) "지금 보는 창" else workKindLabel(w.kind),
                    style = HbType.label.copy(fontSize = 12.5.sp),
                    color = hb.inkSoft,
                    modifier = Modifier.weight(1f).padding(start = 6.dp),
                )
                Tag(w.app, hb.field, hb.inkSoft)
            }
            WorkTitle(w)
        }
    }
}

/**
 * An AI coding session (DECISIONS M-44): its status first — waiting for the user is amber and
 * marked on the edge, working pulses — then title and folder, what it waits for, the model and
 * context in use, smaller facts, and for Claude Code a way to type to it on claude.ai.
 */
@Composable
private fun AgentCard(w: WorkItem, now: String) {
    val hb = Hb.colors
    val context = LocalContext.current
    val a = w.agent
    val activitySecs = w.lastActivity?.let { agoSeconds(it, now) }
    val sinceSecs = a?.statusSince?.let { agoSeconds(it, now) }
    val waiting = a?.status == AgentInfo.WAITING
    val busy = a?.status == AgentInfo.BUSY || (a?.status == null && activitySecs != null && activitySecs < 60)
    Plate(Modifier.padding(horizontal = 12.dp, vertical = 5.dp), lit = waiting) {
        Column(Modifier.padding(14.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Led(
                    when {
                        waiting -> hb.caution
                        busy -> hb.online
                        else -> hb.idle
                    },
                    size = 7.dp,
                    pulse = busy || waiting,
                )
                Text(
                    AgentLook.statusLine(a, sinceSecs, activitySecs),
                    style = HbType.label.copy(fontSize = 12.5.sp),
                    color = if (waiting) hb.caution else hb.inkSoft,
                    modifier = Modifier.weight(1f).padding(start = 6.dp),
                )
                Tag(w.app, hb.field, hb.inkSoft)
            }
            WorkTitle(w)
            if (a == null) return@Column
            if (waiting && a.waitingFor != null) {
                Text(
                    a.waitingFor,
                    style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                    color = hb.ink,
                    maxLines = 3,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 6.dp),
                )
            }
            val model = AgentLook.model(a.model, a.effort)
            val ctx = AgentLook.context(a)
            if (model != null || ctx != null) {
                Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    model?.let {
                        Text(
                            it,
                            style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
                            color = hb.ink,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false).padding(end = 10.dp),
                        )
                    }
                    ctx?.let {
                        Text(
                            it,
                            style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
                            color = hb.inkSoft,
                            maxLines = 1,
                            softWrap = false,
                        )
                    }
                    a.contextShare?.let { share ->
                        Spacer(Modifier.width(6.dp))
                        ShareBar(share, if (share >= 0.75f) hb.load(share * 100.0) else if (hb.dark) hb.lamp else Lit.WallLeft, Modifier.weight(1f))
                    }
                }
            }
            val facts = AgentLook.facts(a)
            if (facts.isNotEmpty()) {
                Text(
                    facts.joinToString(" · "),
                    style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
                    color = hb.inkSoft,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 4.dp),
                )
            }
            a.remoteUrl?.let { url ->
                QuietButton(
                    "Claude에서 열기",
                    onClick = {
                        runCatching {
                            context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                        }
                    },
                    modifier = Modifier.padding(top = 10.dp).fillMaxWidth(),
                )
            }
        }
    }
}

@Composable
private fun WorkTitle(w: WorkItem) {
    val hb = Hb.colors
    Text(
        w.title,
        style = androidx.compose.material3.MaterialTheme.typography.titleSmall,
        color = hb.ink,
        maxLines = 3,
        overflow = TextOverflow.Ellipsis,
        modifier = Modifier.padding(top = 4.dp),
    )
    w.detail?.let {
        Text(
            it,
            style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Medium),
            color = hb.inkSoft,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(top = 2.dp),
        )
    }
}

private fun workKindLabel(kind: String): String = when (kind) {
    WorkItem.BROWSER -> "브라우저 탭"
    WorkItem.DOCUMENT -> "문서"
    WorkItem.EDITOR -> "코드 편집기"
    else -> "작업"
}

@Composable
private fun EmptyNote(title: String, body: String?) {
    val hb = Hb.colors
    Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 28.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Text(title, style = androidx.compose.material3.MaterialTheme.typography.titleSmall, color = hb.ink)
        if (body != null) {
            Text(
                body,
                style = androidx.compose.material3.MaterialTheme.typography.bodySmall,
                color = hb.inkSoft,
                modifier = Modifier.padding(top = 6.dp),
                textAlign = androidx.compose.ui.text.style.TextAlign.Center,
            )
        }
    }
}

/**
 * Under the instrument panel: one quiet button until asked (four tabs don't fit a 360 dp phone), then
 * a card. The PC's local AI looks at its current readings and says what to check; the model's text is
 * shown as plain, selectable text — never as markup or links — with the readings it was given below it.
 */
@Composable
private fun AdviceCard(state: AdviceUi, onAsk: () -> Unit, onClose: () -> Unit) {
    val hb = Hb.colors
    val body = androidx.compose.material3.MaterialTheme.typography.bodyMedium
    val small = androidx.compose.material3.MaterialTheme.typography.bodySmall
    if (state == AdviceUi.Idle) {
        // A key like the remote commands under it, not an outlined button of its own.
        Plate(Modifier.padding(start = 12.dp, end = 12.dp, top = 12.dp), onClick = onAsk) {
            Text(
                "AI 조언 받기",
                style = HbType.label.copy(fontSize = 14.5.sp),
                color = hb.ink,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp).wrapContentHeight(Alignment.CenterVertically),
            )
        }
        return
    }
    Plate(Modifier.padding(horizontal = 12.dp, vertical = 6.dp)) {
        Column(Modifier.padding(14.dp)) {
            Text("AI 조언", style = HbType.label, color = hb.inkSoft, modifier = Modifier.padding(bottom = 8.dp))
            when (state) {
                AdviceUi.Idle -> Unit
                AdviceUi.Asking -> Row(verticalAlignment = Alignment.CenterVertically) {
                    Led(hb.online, size = 8.dp, pulse = true)
                    Text(
                        "PC의 AI가 조언을 쓰는 중… 처음에는 모델을 불러오느라 몇 초 더 걸릴 수 있습니다.",
                        style = body,
                        color = hb.ink,
                        modifier = Modifier.padding(start = 8.dp),
                    )
                }
                is AdviceUi.Failed -> Text(state.message, style = body, color = hb.danger)
                is AdviceUi.Done -> {
                    val r = state.reply
                    val text = r.text
                    if (r.ok && text != null) {
                        SelectionContainer { Text(text, style = body, color = hb.ink) }
                        Text(
                            adviceMeta(r),
                            style = small,
                            color = hb.inkSoft,
                            modifier = Modifier.padding(top = 10.dp),
                        )
                        r.summary?.let { summary ->
                            Text("AI가 본 값", style = HbType.label, color = hb.inkSoft, modifier = Modifier.padding(top = 12.dp))
                            Text(
                                summary,
                                style = small.copy(fontFamily = FontFamily.Monospace),
                                color = hb.inkSoft,
                                modifier = Modifier.padding(top = 4.dp),
                            )
                        }
                    } else {
                        Text(adviceError(r), style = body, color = hb.danger)
                    }
                }
            }
            Spacer(Modifier.height(14.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                QuietButton("다시 받기", onClick = onAsk, modifier = Modifier.weight(1f), enabled = state !is AdviceUi.Asking)
                // While asking, this stops waiting (the PC may still finish; its answer then shows next time within a minute).
                QuietButton(if (state is AdviceUi.Asking) "그만 기다리기" else "닫기", onClick = onClose, modifier = Modifier.weight(1f))
            }
        }
    }
}

/** "모델 llama3.2:1b · 09:30에 작성" (+ reused within a minute). */
internal fun adviceMeta(r: AdviceReply, zone: ZoneId = ZoneId.systemDefault()): String {
    val at = r.generatedAt?.let {
        try {
            OffsetDateTime.parse(it).atZoneSameInstant(zone).format(DateTimeFormatter.ofPattern("HH:mm"))
        } catch (_: Exception) {
            null
        }
    }
    return listOfNotNull(
        r.model?.let { "모델 $it" },
        at?.let { "${it}에 작성" },
        if (r.cached) "1분 안에 다시 물어 방금 것을 보여 줌" else null,
    ).joinToString(" · ")
}

/** Why the PC has no advice, in this app's words: what to do on the PC. */
internal fun adviceError(r: AdviceReply): String = when (r.error) {
    AdviceReply.DISABLED -> "PC에서 AI 조언이 꺼져 있습니다(Agent 설정 파일의 llmAdvisor.enabled)."
    AdviceReply.UNREACHABLE -> "PC의 Ollama가 응답하지 않습니다. PC의 Homebase 설정 › AI 조언에서 Ollama를 시작한 뒤 다시 받으세요."
    AdviceReply.MODEL_MISSING -> "PC에 AI 모델을 아직 받지 않았습니다. PC의 Homebase 설정 › AI 조언에서 '모델 받기'를 누른 뒤 다시 받으세요."
    AdviceReply.TIMEOUT -> "PC의 AI가 제시간에 답하지 못했습니다. 잠시 뒤 다시 받으세요. 작은 모델일수록 빨리 답합니다."
    else -> "조언을 만들지 못했습니다." + ((r.message ?: r.error)?.let { " ($it)" } ?: "")
}

private fun agoSeconds(at: String, now: String): Long? = try {
    Duration.between(OffsetDateTime.parse(at), OffsetDateTime.parse(now)).seconds.coerceAtLeast(0)
} catch (_: Exception) {
    null
}
