@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.home

import androidx.compose.ui.text.AnnotatedString
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.GlassIconButton
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.PingChip
import dev.neoproject.neoray.ui.common.Pill
import dev.neoproject.neoray.ui.common.bytes
import dev.neoproject.neoray.ui.common.elapsed
import dev.neoproject.neoray.ui.common.rateParts
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.Brand
import dev.neoproject.neoray.ui.theme.BrandMark
import dev.neoproject.neoray.ui.theme.MoreIcons
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.theme.glassAccent
import kotlinx.coroutines.delay

internal data class Profile(val id: String, val title: String, val blurb: String, val icon: ImageVector)

internal val Profiles = listOf(
    Profile("Manual", "Manual", "The server you pick, with your settings.", NeoIcons.Sliders),
    Profile("Smart", "Smart", "Picks the fastest working server.", NeoIcons.Sparkle),
    Profile("Gaming", "Gaming", "Lowest ping: no mux, no fragment.", NeoIcons.Gamepad),
    Profile("Privacy", "Privacy", "Everything through the VPN.", NeoIcons.Lock),
)

@Composable
fun HomeScreen(
    s: UiState,
    onConnect: () -> Unit,
    onServers: () -> Unit,
    onMode: (String) -> Unit,
    onLocation: (String) -> Unit,
    onRouting: (String) -> Unit,
    onRoutingSettings: () -> Unit,
    onPaste: () -> Unit,
    onAdd: () -> Unit,
    onSafeguard: () -> Unit,
    onFixTimeZone: () -> Unit,
) {
    val conn = s.conn.state
    var sheet by remember { mutableStateOf(false) }
    Column(
        Modifier
            .fillMaxSize()
            .windowInsetsPadding(WindowInsets.statusBars)
            .verticalScroll(rememberScrollState()),
    ) {
        AppBar(onPaste, onAdd)

        Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
            StatusPill(s)
            ConnectButton(conn, onConnect)

            AnimatedContent(
                targetState = title(s),
                transitionSpec = { (slideInVertically { it / 2 } + fadeIn()) togetherWith (slideOutVertically { -it / 2 } + fadeOut()) },
                label = "title",
            ) { t ->
                Text(t, style = MaterialTheme.typography.headlineMedium, textAlign = TextAlign.Center)
            }
            Spacer(Modifier.height(4.dp))
            AnimatedContent(subtitle(s), transitionSpec = { fadeIn(tween(300)) togetherWith fadeOut(tween(150)) }, label = "sub") { sub ->
                Text(
                    sub, style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
                    textAlign = TextAlign.Center, modifier = Modifier.padding(horizontal = 32.dp),
                    maxLines = 2, overflow = TextOverflow.Ellipsis,
                )
            }
            AnimatedVisibility(conn == ConnState.Connecting && s.conn.stage != "reconnect", enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
                Stages(s.conn.stage)
            }
            AnimatedVisibility(conn == ConnState.On, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Timer(s.conn.sinceMs)
                    if (s.conn.stage == "noNet") Verified(s.conn.stage, s.conn.verifyMs)
                }
            }
        }

        Spacer(Modifier.height(28.dp))
        Column(Modifier.padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
            AnimatedVisibility(conn == ConnState.On, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
                ProtectionCard(s, onSafeguard, onFixTimeZone)
            }
            ServerCard(s, onServers, onLocation)
            RoutingChip(s) { sheet = true }
            // Speeds only mean something while connected.
            AnimatedVisibility(conn == ConnState.On, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
                TrafficRow(s)
            }
            Spacer(Modifier.height(LocalNavInset.current))
        }
    }

    if (sheet) ConnectionSheet(
        s,
        onDismiss = { sheet = false },
        onMode = onMode,
        onRouting = onRouting,
        onMore = { sheet = false; onRoutingSettings() },
    )
}

/** "Protected" only once Safeguard says so: a tunnel that leaks is connected, not protected. */
private fun title(s: UiState) = when (s.conn.state) {
    ConnState.On -> when {
        s.conn.stage == "noNet" -> "Connected, no internet"
        s.tz.blocked -> "Internet paused"
        !s.safeguard.has -> "Connected"
        s.safeguard.score >= 90 -> "You're protected"
        else -> "${Lang.t("Connected")} · ${Lang.t(s.safeguard.grade).lowercase()}"
    }
    ConnState.Connecting -> if (s.conn.stage == "reconnect") "Reconnecting…" else "Connecting…"
    ConnState.Error -> "Couldn't connect"
    ConnState.Off -> "Not connected"
}

