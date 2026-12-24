package io.github.jeiel85.homebase.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.jeiel85.homebase.mesh.MeshSync
import io.github.jeiel85.homebase.net.DeviceEntry
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.DeviceStatus
import java.time.OffsetDateTime
import java.util.Locale

/**
 * What a group device reached through a PC last told the PCs (DECISIONS M-89), laid out like the tray's device page
 * (M-46). Phones have no server, so this is their last report, not a live view; a PC here is one this
 * phone is not paired with, so only its report too. Pure, so the wording is pinned by tests.
 */
object DeviceDetail {
    enum class Tone { NORMAL, WARN, BAD }

    data class Fact(val label: String, val value: String, val tone: Tone = Tone.NORMAL)

    /** A used/total meter (memory, storage); [pct] 0–100. */
    data class Meter(val label: String, val pct: Double, val value: String)

    /** The big readout on the slab: battery for a phone, CPU for a PC. */
    data class Headline(val label: String, val value: String, val state: String?, val good: Boolean)

    data class Model(
        val headline: Headline?,
        /** Facts next to the headline (battery condition, uptime, heat). */
        val vitals: List<Fact>,
        val meters: List<Meter>,
        /** The device's settings and environment. */
        val info: List<Fact>,
        val connection: List<Fact>,
        val note: String,
    )

    fun model(device: MeshSync.OtherDevice, now: OffsetDateTime = OffsetDateTime.now()): Model {
        val d = device.entry
        val s = d.status
        val phone = d.kind != DeviceKind.PC
        val connection = if (device.self) {
            listOf(Fact("연결한 PC", device.via.joinToString(", ")))
        } else {
            listOf(
                Fact("거쳐 온 PC", device.via.joinToString(", ")),
                Fact("마지막 보고", DeviceLine.ago(d.lastSeenAt, now) ?: "—"),
            )
        }
        if (s == null) {
            return Model(null, emptyList(), emptyList(), emptyList(), connection, if (device.self) SELF_NOTE else noReportNote(phone))
        }
        val meters = listOfNotNull(
            meter("메모리", s.memUsedBytes, s.memTotalBytes),
            meter("저장공간", s.storageUsedBytes, s.storageTotalBytes),
            meter("SD 카드", s.sdUsedBytes, s.sdTotalBytes),
        )
        return if (phone) {
            Model(
                headline = s.battery?.let { Headline("배터리", "$it%", if (s.charging == true) "충전 중" else "배터리 사용", s.charging == true) },
                vitals = phoneVitals(s),
                meters = meters,
                info = phoneInfo(d, s),
                connection = connection,
                note = if (device.self) SELF_NOTE else if (s.os == null) OLD_APP_NOTE else PHONE_NOTE,
            )
        } else {
            Model(
                headline = s.cpuPct?.let { Headline("CPU", Fmt.pctShort(it), null, it < 75) },
                vitals = listOfNotNull(
                    s.uptimeSec?.let { Fact("가동 시간", Fmt.uptime(it)) },
                    // A laptop (DECISIONS M-97).
                    s.battery?.let { Fact("배터리", Fmt.pcBattery(it, s.charging == true, s.batteryW)) },
                ),
                meters = meters,
                info = listOfNotNull(
                    s.os?.let { Fact("시스템", it) },
                    d.model?.let { Fact("종류", it) },
                    s.appVersion?.let { Fact("Agent 버전", "v$it") },
                ),
                connection = connection,
                note = PC_NOTE,
            )
        }
    }

