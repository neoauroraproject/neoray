@file:OptIn(ExperimentalMaterial3Api::class, ExperimentalFoundationApi::class)

package dev.neoproject.neoray.ui.servers

import androidx.compose.ui.text.AnnotatedString
import dev.neoproject.neoray.ui.common.Lang
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandHorizontally
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.shrinkHorizontally
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SwipeToDismissBox
import androidx.compose.material3.SwipeToDismissBoxValue
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.material3.rememberSwipeToDismissBoxState
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.EmptyState
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.GlassIconButton
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.common.Pill
import dev.neoproject.neoray.ui.common.SignalBars
import dev.neoproject.neoray.ui.common.pingColor
import dev.neoproject.neoray.ui.common.pingText
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Group
import dev.neoproject.neoray.ui.core.Server
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.Brand
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.theme.glassAccent
import kotlinx.coroutines.launch
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import dev.neoproject.neoray.ui.common.IconBadge
import dev.neoproject.neoray.ui.common.PillChoice
import dev.neoproject.neoray.ui.common.SegmentedTabs
import dev.neoproject.neoray.ui.core.json
import kotlinx.coroutines.coroutineScope
import org.json.JSONObject

private enum class View(val title: String) { All("All"), Subs("Subscriptions"), Mine("My servers") }

/**
 * The server list in three tabs: everything, the subscriptions (each a card with its plan,
 * opening onto its servers) and the servers you added yourself. Tap a server to make it the
 * one Connect uses (its actions open under it); swipe right to edit, left to delete (with Undo);
 * long-press to select several.
 */
