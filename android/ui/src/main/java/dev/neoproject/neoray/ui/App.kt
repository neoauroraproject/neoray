package dev.neoproject.neoray.ui

import dev.neoproject.neoray.ui.theme.panel
import androidx.compose.material3.ripple
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.draw.drawBehind
import androidx.compose.animation.shrinkHorizontally
import androidx.compose.animation.expandHorizontally
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import androidx.compose.runtime.DisposableEffect
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.neoproject.neoray.ui.add.AddSheet
import dev.neoproject.neoray.ui.add.EditTarget
import dev.neoproject.neoray.ui.add.ManualScreen
import dev.neoproject.neoray.ui.add.ScannerScreen
import dev.neoproject.neoray.ui.common.PressSpec
import dev.neoproject.neoray.ui.common.PressScale
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Core
import dev.neoproject.neoray.ui.core.json
import dev.neoproject.neoray.ui.home.HomeScreen
import dev.neoproject.neoray.ui.pages.SettingsScreen
import dev.neoproject.neoray.ui.pages.ShieldScreen
import dev.neoproject.neoray.ui.pages.UsageScreen
import dev.neoproject.neoray.ui.servers.ServersScreen
import dev.neoproject.neoray.ui.theme.BrandMark
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.ControlShape
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import org.json.JSONArray

private enum class Tab(val title: String, val icon: ImageVector) {
    Home("Home", NeoIcons.Home),
    Servers("Servers", NeoIcons.Layers),
    Usage("Usage", NeoIcons.Gauge),
    Settings("Settings", NeoIcons.Settings),
}

/** Full-screen pages that sit on top of the tabs. */
private enum class Page { None, Safeguard, Manual, Editor, Scanner, Apps }

private val BarHeight = 64.dp
private val BarGap = 12.dp