    private fun phoneVitals(s: DeviceStatus): List<Fact> = buildList {
        s.batteryTempC?.let { add(Fact("배터리 온도", temp(it), if (it >= 45) Tone.BAD else if (it >= 40) Tone.WARN else Tone.NORMAL)) }
        s.batteryHealth?.let { add(Fact("배터리 상태", health(it), if (it == "good") Tone.NORMAL else Tone.WARN)) }
        if (s.charging == true) add(Fact("충전 방식", s.plug?.let(::plug) ?: "충전 중"))
        Fmt.batteryPower(s.batteryW)?.let { add(Fact(if (it > 0) "충전 전력" else "소비 전력", Fmt.watts(it))) }
        if (s.charging == true) s.chargeFullSec?.let { add(Fact("완충까지", duration(it))) }
        s.uptimeSec?.let { add(Fact("가동 시간", Fmt.uptime(it))) }
        s.thermal?.let {
            add(Fact("발열", thermal(it), when (it) { "none", "light" -> Tone.NORMAL; "moderate" -> Tone.WARN; else -> Tone.BAD }))
        }
    }

    private fun phoneInfo(d: DeviceEntry, s: DeviceStatus): List<Fact> = buildList {
        add(Fact("네트워크", listOfNotNull(network(s.network), s.linkMbps?.let { "$it Mbps" }).joinToString(" · ")))
        s.signal?.let { add(Fact("신호", "$it/4", if (it <= 1) Tone.BAD else if (it == 2) Tone.WARN else Tone.NORMAL)) }
        s.os?.let { add(Fact("시스템", it)) }
        d.model?.let { add(Fact("모델", it)) }
        s.powerSave?.let { add(Fact("절전 모드", if (it) "켜짐" else "꺼짐", if (it) Tone.WARN else Tone.NORMAL)) }
        s.dnd?.let { add(Fact("방해 금지", if (it) "켜짐" else "꺼짐", if (it) Tone.WARN else Tone.NORMAL)) }
        s.forwarding?.let { add(Fact("알림 전달", if (it) "휴대폰 알림을 PC로 보냄" else "보내지 않음")) }
        s.appVersion?.let { add(Fact("앱 버전", "v$it")) }
    }

    private fun meter(label: String, used: Long?, total: Long?): Meter? {
        if (used == null || total == null || total <= 0) return null
        return Meter(label, (used * 100.0 / total).coerceIn(0.0, 100.0), "${gb(used)} / ${gb(total)}")
    }

    fun network(n: String?): String = when (n) {
        null -> "연결 없음"
        "wifi" -> "Wi-Fi"
        "cellular" -> "모바일 데이터"
        "ethernet" -> "유선"
        else -> n
    }

    // The next three read as the tray's device page does (Fmt.Temp, Fmt.Duration, Fmt.Gb), so the same
    // phone shows the same figures on the PC and here.

    /** Whole degrees: "41°C". */
    fun temp(c: Double): String = String.format(Locale.ROOT, "%.0f°C", c)

    /** "35분" (at least 1), "1시간 5분", "2시간 0분". */
    fun duration(sec: Long): String {
        val s = sec.coerceAtLeast(0)
        return if (s >= 3600) "${s / 3600}시간 ${(s % 3600) / 60}분" else "${maxOf(1, s / 60)}분"
    }

    /** "7.5 GB", and without the decimal from 100 GB up: "238 GB". */
    fun gb(bytes: Long): String {
        val v = bytes / 1_073_741_824.0
        return String.format(Locale.ROOT, if (bytes >= 100L * 1_073_741_824) "%.0f GB" else "%.1f GB", v)
    }

    fun health(h: String): String = when (h) {
        "good" -> "양호"
        "overheat" -> "과열"
        "dead" -> "수명 다함"
        "over_voltage" -> "과전압"
        "cold" -> "저온"
        "failure" -> "이상"
        else -> h
    }

    fun plug(p: String): String = when (p) {
        "ac" -> "충전기"
        "usb" -> "USB"
        "wireless" -> "무선"
        "dock" -> "독"
        else -> p
    }

    fun thermal(t: String): String = when (t) {
        "none" -> "정상"
        "light" -> "약간 따뜻함"
        "moderate" -> "뜨거움"
        "severe" -> "성능 제한 중"
        else -> "위험"
    }

