@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.pages

import androidx.compose.animation.fadeOut
import androidx.compose.animation.fadeIn
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.expandVertically
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.text.AnnotatedString
import dev.neoproject.neoray.ui.common.TickBar
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.background
import dev.neoproject.neoray.ui.common.PageHeader
import dev.neoproject.neoray.ui.common.Lang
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
import dev.neoproject.neoray.ui.common.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.EmptyState
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.core.Usage
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons

@Composable
fun UsageScreen(s: UiState, refreshing: Boolean, onRefresh: () -> Unit, onPaste: () -> Unit) {
    val navInset = dev.neoproject.neoray.ui.common.LocalNavInset.current
    Scaffold(
        containerColor = androidx.compose.ui.graphics.Color.Transparent,
        topBar = {
            PageHeader("Usage")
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
        PullToRefreshBox(isRefreshing = refreshing, onRefresh = onRefresh, modifier = Modifier.padding(pad)) {
            LazyColumn(
                Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = navInset + 12.dp),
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
    var open by rememberSaveable(u.groupId) { mutableStateOf(false) }
    NeoCard(onClick = { open = !open }, contentPadding = PaddingValues(22.dp)) {
        val quiet = MaterialTheme.typography.bodySmall
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(AnnotatedString(u.name), style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            Spacer(Modifier.width(12.dp))
            Text(
                listOfNotNull(if (u.bad) "Running out" else if (u.warn) "Low" else null, if (u.hasExpiry) "${u.daysLeft ?: 0} days" else "No expiry").joinToString(" · ") { Lang.t(it) },
                style = quiet, color = if (u.bad || u.warn) tone else Neo.colors.muted,
            )
        }
        Spacer(Modifier.height(18.dp))
        Row {
            Text(if (u.hasQuota) u.remaining else "∞", style = MaterialTheme.typography.displayLarge, modifier = Modifier.alignByBaseline())
            Spacer(Modifier.width(8.dp))
            Text(
                if (u.hasQuota) Lang.f("{0} left", u.remainingUnit) else "unlimited",
                style = MaterialTheme.typography.bodyLarge, color = Neo.colors.muted, modifier = Modifier.alignByBaseline(),
            )
        }
        if (u.hasQuota) {
            Spacer(Modifier.height(14.dp))
            TickBar((100f - u.usedPercent) / 100f, tone, Modifier.fillMaxWidth().height(24.dp))
            Spacer(Modifier.height(10.dp))
            Row {
                Text("of ${u.total}", style = quiet, color = Neo.colors.muted, modifier = Modifier.weight(1f))
                Text(u.expiry, style = quiet, color = Neo.colors.muted)
            }
        }
        // The rest is one tap away.
        AnimatedVisibility(open, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            Column(Modifier.padding(top = 18.dp)) {
                Row(Modifier.height(IntrinsicSize.Min)) {
                    Stat("Download", u.download, Modifier.weight(1f))
                    StatLine()
                    Stat("Upload", u.upload, Modifier.weight(1f))
                }
                Spacer(Modifier.height(12.dp))
                Text(listOf(u.servers, u.updated).filter { it.isNotBlank() }.joinToString(" · "), style = quiet, color = Neo.colors.muted)
            }
        }
    }
}

@Composable
private fun Stat(label: String, value: String, modifier: Modifier) {
    Column(modifier) {
        Text(value, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.height(2.dp))
        Text(label, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun StatLine() = Box(Modifier.padding(horizontal = 12.dp).width(1.dp).fillMaxHeight().background(Neo.colors.line))