private fun subtitle(s: UiState) = when (s.conn.state) {
    ConnState.On -> when {
        s.conn.stage == "noNet" -> "This server lets nothing through. Try another one."
        s.tz.blocked -> "Internet paused until the time zone matches"
        else -> "Tap to disconnect"
    }
    ConnState.Connecting -> when (s.conn.stage) {
        "reconnect" -> when {
            s.conn.retryIn > 0 -> Lang.f("{0}. Trying again in {1} s…", Lang.t(s.conn.message), s.conn.retryIn)
            s.conn.attempt > 0 -> Lang.f("Reconnecting… (try {0})", s.conn.attempt)
            else -> s.conn.message
        }
        "verify" -> "Making sure the internet works through it"
        "tunnel" -> "Starting the secure tunnel"
        else -> "Getting the server ready"
    }
    ConnState.Error -> s.conn.message.ifBlank { "Try another server" }
    ConnState.Off -> if (s.servers.isEmpty()) "Add a server to get started" else "Tap to connect"
}

@Composable
private fun AppBar(onPaste: () -> Unit, onAdd: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(start = 24.dp, end = 20.dp, top = 12.dp, bottom = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        BrandMark(30.dp)
        Spacer(Modifier.width(2.dp))
        Text("Neoray", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
        GlassIconButton(NeoIcons.Clipboard, "Paste", onPaste)
        GlassIconButton(NeoIcons.Plus, "Add servers", onAdd, accent = true)
    }
}

@Composable
private fun StatusPill(s: UiState) {
    val c = s.conn.state
    val sg = s.safeguard
    val (text, tone) = when (c) {
        ConnState.On -> when {
            !sg.has -> "Checking protection" to "accent"
            sg.score >= 80 -> sg.grade to "good"
            sg.score >= 50 -> sg.grade to "warn"
            else -> sg.grade to "bad"
        }
        ConnState.Connecting -> "Connecting" to "neutral"
        ConnState.Error -> "Not protected" to "bad"
        ConnState.Off -> "Not protected" to "neutral"
    }
    val icon = when (tone) {
        "good" -> NeoIcons.ShieldCheck
        "warn", "bad" -> MoreIcons.Alert
        else -> NeoIcons.Shield
    }
    AnimatedContent(text to tone, transitionSpec = { (fadeIn() + scaleIn(initialScale = 0.9f)) togetherWith fadeOut() }, label = "pill") { (t, tone2) ->
        Pill(t, tone2, icon, Modifier.padding(top = 8.dp))
    }
}

/** Where connecting is at: three steps, the current one pulsing. */
@Composable
private fun Stages(stage: String) {
    val steps = listOf("prepare" to "Prepare", "tunnel" to "Tunnel", "verify" to "Check")
    val at = steps.indexOfFirst { it.first == stage }.coerceAtLeast(0)
    val pulse by rememberInfiniteTransition(label = "pulse").animateFloat(
        0.35f, 1f, infiniteRepeatable(tween(700), RepeatMode.Reverse), label = "p",
    )
    Row(
        Modifier.padding(top = 14.dp).glass(CircleShape).padding(horizontal = 14.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        steps.forEachIndexed { i, (_, label) ->
            val done = i < at
            val now = i == at
            val color by animateColorAsState(if (done || now) MaterialTheme.colorScheme.primary else Neo.colors.faint, label = "step")
            if (i > 0) {
                val line by animateFloatAsState(if (i <= at) 1f else 0f, tween(400), label = "line")
                Box(Modifier.padding(horizontal = 6.dp).width(18.dp).height(2.dp).clip(CircleShape).background(Neo.colors.line)) {
                    Box(Modifier.fillMaxWidth(line).height(2.dp).background(MaterialTheme.colorScheme.primary))
                }
            }
            Box(Modifier.size(16.dp), contentAlignment = Alignment.Center) {
                if (done) Icon(NeoIcons.Check, null, Modifier.size(14.dp), tint = color)
                else Box(Modifier.size(8.dp).alpha(if (now) pulse else 1f).clip(CircleShape).background(color))
            }
            Spacer(Modifier.width(4.dp))
            Text(
                label, style = MaterialTheme.typography.labelMedium,
                color = if (now) MaterialTheme.colorScheme.onSurface else Neo.colors.muted,
                fontWeight = if (now) FontWeight.SemiBold else FontWeight.Normal,
            )
        }
    }
}

@Composable
private fun Verified(stage: String, ms: Int) {
    AnimatedContent(stage, transitionSpec = { (fadeIn() + scaleIn(initialScale = 0.85f, animationSpec = spring(0.55f))) togetherWith fadeOut() }, label = "verified") { st ->
        when (st) {
            "ready" -> Pill("Internet works · $ms ms", "good", NeoIcons.Check, Modifier.padding(top = 10.dp))
            "noNet" -> Pill("No internet through this server", "bad", NeoIcons.Info, Modifier.padding(top = 10.dp))
            else -> Spacer(Modifier.height(0.dp))
        }
    }
}

@Composable
private fun Timer(sinceMs: Long) {
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(sinceMs) {
        while (true) {
            now = System.currentTimeMillis()
            delay(1000 - now % 1000)
        }
    }
    Text(
        if (sinceMs > 0) elapsed(sinceMs, now) else "00:00:00",
        modifier = Modifier.padding(top = 10.dp),
        style = MaterialTheme.typography.titleLarge.copy(fontFeatureSettings = "tnum"),
        color = MaterialTheme.colorScheme.primary,
    )
}

@Composable
private fun ServerCard(s: UiState, onServers: () -> Unit, onLocation: (String) -> Unit) {
    val server = s.selected
    NeoCard(onClick = onServers, contentPadding = PaddingValues(20.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (s.autoServer) Flag(s.location.ifBlank { null }, 48.dp)
            else Flag(server?.flag, 48.dp, fallback = server?.initials)
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Eyebrow(if (s.autoServer) Lang.f("{0} picks the server", Lang.t(s.mode)) else "Server")
                // The server's own name is shown as it is, never translated.
                Text(
                    if (!s.autoServer && server != null) AnnotatedString(server.displayName) else AnnotatedString(Lang.t(when {
                        s.autoServer -> s.locations.firstOrNull { it.code == s.location && it.code.isNotEmpty() }?.let { Lang.f("Fastest in {0}", Lang.country(it.label)) } ?: "Fastest server"
                        else -> "Choose a server"
                    })),
                    style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
                Text(
                    if (s.autoServer) "${s.servers.size} servers to choose from" else server?.meta ?: "Paste a link or scan a QR code",
                    style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
            if (!s.autoServer && server != null) {
                PingChip(server.ping, server.testing)
                Spacer(Modifier.width(8.dp))
            }
            Icon(NeoIcons.ArrowRight, null, Modifier.size(20.dp), tint = Neo.colors.muted)
        }
        if (s.autoServer && s.locations.size > 1) {
            Spacer(Modifier.height(8.dp))
            LocationPicker(s, onLocation)
        }
    }
}

@Composable
private fun LocationPicker(s: UiState, onLocation: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        TextButton(onClick = { open = true }) {
            Icon(NeoIcons.Pin, null, Modifier.size(16.dp))
            Spacer(Modifier.width(6.dp))
            Text(s.locations.firstOrNull { it.code == s.location }?.label?.let { Lang.country(it) } ?: "Any location")
            Icon(NeoIcons.ChevronDown, null, Modifier.size(16.dp).padding(start = 2.dp))
        }
        DropdownMenu(open, onDismissRequest = { open = false }) {
            s.locations.forEach { l ->
                DropdownMenuItem(
                    text = { Text(Lang.country(l.label)) },
                    leadingIcon = { Flag(l.code.ifEmpty { null }, 24.dp) },
                    trailingIcon = { if (l.code == s.location) Icon(NeoIcons.Check, null, tint = MaterialTheme.colorScheme.primary) },
                    onClick = { open = false; onLocation(l.code) },
                )
            }
        }
    }
}

internal fun routingLabel(s: UiState): String {
    if (s.mode == "Privacy" || s.routing.mode != "smart") return "All traffic through VPN"
    val names = s.routing.countries.map { c -> s.routing.regions.firstOrNull { it.code == c }?.name ?: c.uppercase() }
    return if (names.isEmpty()) "All traffic through VPN" else Lang.f("{0} direct", Lang.country(names.joinToString(", ")))
}

/** One glass chip for how the connection works: only what's active shows; the rest is inside. */
@Composable
private fun RoutingChip(s: UiState, onClick: () -> Unit) {
    val profile = Profiles.firstOrNull { it.id == s.mode } ?: Profiles[0]
    NeoCard(onClick = onClick, contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp), shape = RoundedCornerShape(24.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(40.dp).clip(CircleShape).background(Brand.Beam), contentAlignment = Alignment.Center) {
                Icon(profile.icon, null, Modifier.size(20.dp), tint = Color.White)
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                AnimatedContent(profile.title, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "prof") {
                    Text(Lang.f("{0} profile", Lang.t(it)), style = MaterialTheme.typography.titleSmall)
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(NeoIcons.Route, null, Modifier.size(13.dp), tint = Neo.colors.muted)
                    Spacer(Modifier.width(4.dp))
                    Text(routingLabel(s), style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            Icon(NeoIcons.ChevronDown, null, Modifier.size(20.dp), tint = Neo.colors.muted)
        }
    }
}

@Composable
private fun ConnectionSheet(
    s: UiState,
    onDismiss: () -> Unit,
    onMode: (String) -> Unit,
    onRouting: (String) -> Unit,
    onMore: () -> Unit,
) {
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = state,
        containerColor = if (Neo.colors.isDark) Color(0xFF16161B) else Color(0xFFF7F5F1),
        shape = RoundedCornerShape(topStart = 32.dp, topEnd = 32.dp),
    ) {
        Column(
            Modifier
                .navigationBarsPadding()
                .verticalScroll(rememberScrollState())
                .padding(start = 20.dp, end = 20.dp, bottom = 16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text("Connection", style = MaterialTheme.typography.headlineSmall)
            Text(
                if (s.conn.state == ConnState.On) "Changes apply the next time you connect." else "How Neoray connects and where your traffic goes.",
                style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
            )

            Eyebrow("Profile", Modifier.padding(top = 8.dp))
            Profiles.chunked(2).forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    row.forEach { p ->
                        OptionTile(p.title, p.blurb, p.icon, p.id == s.mode, Modifier.weight(1f)) { onMode(p.id) }
                    }
                }
            }

            Eyebrow("Routing", Modifier.padding(top = 8.dp))
            val privacy = s.mode == "Privacy"
            val smart = s.routing.mode == "smart" && !privacy
            val countries = s.routing.countries.map { c -> s.routing.regions.firstOrNull { it.code == c }?.name ?: c.uppercase() }
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OptionTile("Everything", "All apps and sites go through the VPN.", NeoIcons.Globe, !smart, Modifier.weight(1f)) { onRouting("global") }
                OptionTile(
                    "Bypass local",
                    if (countries.isEmpty()) "Pick countries in routing settings." else Lang.f("{0} sites skip the VPN.", Lang.country(countries.joinToString(", "))),
                    MoreIcons.Split, smart, Modifier.weight(1f), enabled = !privacy,
                ) { onRouting("smart") }
            }
            AnimatedVisibility(privacy) {
                Text("The Privacy profile always sends everything through the VPN.", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
            }
            AnimatedVisibility(smart && !s.routing.rulesReady) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (s.routing.downloading) CircularProgressIndicator(Modifier.size(14.dp), strokeWidth = 2.dp)
                    else Icon(NeoIcons.Download, null, Modifier.size(14.dp), tint = Neo.colors.warn)
                    Spacer(Modifier.width(8.dp))
                    Text(
                        if (s.routing.downloading) "Downloading the country rules…" else "Country rules aren't downloaded yet: until then, everything uses the VPN.",
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
                    )
                }
            }

            Eyebrow("Core", Modifier.padding(top = 8.dp))
            Row(
                Modifier.fillMaxWidth().glass(RoundedCornerShape(20.dp)).padding(14.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(MoreIcons.Chip, null, Modifier.size(22.dp), tint = MaterialTheme.colorScheme.primary)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(s.routing.core, style = MaterialTheme.typography.titleSmall)
                    Text("Built in · runs every protocol on Android", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                }
                Icon(NeoIcons.Check, null, Modifier.size(18.dp), tint = MaterialTheme.colorScheme.primary)
            }

            TextButton(onClick = onMore, modifier = Modifier.align(Alignment.End)) {
                Text("Routing rules & DNS")
                Spacer(Modifier.width(4.dp))
                Icon(NeoIcons.ArrowRight, null, Modifier.size(16.dp))
            }
        }
    }
}

/** A choice card: lit indigo when it's the active one. */
@Composable
internal fun OptionTile(
    title: String,
    body: String,
    icon: ImageVector,
    selected: Boolean,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    onClick: () -> Unit,
) {
    val lit by animateFloatAsState(if (selected) 1f else 0f, tween(260), label = "lit")
    val ring = MaterialTheme.colorScheme.primary
    Column(
        modifier
            .alpha(if (enabled) 1f else 0.45f)
            .glass(RoundedCornerShape(22.dp), tint = if (selected) Neo.colors.glassAccent else Color.Unspecified)
            .drawBehind {
                if (lit > 0f) drawRoundRect(
                    ring.copy(alpha = 0.7f * lit), style = Stroke(1.5.dp.toPx()),
                    cornerRadius = androidx.compose.ui.geometry.CornerRadius(22.dp.toPx()),
                )
            }
            .clickable(remember { MutableInteractionSource() }, ripple(), enabled = enabled, onClick = onClick)
            .padding(14.dp)
            .animateContentSize(),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, Modifier.size(20.dp), tint = if (selected) ring else MaterialTheme.colorScheme.onSurface)
            Spacer(Modifier.weight(1f))
            AnimatedVisibility(selected, enter = scaleIn() + fadeIn(), exit = scaleOut() + fadeOut()) {
                Box(Modifier.size(20.dp).clip(CircleShape).background(ring), contentAlignment = Alignment.Center) {
                    Icon(NeoIcons.Check, null, Modifier.size(13.dp), tint = Color.White)
                }
            }
        }
        Spacer(Modifier.height(10.dp))
        Text(title, style = MaterialTheme.typography.titleSmall)
        Spacer(Modifier.height(2.dp))
        Text(body, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, minLines = 2, maxLines = 3)
    }
}