    private fun noReportNote(phone: Boolean) =
        if (phone) "그 휴대폰의 보고가 아직 PC에 없습니다. 그 휴대폰에서 Homebase 앱을 열면 바로 보냅니다." else PC_NOTE

    const val PHONE_NOTE = "휴대폰끼리는 직접 연결되지 않아 PC가 받은 마지막 보고를 보여 줍니다. " +
        "휴대폰은 Homebase 앱을 열 때와 열려 있는 동안 약 1분마다, 닫혀 있으면 약 30분마다 상태를 보냅니다."
    const val SELF_NOTE = "이 기기에서 바로 읽은 상태입니다. 연결한 PC에도 같은 내용을 보내, 그룹의 다른 기기에서 이 기기를 볼 수 있습니다."
    const val OLD_APP_NOTE = "그 휴대폰의 Homebase 앱을 v0.34.0 이상으로 업데이트하면 메모리·저장공간·온도 등도 여기에 보입니다."
    const val PC_NOTE = "이 휴대폰이 아직 이 PC와 직접 연결되지 않아 PC가 받은 마지막 보고만 보여 줍니다. " +
        "같은 그룹이면 곧 직접 연결되어 실시간 상태와 원격 기능을 쓸 수 있습니다. 목록을 당겨서 새로고침하면 바로 다시 시도합니다."
}

/** The detail of a group device reached through a PC, as a bottom sheet over the list (DECISIONS M-89). */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun OtherDeviceSheet(device: MeshSync.OtherDevice, onDismiss: () -> Unit) {
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        // Material3 1.3 pads only the bottom of the sheet (BottomSheetDefaults.windowInsets), so a report
        // taller than the screen opened the sheet up to the very top, its handle over the clock. Padding the
        // sheet itself (before its drag anchors) keeps its top below the status bar and any cutout.
        modifier = Modifier.windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top)),
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = Hb.colors.background,
    ) {
        OtherDeviceDetailBody(
            device,
            DeviceDetail.model(device),
            Modifier
                .widthIn(max = 720.dp)
                .align(Alignment.CenterHorizontally)
                .verticalScroll(rememberScrollState())
                .navigationBarsPadding(),
        )
    }
}

/** The sheet's content: name and state, the slab, the device's settings, how it is reached, a note. */
@Composable
fun OtherDeviceDetailBody(device: MeshSync.OtherDevice, m: DeviceDetail.Model, modifier: Modifier = Modifier) {
    val hb = Hb.colors
    val d = device.entry
    Column(modifier.fillMaxWidth().padding(start = 18.dp, end = 18.dp, bottom = 18.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Led(deviceLamp(d), size = 8.dp, pulse = d.online)
            Spacer(Modifier.width(8.dp))
            Text(
                device.name,
                style = MaterialTheme.typography.titleLarge.copy(fontWeight = FontWeight.Bold),
                color = hb.ink,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).semantics { heading() },
            )
            Tag(DeviceLine.tag(device), hb.hairline, hb.inkSoft)
        }
        Text(
            // Under an alias, the name the device reports too (as the PC's dashboard shows it).
            listOfNotNull(DeviceLine.seen(device), d.name.takeIf { it != device.name }, d.model).joinToString(" · "),
            style = HbType.readout.copy(fontSize = 12.sp, fontWeight = FontWeight.Normal),
            color = hb.inkSoft,
            modifier = Modifier.padding(top = 2.dp, start = 24.dp),
        )

        if (m.headline != null || m.vitals.isNotEmpty() || m.meters.isNotEmpty()) {
            Spacer(Modifier.height(14.dp))
            DetailSlab(m)
        }
        if (m.info.isNotEmpty()) {
            SectionLabel(if (device.self) "이 기기 상태" else if (d.kind == DeviceKind.PC) "PC 상태" else "휴대폰 상태")
            FactPlate(m.info)
        }
        SectionLabel("연결")
        FactPlate(m.connection)
        Text(
            m.note,
            style = MaterialTheme.typography.bodySmall,
            color = hb.inkSoft,
            modifier = Modifier.padding(top = 12.dp),
        )
    }
}

