@file:OptIn(ExperimentalMaterial3Api::class, ExperimentalFoundationApi::class)

package dev.neoproject.neoray.ui.servers

import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.unit.sp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.runtime.LaunchedEffect
import dev.neoproject.neoray.ui.common.TickBar
import dev.neoproject.neoray.ui.theme.FieldShape
import dev.neoproject.neoray.ui.theme.RowShape
import dev.neoproject.neoray.ui.common.PageHeader
import dev.neoproject.neoray.ui.theme.ControlShape
import dev.neoproject.neoray.ui.theme.CardShape
import dev.neoproject.neoray.ui.theme.panel
import androidx.compose.ui.text.AnnotatedString
import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.foundation.shape.RoundedCornerShape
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
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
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
import dev.neoproject.neoray.ui.common.RoundIconButton
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.common.pingText
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Group
import dev.neoproject.neoray.ui.core.Server
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import kotlinx.coroutines.launch
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.material3.AlertDialog
import dev.neoproject.neoray.ui.common.Button
import androidx.compose.material3.ButtonDefaults
import dev.neoproject.neoray.ui.common.FilledTonalButton
import androidx.compose.material3.ModalBottomSheet
import dev.neoproject.neoray.ui.common.OutlinedButton
import dev.neoproject.neoray.ui.common.OutlinedTextField
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.ui.semantics.Role
import dev.neoproject.neoray.ui.common.IconBadge
import dev.neoproject.neoray.ui.common.SegmentedTabs
import dev.neoproject.neoray.ui.core.json
import org.json.JSONObject