@Composable
fun ServersScreen(
    s: UiState,
    onSelect: (String) -> Unit,
    onConnect: (String) -> Unit,
    onEdit: (String) -> Unit,
    onPing: suspend (List<String>) -> Unit,
    onPingAll: suspend (String?) -> Unit,
    onRefreshGroup: suspend (String) -> Unit,
    onDelete: suspend (List<String>, String) -> Boolean,
    onShare: (List<String>) -> Unit,
    onCall: suspend (String, JSONObject) -> JSONObject?,
    onCopy: (String) -> Unit,
    onImport: suspend (String) -> Boolean,
    onAdd: () -> Unit,
    onPaste: () -> Unit,
    onScan: () -> Unit,
) {
    var view by rememberSaveable { mutableStateOf(View.All) }
    var query by rememberSaveable { mutableStateOf("") }
    var refreshing by remember { mutableStateOf(false) }
    var sheetFor by remember { mutableStateOf<String?>(null) }
    val collapsed = remember { mutableStateMapOf<String, Boolean>() }
    val opened = remember { mutableStateMapOf<String, Boolean>() }
    val hidden = remember { mutableStateListOf<String>() }
    val picked = remember { mutableStateListOf<String>() }
    val selecting = picked.isNotEmpty()
    val scope = rememberCoroutineScope()
    val haptics = LocalHapticFeedback.current

    BackHandler(enabled = selecting) { picked.clear() }

    val subs = s.groups.filter { it.isSubscription }
    val mine = s.groups.filter { !it.isSubscription }
    val subIds = subs.map { it.id }.toSet()
    val q = query.trim()
    // Rows waiting on Undo are left out everywhere, counts included.
    val live = s.servers.filter { it.id !in hidden }
    fun matches(r: Server) = q.isEmpty() || r.displayName.contains(q, true) || r.type.contains(q, true)
    val visible = when (view) {
        View.All -> live.filter(::matches)
        View.Subs -> live.filter { it.groupId in subIds && opened[it.groupId] == true }
        View.Mine -> live.filter { it.groupId !in subIds && matches(it) }
    }
    fun count(g: Group) = live.count { it.groupId == g.id }
    // Servers that were deleted for real, or are out of view, leave the picked set too.
    picked.retainAll { id -> visible.any { it.id == id } }
    val testing = s.servers.any { it.testing }

    fun delete(ids: List<String>) {
        if (ids.isEmpty()) return
        hidden.addAll(ids)
        picked.clear()
        scope.launch {
            val gone = onDelete(ids, if (ids.size == 1) "Server removed" else "${ids.size} servers removed")
            if (!gone) hidden.removeAll(ids)
        }
    }
    suspend fun pingMine() = coroutineScope { mine.forEach { g -> launch { onPingAll(g.id) } } }

    val rowActions = RowActions(
        onTap = { id ->
            if (selecting) {
                if (id in picked) picked.remove(id) else picked.add(id)
            } else {
                haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                onSelect(id)
            }
        },
        onLongPress = { id ->
            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
            if (id !in picked) picked.add(id)
        },
        onConnect = { id -> haptics.performHapticFeedback(HapticFeedbackType.LongPress); onConnect(id) },
        onEdit = onEdit,
        onPing = { id -> scope.launch { onPing(listOf(id)) } },
        onShare = { id -> onShare(listOf(id)) },
        onDelete = { id -> delete(listOf(id)) },
    )

    fun LazyListScope.rows(list: List<Server>) = items(list, key = { it.id }) { row ->
        SwipeRow(row, s, selecting, row.id in picked, rowActions, Modifier.animateItem())
    }

    fun LazyListScope.grouped(groups: List<Group>) = groups.forEach { g ->
        val members = visible.filter { it.groupId == g.id }
        if (members.isEmpty()) return@forEach
        val isCollapsed = collapsed[g.id] == true
        item(key = "h-${g.id}") {
            SectionHeader(g, members.size, isCollapsed, Modifier.animateItem(), onMore = { sheetFor = g.id }) { collapsed[g.id] = !isCollapsed }
        }
        if (!isCollapsed) rows(members)
    }

    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.statusBars)) {
        AnimatedContent(
            selecting,
            transitionSpec = { (fadeIn() + slideInVertically { -it / 3 }) togetherWith (fadeOut() + slideOutVertically { -it / 3 }) },
            label = "header",
        ) { sel ->
            if (sel) SelectionBar(
                count = picked.size,
                all = picked.size == visible.size,
                onClose = { picked.clear() },
                onAll = { if (picked.size == visible.size) picked.clear() else { picked.clear(); picked.addAll(visible.map { it.id }) } },
                onPing = { val ids = picked.toList(); scope.launch { onPing(ids) } },
                onShare = { onShare(picked.toList()) },
                onDelete = { delete(picked.toList()) },
            ) else Header(onScan, onPaste, onAdd)
        }

        if (s.servers.isEmpty() && s.groups.isEmpty()) {
            Box(Modifier.fillMaxSize().padding(bottom = LocalNavInset.current), contentAlignment = Alignment.Center) {
                AddFirst(onPaste, onScan, onAdd)
            }
            return@Column
        }

        SegmentedTabs(View.entries, view, { it.title }, { view = it; picked.clear() }, Modifier.padding(horizontal = 20.dp))
        Spacer(Modifier.height(16.dp))

        PullToRefreshBox(
            isRefreshing = refreshing,
            onRefresh = {
                scope.launch {
                    refreshing = true
                    try {
                        when (view) {
                            View.All -> onPingAll(null)
                            View.Subs -> onCall("refreshAll", JSONObject())
                            View.Mine -> pingMine()
                        }
                    } finally {
                        refreshing = false
                    }
                }
            },
        ) {
            LazyColumn(
                Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = LocalNavInset.current + 16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                when (view) {
                    View.All -> {
                        item(key = "search") { SearchField(query) { query = it } }
                        item(key = "tools") { ToolsRow(visible.size, testing) { scope.launch { onPingAll(null) } } }
                        if (q.isEmpty() && s.groups.size > 1) grouped(s.groups) else rows(visible)
                        if (visible.isEmpty()) item(key = "none") { NothingHere(q) }
                    }

                    View.Subs -> {
                        item(key = "add-sub") {
                            AddSubscriptionCard(subs.size, live.count { it.groupId in subIds }, onImport) { onCall("refreshAll", JSONObject()) }
                        }
                        if (subs.isEmpty()) item(key = "no-subs") {
                            Text(
                                "A subscription is a link from your provider that holds many servers. Neoray keeps them up to date by itself.",
                                style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 12.dp),
                            )
                        }
                        subs.forEach { g ->
                            val open = opened[g.id] == true
                            item(key = "sub-${g.id}") {
                                SubscriptionCard(
                                    g, count(g), open, Modifier.animateItem(),
                                    onToggle = { opened[g.id] = !open },
                                    onRefresh = { onRefreshGroup(g.id) },
                                    onMore = { sheetFor = g.id },
                                )
                            }
                            if (open) rows(visible.filter { it.groupId == g.id })
                        }
                    }

                    View.Mine -> {
                        if (mine.isEmpty() || (q.isEmpty() && visible.isEmpty())) {
                            item(key = "no-mine") { Box(Modifier.fillMaxWidth().padding(top = 24.dp)) { AddFirst(onPaste, onScan, onAdd, mine = true) } }
                        } else {
                            item(key = "search") { SearchField(query) { query = it } }
                            item(key = "tools") { ToolsRow(visible.size, testing) { scope.launch { pingMine() } } }
                            if (q.isEmpty() && mine.size > 1) grouped(mine) else rows(visible)
                            if (visible.isEmpty()) item(key = "none") { NothingHere(q) }
                        }
                    }
                }
            }
        }
    }

    s.groups.firstOrNull { it.id == sheetFor }?.let { g -> SourceSheet(g, count(g), onCall, onCopy) { sheetFor = null } }
}

