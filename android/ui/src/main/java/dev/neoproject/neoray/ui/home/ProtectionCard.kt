@file:OptIn(ExperimentalLayoutApi::class)

package dev.neoproject.neoray.ui.home

import androidx.compose.animation.core.animateFloat
import dev.neoproject.neoray.ui.theme.MoreIcons
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.core.Check
import dev.neoproject.neoray.ui.core.TimeZoneState
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons

/**
 * Connected: where websites see you (city, country, ISP, time zone), the protection score as a
 * ring, and only what needs attention: passed checks are a count, the details live in Safeguard.
 * The whole card opens Safeguard.
 */
@Composable
internal fun ProtectionCard(s: UiState, onOpen: () -> Unit, onFixTimeZone: () -> Unit) {
    val g = s.safeguard
    val exit = s.exit
    val c = Neo.colors
    val tone = scoreTone(g.has, g.score)
    val where = exit?.where?.takeIf { it.isNotBlank() && it != "—" }?.let { Lang.country(it) }

    NeoCard(onClick = onOpen, contentPadding = PaddingValues(20.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            ScoreRing(if (g.has) g.score else null, tone, Modifier.size(84.dp))
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Eyebrow("Websites see you in")
                Spacer(Modifier.height(6.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Flag(exit?.flag, 24.dp)
                    Spacer(Modifier.width(8.dp))
                    AnimatedContent(where ?: "Finding your exit…", transitionSpec = { fadeIn(tween(300)) togetherWith fadeOut(tween(150)) }, label = "where") {
                        Text(it, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                }
                Spacer(Modifier.height(6.dp))
                Text(
                    if (g.has) g.grade else "Checking for leaks…",
                    style = MaterialTheme.typography.labelLarge,
                    color = if (g.has) tone else c.muted,
                    fontWeight = FontWeight.SemiBold,
                )
            }
        }

        // Internet paused is serious enough for the full panel; a plain mismatch is a small yellow chip.
        AnimatedVisibility(s.tz.blocked, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            TimeZoneWarning(s.tz, onFixTimeZone, Modifier.padding(top = 16.dp), RoundedCornerShape(8.dp))
        }

        var tzHelp by remember { mutableStateOf(false) }
        val problems = g.checks.filter { it.status == "warn" || it.status == "leak" }
            // The time zone has its own chip.
            .filterNot { it.title == "Time zone" && s.tz.mismatch }
        val showTz = s.tz.mismatch && !s.tz.blocked
        AnimatedVisibility(showTz || (g.has && g.checks.isNotEmpty()), enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            FlowRow(
                Modifier.padding(top = 14.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (showTz) ChipRow("Time zone", NeoIcons.Clock, c.warn, c.warnSoft, Modifier.clickable { tzHelp = true })
                problems.forEach { CheckChip(it) }
                val ok = g.checks.count { it.status == "pass" }
                if (g.has && ok > 0) ChipRow(if (problems.isEmpty() && !showTz) "All $ok checks passed" else "$ok passed", NeoIcons.Check, c.good, c.goodSoft)
            }
        }
        if (tzHelp) TimeZoneSheet(s.tz, onDismiss = { tzHelp = false }, onFix = { tzHelp = false; onFixTimeZone() })
    }
}

/** The full advice behind the small time zone chip: what to change, and where. */
@OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)
@Composable
private fun TimeZoneSheet(tz: TimeZoneState, onDismiss: () -> Unit, onFix: () -> Unit) {
    val c = Neo.colors
    androidx.compose.material3.ModalBottomSheet(
        onDismissRequest = onDismiss,
        containerColor = if (c.isDark) Color(0xFF16161B) else Color(0xFFF7F5F1),
        shape = RoundedCornerShape(topStart = 32.dp, topEnd = 32.dp),
    ) {
        Column(Modifier.navigationBarsPadding().padding(start = 24.dp, end = 24.dp, bottom = 20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(36.dp).clip(CircleShape).background(c.warnSoft), contentAlignment = Alignment.Center) {
                    Icon(NeoIcons.Clock, null, Modifier.size(18.dp), tint = c.warn)
                }
                Spacer(Modifier.width(12.dp))
                Text(Lang.f("Set your time zone to {0}", zoneCity(tz.exit)), style = MaterialTheme.typography.titleLarge)
            }
            Text(
                Lang.f("Websites compare your phone's clock with your IP address. Your IP is in {0}, but the phone says {1}: that difference can give away that you use a VPN.", zoneCity(tz.exit), zoneCity(tz.phone)),
                style = MaterialTheme.typography.bodyMedium, color = c.muted,
            )
            Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp)).background(c.warnSoft).padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                TzLine("Phone now", tz.phone)
                TzLine("Server", tz.exit)
            }
            Eyebrow("How to fix it")
            Step(1, "Open Date & time with the button below.")
            Step(2, "Turn off “Set time zone automatically”.")
            Step(3, Lang.f("Choose {0} ({1}).", zoneCity(tz.exit), tz.exit))
            Step(4, "Come back: Neoray checks again on its own.")
            Text(
                "Switch automatic time zone back on when you stop using this server.",
                style = MaterialTheme.typography.bodySmall, color = c.muted,
            )
            Button(
                onClick = onFix,
                modifier = Modifier.fillMaxWidth(),
                colors = ButtonDefaults.buttonColors(containerColor = c.warn, contentColor = if (c.isDark) Color(0xFF1A1206) else Color.White),
                contentPadding = PaddingValues(vertical = 14.dp),
            ) {
                Icon(NeoIcons.Clock, null, Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text("Open Date & time")
            }
        }
    }
}