/**
 * Every server in one list, a card per source. A subscription's card starts with what is left of
 * its plan and a quiet update arrow. Tap a server to choose it; Connect opens under it and the rest
 * is behind its "…". Swipe right to edit, left to delete (with Undo); long-press to select several.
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
    onAdd: () -> Unit,
    onPaste: () -> Unit,
    onScan: () -> Unit,
) {
    var searching by rememberSaveable { mutableStateOf(false) }
    var query by rememberSaveable { mutableStateOf("") }
    var refreshing by remember { mutableStateOf(false) }
    var sheetFor by remember { mutableStateOf<String?>(null) }
    var serverFor by remember { mutableStateOf<String?>(null) }
    val collapsed = remember { mutableStateMapOf<String, Boolean>() }
    val hidden = remember { mutableStateListOf<String>() }
    val picked = remember { mutableStateListOf<String>() }
    val updating = remember { mutableStateListOf<String>() }
    val selecting = picked.isNotEmpty()
    val scope = rememberCoroutineScope()
    val haptics = LocalHapticFeedback.current

    BackHandler(enabled = searching && !selecting) { searching = false; query = "" }
    BackHandler(enabled = selecting) { picked.clear() }

    val hasSubs = s.groups.any { it.isSubscription }
    val q = query.trim()
    // Rows waiting on Undo are left out everywhere, counts included.
    val live = s.servers.filter { it.id !in hidden }
    fun matches(r: Server) = q.isEmpty() || r.displayName.contains(q, true) || r.type.contains(q, true) || r.endpoint.contains(q, true)
    val visible = live.filter(::matches)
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
        onMore = { id -> serverFor = id },
        onDelete = { id -> delete(listOf(id)) },
    )

    fun LazyListScope.rows(list: List<Server>, under: Boolean = false) = itemsIndexed(list, key = { _, r -> r.id }) { i, row ->
        val first = i == 0
        val last = i == list.lastIndex
        SwipeRow(
            row, s, selecting, row.id in picked, rowActions,
            Modifier
                .animateItem()
                .padding(bottom = if (last) GroupGap else 0.dp)
                .slice(first = first && !under, last = last)
                .padding(top = if (first && !under) 8.dp else 0.dp, bottom = if (last) 8.dp else 0.dp),
        )
    }

    // Kept here, not in the card: scrolling a card out of view must not stop its update.
    fun update(id: String) {
        if (id in updating) return
        updating.add(id)
        scope.launch { try { onRefreshGroup(id) } finally { updating.remove(id) } }
    }

    fun LazyListScope.group(g: Group, size: Int, members: List<Server>, open: Boolean, onToggle: () -> Unit) {
        item(key = "h-${g.id}") {
            GroupHeader(
                g, size, open && members.isNotEmpty(), g.id in updating, Modifier.animateItem(),
                onUpdate = { update(g.id) }, onMore = { sheetFor = g.id }, onToggle = onToggle,
            )
        }
        if (open) rows(members, under = true)
    }

    fun LazyListScope.grouped(groups: List<Group>) = groups.forEach { g ->
        val members = visible.filter { it.groupId == g.id }
        // A subscription left with no servers still shows, so it can be updated or deleted.
        if (members.isEmpty() && !g.isSubscription) return@forEach
        val open = collapsed[g.id] != true
        group(g, members.size, members, open) { collapsed[g.id] = open }
    }

    Column(Modifier.fillMaxSize()) {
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
            ) else PageHeader("Servers") {
                if (s.servers.isEmpty()) return@PageHeader
                RoundIconButton(if (searching) NeoIcons.Close else NeoIcons.Search, if (searching) "Clear" else "Search", { searching = !searching; query = "" })
                RoundIconButton(NeoIcons.Activity, "Ping all", { scope.launch { onPingAll(null) } }, busy = testing)
            }
        }

        // The app keeps a group of its own even with nothing in it.
        if (s.servers.isEmpty() && !hasSubs) {
            Box(Modifier.fillMaxSize().padding(bottom = LocalNavInset.current), contentAlignment = Alignment.Center) {
                AddFirst(onPaste, onScan, onAdd)
            }
            return@Column
        }

        AnimatedVisibility(searching && !selecting, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            SearchField(query) { query = it }
        }

        PullToRefreshBox(
            isRefreshing = refreshing,
            onRefresh = {
                scope.launch {
                    refreshing = true
                    try {
                        // Pulling a list down asks for a newer one; without subscriptions it tests the servers.
                        if (hasSubs) onCall("refreshAll", JSONObject()) else onPingAll(null)
                    } finally {
                        refreshing = false
                    }
                }
            },
        ) {
            LazyColumn(
                Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = LocalNavInset.current + 16.dp),
            ) {
                if (q.isEmpty() && (s.groups.size > 1 || hasSubs)) grouped(s.groups) else rows(visible)
                if (visible.isEmpty() && (q.isNotEmpty() || !hasSubs)) item(key = "none") { NothingHere(q) }
            }
        }
    }

    s.groups.firstOrNull { it.id == sheetFor }?.let { g -> SourceSheet(g, count(g), onCall, onCopy) { sheetFor = null } }
    s.servers.firstOrNull { it.id == serverFor }?.let { row ->
        ServerSheet(
            row, onPing = { rowActions.onPing(row.id) }, onEdit = { onEdit(row.id) },
            onShare = { onShare(listOf(row.id)) }, onDelete = { delete(listOf(row.id)) },
        ) { serverFor = null }
    }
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
    val onMore: (String) -> Unit,
    val onDelete: (String) -> Unit,
)

@Composable
private fun AddFirst(onPaste: () -> Unit, onScan: () -> Unit, onAdd: () -> Unit) {
    EmptyState(
        NeoIcons.Layers,
        "Add your first server",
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
            .windowInsetsPadding(WindowInsets.statusBars)
            .padding(start = 12.dp, end = 12.dp, top = 8.dp, bottom = 12.dp)
            .panel(CardShape, raised = true)
            .padding(horizontal = 6.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        RoundIconButton(NeoIcons.Close, "Cancel", onClose, size = 40.dp)
        AnimatedContent(count, transitionSpec = { (slideInVertically { -it } + fadeIn()) togetherWith (slideOutVertically { it } + fadeOut()) }, label = "count") {
            Text("$it selected", style = MaterialTheme.typography.titleMedium, modifier = Modifier.padding(start = 4.dp))
        }
        Spacer(Modifier.weight(1f))
        RoundIconButton(NeoIcons.Check, if (all) "Select none" else "Select all", onAll, size = 40.dp, accent = all)
        RoundIconButton(NeoIcons.Activity, "Ping selected", onPing, size = 40.dp)
        RoundIconButton(NeoIcons.Share, "Share selected", onShare, size = 40.dp)
        Box(
            Modifier
                .size(40.dp)
                .clip(ControlShape)
                .background(Neo.colors.bad)
                .clickable(onClick = onDelete),
            contentAlignment = Alignment.Center,
        ) { Icon(NeoIcons.Trash, Lang.t("Delete selected"), Modifier.size(18.dp), tint = Color.White) }
    }
}

@Composable
private fun SearchField(value: String, onChange: (String) -> Unit) {
    val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { focus.requestFocus() }
    Row(
        Modifier.padding(start = 20.dp, end = 20.dp, bottom = GroupGap).fillMaxWidth().height(FieldHeight).panel(ControlShape).padding(start = 18.dp, end = 6.dp),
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
                modifier = Modifier.fillMaxWidth().focusRequester(focus),
            )
        }
    }
}

@Composable
private fun RoundAction(icon: ImageVector, label: String, busy: Boolean = false, onClick: () -> Unit) {
    Box(
        Modifier.size(40.dp).clip(CircleShape).clickable(enabled = !busy, role = Role.Button, onClick = onClick),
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
        containerColor = Neo.colors.card,
    ) {
        Column(
            Modifier.fillMaxWidth().padding(start = 24.dp, end = 24.dp, bottom = 32.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconBadge(kindIcon(g.kind), size = 48.dp, bg = Neo.colors.accentSoft, tint = Neo.colors.accentInk)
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
                name, { name = it }, Modifier.fillMaxWidth(), label = { Text("Name") }, singleLine = true, shape = FieldShape,
                trailingIcon = {
                    AnimatedVisibility(name.isNotBlank() && name.trim() != g.name, enter = fadeIn(), exit = fadeOut()) {
                        TextButton(onClick = { scope.launch { onCall("groupRename", json("id" to g.id, "name" to name.trim())) } }) { Text("Save") }
                    }
                },
            )
            if (g.isSubscription) Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text("Update automatically", style = MaterialTheme.typography.labelLarge, color = Neo.colors.muted)
                // An interval set elsewhere (the Windows app has others) picks none of these.
                val now = Intervals.firstOrNull { it.first == g.autoMinutes.coerceAtLeast(0) }
                SegmentedTabs(Intervals, now, { it?.second ?: "" }, { iv ->
                    scope.launch { onCall("groupInterval", json("id" to g.id, "minutes" to (iv?.first ?: 0))) }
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

/**
 * The top of a group's card: its name and, for a subscription, what is left of the plan, when it was
 * updated and an arrow to update it now. Tapping it folds the servers under it.
 */
