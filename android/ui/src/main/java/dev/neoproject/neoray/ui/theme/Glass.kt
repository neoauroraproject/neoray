package dev.neoproject.neoray.ui.theme

import android.graphics.Bitmap
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.ImageShader
import androidx.compose.ui.graphics.ShaderBrush
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.unit.dp

// The look: a softly lit gradient with film grain behind everything, and frosted, translucent
// cards on top of it with a bright rim where the light hits. Same palette, more depth.

/** A tile of random light and dark specks; repeated over a surface it reads as film grain. */
private fun grainTile(dark: Boolean): ImageBitmap {
    val size = 180
    val rnd = java.util.Random(0x6E30L)
    val px = IntArray(size * size) {
        if (rnd.nextBoolean()) {
            val a = rnd.nextInt(if (dark) 22 else 16)
            (a shl 24) // black speck
        } else {
            val a = rnd.nextInt(if (dark) 20 else 34)
            (a shl 24) or 0xFFFFFF // white speck
        }
    }
    return Bitmap.createBitmap(px, size, size, Bitmap.Config.ARGB_8888).asImageBitmap()
}

private val grainCache = HashMap<Boolean, ShaderBrush>()

private fun grain(dark: Boolean): ShaderBrush =
    grainCache.getOrPut(dark) { ShaderBrush(ImageShader(grainTile(dark), TileMode.Repeated, TileMode.Repeated)) }

/**
 * The page background: warm (or night) gradient, three soft glows and grain. [glow] (0..1)
 * brightens the indigo light: the app is protected.
 */
@Composable
fun Backdrop(modifier: Modifier = Modifier, glow: Float = 0f) {
    val dark = Neo.colors.isDark
    val g by animateFloatAsState(glow, tween(1400), label = "glow")
    val brush = remember(dark) { grain(dark) }
    Canvas(modifier.fillMaxSize()) {
        val w = size.width
        val h = size.height
        drawRect(
            Brush.verticalGradient(
                if (dark) listOf(Color(0xFF121218), Color(0xFF0B0B0E), Color(0xFF09090B))
                else listOf(Color(0xFFF5F3EE), Color(0xFFEFECE6), Color(0xFFE8E4DC)),
            ),
        )
        fun blob(color: Color, cx: Float, cy: Float, r: Float) = drawCircle(
            Brush.radialGradient(listOf(color, color.copy(alpha = color.alpha * 0.45f), Color.Transparent), Offset(cx, cy), r),
            radius = r, center = Offset(cx, cy),
        )
        // The logo's colours as light: cyan and indigo above, violet low, the warm canvas between.
        blob(Brand.LogoCyan.copy(alpha = (if (dark) 0.13f else 0.15f) + 0.08f * g), w * 0.0f, h * 0.0f, w * 0.78f)
        blob(Brand.LogoIndigo.copy(alpha = (if (dark) 0.22f else 0.15f) + 0.14f * g), w * 0.34f, h * 0.07f, w * 0.95f)
        blob((if (dark) Brand.LogoViolet else Color(0xFFF1C8AA)).copy(alpha = if (dark) 0.12f else 0.30f), w * 1.05f, h * 0.30f, w * 0.75f)
        blob(Brand.LogoViolet.copy(alpha = (if (dark) 0.12f else 0.09f) + 0.08f * g), w * 0.50f, h * 1.02f, w * 1.05f)
        drawRect(brush)
    }
}

/**
 * Frosted glass: a translucent fill, a sheen from the top, and a rim that is bright above and
 * fades below. [strong] is for things that float over content (the tab bar, sheets).
 */
fun Modifier.glass(shape: Shape, strong: Boolean = false, tint: Color = Color.Unspecified): Modifier = composed {
    val dark = Neo.colors.isDark
    val fill = when {
        tint != Color.Unspecified -> tint
        dark -> Color.White.copy(alpha = if (strong) 0.10f else 0.055f)
        else -> Color.White.copy(alpha = if (strong) 0.93f else 0.58f)
    }
    val base = if (strong && dark) Color(0xFF141419).copy(alpha = 0.985f) else Color.Transparent
    val sheen = Brush.verticalGradient(
        0f to Color.White.copy(alpha = if (dark) 0.07f else 0.40f),
        0.45f to Color.Transparent,
    )
    val rim = Brush.verticalGradient(
        listOf(
            Color.White.copy(alpha = if (dark) 0.20f else 1f),
            if (dark) Color.White.copy(alpha = 0.04f) else Color.Black.copy(alpha = 0.05f),
        ),
    )
    // Floating glass lifts off the page with a soft shadow; flat cards keep only their rim.
    (if (strong) this.shadow(18.dp, shape, ambientColor = Color.Black.copy(alpha = 0.06f), spotColor = Color.Black.copy(alpha = if (dark) 0.5f else 0.14f)) else this)
        .clip(shape)
        .background(base)
        .background(fill)
        .background(sheen)
        .border(1.dp, rim, shape)
}

/** The tint of something selected or active on glass: indigo light through the frost. */
val NeoColors.glassAccent: Color get() = if (isDark) Color(0xFF5B5CF6).copy(alpha = 0.22f) else Color(0xFFE6E6FF).copy(alpha = 0.92f)
