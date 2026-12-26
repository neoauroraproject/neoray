@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.pages

import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.EmptyState
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.Pill
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.core.Usage
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import kotlinx.coroutines.launch

@Composable
fun UsageScreen(s: UiState, onRefresh: suspend () -> Unit, onPaste: () -> Unit) {
    val scope = rememberCoroutineScope()
    var refreshing by remember { mutableStateOf(false) }
    fun refresh() = scope.launch { refreshing = true; try { onRefresh() } finally { refreshing = false } }

    val navInset = dev.neoproject.neoray.ui.common.LocalNavInset.current
    Scaffold(
        containerColor = androidx.compose.ui.graphics.Color.Transparent,
        topBar = {
            TopAppBar(
                title = { Text("Usage", style = MaterialTheme.typography.headlineMedium) },
                actions = { if (s.usage.isNotEmpty()) IconButton(onClick = { refresh() }, enabled = !refreshing) { Icon(NeoIcons.Refresh, Lang.t("Check all")) } },
                colors = TopAppBarDefaults.topAppBarColors(containerColor = androidx.compose.ui.graphics.Color.Transparent),
            )
        },
    ) { pad ->
        if (s.usage.isEmpty()) {
            Box(Modifier.fillMaxSize().padding(pad).padding(bottom = navInset), contentAlignment = Alignment.Center) {
                EmptyState(NeoIcons.Chart, "No subscriptions yet", "Add a subscription link. Its data left and days left will show up here.") {
                    Button(onClick = onPaste) { Icon(NeoIcons.Clipboard, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Paste a subscription") }
                }
            }
            return@Scaffold
        }
        PullToRefreshBox(isRefreshing = refreshing, onRefresh = { refresh() }, modifier = Modifier.padding(pad)) {
            LazyColumn(
                Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = navInset + 12.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                items(s.usage, key = { it.groupId }) { UsageCard(it) }
                item {
                    Text(
                        "Data and days come from your provider and cover every device on the plan.",
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, modifier = Modifier.padding(horizontal = 8.dp),
                    )
                }
            }
        }
    }
}

@Composable
private fun UsageCard(u: Usage) {
    val tone = if (u.bad) Neo.colors.bad else if (u.warn) Neo.colors.warn else MaterialTheme.colorScheme.primary
    NeoCard(contentPadding = PaddingValues(20.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(u.name, style = MaterialTheme.typography.titleLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(listOf(u.servers, u.updated).filter { it.isNotBlank() }.joinToString("  ·  "), style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
            }
            if (u.bad) Pill("Running out", "bad") else if (u.warn) Pill("Low", "warn")
        }
        Spacer(Modifier.height(20.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Ring(
                fraction = if (u.hasQuota) (100f - u.usedPercent) / 100f else 1f,
                color = tone, size = 112.dp,
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(if (u.hasQuota) u.remaining else "∞", style = MaterialTheme.typography.headlineMedium)
                    Text(if (u.hasQuota) Lang.f("{0} left", u.remainingUnit) else "unlimited", style = MaterialTheme.typography.labelSmall, color = Neo.colors.muted)
                }
            }
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Stat(NeoIcons.Clock, "Time left", if (u.hasExpiry) "${u.daysLeft ?: 0} days" else "No expiry", u.expiry)
                Stat(NeoIcons.Activity, "Used", u.used, if (u.hasQuota) "of ${u.total}" else "")
            }
        }
        if (u.hasQuota) {
            Spacer(Modifier.height(18.dp))
            val p by animateFloatAsState(u.usedPercent / 100f, tween(900), label = "used")
            LinearProgressIndicator(
                progress = { p }, modifier = Modifier.fillMaxWidth().height(8.dp).clip(CircleShape),
                color = tone, trackColor = Neo.colors.line, drawStopIndicator = {},
            )
            Spacer(Modifier.height(10.dp))
            Row {
                Icon(NeoIcons.ArrowDown, null, Modifier.size(14.dp), tint = MaterialTheme.colorScheme.primary)
                Spacer(Modifier.width(4.dp))
                Text(u.download, style = MaterialTheme.typography.labelMedium)
                Spacer(Modifier.width(16.dp))
                Icon(NeoIcons.ArrowUp, null, Modifier.size(14.dp), tint = MaterialTheme.colorScheme.primary)
                Spacer(Modifier.width(4.dp))
                Text(u.upload, style = MaterialTheme.typography.labelMedium)
            }
        }
    }
}

@Composable
private fun Stat(icon: ImageVector, label: String, value: String, sub: String) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, null, Modifier.size(18.dp), tint = Neo.colors.muted)
        Spacer(Modifier.width(10.dp))
        Column {
            Eyebrow(label)
            Text(value, style = MaterialTheme.typography.titleMedium)
            if (sub.isNotEmpty()) Text(sub, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

/** A round gauge that fills in when it appears. */
@Composable
fun Ring(fraction: Float, color: Color, size: Dp, stroke: Dp = 10.dp, sweepTotal: Float = 360f, content: @Composable () -> Unit) {
    val f by animateFloatAsState(fraction.coerceIn(0f, 1f), tween(1100), label = "ring")
    val track = Neo.colors.line
    Box(Modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.size(size)) {
            val w = stroke.toPx()
            val start = 90f + (360f - sweepTotal) / 2f
            val inset = androidx.compose.ui.geometry.Offset(w / 2, w / 2)
            val arc = androidx.compose.ui.geometry.Size(this.size.width - w, this.size.height - w)
            drawArc(track, start, sweepTotal, false, inset, arc, style = Stroke(w, cap = StrokeCap.Round))
            if (f > 0f) drawArc(color, start, sweepTotal * f, false, inset, arc, style = Stroke(w, cap = StrokeCap.Round))
        }
        content()
    }
}
