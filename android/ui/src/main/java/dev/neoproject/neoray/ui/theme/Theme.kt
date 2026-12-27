package dev.neoproject.neoray.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.unit.LayoutDirection
import dev.neoproject.neoray.ui.R
import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

// Cool, quiet neutrals and one flat indigo accent. Dark is its night twin.
object Brand {
    val Accent = Color(0xFF5B5CF6)
    val AccentDeep = Color(0xFF4B3FD9)
    val AccentLight = Color(0xFF6E8BFF)
    val Warn = Color(0xFFA35205)
    val Bad = Color(0xFFC4314B)

    // The app icon's gradient (build/brand/make_icon.py): cyan -> indigo -> violet.
    val LogoCyan = Color(0xFF22D3EE)
    val LogoIndigo = Color(0xFF6366F1)
    val LogoViolet = Color(0xFFA855F7)

    /** The logo itself, nothing else: never behind text (white on its cyan end is 1.8:1). */
    val Logo = Brush.linearGradient(
        0f to LogoCyan, 0.52f to LogoIndigo, 1f to LogoViolet,
        start = androidx.compose.ui.geometry.Offset.Zero,
        end = androidx.compose.ui.geometry.Offset(Float.POSITIVE_INFINITY, Float.POSITIVE_INFINITY),
    )
}

/** Colours Material 3 has no slot for. */
@Immutable
data class NeoColors(
    /** The page, and the opaque cards on it. */
    val canvas: Color,
    val card: Color,
    val tile: Color,
    val soft: Color,
    val line: Color,
    val muted: Color,
    val faint: Color,
    val accentSoft: Color,
    /** Accent text on accentSoft: #5B5CF6 there is only 4.1:1. */
    val accentInk: Color,
    /** Passed checks and working things: the accent, as in the Windows app. */
    val good: Color,
    val goodSoft: Color,
    val warn: Color,
    val warnSoft: Color,
    val bad: Color,
    val badSoft: Color,
    val ink: Color,
    val onInk: Color,
    /** On [ink]: quieter text, a control's fill, and the accent. */
    val onInkMuted: Color,
    val inkSoft: Color,
    val accentOnInk: Color,
    val isDark: Boolean,
)

// The Windows app's tokens (Styles/Tokens.axaml): warm neutrals, black (white in dark) for what is
// active, and indigo as the only accent. What works is indigo too; orange and red are for trouble.
private val LightNeo = NeoColors(
    canvas = Color(0xFFEFECE6), card = Color.White, tile = Color(0xFFE5E1DA), soft = Color(0xFFF5F3EF), line = Color(0xFFE2DED7),
    muted = Color(0xFF6B665E), faint = Color(0xFF847F76), accentSoft = Color(0xFFE9E9FF), accentInk = Color(0xFF3D3EC9),
    good = Brand.Accent, goodSoft = Color(0xFFE9E9FF),
    warn = Brand.Warn, warnSoft = Color(0xFFFFF1DE), bad = Brand.Bad, badSoft = Color(0xFFFDECEF),
    ink = Color(0xFF121212), onInk = Color.White, onInkMuted = Color(0xFFB8B4AC), inkSoft = Color(0xFF2A2A2A), accentOnInk = Color(0xFFA5A6FC),
    isDark = false,
)

private val DarkNeo = NeoColors(
    canvas = Color(0xFF111111), card = Color(0xFF1B1B1B), tile = Color(0xFF2A2A2A), soft = Color(0xFF242424), line = Color(0xFF2E2E2E),
    muted = Color(0xFF9C978E), faint = Color(0xFF87827A), accentSoft = Color(0xFF26274D), accentInk = Color(0xFFC4C5FF),
    good = Color(0xFF8384FF), goodSoft = Color(0xFF26274D),
    warn = Color(0xFFF0A859), warnSoft = Color(0xFF3A2A17), bad = Color(0xFFFF6B7F), badSoft = Color(0xFF3A1D22),
    ink = Color(0xFFF2F0EC), onInk = Color(0xFF121212), onInkMuted = Color(0xFF5E5A54), inkSoft = Color(0xFFDAD6CF), accentOnInk = Color(0xFF4C4DEB),
    isDark = true,
)

