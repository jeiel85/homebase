package io.github.jeiel85.homebase.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineBreak
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.jeiel85.homebase.R

/*
 * The lit house (guide/DESIGN.md), shared with the PC tray (src/LocalOpsBot.Tray/Themes/HomebaseTheme.xaml)
 * and the website: one device is one house, and the windows with their lights on are its load. The light
 * theme is day, the dark one night. A wall is dark in both, so the lights always show.
 */

/** Colours that mean the same in both themes: walls and the lights in them. */
object Lit {
    /** The night the instrument panel stands in, top to bottom. */
    val NightTop = Color(0xFF0C2A31)
    val NightBottom = Color(0xFF123D3E)

    /** A building's wall and a pane with its light off. */
    val Wall = Color(0xFF1F5553)
    val WallLeft = Color(0xFF286462)
    val Dark = Color(0xFF0D2B2D)

    /** The strip a [WindowMeter]'s panes are cut in, and a pane there with its light off. */
    val Strip = Color(0xFF0B2A2E)
    val StripPane = Color(0xFF285653)

    /** Lights: as usual, from 75 %, from 90 %. */
    val Lamp = Color(0xFFFFC531)
    val Warm = Color(0xFFFF9A3D)
    val Hot = Color(0xFFFF5A52)

    /** Data coming in, on a wall. */
    val Sky = Color(0xFF6CC5EE)
    val Online = Color(0xFF5AD6A0)
}

/**
 * Role colours. `wall*` is the night panel; it stays dark in both modes (as in the tray), so
 * anything drawn on it uses the `onWall*` roles regardless of the system theme.
 */
@Immutable
data class HbColors(
    val dark: Boolean,
    /** The top of a screen, behind the clock; it runs out into [background]. */
    val sky: Color,
    val background: Color,
    val plate: Color,
    /** A quiet field on a plate or on the background: an unselected choice, a count. */
    val field: Color,
    val ink: Color,
    val inkSoft: Color,
    val hairline: Color,
    val wall: Color,
    val wallRaised: Color,
    val onWall: Color,
    val onWallSoft: Color,
    /** A light that is on. For walls and fills; as text on a plate use [caution]. */
    val lamp: Color,
    val online: Color,
    val offline: Color,
    /** Nothing wrong, just nothing live (a phone between two reports). */
    val idle: Color,
    /** Something waits for the user, as text on a plate. */
    val caution: Color,
    val action: Color,
    val onAction: Color,
    val danger: Color,
)

private val Day = HbColors(
    dark = false,
    sky = Color(0xFFCFE3E9),
    background = Color(0xFFE9F0EF),
    plate = Color(0xFFFFFFFF),
    field = Color(0xFFE2ECEA),
    ink = Color(0xFF0E2B2C),
    inkSoft = Color(0xFF45605D), // 6.8:1 on white
    hairline = Color(0xFFD3DFDD),
    wall = Color(0xFF0F3338),
    wallRaised = Color(0xFF17434A),
    onWall = Color(0xFFEAF3F1),
    onWallSoft = Color(0xFFA3BFBB), // 7:1 on the wall
    lamp = Lit.Lamp,
    online = Color(0xFF14784F),
    offline = Color(0xFFC22F34),
    idle = Color(0xFF7E918F),
    caution = Color(0xFFA85400), // 5.4:1 on white
    action = Color(0xFF0F4A45),
    onAction = Color(0xFFFFFFFF),
    danger = Color(0xFFC22F34),
)

private val Night = HbColors(
    dark = true,
    sky = Color(0xFF06161B),
    background = Color(0xFF0A1F24),
    plate = Color(0xFF12323A),
    field = Color(0xFF1C424A),
    ink = Color(0xFFEAF3F1),
    inkSoft = Color(0xFFA3BFBB), // 6.9:1 on a plate
    hairline = Color(0xFF25474E),
    wall = Color(0xFF0F3338),
    wallRaised = Color(0xFF17434A),
    onWall = Color(0xFFEAF3F1),
    onWallSoft = Color(0xFFA3BFBB),
    lamp = Lit.Lamp,
    online = Lit.Online,
    offline = Color(0xFFFF7A73),
    idle = Color(0xFF6F8E8B),
    caution = Color(0xFFFFB05C),
    action = Lit.Lamp,
    onAction = Color(0xFF1B1400), // 11:1
    danger = Color(0xFFFF8A84),
)

val LocalHb = staticCompositionLocalOf { Day }