fun kindIcon(kind: String) = when (kind) {
    "subscription" -> NeoIcons.Link
    "locked", "service" -> NeoIcons.Lock
    else -> NeoIcons.Pin
}

private class RowActions(
    val onTap: (String) -> Unit,
    val onLongPress: (String) -> Unit,
    val onConnect: (String) -> Unit,
    val onEdit: (String) -> Unit,
    val onPing: (String) -> Unit,
    val onShare: (String) -> Unit,
    val onDelete: (String) -> Unit,
)

@Composable
private fun Header(onScan: () -> Unit, onPaste: () -> Unit, onAdd: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(start = 24.dp, end = 20.dp, top = 12.dp, bottom = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Servers", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
        GlassIconButton(NeoIcons.Qr, "Scan a QR code", onScan)
        GlassIconButton(NeoIcons.Clipboard, "Paste", onPaste)
        GlassIconButton(NeoIcons.Plus, "Add servers", onAdd, accent = true)
    }
}

@Composable
private fun AddFirst(onPaste: () -> Unit, onScan: () -> Unit, onAdd: () -> Unit, mine: Boolean = false) {
    EmptyState(
        NeoIcons.Layers,
        if (mine) "No servers of your own" else "Add your first server",
        "Copy a server link, a subscription or a WireGuard config, then paste it here. Or scan its QR code.",
    ) {
        Button(onClick = onPaste, modifier = Modifier.fillMaxWidth()) {
            Icon(NeoIcons.Clipboard, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Paste from clipboard")
        }
        Spacer(Modifier.height(8.dp))
        OutlinedButton(onClick = onScan, modifier = Modifier.fillMaxWidth()) {
            Icon(NeoIcons.Qr, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Scan a QR code")
        }
        Spacer(Modifier.height(4.dp))
        TextButton(onClick = onAdd) { Text("More ways to add") }
    }
}

@Composable
private fun ToolsRow(count: Int, testing: Boolean, onPingAll: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(start = 8.dp, top = 4.dp, bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(
            "$count ${if (count == 1) "server" else "servers"}",
            style = MaterialTheme.typography.labelLarge, color = Neo.colors.muted, modifier = Modifier.weight(1f),
        )
        PingAllButton(testing, onPingAll)
    }
}

@Composable
private fun NothingHere(q: String) {
    Text(
        if (q.isEmpty()) "Nothing here." else "No servers match “$q”.",
        style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted, modifier = Modifier.padding(24.dp),
    )
}

@Composable
private fun SelectionBar(
    count: Int,
    all: Boolean,
    onClose: () -> Unit,
    onAll: () -> Unit,
    onPing: () -> Unit,
    onShare: () -> Unit,
    onDelete: () -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 8.dp)
            .glass(RoundedCornerShape(26.dp), strong = true)
            .padding(horizontal = 6.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        GlassIconButton(NeoIcons.Close, "Cancel", onClose, size = 40.dp)
        AnimatedContent(count, transitionSpec = { (slideInVertically { -it } + fadeIn()) togetherWith (slideOutVertically { it } + fadeOut()) }, label = "count") {
            Text("$it selected", style = MaterialTheme.typography.titleMedium, modifier = Modifier.padding(start = 4.dp))
        }
        Spacer(Modifier.weight(1f))
        GlassIconButton(NeoIcons.Check, if (all) "Select none" else "Select all", onAll, size = 40.dp, accent = all)
        GlassIconButton(NeoIcons.Activity, "Ping selected", onPing, size = 40.dp)
        GlassIconButton(NeoIcons.Share, "Share selected", onShare, size = 40.dp)
        Box(
            Modifier
                .size(40.dp)
                .clip(CircleShape)
                .background(Neo.colors.bad)
                .clickable(onClick = onDelete),
            contentAlignment = Alignment.Center,
        ) { Icon(NeoIcons.Trash, Lang.t("Delete selected"), Modifier.size(18.dp), tint = Color.White) }
    }
}

@Composable
private fun SearchField(value: String, onChange: (String) -> Unit) {
    Row(
        Modifier.fillMaxWidth().height(52.dp).glass(CircleShape).padding(start = 18.dp, end = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NeoIcons.Search, null, Modifier.size(20.dp), tint = Neo.colors.muted)
        Spacer(Modifier.width(10.dp))
        Box(Modifier.weight(1f)) {
            if (value.isEmpty()) Text("Search servers", style = MaterialTheme.typography.bodyLarge, color = Neo.colors.faint)
            BasicTextField(
                value, onChange, singleLine = true,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = MaterialTheme.colorScheme.onSurface),
                cursorBrush = SolidColor(MaterialTheme.colorScheme.primary),
                modifier = Modifier.fillMaxWidth(),
            )
        }
        AnimatedVisibility(value.isNotEmpty(), enter = fadeIn() + scaleIn(), exit = fadeOut() + scaleOut()) {
            Box(Modifier.size(38.dp).clip(CircleShape).clickable { onChange("") }, contentAlignment = Alignment.Center) {
                Icon(NeoIcons.Close, Lang.t("Clear"), Modifier.size(18.dp), tint = Neo.colors.muted)
            }
        }
    }
}