@Composable
fun App(actions: Actions, addRequest: MutableStateFlow<String?>) {
    val s by Core.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    var tab by rememberSaveable { mutableStateOf(Tab.Home) }
    var page by rememberSaveable { mutableStateOf(Page.None) }
    var settingsSection by rememberSaveable { mutableStateOf("general") }
    var editing by remember { mutableStateOf<EditTarget?>(null) }
    val addText by addRequest.collectAsState()
    val context = LocalContext.current

    // Android lets only system apps set the time zone: open Date & time settings for the person.
    val fixTimeZone: () -> Unit = {
        runCatching { context.startActivity(Intent(android.provider.Settings.ACTION_DATE_SETTINGS)) }
            .onFailure { runCatching { context.startActivity(Intent(android.provider.Settings.ACTION_SETTINGS)) } }
    }
    // Back from those settings, or the zone changed while Neoray is open: grade it again.
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    DisposableEffect(lifecycle) {
        val observer = LifecycleEventObserver { _, e ->
            if (e == Lifecycle.Event.ON_RESUME) {
                scope.launch { Core.tryCall("tzCheck") }
                dev.neoproject.neoray.ui.update.Updater.resumeInstall(context)
            }
        }
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context?, i: Intent?) {
                scope.launch { Core.tryCall("tzCheck") }
            }
        }
        lifecycle.addObserver(observer)
        ContextCompat.registerReceiver(context, receiver, IntentFilter(Intent.ACTION_TIMEZONE_CHANGED), ContextCompat.RECEIVER_NOT_EXPORTED)
        onDispose {
            lifecycle.removeObserver(observer)
            runCatching { context.unregisterReceiver(receiver) }
        }
    }

    // Updates: checked at launch (and every few hours); a check the network blocked runs again through the VPN.
    val update by dev.neoproject.neoray.ui.update.Updater.state.collectAsStateWithLifecycle()
    val updateSheet by dev.neoproject.neoray.ui.update.Updater.sheetOpen.collectAsStateWithLifecycle()
    LaunchedEffect(s.ready) {
        if (s.ready) { kotlinx.coroutines.delay(3000); dev.neoproject.neoray.ui.update.Updater.check(context) }
    }
    LaunchedEffect(s.conn.state) {
        if (s.conn.state == ConnState.On && dev.neoproject.neoray.ui.update.Updater.lastCheckFailed) {
            kotlinx.coroutines.delay(4000)
            dev.neoproject.neoray.ui.update.Updater.check(context)
        }
    }

    LaunchedEffect(Unit) {
        Core.notices.collect { n ->
            snackbar.currentSnackbarData?.dismiss()
            snackbar.showSnackbar(
                if (n.body.isBlank()) Lang.t(n.title) else "${Lang.t(n.title)}\n${Lang.t(n.body)}",
                duration = if (n.body.length > 60) SnackbarDuration.Long else SnackbarDuration.Short,
            )
        }
    }

    BackHandler(enabled = page != Page.None || tab != Tab.Home) {
        if (page != Page.None) page = Page.None else tab = Tab.Home
    }
    if (page == Page.Editor && editing == null) page = Page.None

    val openAdd = { addRequest.value = "" }
    var checkingUsage by remember { mutableStateOf(false) }
    val checkUsage: () -> Unit = {
        if (!checkingUsage) scope.launch { checkingUsage = true; try { Core.tryCall("refreshUsage") } finally { checkingUsage = false } }
    }
    suspend fun import(text: String, password: String? = null, name: String? = null): Boolean =
        actions.importText(text, password, name).await()

    fun edit(id: String) = scope.launch {
        val r = Core.tryCall("edit", json("id" to id)) ?: return@launch
        editing = EditTarget(id, r.optString("text"), r.optString("name"), r.optBoolean("fromSubscription"))
        page = Page.Editor
    }

    /** Hides, then deletes once the snackbar goes without Undo. Returns when it's settled. */
    suspend fun deleteWithUndo(ids: List<String>, label: String): Boolean {
        snackbar.currentSnackbarData?.dismiss()
        val undone = snackbar.showSnackbar(Lang.t(label), actionLabel = Lang.t("Undo"), duration = SnackbarDuration.Long) == SnackbarResult.ActionPerformed
        if (!undone) Core.tryCall("deleteMany", json("ids" to JSONArray(ids)))
        return !undone
    }

    if (!s.ready) {
        Splash()
        return
    }

    val navBottom = with(LocalDensity.current) { WindowInsets.navigationBars.getBottom(this).toDp() }
    val navInset = BarHeight + BarGap * 2 + navBottom

    Box(Modifier.fillMaxSize().background(Neo.colors.canvas)) {

        // Tabs and pages come in from the left in Persian, where forward points that way.
        val forward = if (Lang.isRtl) -1 else 1
        CompositionLocalProvider(LocalNavInset provides navInset) {
            AnimatedContent(
                targetState = tab,
                transitionSpec = {
                    val way = if (targetState.ordinal > initialState.ordinal) forward else -forward
                    (fadeIn(tween(260, 40)) + slideInHorizontally(tween(320)) { way * it / 8 }) togetherWith
                        (fadeOut(tween(140)) + slideOutHorizontally(tween(320)) { -way * it / 8 })
                },
                label = "tabs",
            ) { t ->
                when (t) {
                    Tab.Home -> HomeScreen(
                        s,
                        onConnect = { actions.connect(null) },
                        onServers = { tab = Tab.Servers },
                        onMode = { m -> scope.launch { Core.tryCall("mode", json("id" to m)) } },
                        onLocation = { c -> scope.launch { Core.tryCall("location", json("code" to c)) } },
                        onRouting = { mode -> scope.launch { Core.tryCall("setting", json("key" to "routing", "value" to mode)) } },
                        onRoutingSettings = { settingsSection = "routing"; tab = Tab.Settings },
                        onPaste = actions.paste,
                        onAdd = openAdd,
                        onSafeguard = { page = Page.Safeguard },
                        onFixTimeZone = fixTimeZone,
                    )
                    Tab.Servers -> ServersScreen(
                        s,
                        onSelect = { id -> scope.launch { Core.tryCall("select", json("id" to id)) } },
                        onConnect = { id -> actions.connect(id) },
                        onEdit = { id -> edit(id) },
                        onPing = { ids -> Core.tryCall("ping", json("ids" to JSONArray(ids))) },
                        onPingAll = { groupId -> Core.tryCall("ping", json("groupId" to groupId)) },
                        onRefreshGroup = { groupId -> Core.tryCall("refresh", json("groupId" to groupId)) },
                        onDelete = { ids, label -> deleteWithUndo(ids, label) },
                        onShare = { ids ->
                            scope.launch {
                                val links = ids.mapNotNull { id -> runCatching { Core.call("link", json("id" to id)).optString("link") }.getOrNull()?.takeIf { it.isNotBlank() } }
                                if (links.isEmpty()) Core.notify("Nothing to share", "Locked servers can't be shared.")
                                else actions.share(links.joinToString("\n"))
                            }
                        },
                        onCall = { method, args -> Core.tryCall(method, args) },
                        onCopy = actions.copy,
                        onAdd = openAdd,
                        onPaste = actions.paste,
                        onScan = { page = Page.Scanner },
                    )
                    Tab.Usage -> UsageScreen(s, checkingUsage, onRefresh = checkUsage, onPaste = actions.paste)
                    Tab.Settings -> SettingsScreen(
                        s,
                        section = settingsSection,
                        onSection = { settingsSection = it },
                        onSetting = { k, v -> scope.launch { Core.tryCall("setting", json("key" to k, "value" to v)) } },
                        onCall = { method, args -> Core.tryCall(method, args) },
                        onKillSwitch = actions.killSwitch,
                        onOpenLink = actions.openLink,
                        onSafeguard = { page = Page.Safeguard },
                        onApps = { page = Page.Apps },
                    )
                }
            }
        }

        // The round button does the one thing its tab is for.
        val main = when (tab) {
            Tab.Home -> when {
                s.servers.isEmpty() -> MainAction(NeoIcons.Plus, "Add servers", run = openAdd)
                s.conn.state == ConnState.On -> MainAction(NeoIcons.Power, "Disconnect", stop = true) { actions.connect(null) }
                s.conn.state == ConnState.Connecting -> MainAction(NeoIcons.Close, "Cancel", busy = true) { actions.connect(null) }
                else -> MainAction(NeoIcons.Power, "Connect") { actions.connect(null) }
            }
            Tab.Servers -> MainAction(NeoIcons.Plus, "Add servers", run = openAdd)
            Tab.Usage ->
                if (s.usage.isEmpty()) MainAction(NeoIcons.Plus, "Add servers", run = openAdd)
                else MainAction(NeoIcons.Refresh, "Check all", busy = checkingUsage, run = checkUsage)
            Tab.Settings -> MainAction(NeoIcons.ShieldCheck, "Safeguard") { page = Page.Safeguard }
        }
        TabBar(
            current = tab,
            main = main,
            onSelect = { t -> if (t == tab && t == Tab.Settings) settingsSection = "general"; tab = t },
            modifier = Modifier.align(Alignment.BottomCenter),
        )

        SnackbarHost(
            snackbar,
            Modifier
                .align(Alignment.BottomCenter)
                .padding(bottom = navInset + 4.dp)
                .padding(horizontal = 8.dp),
        ) { data ->
            Snackbar(data, shape = ControlShape, actionColor = MaterialTheme.colorScheme.inversePrimary)
        }

        // Pages over the tabs: they slide in from the side, the scanner rises.
        AnimatedContent(
            targetState = page,
            transitionSpec = {
                if (targetState == Page.Scanner || initialState == Page.Scanner)
                    (fadeIn() + scaleIn(initialScale = 0.96f)) togetherWith (fadeOut() + scaleOut(targetScale = 0.96f))
                else if (targetState != Page.None)
                    slideInHorizontally(tween(320)) { it * forward } togetherWith fadeOut(tween(200))
                else
                    fadeIn(tween(1)) togetherWith slideOutHorizontally(tween(280)) { it * forward }
            },
            label = "pages",
        ) { p ->
            when (p) {
                Page.None -> Box(Modifier)
                Page.Safeguard -> PageFrame {
                    ShieldScreen(
                        s,
                        onBack = { page = Page.None },
                        onRecheck = { scope.launch { Core.tryCall("recheck") } },
                        onCheckAi = { scope.launch { Core.tryCall("checkAi") } },
                        onKillSwitch = actions.killSwitch,
                        onFixTimeZone = fixTimeZone,
                    )
                }
                Page.Apps -> PageFrame {
                    dev.neoproject.neoray.ui.pages.AppsScreen(
                        s,
                        onBack = { page = Page.None },
                        onSetting = { k, v -> scope.launch { Core.tryCall("setting", json("key" to k, "value" to v)) } },
                        onReconnect = { scope.launch { Core.tryCall("reapply") } },
                    )
                }
                Page.Manual -> PageFrame {
                    ManualScreen(onBack = { page = Page.None }, onSave = { text, _ -> import(text) })
                }
                Page.Editor -> PageFrame {
                    val target = editing
                    if (target != null) ManualScreen(
                        onBack = { page = Page.None; editing = null },
                        edit = target,
                        onSave = { text, name ->
                            Core.tryCall("update", json("id" to target.id, "text" to text, "name" to name)) != null
                        },
                        onDelete = {
                            page = Page.None
                            editing = null
                            scope.launch { deleteWithUndo(listOf(target.id), "Server removed") }
                        },
                        onShare = { scope.launch { Core.tryCall("link", json("id" to target.id))?.optString("link")?.takeIf { it.isNotEmpty() }?.let(actions.share) } },
                        onCopy = { scope.launch { Core.tryCall("link", json("id" to target.id))?.optString("link")?.takeIf { it.isNotEmpty() }?.let(actions.copy) } },
                    )
                }
                Page.Scanner -> ScannerScreen(
                    onResult = { text ->
                        page = Page.None
                        scope.launch { import(text) }
                    },
                    onPhoto = { page = Page.None; actions.pickPhoto() },
                    onClose = { page = Page.None },
                )
            }
        }

        addText?.let { initial ->
            AddSheet(
                initialText = initial,
                onDismiss = { addRequest.value = null },
                onPaste = actions.paste,
                onScan = { page = Page.Scanner },
                onPhoto = actions.pickPhoto,
                onFile = actions.pickFile,
                onManual = { page = Page.Manual },
                onImport = { text, password, name -> import(text, password, name) },
            )
        }

        if (updateSheet && update.available) {
            dev.neoproject.neoray.ui.update.UpdateSheet(
                update,
                current = dev.neoproject.neoray.ui.update.Updater.currentVersion(context),
                onUpdate = { scope.launch { dev.neoproject.neoray.ui.update.Updater.downloadAndInstall(context) } },
                onDismiss = { dev.neoproject.neoray.ui.update.Updater.sheetOpen.value = false },
            )
        }
    }
}