@Composable
private fun TzLine(label: String, zone: String) {
    Row {
        Text(label, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, modifier = Modifier.weight(1f))
        Text(zone, style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun Step(n: Int, text: String) {
    Row(verticalAlignment = Alignment.Top) {
        Box(Modifier.size(22.dp).clip(CircleShape).background(MaterialTheme.colorScheme.primary), contentAlignment = Alignment.Center) {
            Text("$n", style = MaterialTheme.typography.labelSmall, color = Color.White, fontWeight = FontWeight.Bold)
        }
        Spacer(Modifier.width(10.dp))
        Text(text, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(top = 1.dp))
    }
}

@Composable
internal fun scoreTone(has: Boolean, score: Int): Color = when {
    !has -> MaterialTheme.colorScheme.primary
    score >= 80 -> Neo.colors.good
    score >= 50 -> Neo.colors.warn
    else -> Neo.colors.bad
}

/** The score as a ring that fills to it; spins while the tests run. */
@Composable
internal fun ScoreRing(score: Int?, tone: Color, modifier: Modifier = Modifier) {
    val fill by animateFloatAsState((score ?: 0) / 100f, tween(900, easing = FastOutSlowInEasing), label = "score")
    val spin by rememberInfiniteTransition(label = "ring").animateFloat(
        0f, 360f, infiniteRepeatable(tween(1100, easing = LinearEasing)), label = "spin",
    )
    val track = Neo.colors.line
    Box(
        modifier.semantics { contentDescription = Lang.t(if (score == null) "Checking protection" else "Protection $score percent") },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val stroke = 7.dp.toPx()
            val inset = stroke / 2
            val arc = Size(size.width - stroke, size.height - stroke)
            drawArc(track, 0f, 360f, false, Offset(inset, inset), arc, style = Stroke(stroke))
            rotate(if (score == null) spin else -90f) {
                drawArc(
                    Brush.sweepGradient(listOf(tone.copy(alpha = 0.45f), tone), center),
                    startAngle = 0f, sweepAngle = if (score == null) 80f else 360f * fill, useCenter = false,
                    topLeft = Offset(inset, inset), size = arc, style = Stroke(stroke, cap = StrokeCap.Round),
                )
            }
        }
        if (score != null) {
            Row(verticalAlignment = Alignment.Bottom) {
                Text("$score", style = MaterialTheme.typography.headlineSmall.copy(fontFeatureSettings = "tnum"), fontWeight = FontWeight.Bold)
                Text("%", style = MaterialTheme.typography.labelMedium, color = Neo.colors.muted, modifier = Modifier.padding(bottom = 4.dp, start = 1.dp))
            }
        } else {
            Icon(NeoIcons.Shield, null, Modifier.size(24.dp), tint = Neo.colors.muted)
        }
    }
}

/** One check: an icon and a colour, so the state never rests on colour alone. */
@Composable
private fun CheckChip(check: Check) {
    val c = Neo.colors
    val (icon, fg, bg) = when (check.status) {
        "pass" -> Triple(NeoIcons.Check, c.good, c.goodSoft)
        "warn" -> Triple(MoreIcons.Alert, c.warn, c.warnSoft)
        "leak" -> Triple(NeoIcons.Close, c.bad, c.badSoft)
        else -> Triple(NeoIcons.Info, c.muted, if (c.isDark) Color.White.copy(alpha = 0.08f) else Color.White.copy(alpha = 0.7f))
    }
    ChipRow(check.title, icon, fg, bg)
}

@Composable
private fun ChipRow(text: String, icon: ImageVector, fg: Color, bg: Color, modifier: Modifier = Modifier) {
    Row(
        modifier.clip(CircleShape).background(bg).padding(start = 8.dp, end = 10.dp, top = 5.dp, bottom = 5.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, null, Modifier.size(14.dp), tint = fg)
        Spacer(Modifier.width(4.dp))
        Text(text, style = MaterialTheme.typography.labelMedium, color = fg, fontWeight = FontWeight.SemiBold, maxLines = 1)
    }
}

/** "Europe/Istanbul" -> "Istanbul". */
internal fun zoneCity(id: String): String = id.substringAfterLast('/').replace('_', ' ')

/**
 * The phone's time zone is not the exit's. Android lets only system apps change it, so this
 * names the zone to pick and opens Date & time settings; Neoray checks again when you return.
 */
@Composable
internal fun TimeZoneWarning(tz: TimeZoneState, onFix: () -> Unit, modifier: Modifier = Modifier, shape: androidx.compose.ui.graphics.Shape = RoundedCornerShape(18.dp)) {
    val c = Neo.colors
    Column(modifier.fillMaxWidth().clip(shape).background(c.warnSoft).padding(14.dp)) {
        Row {
            Icon(if (tz.blocked) MoreIcons.Ban else NeoIcons.Clock, null, Modifier.size(20.dp).padding(top = 1.dp), tint = c.warn)
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    if (tz.blocked) "Internet paused: time zone doesn't match" else "Time zone doesn't match",
                    style = MaterialTheme.typography.titleSmall,
                )
                Spacer(Modifier.height(2.dp))
                Text(
                    "Phone: ${tz.phone}  ·  Server: ${tz.exit}",
                    style = MaterialTheme.typography.bodySmall, color = c.muted,
                )
                Text(
                    Lang.f("Websites compare your clock with your IP. Turn off automatic time zone and pick {0}.", zoneCity(tz.exit)) +
                        if (tz.blocked) " " + Lang.t("The internet comes back once it matches.") else "",
                    style = MaterialTheme.typography.bodySmall, color = c.muted,
                )
            }
        }
        Spacer(Modifier.height(10.dp))
        Button(
            onClick = onFix,
            colors = ButtonDefaults.buttonColors(containerColor = c.warn, contentColor = if (c.isDark) Color(0xFF1A1206) else Color.White),
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
        ) {
            Icon(NeoIcons.Clock, null, Modifier.size(16.dp))
            Spacer(Modifier.width(6.dp))
            Text("Change time zone")
        }
    }
}
