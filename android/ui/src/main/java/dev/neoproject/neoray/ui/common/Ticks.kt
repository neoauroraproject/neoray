package dev.neoproject.neoray.ui.common

import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.theme.Neo
import kotlin.math.cos
import kotlin.math.sin

// Neoray's own mark: whatever is measured (time connected, data left, the Safeguard score) is a
// run of fine ticks that light up in the accent.

/** An unlit tick. */
@Composable
fun tickRest(): Color = Neo.colors.muted.copy(alpha = 0.26f)

/** One tick of a round scale, [degrees] clockwise from the top, from [inner] to [outer] pixels off the centre. */
fun DrawScope.tick(degrees: Float, inner: Float, outer: Float, color: Color, width: Float) {
    val a = Math.toRadians(degrees - 90.0)
    val dir = Offset(cos(a).toFloat(), sin(a).toFloat())
    drawLine(color, center + dir * inner, center + dir * outer, width, StrokeCap.Round)
}

/** Fills from nothing the first time it shows, then follows [fraction]. */
@Composable
private fun filled(fraction: Float): Float {
    var shown by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) { shown = true }
    val f by animateFloatAsState(if (shown) fraction.coerceIn(0f, 1f) else 0f, tween(900, easing = FastOutSlowInEasing), label = "ticks")
    return f
}

/** A straight scale, filled from the reading side. Anything above zero lights at least one tick. */
@Composable
fun TickBar(fraction: Float, color: Color, modifier: Modifier = Modifier) {
    val f = filled(fraction)
    val rest = tickRest()
    Canvas(modifier) {
        val w = 3.dp.toPx()
        val n = ((size.width + 4.dp.toPx()) / 7.dp.toPx()).toInt().coerceAtLeast(2)
        val step = (size.width - w) / (n - 1)
        val lit = if (f <= 0f) 0f else (f * n).coerceAtLeast(1f)
        repeat(n) { i ->
            val along = w / 2 + i * step
            val x = if (layoutDirection == LayoutDirection.Rtl) size.width - along else along
            drawLine(lerp(rest, color, (lit - i).coerceIn(0f, 1f)), Offset(x, w / 2), Offset(x, size.height - w / 2), w, StrokeCap.Round)
        }
    }
}

/** A round scale open at the bottom, with [content] inside. */
@Composable
fun TickGauge(fraction: Float, color: Color, size: Dp, content: @Composable () -> Unit) {
    val f = filled(fraction)
    val rest = tickRest()
    Box(Modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.size(size)) {
            val n = 49
            val outer = this.size.minDimension / 2 - 2.dp.toPx()
            repeat(n) { i ->
                tick(-135f + 270f * i / (n - 1), outer - 13.dp.toPx(), outer, lerp(rest, color, (f * n - i).coerceIn(0f, 1f)), 3.dp.toPx())
            }
        }
        content()
    }
}