/** The carbon panel: the headline readout with its vitals beside it, then the meters. */
@Composable
private fun DetailSlab(m: DeviceDetail.Model) {
    val hb = Hb.colors
    Column(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(10.dp))
            .background(hb.slab)
            .padding(16.dp),
    ) {
        Row(verticalAlignment = Alignment.Top) {
            m.headline?.let { h ->
                Column(Modifier.widthIn(min = 110.dp).padding(end = 16.dp)) {
                    Text(h.label, style = HbType.label, color = hb.onSlabSoft)
                    Text(h.value, style = HbType.readout.copy(fontSize = 34.sp, letterSpacing = (-0.5).sp), color = hb.onSlab, maxLines = 1)
                    h.state?.let {
                        Text(it, style = HbType.label.copy(fontSize = 11.sp), color = if (h.good) hb.ledOn else hb.onSlabSoft)
                    }
                }
            }
            if (m.vitals.isNotEmpty()) {
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    m.vitals.chunked(2).forEach { pair ->
                        Row {
                            pair.forEach { f ->
                                Column(Modifier.weight(1f)) {
                                    Text(f.label, style = HbType.label.copy(fontSize = 10.sp), color = hb.onSlabSoft)
                                    Text(f.value, style = MaterialTheme.typography.bodyMedium, color = toneOnSlab(f.tone), maxLines = 1)
                                }
                            }
                            if (pair.size == 1) Spacer(Modifier.weight(1f))
                        }
                    }
                }
            }
        }
        m.meters.forEach { meter ->
            Row(Modifier.padding(top = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(meter.label, style = HbType.label.copy(fontSize = 11.sp), color = hb.onSlabSoft, modifier = Modifier.width(64.dp))
                SegmentMeter(meter.pct, Modifier.weight(1f), height = 12.dp, description = "${meter.label} ${meter.value}")
                Text(
                    meter.value,
                    style = HbType.readout.copy(fontSize = 11.sp, fontWeight = FontWeight.Normal),
                    color = hb.onSlab,
                    maxLines = 1,
                    modifier = Modifier.padding(start = 10.dp),
                )
            }
        }
    }
}

/** Label–value rows on a plate. */
@Composable
private fun FactPlate(facts: List<DeviceDetail.Fact>) {
    val hb = Hb.colors
    Plate {
        Column(Modifier.padding(horizontal = 14.dp, vertical = 6.dp)) {
            facts.forEach { f ->
                Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(f.label, style = MaterialTheme.typography.bodyMedium, color = hb.inkSoft, modifier = Modifier.width(110.dp))
                    Text(
                        f.value,
                        style = MaterialTheme.typography.bodyMedium.copy(
                            fontWeight = if (f.tone == DeviceDetail.Tone.NORMAL) FontWeight.Normal else FontWeight.SemiBold,
                        ),
                        color = toneOnPlate(f.tone),
                        modifier = Modifier.weight(1f),
                    )
                }
            }
        }
    }
}

@Composable
private fun toneOnSlab(t: DeviceDetail.Tone): Color = when (t) {
    DeviceDetail.Tone.NORMAL -> Hb.colors.onSlab
    DeviceDetail.Tone.WARN -> Hb.colors.accent
    DeviceDetail.Tone.BAD -> Hb.colors.ledOff
}

/** Amber text is too faint on the light theme's white plate, so a warning there is bold ink instead. */
@Composable
private fun toneOnPlate(t: DeviceDetail.Tone): Color = when (t) {
    DeviceDetail.Tone.NORMAL -> Hb.colors.ink
    DeviceDetail.Tone.WARN -> if (Hb.colors.dark) Hb.colors.accent else Hb.colors.ink
    DeviceDetail.Tone.BAD -> Hb.colors.danger
}