@Composable
private fun PingAllButton(testing: Boolean, onClick: () -> Unit) {
    Row(
        Modifier
            .height(36.dp)
            .glass(CircleShape)
            .clickable(enabled = !testing, onClick = onClick)
            .padding(horizontal = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (testing) CircularProgressIndicator(Modifier.size(14.dp), strokeWidth = 2.dp)
        else Icon(NeoIcons.Activity, null, Modifier.size(16.dp), tint = Neo.colors.accentInk)
        Spacer(Modifier.width(6.dp))
        Text(if (testing) "Testing…" else "Ping all", style = MaterialTheme.typography.labelLarge)
    }
}

/** Paste a subscription link; with subscriptions already there, update them all at once. */
@Composable
private fun AddSubscriptionCard(subs: Int, servers: Int, onImport: suspend (String) -> Boolean, onUpdateAll: suspend () -> Unit) {
    var url by rememberSaveable { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var updating by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    fun add() {
        if (url.isBlank()) return
        scope.launch { busy = true; try { if (onImport(url.trim())) url = "" } finally { busy = false } }
    }
    Column(Modifier.fillMaxWidth().glass(RoundedCornerShape(28.dp)).padding(20.dp)) {
        if (subs > 0) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text("$subs ${if (subs == 1) "subscription" else "subscriptions"}", style = MaterialTheme.typography.titleSmall)
                    Text("$servers servers", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                }
                TextButton(onClick = { scope.launch { updating = true; try { onUpdateAll() } finally { updating = false } } }, enabled = !updating) {
                    if (updating) CircularProgressIndicator(Modifier.size(14.dp), strokeWidth = 2.dp)
                    else Icon(NeoIcons.Refresh, null, Modifier.size(16.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(if (updating) "Updating…" else "Update all")
                }
            }
            Spacer(Modifier.height(14.dp))
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(
                url, { url = it }, Modifier.weight(1f),
                placeholder = { Text("Paste a subscription link", color = Neo.colors.faint) },
                singleLine = true, shape = RoundedCornerShape(16.dp),
                leadingIcon = { Icon(NeoIcons.Link, null, Modifier.size(18.dp)) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go, autoCorrectEnabled = false),
                keyboardActions = KeyboardActions(onGo = { add() }),
            )
            Spacer(Modifier.width(10.dp))
            Button(onClick = ::add, enabled = url.isNotBlank() && !busy, modifier = Modifier.height(56.dp), shape = RoundedCornerShape(16.dp)) {
                if (busy) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp, color = MaterialTheme.colorScheme.onPrimary) else Text("Add")
            }
        }
    }
}

/** One subscription: name, size, last update, its plan; tapping shows its servers under it. */
@Composable
private fun SubscriptionCard(
    g: Group,
    count: Int,
    open: Boolean,
    modifier: Modifier,
    onToggle: () -> Unit,
    onRefresh: suspend () -> Unit,
    onMore: () -> Unit,
) {
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    val chevron by animateFloatAsState(if (open) 180f else 0f, tween(200), label = "subchev")
    val shape = RoundedCornerShape(28.dp)
    Column(
        modifier
            .fillMaxWidth()
            .glass(shape, tint = if (open) Neo.colors.glassAccent else Color.Unspecified)
            .clickable(onClick = onToggle)
            .padding(start = 20.dp, end = 12.dp, top = 18.dp, bottom = 14.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconBadge(NeoIcons.Link, size = 44.dp, bg = if (open) MaterialTheme.colorScheme.surface.copy(alpha = 0.7f) else Neo.colors.glassAccent, tint = Neo.colors.accentInk)
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Text(g.name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(
                    listOfNotNull("$count ${if (count == 1) "server" else "servers"}", g.updated).joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 2, overflow = TextOverflow.Ellipsis,
                )
            }
            RoundAction(NeoIcons.Refresh, "Update now", busy) { scope.launch { busy = true; try { onRefresh() } finally { busy = false } } }
            RoundAction(NeoIcons.More, "Options for ${g.name}", onClick = onMore)
        }
        g.quotaText?.let { quota ->
            Column(Modifier.padding(top = 16.dp, end = 8.dp)) {
                Row {
                    Text("Plan", style = MaterialTheme.typography.labelMedium, color = Neo.colors.muted, modifier = Modifier.weight(1f))
                    Text(quota, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.SemiBold)
                }
                Spacer(Modifier.height(8.dp))
                val color = if (g.quotaBad) Neo.colors.bad else if (g.quotaWarn) Neo.colors.warn else MaterialTheme.colorScheme.primary
                val progress by animateFloatAsState(g.quotaPercent / 100f, label = "quota")
                LinearProgressIndicator(
                    progress = { progress }, modifier = Modifier.fillMaxWidth().height(6.dp).clip(CircleShape),
                    color = color, trackColor = Neo.colors.line, drawStopIndicator = {},
                )
            }
        }
        Row(Modifier.padding(top = 12.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(
                if (open) "Hide servers" else "Show servers",
                style = MaterialTheme.typography.labelLarge, color = Neo.colors.accentInk, modifier = Modifier.weight(1f),
            )
            Icon(NeoIcons.ChevronDown, null, Modifier.size(18.dp).rotate(chevron), tint = Neo.colors.accentInk)
        }
    }
}

@Composable
private fun RoundAction(icon: ImageVector, label: String, busy: Boolean = false, onClick: () -> Unit) {
    Box(
        Modifier.size(44.dp).clip(CircleShape).clickable(enabled = !busy, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        if (busy) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
        else Icon(icon, Lang.t(label), Modifier.size(20.dp), tint = Neo.colors.muted)
    }
}

private val Intervals = listOf(0 to "Off", 60 to "1h", 360 to "6h", 720 to "12h", 1440 to "24h")

/** Everything you can do to a source, in a sheet: rename, update interval, copy link, delete. */
@Composable
private fun SourceSheet(g: Group, count: Int, onCall: suspend (String, JSONObject) -> JSONObject?, onCopy: (String) -> Unit, onDismiss: () -> Unit) {
    val scope = rememberCoroutineScope()
    var name by remember(g.id) { mutableStateOf(g.name) }
    var confirm by remember { mutableStateOf(false) }
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = MaterialTheme.colorScheme.surface,
    ) {
        Column(
            Modifier.fillMaxWidth().padding(start = 24.dp, end = 24.dp, bottom = 32.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconBadge(kindIcon(g.kind), size = 48.dp, bg = Neo.colors.glassAccent, tint = Neo.colors.accentInk)
                Spacer(Modifier.width(16.dp))
                Column(Modifier.weight(1f)) {
                    Text(g.name, style = MaterialTheme.typography.titleLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(
                        listOfNotNull("$count ${if (count == 1) "server" else "servers"}", g.updated).joinToString(" · "),
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
                    )
                }
            }
            OutlinedTextField(
                name, { name = it }, Modifier.fillMaxWidth(), label = { Text("Name") }, singleLine = true, shape = RoundedCornerShape(16.dp),
                trailingIcon = {
                    AnimatedVisibility(name.isNotBlank() && name.trim() != g.name, enter = fadeIn(), exit = fadeOut()) {
                        TextButton(onClick = { scope.launch { onCall("groupRename", json("id" to g.id, "name" to name.trim())) } }) { Text("Save") }
                    }
                },
            )
            if (g.isSubscription) Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text("Update automatically", style = MaterialTheme.typography.labelLarge, color = Neo.colors.muted)
                PillChoice(Intervals, { it.first == g.autoMinutes || (it.first == 0 && g.autoMinutes <= 0) }, { it.second }, { iv ->
                    scope.launch { onCall("groupInterval", json("id" to g.id, "minutes" to iv.first)) }
                })
            }
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                if (g.url != null) FilledTonalButton(onClick = { onCopy(g.url) }, Modifier.weight(1f).height(48.dp)) {
                    Icon(NeoIcons.Copy, null, Modifier.size(16.dp)); Spacer(Modifier.width(8.dp)); Text("Copy link")
                }
                Button(
                    onClick = { confirm = true },
                    modifier = Modifier.weight(1f).height(48.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = Neo.colors.badSoft, contentColor = Neo.colors.bad),
                ) { Icon(NeoIcons.Trash, null, Modifier.size(16.dp)); Spacer(Modifier.width(8.dp)); Text("Delete") }
            }
        }
    }
    if (confirm) AlertDialog(
        onDismissRequest = { confirm = false },
        title = { Text(Lang.f("Delete {0}?", Lang.t(g.name))) },
        text = { Text(Lang.t("Its $count servers are removed too.") + if (g.isSubscription) " " + Lang.t("You can add the link again later.") else "") },
        confirmButton = {
            TextButton(onClick = {
                confirm = false
                scope.launch { onCall("groupDelete", json("id" to g.id)) }
                onDismiss()
            }) { Text("Delete", color = Neo.colors.bad) }
        },
        dismissButton = { TextButton(onClick = { confirm = false }) { Text("Cancel") } },
    )
}

@Composable
private fun SectionHeader(g: Group, count: Int, collapsed: Boolean, modifier: Modifier, onMore: () -> Unit, onToggle: () -> Unit) {
    val angle by animateFloatAsState(if (collapsed) -90f else 0f, tween(200), label = "chev")
    Row(
        modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .clickable(onClick = onToggle)
            .padding(start = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NeoIcons.ChevronDown, Lang.t(if (collapsed) "Expand" else "Collapse"), Modifier.size(18.dp).rotate(angle), tint = Neo.colors.muted)
        Spacer(Modifier.width(8.dp))
        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
            Text(g.name, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
            Spacer(Modifier.width(8.dp))
            Text("$count", style = MaterialTheme.typography.labelLarge, color = Neo.colors.muted)
            if (g.quotaText != null) {
                Spacer(Modifier.width(8.dp))
                Pill(g.quotaText, if (g.quotaBad) "bad" else if (g.quotaWarn) "warn" else "neutral")
            }
        }
        RoundAction(NeoIcons.More, "Options for ${g.name}", onClick = onMore)
    }
}

/** Swipe right: edit. Swipe left: delete. Both off while picking several. */
@Composable
private fun SwipeRow(row: Server, s: UiState, selecting: Boolean, picked: Boolean, a: RowActions, modifier: Modifier) {
    val haptics = LocalHapticFeedback.current
    val state = rememberSwipeToDismissBoxState(
        confirmValueChange = { v ->
            when (v) {
                SwipeToDismissBoxValue.StartToEnd -> { haptics.performHapticFeedback(HapticFeedbackType.LongPress); a.onEdit(row.id); false }
                SwipeToDismissBoxValue.EndToStart -> { haptics.performHapticFeedback(HapticFeedbackType.LongPress); a.onDelete(row.id); true }
                else -> true
            }
        },
        positionalThreshold = { it * 0.32f },
    )
    SwipeToDismissBox(
        state = state,
        modifier = modifier,
        enableDismissFromStartToEnd = !selecting && !row.protected,
        enableDismissFromEndToStart = !selecting,
        backgroundContent = {
            val dir = state.dismissDirection
            val edit = dir == SwipeToDismissBoxValue.StartToEnd
            val color = when (dir) {
                SwipeToDismissBoxValue.StartToEnd -> MaterialTheme.colorScheme.primary
                SwipeToDismissBoxValue.EndToStart -> Neo.colors.bad
                else -> Color.Transparent
            }
            val reached = state.targetValue != SwipeToDismissBoxValue.Settled
            val iconScale by animateFloatAsState(if (reached) 1.15f else 0.85f, spring(0.45f), label = "swipeicon")
            Row(
                Modifier.fillMaxSize().clip(RoundedCornerShape(22.dp)).background(color).padding(horizontal = 24.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = if (edit) Arrangement.Start else Arrangement.End,
            ) {
                if (dir != SwipeToDismissBoxValue.Settled) {
                    if (!edit) Text("Delete", color = Color.White, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(end = 10.dp))
                    Icon(if (edit) NeoIcons.Edit else NeoIcons.Trash, null, Modifier.size(22.dp).scale(iconScale), tint = Color.White)
                    if (edit) Text("Edit", color = Color.White, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(start = 10.dp))
                }
            }
        },
    ) {
        ServerRow(row, s, selecting, picked, a)
    }
}

@Composable
private fun ServerRow(row: Server, s: UiState, selecting: Boolean, picked: Boolean, a: RowActions) {
    val selected = row.id == s.selected?.id && !s.autoServer
    val live = row.id == s.conn.liveId && s.conn.state == ConnState.On
    val dialing = row.id == s.conn.liveId && s.conn.state == ConnState.Connecting
    val open = selected && !selecting
    val ring by animateColorAsState(
        when {
            picked -> MaterialTheme.colorScheme.primary
            selected && !selecting -> MaterialTheme.colorScheme.primary.copy(alpha = 0.55f)
            else -> Color.Transparent
        }, label = "ring",
    )
    val shape = RoundedCornerShape(22.dp)
    Column(
        Modifier
            .fillMaxWidth()
            // While picking, only the picked rows light up, so the selection reads at a glance.
            .glass(shape, tint = if (if (selecting) picked else selected) Neo.colors.glassAccent else Color.Unspecified)
            .border(1.5.dp, ring, shape)
            .combinedClickable(onClick = { a.onTap(row.id) }, onLongClick = { a.onLongPress(row.id) })
            .padding(start = 14.dp, top = 12.dp, bottom = 12.dp, end = 12.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            AnimatedVisibility(selecting, enter = expandHorizontally() + fadeIn(), exit = shrinkHorizontally() + fadeOut()) {
                CheckCircle(picked, Modifier.padding(end = 10.dp))
            }
            Box {
                Flag(row.flag, 44.dp, fallback = row.initials)
                if (row.protected) Box(
                    Modifier.align(Alignment.BottomEnd).size(18.dp).clip(CircleShape).background(Neo.colors.ink),
                    contentAlignment = Alignment.Center,
                ) { Icon(NeoIcons.Lock, null, Modifier.size(10.dp), tint = Neo.colors.onInk) }
            }
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(AnnotatedString(row.displayName), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                    AnimatedVisibility(live || dialing) {
                        Pill(if (live) "Live" else "…", if (live) "good" else "neutral", modifier = Modifier.padding(start = 6.dp))
                    }
                }
                Text(row.meta, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Spacer(Modifier.width(8.dp))
            LatencyButton(row.ping, row.testing, enabled = !selecting) { a.onPing(row.id) }
        }

        AnimatedVisibility(open, enter = expandVertically(spring(0.8f, 500f)) + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            Row(Modifier.fillMaxWidth().padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                ActionButton(
                    if (live || dialing) "Disconnect" else "Connect", NeoIcons.Power, Modifier.weight(1.3f), primary = true,
                ) { a.onConnect(row.id) }
                if (!row.protected) ActionButton("Edit", NeoIcons.Edit, Modifier.weight(1f)) { a.onEdit(row.id) }
                if (!row.protected) ActionButton("Share", NeoIcons.Share, Modifier.weight(1f)) { a.onShare(row.id) }
                ActionButton("Delete", NeoIcons.Trash, Modifier.weight(1f), danger = true) { a.onDelete(row.id) }
            }
        }
    }
}

/** The latency, as a pill you can tap to test that one server again. */
@Composable
private fun LatencyButton(ms: Int?, testing: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val color = pingColor(ms)
    Row(
        Modifier
            .height(32.dp)
            .clip(CircleShape)
            .background(if (Neo.colors.isDark) Color.White.copy(alpha = 0.07f) else Color.White.copy(alpha = 0.75f))
            .clickable(remember { MutableInteractionSource() }, ripple(), enabled = enabled && !testing, onClick = onClick)
            .padding(horizontal = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (testing) CircularProgressIndicator(Modifier.size(12.dp), strokeWidth = 1.5.dp)
        else if (ms == null) Icon(NeoIcons.Activity, null, Modifier.size(14.dp), tint = Neo.colors.muted)
        else SignalBars(ms, Modifier.size(14.dp))
        Spacer(Modifier.width(6.dp))
        Text(
            if (ms == null && !testing) "Ping" else pingText(ms, testing),
            style = MaterialTheme.typography.labelMedium.copy(fontFeatureSettings = "tnum"),
            color = if (ms == null || testing) Neo.colors.muted else color,
        )
    }
}

@Composable
private fun ActionButton(text: String, icon: ImageVector, modifier: Modifier, primary: Boolean = false, danger: Boolean = false, onClick: () -> Unit) {
    val fg = when {
        primary -> Color.White
        danger -> Neo.colors.bad
        else -> MaterialTheme.colorScheme.onSurface
    }
    Column(
        modifier
            .clip(RoundedCornerShape(16.dp))
            .then(if (primary) Modifier.background(Brand.Beam) else Modifier.glass(RoundedCornerShape(16.dp)))
            .clickable(onClick = onClick)
            .padding(vertical = 10.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Icon(icon, null, Modifier.size(18.dp), tint = fg)
        Spacer(Modifier.height(4.dp))
        Text(text, style = MaterialTheme.typography.labelMedium, color = fg, maxLines = 1)
    }
}

@Composable
private fun CheckCircle(checked: Boolean, modifier: Modifier = Modifier) {
    val bg by animateColorAsState(if (checked) MaterialTheme.colorScheme.primary else Color.Transparent, label = "check")
    val edge by animateColorAsState(if (checked) MaterialTheme.colorScheme.primary else Neo.colors.faint, label = "checkedge")
    Box(
        modifier.size(24.dp).clip(CircleShape).background(bg).border(2.dp, edge, CircleShape),
        contentAlignment = Alignment.Center,
    ) {
        AnimatedVisibility(checked, enter = scaleIn(spring(0.4f)) + fadeIn(), exit = scaleOut() + fadeOut()) {
            Icon(NeoIcons.Check, null, Modifier.size(15.dp).alpha(1f), tint = Color.White)
        }
    }
}