@Composable
private fun GroupHeader(
    g: Group,
    count: Int,
    open: Boolean,
    busy: Boolean,
    modifier: Modifier,
    onUpdate: () -> Unit,
    onMore: () -> Unit,
    onToggle: () -> Unit,
) {
    val turn by animateFloatAsState(if (open) 180f else 0f, tween(200), label = "chev")
    // "Updated 2h ago · auto every 6h": beside the arrow only the time is needed.
    val updated = if (g.isSubscription && !busy) g.updated?.substringBefore(" · ")?.removePrefix("Updated ") else null
    val tone = if (g.quotaBad) Neo.colors.bad else if (g.quotaWarn) Neo.colors.warn else null
    Column(
        modifier
            .fillMaxWidth()
            .padding(bottom = if (open) 0.dp else GroupGap)
            .slice(first = true, last = !open)
            .clickable(onClickLabel = Lang.t(if (open) "Collapse" else "Expand"), onClick = onToggle)
            .padding(top = 14.dp, bottom = 14.dp),
    ) {
        Row(Modifier.padding(start = RowInset, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(groupName(g), style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                    Spacer(Modifier.width(6.dp))
                    Icon(NeoIcons.ChevronDown, null, Modifier.size(16.dp).rotate(turn), tint = Neo.colors.faint)
                }
                Spacer(Modifier.height(2.dp))
                Text(
                    g.quotaText ?: listOfNotNull(kindName(g.kind), "$count ${if (count == 1) "server" else "servers"}").joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall, color = tone ?: Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
            if (g.isSubscription) {
                updated?.let { Text(it, style = MaterialTheme.typography.labelSmall.copy(fontWeight = FontWeight.Normal), color = Neo.colors.faint, maxLines = 1) }
                RoundAction(NeoIcons.Refresh, "Update now", busy, onUpdate)
            }
            RoundAction(NeoIcons.More, "Options for ${g.name}", onClick = onMore)
        }
        // A plan with no data limit has only its days, so there is nothing to draw.
        if (g.quotaText?.contains(" left") == true) {
            Spacer(Modifier.height(10.dp))
            TickBar(g.quotaPercent / 100f, tone ?: MaterialTheme.colorScheme.primary, Modifier.padding(horizontal = RowInset).fillMaxWidth().height(12.dp))
        }
    }
}

/** A subscription's name is its provider's, shown as it is; the app's own groups are translated. */
private fun groupName(g: Group) = AnnotatedString(if (g.isSubscription) g.name else Lang.t(g.name))

private fun kindName(kind: String): String? = when (kind) {
    "subscription" -> "Subscription"
    "locked" -> "Locked"
    "service" -> "Service"
    else -> null
}

private val GroupGap = 12.dp
private val FieldHeight = 50.dp
private val FlagSize = 38.dp

/** From a card's edge to what is in it. */
private val RowInset = 18.dp

/**
 * One piece of a group's card. The card is a single surface, but each server is its own item in
 * the lazy list, so only the first and last pieces have round corners.
 */
@Composable
private fun Modifier.slice(first: Boolean, last: Boolean): Modifier {
    val r = 28.dp
    val top = if (first) r else 0.dp
    val bottom = if (last) r else 0.dp
    return clip(RoundedCornerShape(top, top, bottom, bottom)).background(Neo.colors.card)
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
                Modifier.fillMaxSize().background(color).padding(horizontal = 24.dp),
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
    // While picking, only the picked rows light up, so the selection reads at a glance.
    val c = Neo.colors
    val lit by animateColorAsState(if (if (selecting) picked else selected) c.soft else c.card, tween(180), label = "lit")
    Column(
        Modifier
            .fillMaxWidth()
            .background(Neo.colors.card) // opaque, over what a swipe uncovers
            .padding(horizontal = 8.dp)
            .clip(RowShape)
            .background(lit)
            .combinedClickable(onClick = { a.onTap(row.id) }, onLongClick = { a.onLongPress(row.id) })
            .padding(start = RowInset - 8.dp, top = 10.dp, bottom = 10.dp, end = 4.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            AnimatedVisibility(selecting, enter = expandHorizontally() + fadeIn(), exit = shrinkHorizontally() + fadeOut()) {
                CheckCircle(picked, Modifier.padding(end = 10.dp))
            }
            Box {
                Flag(row.flag, FlagSize, fallback = row.initials)
                if (row.protected) Box(
                    Modifier.align(Alignment.BottomEnd).size(16.dp).clip(CircleShape).background(Neo.colors.ink),
                    contentAlignment = Alignment.Center,
                ) { Icon(NeoIcons.Lock, null, Modifier.size(9.dp), tint = Neo.colors.onInk) }
            }
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(AnnotatedString(row.displayName), style = MaterialTheme.typography.bodyLarge.copy(fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium), maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                    AnimatedVisibility(live || dialing) {
                        Text(
                            if (live) "Live" else "…", style = MaterialTheme.typography.labelMedium, maxLines = 1,
                            color = MaterialTheme.colorScheme.primary, modifier = Modifier.padding(start = 8.dp),
                        )
                    }
                }
                // A locked server shows what it is instead: its address stays its provider's.
                if (row.endpoint.isEmpty()) Text(row.meta, style = MaterialTheme.typography.labelSmall, color = c.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                else Endpoint(row.endpoint)
            }
            Spacer(Modifier.width(8.dp))
            LatencyButton(row.ping, row.testing, enabled = !selecting) { a.onPing(row.id) }
        }

        AnimatedVisibility(open, enter = expandVertically(spring(0.8f, 500f)) + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            Row(Modifier.fillMaxWidth().padding(top = 12.dp, bottom = 4.dp, end = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = { a.onConnect(row.id) }, modifier = Modifier.weight(1f).height(46.dp)) {
                    Text(if (live || dialing) "Disconnect" else "Connect", maxLines = 1)
                }
                Box(
                    Modifier.size(46.dp).clip(CircleShape).background(c.card).clickable(role = Role.Button) { a.onMore(row.id) },
                    contentAlignment = Alignment.Center,
                ) { Icon(NeoIcons.More, Lang.t("More"), Modifier.size(20.dp), tint = c.ink) }
            }
        }
    }
}

/** The latency; tap it to test that one server again. A server not tested yet shows only the icon. */
@Composable
private fun LatencyButton(ms: Int?, testing: Boolean, enabled: Boolean, onClick: () -> Unit) {
    Row(
        Modifier
            .height(40.dp)
            .widthIn(min = 40.dp)
            .clip(ControlShape)
            .clickable(remember { MutableInteractionSource() }, ripple(), enabled = enabled && !testing, onClickLabel = Lang.t("Ping"), onClick = onClick)
            .padding(horizontal = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.End,
    ) {
        if (testing) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 1.5.dp)
        else if (ms == null || ms == 0) Icon(NeoIcons.Activity, Lang.t("Ping"), Modifier.size(18.dp), tint = Neo.colors.faint)
        else Text(
            pingText(ms), style = MaterialTheme.typography.bodySmall.copy(fontFeatureSettings = "tnum"), maxLines = 1,
            color = if (ms > 0) Neo.colors.muted else Neo.colors.bad,
        )
    }
}

/** "host:port", small. A long host is cut, never the port; it reads left to right in every language. */
@Composable
private fun Endpoint(text: String) = CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
    val style = MaterialTheme.typography.labelSmall.copy(fontWeight = FontWeight.Normal, letterSpacing = 0.sp, textDirection = TextDirection.Ltr)
    val port = text.lastIndexOf(':').takeIf { it > 0 && !text.endsWith(']') } ?: text.length
    Row {
        Text(AnnotatedString(text.substring(0, port)), style = style, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
        Text(AnnotatedString(text.substring(port)), style = style, color = Neo.colors.muted, maxLines = 1)
    }
}

/** What can be done to one server. */
@Composable
private fun ServerSheet(row: Server, onPing: () -> Unit, onEdit: () -> Unit, onShare: () -> Unit, onDelete: () -> Unit, onDismiss: () -> Unit) {
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = Neo.colors.card,
    ) {
        Column(Modifier.fillMaxWidth().padding(start = 12.dp, end = 12.dp, bottom = 24.dp)) {
            Row(Modifier.padding(start = 12.dp, end = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                Flag(row.flag, 44.dp, fallback = row.initials)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text(AnnotatedString(row.displayName), style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(row.meta, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (row.endpoint.isNotEmpty()) Endpoint(row.endpoint)
                }
            }
            @Composable
            fun line(icon: ImageVector, label: String, tint: Color = Neo.colors.ink, run: () -> Unit) = Row(
                Modifier.fillMaxWidth().clip(RowShape).clickable(role = Role.Button) { onDismiss(); run() }.padding(horizontal = 12.dp, vertical = 16.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(icon, null, Modifier.size(22.dp), tint = tint)
                Spacer(Modifier.width(16.dp))
                Text(label, style = MaterialTheme.typography.bodyLarge, color = tint)
            }
            line(NeoIcons.Activity, "Ping", run = onPing)
            // A locked server's settings are its provider's business.
            if (!row.protected) line(NeoIcons.Edit, "Edit", run = onEdit)
            if (!row.protected) line(NeoIcons.Share, "Share", run = onShare)
            line(NeoIcons.Trash, "Delete", Neo.colors.bad, onDelete)
        }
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
            Icon(NeoIcons.Check, null, Modifier.size(15.dp), tint = MaterialTheme.colorScheme.onPrimary)
        }
    }
}
