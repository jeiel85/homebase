package io.github.jeiel85.homebase.ui

import android.provider.Settings
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.jeiel85.homebase.R
import io.github.jeiel85.homebase.data.PcMark
import kotlin.math.ceil
import kotlin.math.roundToInt

internal val PlateShape = RoundedCornerShape(20.dp)

/** Fields, keys and small panels on or next to a plate. */
internal val KeyShape = RoundedCornerShape(14.dp)

/** The top of a screen: its name on the sky, drawn under the status bar, with [subtitle] and [status] below it. */
@Composable
fun TopBar(
    title: String,
    onBack: (() -> Unit)? = null,
    subtitle: String? = null,
    status: (@Composable () -> Unit)? = null,
    actions: @Composable RowScope.() -> Unit = {},
) {
    val hb = Hb.colors
    Row(
        Modifier
            .fillMaxWidth()
            .background(Brush.verticalGradient(listOf(hb.sky, hb.background)))
            .statusBarsPadding()
            .heightIn(min = 68.dp)
            .padding(start = if (onBack == null) 20.dp else 4.dp, end = 8.dp, top = 8.dp, bottom = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (onBack != null) {
            IconButton(onClick = onBack) {
                Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "뒤로", tint = hb.ink)
            }
        }
        Column(Modifier.weight(1f)) {
            Text(
                title,
                style = HbType.display.copy(fontSize = if (onBack == null) 27.sp else 22.sp, letterSpacing = (-0.8).sp),
                color = hb.ink,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.semantics { heading() },
            )
            if (subtitle != null) {
                Text(subtitle, style = HbType.label.copy(fontSize = 13.sp), color = hb.inkSoft, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            if (status != null) {
                Spacer(Modifier.height(1.dp))
                status()
            }
        }
        actions()
    }
}

/** What the plates below it are, on the page background. */
@Composable
fun SectionLabel(text: String, modifier: Modifier = Modifier, trailing: String? = null) {
    val hb = Hb.colors
    Row(modifier.fillMaxWidth().padding(start = 6.dp, end = 6.dp, top = 22.dp, bottom = 9.dp), verticalAlignment = Alignment.Bottom) {
        Text(text, style = HbType.display.copy(fontSize = 17.sp), color = hb.ink, modifier = Modifier.weight(1f).semantics { heading() })
        if (trailing != null) Text(trailing, style = HbType.label.copy(fontSize = 13.sp), color = hb.inkSoft)
    }
}

/** A sheet of paper on the page: a device, an app, a group of settings. [lit] outlines the one that is live (the foreground window). */
@Composable
fun Plate(
    modifier: Modifier = Modifier,
    onClick: (() -> Unit)? = null,
    onClickLabel: String? = null,
    lit: Boolean = false,
    content: @Composable ColumnScope.() -> Unit,
) {
    val hb = Hb.colors
    val click = if (onClick != null) Modifier.clickable(onClickLabel = onClickLabel, role = Role.Button, onClick = onClick) else Modifier
    Column(
        modifier
            .fillMaxWidth()
            .clip(PlateShape)
            .background(hb.plate)
            .then(if (lit) Modifier.border(2.dp, hb.lamp, PlateShape) else Modifier)
            .then(click),
        content = content,
    )
}

/** The night a PC's readings stand in: dark in both themes. */
@Composable
fun NightPanel(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(26.dp))
            .background(Brush.verticalGradient(listOf(Lit.NightTop, Lit.NightBottom))),
        content = content,
    )
}

/** Small filled tag (e.g. "사용 중", "v0.14.0"). */
@Composable
fun Tag(text: String, background: Color, foreground: Color, modifier: Modifier = Modifier) {
    Text(
        text,
        style = HbType.label.copy(fontSize = 11.5.sp),
        color = foreground,
        maxLines = 1,
        modifier = modifier.clip(RoundedCornerShape(7.dp)).background(background).padding(horizontal = 7.dp, vertical = 2.dp),
    )
}

// ── Devices ──────────────────────────────────────────────────────────────────────────────────