/** A page over the tabs paints its own backdrop, so the tabs don't show through. */
@Composable
private fun PageFrame(content: @Composable () -> Unit) {
    Box(Modifier.fillMaxSize()) {
        Box(Modifier.matchParentSize().background(Neo.colors.canvas))
        CompositionLocalProvider(LocalNavInset provides 0.dp) { content() }
    }
}

/** What the round button beside the tabs does now. [stop]: it ends something, so it turns black. */
private class MainAction(val icon: ImageVector, val label: String, val stop: Boolean = false, val busy: Boolean = false, val run: () -> Unit)

/**
 * The tabs in a floating pill, only the open one with its name, and beside it one round button
 * that does what the open tab is for. The page fades out under them.
 */
@Composable
private fun TabBar(current: Tab, main: MainAction, onSelect: (Tab) -> Unit, modifier: Modifier = Modifier) {
    val haptics = LocalHapticFeedback.current
    val canvas = Neo.colors.canvas
    Row(
        modifier
            .fillMaxWidth()
            .background(Brush.verticalGradient(0f to canvas.copy(alpha = 0f), 0.45f to canvas.copy(alpha = 0.96f), 1f to canvas))
            // Taps between the two don't reach the rows underneath.
            .pointerInput(Unit) { detectTapGestures { } }
            .windowInsetsPadding(WindowInsets.navigationBars)
            .padding(horizontal = 20.dp, vertical = BarGap),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Row(
            Modifier.weight(1f).widthIn(max = 420.dp).height(BarHeight).panel(ControlShape, raised = true, tint = if (Neo.colors.isDark) Neo.colors.soft else Neo.colors.card).padding(6.dp),
        ) {
            Tab.entries.forEach { t ->
                val open by animateFloatAsState(if (t == current) 1f else 0f, spring(0.82f, 420f), label = "open")
                TabItem(t, t == current, open.coerceIn(0f, 1f), Modifier.weight(1f + 1.7f * open.coerceAtLeast(0f)).fillMaxHeight()) {
                    if (t != current) haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                    onSelect(t)
                }
            }
        }
        MainButton(main)
    }
}