@Composable
private fun TrafficRow(s: UiState) {
    // The last minute of rates, for the sparklines.
    val down = remember { mutableStateListOf<Long>() }
    val up = remember { mutableStateListOf<Long>() }
    LaunchedEffect(s.traffic.downTotal, s.traffic.upTotal, s.conn.state) {
        if (s.conn.state != ConnState.On) { down.clear(); up.clear(); return@LaunchedEffect }
        down.add(s.traffic.down); up.add(s.traffic.up)
        while (down.size > 60) down.removeAt(0)
        while (up.size > 60) up.removeAt(0)
    }
    Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        RateCard("Download", NeoIcons.ArrowDown, s.traffic.down, bytes(s.traffic.downTotal), down, Modifier.weight(1f))
        RateCard("Upload", NeoIcons.ArrowUp, s.traffic.up, bytes(s.traffic.upTotal), up, Modifier.weight(1f))
    }
}

@Composable
private fun RateCard(label: String, icon: ImageVector, rate: Long, total: String, history: List<Long>, modifier: Modifier) {
    val accent = MaterialTheme.colorScheme.primary
    NeoCard(modifier, contentPadding = PaddingValues(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(26.dp).clip(CircleShape).background(Neo.colors.glassAccent), contentAlignment = Alignment.Center) {
                Icon(icon, null, Modifier.size(14.dp), tint = accent)
            }
            Spacer(Modifier.width(8.dp))
            Eyebrow(label)
        }
        Spacer(Modifier.height(10.dp))
        val (num, unit) = rateParts(rate)
        Row(verticalAlignment = Alignment.Bottom) {
            AnimatedContent(num, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "rate") {
                Text(it, style = MaterialTheme.typography.headlineMedium.copy(fontFeatureSettings = "tnum"))
            }
            Spacer(Modifier.width(4.dp))
            Text(unit, style = MaterialTheme.typography.labelMedium, color = Neo.colors.muted, modifier = Modifier.padding(bottom = 5.dp))
        }
        Spacer(Modifier.height(6.dp))
        Sparkline(history, Modifier.fillMaxWidth().height(28.dp), accent)
        Spacer(Modifier.height(6.dp))
        Text("$total total", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
    }
}