/** A house seen from the front, filling [w] × [h] from ([x], [y]): the roof's tip in the middle, the eaves at a third. */
private fun housePath(x: Float, y: Float, w: Float, h: Float): Path {
    val r = w * 0.13f
    val eaves = y + h * 0.36f
    return Path().apply {
        moveTo(x + w * 0.44f, y + h * 0.045f)
        quadraticTo(x + w * 0.5f, y, x + w * 0.56f, y + h * 0.045f)
        lineTo(x + w - r * 0.4f, eaves - r * 0.35f)
        quadraticTo(x + w, eaves, x + w, eaves + r * 0.6f)
        lineTo(x + w, y + h - r)
        quadraticTo(x + w, y + h, x + w - r, y + h)
        lineTo(x + r, y + h)
        quadraticTo(x, y + h, x, y + h - r)
        lineTo(x, eaves + r * 0.6f)
        quadraticTo(x, eaves, x + r * 0.4f, eaves - r * 0.35f)
        close()
    }
}

/**
 * A PC's (or relayed device's) badge: a house in its colour with the first letter of its name, the same one its
 * Android notifications carry, so a notification can be matched to its PC at a glance (DECISIONS M-38).
 * Decorative: the name always sits next to it, so screen readers skip it.
 */
@Composable
fun PcBadge(mark: PcMark, modifier: Modifier = Modifier, size: Dp = 20.dp) {
    Box(modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.matchParentSize()) {
            val w = this.size.width * 0.94f
            drawPath(housePath((this.size.width - w) / 2, 0f, w, this.size.height), Color(mark.argb))
        }
        Text(
            mark.letter,
            style = HbType.display.copy(fontSize = (size.value * 0.46f).sp, letterSpacing = 0.sp),
            color = Color.White,
            maxLines = 1,
            modifier = Modifier.padding(top = size * 0.2f),
        )
    }
}

/** How many of [panes] windows are lit at [pct]: none only at zero, so a PC that is on never looks dark. */
internal fun litPanes(pct: Double, panes: Int): Int {
    val p = pct.coerceIn(0.0, 100.0)
    return if (p <= 0.0) 0 else (p * panes / 100).roundToInt().coerceAtLeast(1)
}

/** A grid of panes filling the given box, the lowest [lit] ones on. */
private fun DrawScope.panes(x: Float, y: Float, w: Float, h: Float, cols: Int, rows: Int, lit: Int, on: Color, off: Color, gapX: Float, gapY: Float, glow: Boolean = false) {
    val pw = (w - gapX * (cols - 1)) / cols
    val ph = (h - gapY * (rows - 1)) / rows
    val r = CornerRadius(pw * 0.14f)
    for (i in 0 until cols * rows) {
        val at = Offset(x + (i % cols) * (pw + gapX), y + (rows - 1 - i / cols) * (ph + gapY))
        val isLit = i < lit
        if (isLit && glow) {
            val g = pw * 0.16f
            drawRoundRect(on.copy(alpha = 0.18f), at - Offset(g, g), Size(pw + 2 * g, ph + 2 * g), CornerRadius(pw * 0.26f))
        }
        drawRoundRect(if (isLit) on else off, at, Size(pw, ph), r)
    }
}

/**
 * A PC as the house it is in the list: its colour on the roof, the light over the door on while it answers, and
 * [cpuPct] of the windows lit (none when the load isn't known). Decorative; the card says all of it in words.
 */
@Composable
fun DeviceHouse(mark: PcMark, online: Boolean, cpuPct: Double?, modifier: Modifier = Modifier, width: Dp = 58.dp) {
    val hb = Hb.colors
    val roof = if (online) Color(mark.argb) else hb.idle
    Box(modifier.size(width, width * 1.16f)) {
        Canvas(Modifier.matchParentSize()) {
            val w = size.width
            val h = size.height
            val eaves = h * 0.45f
            // Chimney, walls, then the roof over both.
            drawRoundRect(roof.copy(alpha = 0.78f), Offset(w * 0.68f, h * 0.08f), Size(w * 0.12f, h * 0.25f), CornerRadius(w * 0.02f))
            drawRoundRect(Lit.Wall, Offset(w * 0.1f, h * 0.34f), Size(w * 0.8f, h * 0.66f), CornerRadius(w * 0.045f))
            val tip = Path().apply {
                moveTo(w * 0.45f, h * 0.035f)
                quadraticTo(w * 0.5f, 0f, w * 0.55f, h * 0.035f)
                lineTo(w * 0.985f, eaves - h * 0.055f)
                quadraticTo(w * 1.01f, eaves, w * 0.95f, eaves)
                lineTo(w * 0.05f, eaves)
                quadraticTo(w * -0.01f, eaves, w * 0.015f, eaves - h * 0.055f)
                close()
            }
            drawPath(tip, roof)
            val lit = if (online && cpuPct != null) litPanes(cpuPct, 15) else 0
            panes(w * 0.17f, h * 0.505f, w * 0.66f, h * 0.27f, 5, 3, lit, hb.load(cpuPct ?: 0.0), Lit.Dark, w * 0.035f, h * 0.028f)
            // The door, and the light that says somebody is home.
            drawRoundRect(if (online) hb.lamp else Lit.Dark, Offset(w * 0.415f, h * 0.835f), Size(w * 0.17f, h * 0.165f), CornerRadius(w * 0.03f))
        }
        Text(
            mark.letter,
            style = HbType.display.copy(fontSize = (width.value * 0.235f).sp, letterSpacing = 0.sp),
            color = Color.White,
            maxLines = 1,
            modifier = Modifier.align(Alignment.TopCenter).padding(top = width * 0.165f),
        )
    }
}