@Composable
private fun TabItem(t: Tab, selected: Boolean, open: Float, modifier: Modifier, onClick: () -> Unit) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")
    val tint by animateColorAsState(if (selected) Neo.colors.ink else Neo.colors.muted, tween(180), label = "tint")
    val block = if (Neo.colors.isDark) Color(0xFF3A3A3A) else Neo.colors.tile
    Row(
        modifier
            .clip(ControlShape)
            .drawBehind { drawRect(block, alpha = open) }
            .clickable(interaction, indication = null, role = Role.Tab, onClick = onClick)
            .semantics { this.selected = selected; contentDescription = Lang.t(t.title) }
            .scale(press),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(t.icon, null, Modifier.size(22.dp), tint = tint)
        AnimatedVisibility(
            selected,
            enter = expandHorizontally(spring(0.82f, 420f)) + fadeIn(tween(200, 80)),
            exit = shrinkHorizontally(spring(0.9f, 500f)) + fadeOut(tween(90)),
        ) {
            Text(
                t.title, style = MaterialTheme.typography.labelLarge, color = tint, maxLines = 1, softWrap = false,
                overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 8.dp).clearAndSetSemantics { },
            )
        }
    }
}

@Composable
private fun MainButton(a: MainAction) {
    val haptics = LocalHapticFeedback.current
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val press by animateFloatAsState(if (pressed) 0.92f else 1f, spring(0.6f, 600f), label = "press")
    val fill by animateColorAsState(if (a.stop) Neo.colors.ink else MaterialTheme.colorScheme.primary, tween(250), label = "fill")
    val tint by animateColorAsState(if (a.stop) Neo.colors.onInk else Color.White, tween(250), label = "tint")
    Box(
        Modifier
            .scale(press)
            .size(BarHeight)
            .panel(CircleShape, raised = true, tint = fill)
            .clickable(interaction, indication = ripple(), role = Role.Button) {
                haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                a.run()
            }
            .semantics { contentDescription = Lang.t(a.label) },
        contentAlignment = Alignment.Center,
    ) {
        if (a.busy) CircularProgressIndicator(Modifier.size(BarHeight - 14.dp), color = tint, strokeWidth = 2.5.dp, trackColor = Color.Transparent)
        AnimatedContent(
            a.icon,
            transitionSpec = { (scaleIn(spring(0.6f, 500f), 0.4f) + fadeIn(tween(140))) togetherWith (scaleOut(tween(120), 0.4f) + fadeOut(tween(90))) },
            label = "main",
        ) { Icon(it, null, Modifier.size(26.dp), tint = tint) }
    }
}

@Composable
private fun Splash() {
    Box(Modifier.fillMaxSize().background(Neo.colors.canvas), contentAlignment = Alignment.Center) {
        BrandMark(72.dp)
        CircularProgressIndicator(Modifier.align(Alignment.BottomCenter).padding(bottom = 96.dp).size(24.dp), strokeWidth = 2.dp)
    }
}