@Composable
private fun Sparkline(points: List<Long>, modifier: Modifier, color: Color) {
    val line by animateColorAsState(if (points.size > 1) color else Neo.colors.line, label = "spark")
    Canvas(modifier) {
        if (points.size < 2) {
            drawLine(line, Offset(0f, size.height - 1), Offset(size.width, size.height - 1), strokeWidth = 2.dp.toPx(), cap = StrokeCap.Round)
            return@Canvas
        }
        val max = (points.maxOrNull() ?: 1L).coerceAtLeast(1L).toFloat()
        val step = size.width / (60 - 1)
        val startX = size.width - step * (points.size - 1)
        val path = Path()
        points.forEachIndexed { i, v ->
            val x = startX + i * step
            val y = size.height - (v / max) * (size.height - 3.dp.toPx()) - 1.5.dp.toPx()
            if (i == 0) path.moveTo(x, y) else path.lineTo(x, y)
        }
        val fill = Path().apply {
            addPath(path)
            lineTo(size.width, size.height)
            lineTo(startX, size.height)
            close()
        }
        drawPath(fill, Brush.verticalGradient(listOf(color.copy(alpha = 0.25f), Color.Transparent)))
        drawPath(path, line, style = Stroke(2.dp.toPx(), cap = StrokeCap.Round))
    }
}