/** A phone or tablet in the list: its charge as windows, 5 % each. Unlit while nothing is known. Decorative, like [DeviceHouse]. */
@Composable
fun DevicePhone(tablet: Boolean, batteryPct: Int?, modifier: Modifier = Modifier, height: Dp = 64.dp) {
    val hb = Hb.colors
    Canvas(modifier.size(height * if (tablet) 0.76f else 0.56f, height)) {
        val w = size.width
        val h = size.height
        val edge = h * 0.055f
        drawRoundRect(Lit.Wall, size = size, cornerRadius = CornerRadius(h * 0.13f))
        drawRoundRect(Lit.Dark, Offset(edge, edge), Size(w - 2 * edge, h - 2 * edge), CornerRadius(h * 0.085f))
        val pad = edge * 2.1f
        val lit = batteryPct?.let { litPanes(it.toDouble(), 20) } ?: 0
        val on = if (batteryPct != null && batteryPct <= 15) Lit.Hot else hb.lamp
        panes(pad, pad, w - 2 * pad, h - 2 * pad, 4, 5, lit, on, Lit.Wall.copy(alpha = 0.55f), w * 0.045f, h * 0.028f)
    }
}

/** A house with its lights still off: nothing paired yet, or a PC that doesn't answer. */
@Composable
fun EmptyHouse(modifier: Modifier = Modifier) {
    Image(
        // By the app's own theme, which a -night resource folder doesn't know about.
        painterResource(if (Hb.colors.dark) R.drawable.empty_house_night else R.drawable.empty_house_day),
        contentDescription = null,
        contentScale = ContentScale.FillWidth,
        modifier = modifier.fillMaxWidth(),
    )
}

/** One device in the list: its [figure], name, state line, [body] (load meters), then a quieter line of what it is. */
@Composable
fun DeviceRow(
    figure: @Composable () -> Unit,
    name: String,
    state: String,
    stateColor: Color,
    stateDot: Color,
    pulse: Boolean,
    meta: String,
    trailing: @Composable RowScope.() -> Unit,
    body: (@Composable ColumnScope.() -> Unit)? = null,
) {
    val hb = Hb.colors
    Row(Modifier.fillMaxWidth().padding(start = 14.dp, top = 6.dp, bottom = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.width(62.dp).padding(top = 8.dp), contentAlignment = Alignment.Center) { figure() }
        Column(Modifier.weight(1f).padding(start = 14.dp)) {
            // As tall as a menu button (48dp) whatever is at the end, so every device's name lines up.
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    name,
                    style = HbType.display.copy(fontSize = 20.sp),
                    color = hb.ink,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                trailing()
            }
            Column(Modifier.padding(end = 16.dp)) {
                Row(verticalAlignment = Alignment.Top) {
                    Led(stateDot, Modifier.padding(top = 1.dp, end = 4.dp), size = 8.dp, pulse = pulse)
                    Text(state, style = MaterialTheme.typography.titleSmall.copy(fontSize = 14.sp), color = stateColor, maxLines = 2)
                }
                if (body != null) {
                    Spacer(Modifier.height(9.dp))
                    body()
                }
                if (meta.isNotEmpty()) {
                    Text(meta, style = MaterialTheme.typography.bodySmall, color = hb.inkSoft, modifier = Modifier.padding(top = if (body != null) 9.dp else 3.dp))
                }
            }
        }
    }
}

/** True when the user turned animations off (Developer options / accessibility "Remove animations"). */
@Composable
fun rememberReduceMotion(): Boolean {
    val context = LocalContext.current
    return remember(context) {
        Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
    }
}

