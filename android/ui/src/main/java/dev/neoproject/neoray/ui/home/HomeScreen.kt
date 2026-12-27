@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.home

import dev.neoproject.neoray.ui.common.RoundIconButton
import dev.neoproject.neoray.ui.theme.ControlShape
import dev.neoproject.neoray.ui.common.pingText
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.Role
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.fillMaxHeight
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.bytes
import dev.neoproject.neoray.ui.common.rateParts
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.BrandMark
import dev.neoproject.neoray.ui.theme.MoreIcons
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.RowShape
import dev.neoproject.neoray.ui.theme.panel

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
    var sheet by remember { mutableStateOf(false) }
    BoxWithConstraints(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.statusBars)) {
        val dial = minOf(maxWidth * 0.68f, maxHeight * 0.36f).coerceIn(190.dp, 290.dp)
        // Three calm blocks that share the height; it only scrolls where a screen is too short.
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).heightIn(min = maxHeight),
            verticalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(Modifier.fillMaxWidth().padding(start = 24.dp, end = 20.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                BrandMark(30.dp)
                Spacer(Modifier.width(10.dp))
                Text("Neoray", style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                RoundIconButton(NeoIcons.Clipboard, "Paste", onPaste)
                Spacer(Modifier.width(10.dp))
                RoundIconButton(NeoIcons.Plus, "Add servers", onAdd)
            }

            Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                ConnectDial(s.conn, onConnect, size = dial)
                Spacer(Modifier.height(20.dp))
                Box(Modifier.fillMaxWidth().heightIn(min = 72.dp), contentAlignment = Alignment.Center) {
                    AnimatedContent(
                        if (working(s)) null else title(s) to subtitle(s),
                        transitionSpec = { fadeIn(tween(260, 60)) togetherWith fadeOut(tween(120)) },
                        contentAlignment = Alignment.Center, label = "state",
                    ) { said ->
                        if (said == null) Speeds(s) else Column(Modifier.padding(horizontal = 32.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                            Text(said.first, style = MaterialTheme.typography.headlineSmall, textAlign = TextAlign.Center)
                            said.second?.let {
                                Spacer(Modifier.height(4.dp))
                                Text(
                                    it, style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
                                    textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }
                }
            }

            Column(Modifier.padding(horizontal = 20.dp).padding(top = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                AnimatedVisibility(s.tz.blocked && s.conn.state == ConnState.On, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
                    TimeZoneWarning(s.tz, onFixTimeZone)
                }
                ServerCard(s, onServers, onLocation)
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    val profile = Profiles.firstOrNull { it.id == s.mode } ?: Profiles[0]
                    QuietPill(Modifier.weight(1f), { sheet = true }) {
                        Icon(profile.icon, null, Modifier.size(18.dp), tint = Neo.colors.muted)
                        Spacer(Modifier.width(10.dp))
                        Text(
                            "${Lang.t(profile.title)} · ${Lang.t(routingLabel(s))}", style = MaterialTheme.typography.labelLarge,
                            maxLines = 1, overflow = TextOverflow.Ellipsis,
                        )
                    }
                    ProtectionPill(s, named = this@BoxWithConstraints.maxWidth >= 360.dp, onSafeguard)
                }
                Spacer(Modifier.height(LocalNavInset.current))
            }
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

/** Connected with nothing to say about it: the dial says so, and the speeds take the words' place. */
private fun working(s: UiState) = s.conn.state == ConnState.On && s.conn.stage != "noNet" && !s.tz.blocked

private fun title(s: UiState) = when (s.conn.state) {
    ConnState.On -> if (s.conn.stage == "noNet") "Connected, no internet" else if (s.tz.blocked) "Internet paused" else "Connected"
    ConnState.Connecting -> if (s.conn.stage == "reconnect") "Reconnecting…" else "Connecting…"
    ConnState.Error -> "Couldn't connect"
    ConnState.Off -> "Not connected"
}

/** Only what helps: a plain "off" needs no second line. */
private fun subtitle(s: UiState): String? = when (s.conn.state) {
    ConnState.On -> if (s.conn.stage == "noNet") "This server lets nothing through. Try another one." else "Internet paused until the time zone matches"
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
    ConnState.Off -> if (s.servers.isEmpty()) "Add a server to get started" else null
}

@Composable
private fun ServerCard(s: UiState, onServers: () -> Unit, onLocation: (String) -> Unit) {
    val server = s.selected
    NeoCard(onClick = onServers, contentPadding = PaddingValues(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (s.autoServer) Flag(s.location.ifBlank { null }, 44.dp)
            else Flag(server?.flag, 44.dp, fallback = server?.initials)
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                // The server's own name is shown as it is, never translated.
                Text(
                    if (!s.autoServer && server != null) AnnotatedString(server.displayName) else AnnotatedString(Lang.t(when {
                        s.autoServer -> s.locations.firstOrNull { it.code == s.location && it.code.isNotEmpty() }?.let { Lang.f("Fastest in {0}", Lang.country(it.label)) } ?: "Fastest server"
                        else -> "Choose a server"
                    })),
                    style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
                // One quiet line under it: the ping once there is one.
                val ping = server?.ping?.takeIf { !s.autoServer && it != 0 }
                Text(
                    when {
                        s.autoServer -> "${s.servers.size} servers to choose from"
                        server?.testing == true -> "Testing…"
                        ping != null -> pingText(ping)
                        else -> server?.meta ?: "Paste a link or scan a QR code"
                    },
                    style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    color = if (ping != null && ping < 0) Neo.colors.bad else Neo.colors.muted,
                )
            }
            Icon(NeoIcons.ChevronRight, null, Modifier.size(20.dp), tint = Neo.colors.muted)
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

/** A small white pill for what is set once and rarely touched. */
@Composable
private fun QuietPill(modifier: Modifier = Modifier, onClick: () -> Unit, content: @Composable RowScope.() -> Unit) = Row(
    modifier.height(52.dp).panel(ControlShape).clickable(role = Role.Button, onClick = onClick).padding(horizontal = 18.dp),
    verticalAlignment = Alignment.CenterVertically, content = content,
)

/** Safeguard in one pill: the score once there is one. Colour only when something needs a look. */
@Composable
private fun ProtectionPill(s: UiState, named: Boolean, onOpen: () -> Unit) {
    val g = s.safeguard
    val on = s.conn.state == ConnState.On
    val c = Neo.colors
    val score = on && g.has
    val trouble = on && ((g.has && g.score < 80) || s.tz.mismatch)
    val tone = if (!on || !g.has) c.muted else if (g.score < 50) c.bad else if (trouble) c.warn else c.good
    QuietPill(onClick = onOpen) {
        if (on && !g.has) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp, color = c.muted)
        else Icon(if (trouble) MoreIcons.Alert else if (on) NeoIcons.ShieldCheck else NeoIcons.Shield, if (score || named) null else Lang.t("Safeguard"), Modifier.size(18.dp), tint = tone)
        if (!score && !named) return@QuietPill
        Spacer(Modifier.width(8.dp))
        Text(
            if (score) "${g.score}%" else "Safeguard", style = MaterialTheme.typography.labelLarge, maxLines = 1,
            modifier = Modifier.semantics { if (score) contentDescription = Lang.t("Protection ${g.score} percent") },
        )
    }
}

/** Down and up, side by side with no box. A tap swaps the speeds for the totals of this connection. */
@Composable
private fun Speeds(s: UiState) {
    var totals by remember { mutableStateOf(false) }
    Row(
        Modifier.clip(RowShape).clickable(remember { MutableInteractionSource() }, indication = null) { totals = !totals },
        horizontalArrangement = Arrangement.spacedBy(44.dp),
    ) {
        Speed("Download", NeoIcons.ArrowDown, s.traffic.down, s.traffic.downTotal, totals)
        Speed("Upload", NeoIcons.ArrowUp, s.traffic.up, s.traffic.upTotal, totals)
    }
}

@Composable
private fun Speed(label: String, icon: ImageVector, rate: Long, total: Long, totals: Boolean) {
    Column(Modifier.widthIn(min = 96.dp).padding(vertical = 6.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Text(
            if (totals) bytes(total) else rateParts(rate).let { (n, unit) -> "$n $unit" },
            style = MaterialTheme.typography.titleLarge.copy(fontFeatureSettings = "tnum"), maxLines = 1,
        )
        Spacer(Modifier.height(2.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, Modifier.size(13.dp), tint = MaterialTheme.colorScheme.primary)
            Spacer(Modifier.width(4.dp))
            Text(if (totals) "Total" else label, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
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
        containerColor = Neo.colors.card,
        shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp),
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
                Row(Modifier.height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    row.forEach { p ->
                        OptionTile(p.title, p.blurb, p.icon, p.id == s.mode, Modifier.weight(1f).fillMaxHeight()) { onMode(p.id) }
                    }
                }
            }

            Eyebrow("Routing", Modifier.padding(top = 8.dp))
            val privacy = s.mode == "Privacy"
            val smart = s.routing.mode == "smart" && !privacy
            val countries = s.routing.countries.map { c -> s.routing.regions.firstOrNull { it.code == c }?.name ?: c.uppercase() }
            Row(Modifier.height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OptionTile("Everything", "All apps and sites go through the VPN.", NeoIcons.Globe, !smart, Modifier.weight(1f).fillMaxHeight()) { onRouting("global") }
                OptionTile(
                    "Bypass local",
                    if (countries.isEmpty()) "Pick countries in routing settings." else Lang.f("{0} sites skip the VPN.", Lang.country(countries.joinToString(", "))),
                    MoreIcons.Split, smart, Modifier.weight(1f).fillMaxHeight(), enabled = !privacy,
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
                Modifier.fillMaxWidth().panel(RowShape, tint = Neo.colors.soft).padding(14.dp),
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
                Icon(NeoIcons.ChevronRight, null, Modifier.size(16.dp))
            }
        }
    }
}

/** A choice card: black (white in dark) when it's the active one. */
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
    val c = Neo.colors
    val fill by animateColorAsState(if (selected) c.ink else c.soft, tween(200), label = "fill")
    val ink = if (selected) c.onInk else c.ink
    Column(
        modifier
            .alpha(if (enabled) 1f else 0.45f)
            .panel(RowShape, tint = fill)
            .clickable(remember { MutableInteractionSource() }, ripple(), enabled = enabled, onClick = onClick)
            .padding(16.dp)
            .animateContentSize(),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, Modifier.size(20.dp), tint = ink)
            Spacer(Modifier.weight(1f))
            AnimatedVisibility(selected, enter = scaleIn() + fadeIn(), exit = scaleOut() + fadeOut()) {
                Icon(NeoIcons.Check, null, Modifier.size(18.dp), tint = c.accentOnInk)
            }
        }
        Spacer(Modifier.height(10.dp))
        Text(title, style = MaterialTheme.typography.titleSmall, color = ink)
        Spacer(Modifier.height(2.dp))
        Text(body, style = MaterialTheme.typography.bodySmall, color = if (selected) c.onInkMuted else c.muted, minLines = 2, maxLines = 3)
    }
}
