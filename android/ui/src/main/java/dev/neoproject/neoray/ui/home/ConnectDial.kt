package dev.neoproject.neoray.ui.home

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.keyframes
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.PressScale
import dev.neoproject.neoray.ui.common.PressSpec
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.common.tick
import dev.neoproject.neoray.ui.common.tickRest
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Connection
import dev.neoproject.neoray.ui.theme.MoreIcons
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.panel
import kotlinx.coroutines.delay
import kotlin.math.exp
import kotlin.math.min
import kotlin.math.roundToInt

private const val Ticks = 60

/**
 * The connection as a living clock: sixty ticks around a white disc. Off, they rest. Connecting, a
 * light runs around them. Connected, they fill once and then the light moves one tick a second,
 * with the time inside. Tapping it does what the round button below does.
 */
@Composable
fun ConnectDial(conn: Connection, onClick: () -> Unit, modifier: Modifier = Modifier, size: Dp = 264.dp) {
    val haptics = LocalHapticFeedback.current
    val c = Neo.colors
    val state = conn.state
    val on = state == ConnState.On
    val busy = state == ConnState.Connecting
    val error = state == ConnState.Error

    // Haptic tick when the tunnel comes up or fails (the press itself has its own).
    LaunchedEffect(state) {
        if (state == ConnState.On || state == ConnState.Error) haptics.performHapticFeedback(HapticFeedbackType.LongPress)
    }

    // Seconds connected; only runs while there is something to count.
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(on, conn.sinceMs) {
        while (on) {
            now = System.currentTimeMillis()
            delay(1000 - now % 1000)
        }
    }
    val seconds = if (on && conn.sinceMs > 0) ((now - conn.sinceMs) / 1000).coerceAtLeast(0) else 0L

    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val pressScale by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")

    // A short horizontal shake when a connect fails.
    val shake = remember { Animatable(0f) }
    LaunchedEffect(error) {
        if (error) shake.animateTo(0f, keyframes {
            durationMillis = 420
            -14f at 60; 12f at 130; -8f at 200; 5f at 270; -2f at 340; 0f at 420
        })
    }

    Box(
        modifier.size(size).offset { IntOffset(shake.value.roundToInt(), 0) }.scale(pressScale),
        contentAlignment = Alignment.Center,
    ) {
        if (busy) RunningTicks() else RestingTicks(seconds, on, error)

        Box(
            Modifier
                .fillMaxSize()
                .padding(size * 0.115f)
                .panel(CircleShape, raised = true)
                .semantics { contentDescription = Lang.t(if (on || busy) "Disconnect" else "Connect") }
                .clickable(interaction, indication = null, role = Role.Button) {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    onClick()
                },
            contentAlignment = Alignment.Center,
        ) {
            AnimatedContent(
                if (busy) conn.stage else state.name,
                transitionSpec = { (fadeIn(tween(220, 60)) + scaleIn(tween(260, 60), 0.92f)) togetherWith fadeOut(tween(120)) },
                contentAlignment = Alignment.Center, label = "dial",
            ) { shown ->
                when (shown) {
                    ConnState.On.name -> Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Text("Connected", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.primary)
                        Text(
                            clock(seconds),
                            style = MaterialTheme.typography.displayMedium.copy(
                                fontFeatureSettings = "tnum", fontWeight = FontWeight.Medium,
                                fontSize = if (seconds < 3600) 46.sp else 36.sp, lineHeight = 56.sp,
                            ),
                            color = c.ink, maxLines = 1, softWrap = false,
                        )
                    }
                    ConnState.Off.name -> Icon(NeoIcons.Power, null, Modifier.size(52.dp), tint = c.ink)
                    ConnState.Error.name -> Icon(MoreIcons.Alert, null, Modifier.size(48.dp), tint = c.bad)
                    else -> Text(
                        when (shown) { "tunnel" -> "Tunnel"; "verify" -> "Check"; "reconnect" -> "Reconnecting…"; else -> "Prepare" },
                        style = MaterialTheme.typography.titleLarge, color = c.muted,
                    )
                }
            }
        }
    }
}

/** 1:05, 12:40, 2:03:09: hours only once there are some. */
private fun clock(s: Long): String {
    val h = s / 3600
    val rest = "%02d:%02d".format(java.util.Locale.US, s / 60 % 60, s % 60)
    return if (h > 0) "$h:$rest" else rest
}

/** Draws the scale. [hand] is where the light is, in ticks; [glow] says how lit a tick is that many ticks behind it. */
@Composable
private fun Scale(hand: () -> Float, rest: Color, glow: (index: Int, behind: Float) -> Float, bump: () -> Float) {
    val accent = MaterialTheme.colorScheme.primary
    Canvas(Modifier.fillMaxSize()) {
        val outer = size.minDimension / 2 - 2.dp.toPx()
        val inner = outer - 17.dp.toPx()
        val at = hand().mod(Ticks.toFloat())
        val lift = bump()
        repeat(Ticks) { i ->
            val behind = (at - i).mod(Ticks.toFloat())
            val near = min(behind, Ticks - behind)
            // The ticks around the light stand taller.
            val length = 9.dp.toPx() + 8.dp.toPx() * exp(-near * near / 5f) * lift
            tick(i * 360f / Ticks, inner, inner + length, lerp(rest, accent, glow(i, behind)), 3.dp.toPx())
        }
    }
}

@Composable
private fun RestingTicks(seconds: Long, on: Boolean, error: Boolean) {
    // Moves on one tick a second; jumps when the count starts somewhere else.
    val hand = remember { Animatable(seconds.toFloat()) }
    LaunchedEffect(seconds) {
        val to = seconds.toFloat()
        if (kotlin.math.abs(to - hand.value) > 3f) hand.snapTo(to) else hand.animateTo(to, spring(0.75f, 160f))
    }
    val fill by animateFloatAsState(if (on) 1f else 0f, tween(if (on) 1000 else 450, easing = FastOutSlowInEasing), label = "fill")
    val rest = if (error) Neo.colors.bad.copy(alpha = 0.45f) else tickRest()
    Scale(
        hand = { hand.value }, rest = rest, bump = { fill },
        glow = { i, behind -> (0.22f + 0.78f * (1f - behind / Ticks)) * (fill * Ticks - i).coerceIn(0f, 1f) },
    )
}

/** Only composed while connecting, so nothing animates on its own the rest of the time. */
@Composable
private fun RunningTicks() {
    val hand by rememberInfiniteTransition(label = "run").animateFloat(0f, Ticks.toFloat(), infiniteRepeatable(tween(1700, easing = LinearEasing)), label = "hand")
    Scale(
        hand = { hand }, rest = tickRest(), bump = { 1f },
        glow = { _, behind -> (1f - behind / 34f).coerceAtLeast(0f) },
    )
}