/** Status light; with [pulse] its halo breathes slowly while a live stream is flowing. */
@Composable
fun Led(color: Color, modifier: Modifier = Modifier, size: Dp = 10.dp, pulse: Boolean = false) {
    val still = rememberReduceMotion()
    val halo = if (pulse && !still) {
        val t = rememberInfiniteTransition(label = "led")
        val a by t.animateFloat(0.08f, 0.34f, infiniteRepeatable(tween(1100), RepeatMode.Reverse), label = "halo")
        a
    } else {
        0.16f
    }
    Canvas(modifier.size(size * 2)) {
        drawCircle(color.copy(alpha = halo), radius = size.toPx() * 0.92f)
        drawCircle(color, radius = size.toPx() / 2)
    }
}

// ── Windows as meters ────────────────────────────────────────────────────────────────────────

/**
 * The signature instrument: a strip of dark wall with a row of windows, [pct] of them lit. The light itself says
 * where trouble starts: orange from 75 %, red from 90 %. [calm]: a level that is good when high (a battery).
 */
@Composable
fun WindowMeter(
    pct: Double,
    modifier: Modifier = Modifier,
    windows: Int = 24,
    height: Dp = 16.dp,
    calm: Boolean = false,
    description: String? = null,
) {
    val hb = Hb.colors
    val on = if (calm) hb.lamp else hb.load(pct)
    val sem = if (description != null) Modifier.semantics { contentDescription = description } else Modifier
    Canvas(modifier.fillMaxWidth().height(height).then(sem)) {
        drawRoundRect(Lit.Strip, cornerRadius = CornerRadius(size.height * 0.3f))
        val pad = size.height * 0.2f
        val gap = (size.width / windows * 0.16f).coerceIn(1.dp.toPx(), 2.5.dp.toPx())
        panes(pad, pad, size.width - 2 * pad, size.height - 2 * pad, windows, 1, litPanes(pct, windows), on, Lit.StripPane, gap, 0f)
    }
}

/** The roof of a [Building]. */
enum class Roof { Gable, Flat }

/**
 * CPU or RAM as a building of [COLS] × [ROWS] windows, 2 % each, lit from the ground up, with the figure beside it.
 * Drawn on a [NightPanel].
 */
@Composable
fun Building(pct: Double, label: String, value: String, detail: String?, roof: Roof, roofColor: Color, modifier: Modifier = Modifier) {
    val hb = Hb.colors
    Row(
        modifier.semantics(mergeDescendants = true) { contentDescription = "$label $value" + (detail?.let { ", $it" } ?: "") },
        verticalAlignment = Alignment.Bottom,
    ) {
        Canvas(Modifier.size(66.dp, 138.dp)) {
            val over = 4.dp.toPx() // the eaves
            val top = 24.dp.toPx()
            val w = size.width - 2 * over
            val h = size.height - top
            drawRoundRect(Lit.Wall, Offset(over + w * 0.62f, 6.dp.toPx()), Size(w * 0.17f, top), CornerRadius(1.5.dp.toPx()))
            drawRect(Brush.horizontalGradient(listOf(Lit.WallLeft, Lit.Wall), over, over + w), Offset(over, top), Size(w, h))
            when (roof) {
                Roof.Gable -> drawPath(
                    Path().apply {
                        moveTo(0f, top + 1f)
                        lineTo(size.width / 2, 0f)
                        lineTo(size.width, top + 1f)
                        close()
                    },
                    roofColor,
                )
                Roof.Flat -> drawRoundRect(roofColor, Offset(over / 2, top - 6.dp.toPx()), Size(size.width - over, 7.dp.toPx()), CornerRadius(1.5.dp.toPx()))
            }
            val pad = w * 0.1f
            panes(over + pad, top + pad * 1.2f, w - 2 * pad, h - pad * 2.2f, COLS, ROWS, litPanes(pct, COLS * ROWS), hb.load(pct), Lit.Dark, w * 0.05f, h * 0.024f, glow = true)
        }
        Column(Modifier.padding(start = 10.dp, bottom = 9.dp)) {
            Text(label, style = HbType.label.copy(fontSize = 13.sp), color = hb.onWallSoft)
            Text(value, style = HbType.readout.copy(fontSize = 29.sp, letterSpacing = (-1.2).sp), color = hb.onWall, maxLines = 1, softWrap = false)
            if (detail != null) Text(detail, style = HbType.label.copy(fontSize = 11.5.sp, lineHeight = 15.sp), color = hb.onWallSoft, maxLines = 2)
        }
    }
}