/** Shorthand: `Hb.colors.plate`. */
object Hb {
    val colors: HbColors
        @Composable get() = LocalHb.current
}

/** SUITE (OFL 1.1, assets/licenses): one face for names, figures and text, the same as the tray's and the website's. */
private val Suite = FontFamily(
    Font(R.font.suite_medium, FontWeight.Medium),
    Font(R.font.suite_bold, FontWeight.Bold),
    Font(R.font.suite_extrabold, FontWeight.ExtraBold),
)

/** Display and readout styles. */
object HbType {
    /** Names and titles. */
    val display = TextStyle(fontFamily = Suite, fontWeight = FontWeight.ExtraBold, letterSpacing = (-0.4).sp)

    /** Small labels ("CPU", "핑"). No tracking — it breaks up Hangul. */
    val label = TextStyle(fontFamily = Suite, fontWeight = FontWeight.Bold, fontSize = 12.sp, letterSpacing = 0.sp)

    /** Figures — tabular (fixed-width) digits so values don't jitter every second. */
    val readout = TextStyle(fontFamily = Suite, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.sp, fontFeatureSettings = "tnum")
}

/** The light by load: lamp yellow by default, orange from 75 %, red from 90 % (same thresholds as the tray). */
fun HbColors.load(pct: Double): Color = when {
    pct >= 90 -> Lit.Hot
    pct >= 75 -> Lit.Warm
    else -> lamp
}

/**
 * Body text breaks between words (phrase-based breaking, where the platform supports it for
 * Korean) instead of mid-word, which reads badly on narrow screens.
 */
private val suiteTypography: Typography = Typography().let { t ->
    val lb = LineBreak.Paragraph.copy(wordBreak = LineBreak.WordBreak.Phrase)
    fun TextStyle.suite(weight: FontWeight = FontWeight.Medium) = copy(fontFamily = Suite, fontWeight = weight, letterSpacing = 0.sp, lineBreak = lb)
    t.copy(
        headlineSmall = t.headlineSmall.suite(FontWeight.ExtraBold),
        titleLarge = t.titleLarge.suite(FontWeight.ExtraBold),
        titleMedium = t.titleMedium.suite(FontWeight.ExtraBold),
        titleSmall = t.titleSmall.suite(FontWeight.Bold).copy(fontSize = 15.sp),
        bodyLarge = t.bodyLarge.suite(),
        bodyMedium = t.bodyMedium.suite(),
        bodySmall = t.bodySmall.suite().copy(fontSize = 12.5.sp, lineHeight = 17.sp),
        labelLarge = t.labelLarge.suite(FontWeight.Bold),
        labelMedium = t.labelMedium.suite(FontWeight.Bold),
        labelSmall = t.labelSmall.suite(FontWeight.Bold),
    )
}

private val shapes = Shapes(
    extraSmall = RoundedCornerShape(12.dp), // menus, text fields
    small = RoundedCornerShape(12.dp),
    medium = RoundedCornerShape(16.dp),
    large = RoundedCornerShape(20.dp),
    extraLarge = RoundedCornerShape(26.dp), // dialogs, sheets
)

@Composable
fun HomebaseTheme(dark: Boolean = isSystemInDarkTheme(), content: @Composable () -> Unit) {
    val hb = if (dark) Night else Day
    // Material components (dialogs, text fields, switches) follow the same roles.
    val scheme = (if (hb.dark) darkColorScheme() else lightColorScheme()).copy(
        primary = hb.action, onPrimary = hb.onAction,
        primaryContainer = hb.field, onPrimaryContainer = hb.ink,
        secondary = hb.action, onSecondary = hb.onAction,
        secondaryContainer = hb.field, onSecondaryContainer = hb.ink,
        tertiary = hb.action, onTertiary = hb.onAction,
        background = hb.background, onBackground = hb.ink,
        surface = hb.plate, onSurface = hb.ink, surfaceTint = hb.plate,
        surfaceVariant = hb.field, onSurfaceVariant = hb.inkSoft,
        surfaceContainerLowest = hb.plate, surfaceContainerLow = hb.plate, surfaceContainer = hb.plate,
        surfaceContainerHigh = hb.plate, surfaceContainerHighest = hb.field,
        outline = hb.inkSoft, outlineVariant = hb.hairline,
        error = hb.danger, onError = if (hb.dark) hb.onAction else Color.White,
    )
    CompositionLocalProvider(LocalHb provides hb) {
        MaterialTheme(colorScheme = scheme, typography = suiteTypography, shapes = shapes, content = content)
    }
}