private fun schemeOf(c: NeoColors, base: ColorScheme, accent: Color) = base.copy(
    primary = accent, onPrimary = Color.White, primaryContainer = c.accentSoft, onPrimaryContainer = c.accentInk,
    secondary = c.ink, onSecondary = c.onInk, secondaryContainer = c.tile, onSecondaryContainer = c.ink,
    background = c.canvas, onBackground = c.ink, surface = c.canvas, onSurface = c.ink,
    surfaceVariant = c.tile, onSurfaceVariant = c.muted, surfaceTint = Color.Transparent,
    surfaceContainerLowest = c.card, surfaceContainerLow = c.card, surfaceContainer = c.card,
    surfaceContainerHigh = c.card, surfaceContainerHighest = c.tile,
    outline = c.line, outlineVariant = c.line,
    error = c.bad, onError = if (c.isDark) Color(0xFF3D0010) else Color.White, errorContainer = c.badSoft, onErrorContainer = c.bad,
    inverseSurface = c.ink, inverseOnSurface = c.onInk, inversePrimary = c.accentOnInk,
    scrim = Color.Black,
)

private val LightScheme = schemeOf(LightNeo, lightColorScheme(), Brand.Accent)
private val DarkScheme = schemeOf(DarkNeo, darkColorScheme(), Color(0xFF7172FF))

// Android's own typeface (Roboto / Google Sans on Pixels) with the Windows scale: tight, confident headings.
// Persian uses Vazir (bundled); Russian and Chinese use the system fonts, which cover them.
private val Vazir = FontFamily(
    Font(R.font.vazir_regular, FontWeight.Normal),
    Font(R.font.vazir_medium, FontWeight.Medium),
    Font(R.font.vazir_bold, FontWeight.SemiBold),
    Font(R.font.vazir_bold, FontWeight.Bold),
)

private fun neoTypography(Sans: FontFamily) = Typography(
    displayLarge = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 52.sp, lineHeight = 56.sp, letterSpacing = (-1.5).sp),
    displayMedium = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 40.sp, lineHeight = 46.sp, letterSpacing = (-1).sp),
    displaySmall = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 32.sp, lineHeight = 38.sp, letterSpacing = (-0.8).sp),
    headlineLarge = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 30.sp, lineHeight = 36.sp, letterSpacing = (-0.6).sp),
    headlineMedium = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 26.sp, lineHeight = 32.sp, letterSpacing = (-0.4).sp),
    headlineSmall = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 22.sp, lineHeight = 28.sp, letterSpacing = (-0.3).sp),
    titleLarge = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 20.sp, lineHeight = 26.sp, letterSpacing = (-0.2).sp),
    titleMedium = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 16.sp, lineHeight = 22.sp),
    titleSmall = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, lineHeight = 20.sp),
    bodyLarge = TextStyle(fontFamily = Sans, fontWeight = FontWeight.Normal, fontSize = 16.sp, lineHeight = 23.sp),
    bodyMedium = TextStyle(fontFamily = Sans, fontWeight = FontWeight.Normal, fontSize = 14.sp, lineHeight = 20.sp),
    bodySmall = TextStyle(fontFamily = Sans, fontWeight = FontWeight.Normal, fontSize = 12.sp, lineHeight = 16.sp),
    labelLarge = TextStyle(fontFamily = Sans, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, lineHeight = 20.sp),
    labelMedium = TextStyle(fontFamily = Sans, fontWeight = FontWeight.Medium, fontSize = 12.sp, lineHeight = 16.sp, letterSpacing = 0.2.sp),
    labelSmall = TextStyle(fontFamily = Sans, fontWeight = FontWeight.Medium, fontSize = 11.sp, lineHeight = 14.sp, letterSpacing = 0.4.sp),
)

private val NeoShapes = Shapes(
    extraSmall = RoundedCornerShape(14.dp),
    small = RoundedCornerShape(14.dp),
    medium = RoundedCornerShape(20.dp),
    large = RoundedCornerShape(28.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

val LocalNeoColors = staticCompositionLocalOf { LightNeo }

@Composable
fun NeorayTheme(dark: Boolean = isSystemInDarkTheme(), content: @Composable () -> Unit) {
    CompositionLocalProvider(LocalNeoColors provides if (dark) DarkNeo else LightNeo) {
        val scheme = if (dark) DarkScheme else LightScheme
        val typography = remember(Lang.code) { neoTypography(if (Lang.isRtl) Vazir else FontFamily.Default) }
        val direction = if (Lang.isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
        MaterialTheme(colorScheme = scheme, typography = typography, shapes = NeoShapes) {
            // Pages sit on a plain background, not on a Surface: give text and icons the
            // background's ink, or they fall back to black in dark mode.
            CompositionLocalProvider(
                androidx.compose.material3.LocalContentColor provides scheme.onBackground,
                LocalLayoutDirection provides direction,
                content = content,
            )
        }
    }
}

/** Shorthand: `Neo.colors.muted`. */
object Neo {
    val colors: NeoColors @Composable get() = LocalNeoColors.current
}
