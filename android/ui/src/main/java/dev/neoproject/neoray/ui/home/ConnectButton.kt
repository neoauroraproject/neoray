package dev.neoproject.neoray.ui.home

import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.keyframes
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.draw.scale
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.common.PressScale
import dev.neoproject.neoray.ui.common.PressSpec
import dev.neoproject.neoray.ui.theme.Brand
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import kotlin.math.roundToInt

/**
 * The one button. Off: a calm white disc. Connecting: a comet circles it and it breathes.
 * Connected: the logo's cyan-to-violet disc with its sparkle, a glow and rings rippling outward.
 * Error: red ring, a shake.
 */
@Composable
fun ConnectButton(state: ConnState, onClick: () -> Unit, modifier: Modifier = Modifier, size: Dp = 176.dp) {
    val haptics = LocalHapticFeedback.current
    val c = Neo.colors
    val on = state == ConnState.On
    val busy = state == ConnState.Connecting
    val error = state == ConnState.Error

    // Haptic tick when the tunnel comes up or fails (the press itself has its own).
    LaunchedEffect(state) {
        if (state == ConnState.On || state == ConnState.Error) haptics.performHapticFeedback(HapticFeedbackType.LongPress)
    }

    val fill by animateFloatAsState(if (on || busy) 1f else 0f, tween(600, easing = FastOutSlowInEasing), label = "fill")
    val iconTint by animateColorAsState(if (on || busy) Color.White else MaterialTheme.colorScheme.onSurface, tween(500), label = "icon")
    val ringColor by animateColorAsState(
        when {
            error -> c.bad
            on || busy -> MaterialTheme.colorScheme.primary
            else -> c.line
        }, tween(500), label = "ring",
    )
    val elevation by animateDpAsState(if (on) 28.dp else if (busy) 18.dp else 10.dp, tween(600), label = "elev")

    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val pressScale by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")
    val logo by animateFloatAsState(if (on) 1f else 0f, tween(700, easing = FastOutSlowInEasing), label = "logo")

    val infinite = rememberInfiniteTransition(label = "orb")
    val spin by infinite.animateFloat(0f, 360f, infiniteRepeatable(tween(1400, easing = LinearEasing)), label = "spin")
    val breathe by infinite.animateFloat(0.965f, 1f, infiniteRepeatable(tween(900, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "breathe")
    val ripple by infinite.animateFloat(0f, 1f, infiniteRepeatable(tween(2600, easing = LinearEasing)), label = "ripple")

    // A short horizontal shake when a connect fails.
    val shake = remember { Animatable(0f) }
    LaunchedEffect(error) {
        if (error) shake.animateTo(0f, keyframes {
            durationMillis = 420
            -14f at 60; 12f at 130; -8f at 200; 5f at 270; -2f at 340; 0f at 420
        })
    }

    val accent = MaterialTheme.colorScheme.primary
    val outer = size * 1.42f

    Box(
        modifier
            .size(outer)
            .offset { IntOffset(shake.value.roundToInt(), 0) },
        contentAlignment = Alignment.Center,
    ) {
        // Glow and ripples behind the disc.
        Canvas(Modifier.fillMaxSize()) {
            val center = Offset(this.size.width / 2, this.size.height / 2)
            val r = size.toPx() / 2
            if (fill > 0f) {
                drawCircle(
                    Brush.radialGradient(
                        listOf(accent.copy(alpha = 0.30f * fill), accent.copy(alpha = 0.10f * fill), Color.Transparent),
                        center = center, radius = r * 1.5f,
                    ),
                    radius = r * 1.5f, center = center,
                )
            }
            if (on) {
                for (i in 0 until 3) {
                    val p = (ripple + i / 3f) % 1f
                    drawCircle(
                        color = accent.copy(alpha = 0.32f * (1f - p)),
                        radius = r * (1.02f + 0.46f * p),
                        center = center,
                        style = Stroke(width = (2.5f - 1.5f * p).dp.toPx()),
                    )
                }
            }
        }

        // The track ring around the disc, and the comet while connecting.
        Canvas(Modifier.size(size + 22.dp)) {
            val stroke = 3.dp.toPx()
            val inset = stroke / 2
            val arcSize = Size(this.size.width - stroke, this.size.height - stroke)
            drawCircle(ringColor.copy(alpha = if (on) 0.35f else 1f), style = Stroke(stroke))
            if (busy) {
                rotate(spin) {
                    drawArc(
                        brush = Brush.sweepGradient(listOf(Color.Transparent, accent.copy(alpha = 0.2f), accent, Color.White)),
                        startAngle = 0f, sweepAngle = 300f, useCenter = false,
                        topLeft = Offset(inset, inset), size = arcSize,
                        style = Stroke(stroke * 1.6f, cap = StrokeCap.Round),
                    )
                }
            }
        }

        // The disc.
        Box(
            Modifier
                .size(size)
                .scale(pressScale * if (busy) breathe else 1f)
                .shadow(elevation, CircleShape, ambientColor = if (on || busy) accent else Color.Black, spotColor = if (on || busy) accent else Color.Black)
                .clip(CircleShape)
                .background(MaterialTheme.colorScheme.surfaceContainer)
                .semantics { contentDescription = Lang.t(if (on || busy) "Disconnect" else "Connect") }
                .clickable(interaction, indication = null, role = Role.Button) {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onClick()
                },
            contentAlignment = Alignment.Center,
        ) {
            Box(Modifier.fillMaxSize().graphicsLayer { alpha = fill }.background(Brand.Beam))
            Box(Modifier.fillMaxSize().graphicsLayer { alpha = logo }.background(Brand.Logo))
            // A soft highlight on top: reads as a lit, slightly domed surface.
            Box(
                Modifier.fillMaxSize().background(
                    Brush.verticalGradient(listOf(Color.White.copy(alpha = 0.18f * fill), Color.Transparent)),
                ),
            )
            Icon(NeoIcons.Power, null, Modifier.size(size * 0.3f), tint = iconTint)
            // The logo's sparkle, as on the Windows orb, once the tunnel is up.
            Icon(
                NeoIcons.Sparkle, null,
                Modifier
                    .offset(x = size * 0.17f, y = -size * 0.17f)
                    .size(size * 0.1f)
                    .graphicsLayer { scaleX = logo; scaleY = logo; alpha = logo },
                tint = Color.White,
            )
        }
    }
}
