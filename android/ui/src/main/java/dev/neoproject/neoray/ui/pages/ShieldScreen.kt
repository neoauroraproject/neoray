@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.pages

import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.home.TimeZoneWarning
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.IconBadge
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.Pill
import dev.neoproject.neoray.ui.common.maskIps
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Place
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons

@Composable
fun ShieldScreen(s: UiState, onBack: () -> Unit, onRecheck: () -> Unit, onCheckAi: () -> Unit, onKillSwitch: () -> Unit, onFixTimeZone: () -> Unit) {
    var reveal by rememberSaveable { mutableStateOf(false) }
    var tab by rememberSaveable { mutableStateOf("leaks") }
    val on = s.conn.state == ConnState.On
    val g = s.safeguard
    val scoreColor = when {
        !g.has -> Neo.colors.faint
        g.score >= 80 -> Neo.colors.good
        g.score >= 50 -> Neo.colors.warn
        else -> Neo.colors.bad
    }

    Scaffold(
        containerColor = androidx.compose.ui.graphics.Color.Transparent,
        topBar = {
            TopAppBar(
                title = { Text("Safeguard", style = MaterialTheme.typography.headlineMedium) },
                navigationIcon = { IconButton(onClick = onBack) { Icon(NeoIcons.Back, Lang.t("Back")) } },
                actions = {
                    IconButton(onClick = { reveal = !reveal }) {
                        Icon(if (reveal) NeoIcons.EyeOff else NeoIcons.Eye, Lang.t(if (reveal) "Hide IP addresses" else "Show IP addresses"))
                    }
                },
                colors = TopAppBarDefaults.topAppBarColors(containerColor = androidx.compose.ui.graphics.Color.Transparent),
            )
        },
    ) { pad ->
        Column(
            Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            // Score
            NeoCard(contentPadding = PaddingValues(24.dp)) {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Ring(if (g.has) g.score / 100f else 0f, scoreColor, 184.dp, stroke = 14.dp, sweepTotal = 270f) {
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            if (g.testing && !g.has) CircularProgressIndicator(Modifier.size(28.dp), strokeWidth = 3.dp)
                            else Text(if (g.has) "${g.score}" else "—", style = MaterialTheme.typography.displayLarge)
                            Text(if (g.has) "out of 100" else "no score yet", style = MaterialTheme.typography.labelMedium, color = Neo.colors.muted)
                        }
                    }
                    Spacer(Modifier.height(4.dp))
                    AnimatedContent(g.grade.ifBlank { if (on) "Testing…" else "Not scored yet" }, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "grade") {
                        Text(it, style = MaterialTheme.typography.headlineSmall, textAlign = TextAlign.Center)
                    }
                    if (g.status.isNotBlank()) Text(g.status, style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted, textAlign = TextAlign.Center)
                    Spacer(Modifier.height(16.dp))
                    Button(onClick = onRecheck, enabled = on && !g.testing, modifier = Modifier.fillMaxWidth().height(52.dp)) {
                        if (g.testing) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = MaterialTheme.colorScheme.onPrimary)
                        else Icon(NeoIcons.Refresh, null, Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(if (g.testing) "Testing…" else "Run leak test again")
                    }
                    if (!on) Text(
                        "Connect first: the tests run through the tunnel automatically.",
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, textAlign = TextAlign.Center,
                        modifier = Modifier.padding(top = 10.dp),
                    )
                }
            }

            AnimatedVisibility(s.tz.mismatch && on) {
                TimeZoneWarning(s.tz, onFixTimeZone, shape = RoundedCornerShape(28.dp))
            }

            // Real vs. what websites see
            NeoCard(contentPadding = PaddingValues(20.dp)) {
                PlaceRow("Your real connection", s.home, reveal, Color.Unspecified)
                Box(Modifier.padding(start = 18.dp, top = 6.dp, bottom = 6.dp).size(24.dp).clip(CircleShape).background(Neo.colors.ink), contentAlignment = Alignment.Center) {
                    Icon(NeoIcons.ArrowDown, null, Modifier.size(14.dp), tint = Neo.colors.onInk)
                }
                if (on) PlaceRow("What websites see", s.exit, reveal, Neo.colors.good)
                else Column {
                    Eyebrow("What websites see")
                    Spacer(Modifier.height(6.dp))
                    Pill("Same as your real connection", "warn")
                }
            }

            // Kill switch (Android's own)
            NeoCard(onClick = onKillSwitch, contentPadding = PaddingValues(18.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconBadge(NeoIcons.Lock, bg = Neo.colors.accentSoft, tint = MaterialTheme.colorScheme.primary)
                    Spacer(Modifier.width(14.dp))
                    Column(Modifier.weight(1f)) {
                        Text("Kill switch", style = MaterialTheme.typography.titleSmall)
                        Text(
                            "Turn on Always-on VPN and Block connections without VPN in Android's settings.",
                            style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
                        )
                    }
                    Icon(NeoIcons.ArrowRight, null, Modifier.size(18.dp), tint = Neo.colors.muted)
                }
            }

            // Leaks / AI
            NeoCard(contentPadding = PaddingValues(16.dp)) {
                SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
                    listOf("leaks" to "Leak tests", "ai" to "AI services").forEachIndexed { i, (id, title) ->
                        SegmentedButton(tab == id, { tab = id }, SegmentedButtonDefaults.itemShape(i, 2), colors = dev.neoproject.neoray.ui.common.segmentColors(), icon = {}) { Text(title) }
                    }
                }
                Spacer(Modifier.height(12.dp))
                AnimatedContent(tab, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "tab") { t ->
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (t == "leaks") {
                            if (g.checks.isEmpty()) Text(
                                if (on) "Running the tests…" else "Results appear here a few seconds after you connect.",
                                style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted, modifier = Modifier.padding(8.dp),
                            )
                            g.checks.forEach { c ->
                                CheckRow(c.title, maskIps(c.detail, reveal), c.status)
                            }
                        } else {
                            if (s.ai.summary.isNotBlank()) Text(s.ai.summary, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                            s.ai.services.forEach { a ->
                                CheckRow(
                                    a.name, a.hint,
                                    when (a.state) { "ok" -> "pass"; "geo" -> "leak"; "challenge" -> "warn"; "checking" -> "checking"; else -> "info" },
                                    label = a.status,
                                )
                            }
                            FilledTonalButton(onClick = onCheckAi, enabled = !s.ai.checking, modifier = Modifier.fillMaxWidth()) {
                                Icon(NeoIcons.Sparkle, null, Modifier.size(16.dp)); Spacer(Modifier.width(8.dp))
                                Text(if (s.ai.checking) "Checking…" else if (on) "Check through the VPN" else "Check my real connection")
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun PlaceRow(label: String, p: Place?, reveal: Boolean, nameColor: Color) {
    Column {
        Eyebrow(label)
        Spacer(Modifier.height(8.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Flag(p?.flag, 52.dp)
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Text(p?.where?.ifBlank { null }?.let { Lang.country(it) } ?: "Finding…", style = MaterialTheme.typography.titleLarge,
                    color = if (nameColor == Color.Unspecified) MaterialTheme.colorScheme.onSurface else nameColor)
                Text(maskIps(p?.ip?.ifBlank { null } ?: "—", reveal), style = MaterialTheme.typography.bodyMedium.copy(fontFeatureSettings = "tnum"))
                val extra = listOfNotNull(p?.isp?.ifBlank { null }, p?.timeZone?.ifBlank { null }).joinToString("  ·  ")
                if (extra.isNotEmpty()) Text(extra, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

@Composable
private fun CheckRow(title: String, detail: String, status: String, label: String? = null) {
    val c = Neo.colors
    val (tone, text) = when (status) {
        "pass" -> c.good to "OK"
        "warn" -> c.warn to "WARN"
        "leak" -> c.bad to "LEAK"
        "checking" -> c.faint to "…"
        else -> c.faint to "INFO"
    }
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp)).background(c.soft).padding(14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(10.dp).clip(CircleShape).background(tone))
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            if (detail.isNotBlank()) Text(detail, style = MaterialTheme.typography.bodySmall, color = c.muted)
        }
        Spacer(Modifier.width(8.dp))
        Text(label ?: text, style = MaterialTheme.typography.labelMedium, color = tone, fontWeight = FontWeight.Bold)
    }
}
