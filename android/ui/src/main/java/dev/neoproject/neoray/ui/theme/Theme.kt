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

// The Windows palette (Tokens.axaml): warm neutrals, one indigo accent. Dark is its night twin.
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

    /** The logo itself, glows and gauges: never behind text (white on its cyan end is 1.8:1). */
    val Logo = Brush.linearGradient(
        0f to LogoCyan, 0.52f to LogoIndigo, 1f to LogoViolet,
        start = androidx.compose.ui.geometry.Offset.Zero,
        end = androidx.compose.ui.geometry.Offset(Float.POSITIVE_INFINITY, Float.POSITIVE_INFINITY),
    )

    /**
     * Filled buttons: the logo's blue -> indigo -> violet, each stop dark enough for white text
     * (measured 4.88, 4.88 and 4.99 to 1).
     */
    val Beam = Brush.linearGradient(listOf(Color(0xFF3366F0), Accent, Color(0xFF8B45F0)))
}

/** Colours Material 3 has no slot for. */
@Immutable
data class NeoColors(
    val canvas: Color,
    val tile: Color,
    val soft: Color,
    val line: Color,
    val muted: Color,
    val faint: Color,
    val accentSoft: Color,
    /** Accent text on accentSoft or glass: #5B5CF6 there is only 4.1:1. */
    val accentInk: Color,
    /** Passed checks and working things: a green apart from the indigo accent. */
    val good: Color,
    val goodSoft: Color,
    val warn: Color,
    val warnSoft: Color,
    val bad: Color,
    val badSoft: Color,
    val ink: Color,
    val onInk: Color,
    val isDark: Boolean,
)

private val LightNeo = NeoColors(
    canvas = Color(0xFFEFECE6), tile = Color(0xFFE5E1DA), soft = Color(0xFFF5F3EF), line = Color(0xFFE2DED7),
    muted = Color(0xFF6B665E), faint = Color(0xFF736E66), accentSoft = Color(0xFFE9E9FF), accentInk = Color(0xFF3D3EC9),
    good = Color(0xFF13795B), goodSoft = Color(0xFFE3F3EA),
    warn = Brand.Warn, warnSoft = Color(0xFFFFF1DE), bad = Brand.Bad, badSoft = Color(0xFFFDECEF),
    ink = Color(0xFF121212), onInk = Color.White, isDark = false,
)

private val DarkNeo = NeoColors(
    canvas = Color(0xFF0E0E10), tile = Color(0xFF1F1F23), soft = Color(0xFF1A1A1E), line = Color(0xFF2A2A30),
    muted = Color(0xFFA09B93), faint = Color(0xFF8F8A83), accentSoft = Color(0xFF26264A), accentInk = Color(0xFFA5A6FC),
    good = Color(0xFF34D399), goodSoft = Color(0xFF123326), warn = Color(0xFFF0A24B), warnSoft = Color(0xFF3A2A16), bad = Color(0xFFFF6B83), badSoft = Color(0xFF3D1C24),
    ink = Color(0xFFF2F0EC), onInk = Color(0xFF121212), isDark = true,
)

private val LightScheme: ColorScheme = lightColorScheme(
    primary = Brand.Accent, onPrimary = Color.White,
    primaryContainer = Color(0xFFE9E9FF), onPrimaryContainer = Color(0xFF2A2B99),
    secondary = Color(0xFF121212), onSecondary = Color.White,
    secondaryContainer = Color(0xFFE5E1DA), onSecondaryContainer = Color(0xFF121212),
    background = Color(0xFFEFECE6), onBackground = Color(0xFF121212),
    surface = Color(0xFFEFECE6), onSurface = Color(0xFF121212),
    surfaceVariant = Color(0xFFE5E1DA), onSurfaceVariant = Color(0xFF6B665E),
    surfaceContainerLowest = Color.White, surfaceContainerLow = Color(0xFFF7F5F1),
    surfaceContainer = Color.White, surfaceContainerHigh = Color(0xFFF5F3EF), surfaceContainerHighest = Color(0xFFE5E1DA),
    outline = Color(0xFFCFCAC2), outlineVariant = Color(0xFFE2DED7),
    error = Brand.Bad, onError = Color.White, errorContainer = Color(0xFFFDECEF), onErrorContainer = Color(0xFF7A1528),
    inverseSurface = Color(0xFF121212), inverseOnSurface = Color.White, inversePrimary = Color(0xFFA5A6FC),
    scrim = Color(0xFF121212),
)

private val DarkScheme: ColorScheme = darkColorScheme(
    primary = Color(0xFF8C8DFF), onPrimary = Color(0xFF12124A),
    primaryContainer = Color(0xFF3D3EC9), onPrimaryContainer = Color(0xFFE9E9FF),
    secondary = Color(0xFFF2F0EC), onSecondary = Color(0xFF121212),
    secondaryContainer = Color(0xFF2A2A30), onSecondaryContainer = Color(0xFFF2F0EC),
    background = Color(0xFF0E0E10), onBackground = Color(0xFFF2F0EC),
    surface = Color(0xFF0E0E10), onSurface = Color(0xFFF2F0EC),
    surfaceVariant = Color(0xFF1F1F23), onSurfaceVariant = Color(0xFFA09B93),
    surfaceContainerLowest = Color(0xFF09090A), surfaceContainerLow = Color(0xFF141417),
    surfaceContainer = Color(0xFF17171A), surfaceContainerHigh = Color(0xFF1F1F23), surfaceContainerHighest = Color(0xFF2A2A30),
    outline = Color(0xFF4A4A52), outlineVariant = Color(0xFF2A2A30),
    error = Color(0xFFFF6B83), onError = Color(0xFF3D0010),
    inverseSurface = Color(0xFFF2F0EC), inverseOnSurface = Color(0xFF121212), inversePrimary = Brand.Accent,
    scrim = Color.Black,
)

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
    extraSmall = RoundedCornerShape(10.dp),
    small = RoundedCornerShape(14.dp),
    medium = RoundedCornerShape(20.dp),
    large = RoundedCornerShape(28.dp),
    extraLarge = RoundedCornerShape(32.dp),
)

val LocalNeoColors = staticCompositionLocalOf { LightNeo }

@Composable
fun NeorayTheme(dark: Boolean = isSystemInDarkTheme(), content: @Composable () -> Unit) {
    CompositionLocalProvider(LocalNeoColors provides if (dark) DarkNeo else LightNeo) {
        val scheme = if (dark) DarkScheme else LightScheme
        val typography = remember(Lang.code) { neoTypography(if (Lang.isRtl) Vazir else FontFamily.Default) }
        val direction = if (Lang.isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
        MaterialTheme(colorScheme = scheme, typography = typography, shapes = NeoShapes) {
            // Pages sit on the glass backdrop, not on a Surface: give text and icons the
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