private const val COLS = 5
private const val ROWS = 10

/** The last samples as a skyline: one roof a second, lit by its own load, the newest on the right. Drawn on a wall. */
@Composable
fun Skyline(values: List<Float>, modifier: Modifier = Modifier, capacity: Int = 60, height: Dp = 28.dp) {
    val hb = Hb.colors
    Canvas(modifier.fillMaxWidth().height(height)) {
        val step = size.width / capacity
        val gap = (step * 0.2f).coerceAtLeast(0.5f)
        val roof = 1.75.dp.toPx()
        drawLine(Lit.Wall, Offset(0f, size.height - 0.5f), Offset(size.width, size.height - 0.5f), strokeWidth = 1f)
        val offset = capacity - values.size
        values.forEachIndexed { i, v ->
            val h = ceil((v.coerceIn(0f, 100f) / 100f) * (size.height - roof)) + roof
            val at = Offset((offset + i) * step, size.height - h)
            drawRect(Lit.Wall, at, Size(step - gap, h))
            drawRect(hb.load(v.toDouble()), at, Size(step - gap, roof))
        }
    }
}

/**
 * Rolling line for unbounded values (bytes/s, ping ms): auto-scales to the window's peak (at least
 * [floor]) so the shape is readable even when the absolute number isn't. Filled area under a line.
 */
@Composable
fun RateTrace(
    values: List<Float>,
    color: Color,
    modifier: Modifier = Modifier,
    capacity: Int = 60,
    height: Dp = 30.dp,
    floor: Float = 1024f,
) {
    Canvas(modifier.fillMaxWidth().height(height)) {
        drawLine(Lit.Wall, Offset(0f, size.height - 0.5f), Offset(size.width, size.height - 0.5f), strokeWidth = 1f)
        if (values.size < 2) return@Canvas
        val peak = values.max().coerceAtLeast(floor) // below the floor (1 KB/s for rates) everything is "flat"
        val step = size.width / (capacity - 1)
        val x0 = (capacity - values.size) * step
        val line = Path()
        values.forEachIndexed { i, v ->
            val x = x0 + i * step
            val y = size.height - (v / peak) * (size.height - 2f) - 1f
            if (i == 0) line.moveTo(x, y) else line.lineTo(x, y)
        }
        val area = Path().apply {
            addPath(line)
            lineTo(x0 + (values.size - 1) * step, size.height)
            lineTo(x0, size.height)
            close()
        }
        drawPath(area, Brush.verticalGradient(listOf(color.copy(alpha = 0.34f), color.copy(alpha = 0.04f))))
        drawPath(line, color, style = Stroke(width = 1.8.dp.toPx()))
    }
}

/** Thin proportion bar (share of something), for per-app CPU/RAM. */
@Composable
fun ShareBar(fraction: Float, color: Color, modifier: Modifier = Modifier, height: Dp = 6.dp, track: Color = Hb.colors.field) {
    Canvas(modifier.height(height)) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(track, size = size, cornerRadius = r)
        val w = size.width * fraction.coerceIn(0f, 1f)
        if (w > 0f) drawRoundRect(color, size = Size(w.coerceAtLeast(size.height), size.height), cornerRadius = r)
    }
}

/** The one forward action on a screen: filled, full width, 56 dp tall. */
@Composable
fun PrimaryButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true) {
    val hb = Hb.colors
    Button(
        onClick = onClick,
        enabled = enabled,
        shape = RoundedCornerShape(16.dp),
        colors = ButtonDefaults.buttonColors(containerColor = hb.action, contentColor = hb.onAction),
        modifier = modifier.fillMaxWidth().heightIn(min = 56.dp),
    ) { Text(text, style = HbType.display.copy(fontSize = 17.sp)) }
}

/** Secondary command — outlined, 48 dp minimum. */
@Composable
fun QuietButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true) {
    val hb = Hb.colors
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        shape = KeyShape,
        colors = ButtonDefaults.outlinedButtonColors(contentColor = hb.ink),
        border = BorderStroke(1.5.dp, if (enabled) hb.idle else hb.hairline),
        modifier = modifier.fillMaxWidth().heightIn(min = 48.dp),
    ) { Text(text, style = HbType.label.copy(fontSize = 14.5.sp)) }
}
