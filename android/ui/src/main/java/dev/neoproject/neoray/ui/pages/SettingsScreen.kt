@file:OptIn(ExperimentalLayoutApi::class)

package dev.neoproject.neoray.ui.pages

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.ChoicePill
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.FullWidthDivider
import dev.neoproject.neoray.ui.common.Fold
import dev.neoproject.neoray.ui.common.SegmentedTabs
import dev.neoproject.neoray.ui.common.IconBadge
import dev.neoproject.neoray.ui.common.LocalNavInset
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.PillChoice
import dev.neoproject.neoray.ui.core.Group
import dev.neoproject.neoray.ui.core.Rule
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.core.json
import dev.neoproject.neoray.ui.home.OptionTile
import dev.neoproject.neoray.ui.home.Profiles
import dev.neoproject.neoray.ui.servers.kindIcon
import dev.neoproject.neoray.ui.theme.BrandMark
import dev.neoproject.neoray.ui.theme.MoreIcons
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.theme.glassAccent
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject

private data class Section(val id: String, val title: String, val icon: ImageVector)

private val Sections = listOf(
    Section("general", "General", NeoIcons.Settings),
    Section("network", "Network", NeoIcons.Route),
    Section("advanced", "Advanced", MoreIcons.Chip),
)

/**
 * Three tabs. General holds what most people ever touch; Network and Advanced fold their
 * options into groups that say what they are set to, so nothing has to be opened to check it.
 * Subscriptions live on the Servers page, next to their servers.
 */
@Composable
fun SettingsScreen(
    s: UiState,
    section: String,
    onSection: (String) -> Unit,
    onSetting: (String, Any) -> Unit,
    onCall: suspend (String, JSONObject) -> JSONObject?,
    onKillSwitch: () -> Unit,
    onOpenLink: (String) -> Unit,
    onSafeguard: () -> Unit,
    onApps: () -> Unit,
) {
    val current = Sections.firstOrNull { it.id == section } ?: Sections[0]
    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.statusBars)) {
        Text("Settings", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.padding(start = 24.dp, top = 16.dp, bottom = 16.dp))
        SegmentedTabs(Sections, current, { it.title }, { onSection(it.id) }, Modifier.padding(horizontal = 20.dp), icon = { it.icon })
        // Tab switches are frequent: a short cross-fade, no slide.
        AnimatedContent(current, transitionSpec = { fadeIn(tween(150)) togetherWith fadeOut(tween(100)) }, label = "section") { sec ->
            Column(
                Modifier
                    .fillMaxSize()
                    .imePadding()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 20.dp)
                    .padding(top = 20.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                when (sec.id) {
                    "network" -> NetworkTab(s, onSetting, onCall, onApps)
                    "advanced" -> AdvancedTab(s, onSetting, onCall)
                    else -> General(s, onCall, onSetting, onKillSwitch, onSafeguard, onOpenLink)
                }
                Spacer(Modifier.height(LocalNavInset.current + 8.dp))
            }
        }
    }
}

// ═══════════════════════════════ General ═══════════════════════════════

@Composable
private fun General(
    s: UiState,
    onCall: suspend (String, JSONObject) -> JSONObject?,
    onSetting: (String, Any) -> Unit,
    onKillSwitch: () -> Unit,
    onSafeguard: () -> Unit,
    onOpenLink: (String) -> Unit,
) {
    val scope = rememberCoroutineScope()
    Card("Profile") {
        PillChoice(Profiles, { it.id == s.mode }, { it.title }, { p -> scope.launch { onCall("mode", json("id" to p.id)) } }, icon = { it.icon })
        Spacer(Modifier.height(12.dp))
        Text(Profiles.firstOrNull { it.id == s.mode }?.blurb ?: "", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
    }
    Card("Protection") {
        LinkRow(NeoIcons.Shield, "Safeguard", "Leak tests and where websites see you", onSafeguard)
        FullWidthDivider()
        LinkRow(NeoIcons.Lock, "Kill switch", "No internet when the VPN drops", onKillSwitch)
    }
    TimeZoneFold(s, onSetting)
    Card("Appearance") {
        PillChoice(
            listOf("system" to "System", "light" to "Light", "dark" to "Dark"),
            { it.first == s.advanced.theme }, { it.second }, { onSetting("theme", it.first) },
            icon = { if (it.first == "dark") MoreIcons.Moon else if (it.first == "light") NeoIcons.Sparkle else NeoIcons.Settings },
        )
    }
    WidgetsFold()
    LanguageCard()
    AboutCard(s, onOpenLink)
}

/** The home screen widgets and the quick settings tile, each added from here with one tap. */
@Composable
private fun WidgetsFold() {
    val context = androidx.compose.ui.platform.LocalContext.current
    val manager = remember { android.appwidget.AppWidgetManager.getInstance(context) }
    val canPin = remember { android.os.Build.VERSION.SDK_INT >= 26 && manager?.isRequestPinAppWidgetSupported == true }
    val canAddTile = android.os.Build.VERSION.SDK_INT >= 33
    Fold(MoreIcons.Grid, "Widgets", summary = "Connect and change location from the home screen") {
        if (canPin) {
            listOf(
                Triple(dev.neoproject.neoray.ui.widget.PowerWidget::class.java, "Power button", "Connect and disconnect with one tap"),
                Triple(dev.neoproject.neoray.ui.widget.PanelWidget::class.java, "Connection panel", "Live speed, time and quick locations"),
                Triple(dev.neoproject.neoray.ui.widget.PlacesWidget::class.java, "Locations", "Every location, one tap to switch"),
                Triple(dev.neoproject.neoray.ui.widget.BarWidget::class.java, "Slim bar", "Status and switch in one row"),
            ).forEach { (type, title, about) ->
                AddRow(title, about) {
                    if (android.os.Build.VERSION.SDK_INT >= 26) runCatching { manager?.requestPinAppWidget(android.content.ComponentName(context, type), null, null) }
                }
            }
        } else {
            Text("Touch and hold the home screen, then choose Widgets and Neoray.", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
        }
        if (canAddTile) {
            AddRow("Quick settings switch", "Next to Wi-Fi when you swipe down") {
                if (android.os.Build.VERSION.SDK_INT >= 33) runCatching {
                    context.getSystemService(android.app.StatusBarManager::class.java)?.requestAddTileService(
                        android.content.ComponentName(context, dev.neoproject.neoray.ui.widget.ConnectTile::class.java), "Neoray",
                        android.graphics.drawable.Icon.createWithResource(context, dev.neoproject.neoray.ui.R.drawable.ic_stat_neoray),
                        context.mainExecutor,
                    ) { }
                }
            }
        }
    }
}

@Composable
private fun AddRow(title: String, sub: String, onAdd: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            Text(sub, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
        }
        Spacer(Modifier.width(12.dp))
        FilledTonalButton(onClick = onAdd) { Text("Add") }
    }
}

/** English, Persian (right to left, Vazir), Russian, Chinese. Applying recreates the screen. */
@Composable
private fun LanguageCard() {
    val context = androidx.compose.ui.platform.LocalContext.current
    Card("Language") {
        PillChoice(
            Lang.all,
            { it.first == Lang.code }, { it.second },
            { (code, _) ->
                if (code != Lang.code) {
                    Lang.save(context, code)
                    dev.neoproject.neoray.ui.widget.Widgets.refresh(context)
                    (context as? android.app.Activity)?.recreate()
                }
            },
            scroll = true,
        )
    }
}

@Composable
private fun TimeZoneFold(s: UiState, onSetting: (String, Any) -> Unit) {
    val tz = s.tz
    Fold(
        NeoIcons.Clock, "Time zone check",
        summary = when {
            tz.mismatch -> "Doesn't match the server"
            tz.guard == "block" -> "Pause internet until it matches"
            else -> "Warn me when it doesn't match"
        },
        summaryColor = if (tz.mismatch) Neo.colors.warn else Color.Unspecified,
    ) {
        Text(
            "Websites compare your phone's time zone with the server's country. Android doesn't let apps change it, so Neoray checks it for you.",
            style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
        )
        Spacer(Modifier.height(14.dp))
        PillChoice(
            listOf("warn" to "Warn me", "block" to "Pause internet"),
            { it.first == tz.guard }, { it.second }, { onSetting("tzGuard", it.first) },
            icon = { if (it.first == "warn") MoreIcons.Alert else MoreIcons.Ban },
        )
        if (tz.phone.isNotEmpty()) {
            Spacer(Modifier.height(14.dp))
            Text(
                "This phone: ${tz.phone}" + if (tz.exit.isNotEmpty()) "\nServer: ${tz.exit}" else "",
                style = MaterialTheme.typography.labelMedium,
                color = if (tz.mismatch) Neo.colors.warn else MaterialTheme.colorScheme.onSurface,
            )
        }
    }
}

@Composable
private fun AboutCard(s: UiState, onOpenLink: (String) -> Unit) {
    NeoCard(contentPadding = PaddingValues(20.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            BrandMark(44.dp)
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Text("Neoray", style = MaterialTheme.typography.titleMedium)
                Text(s.version, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
            }
            FilledTonalButton(onClick = { onOpenLink("https://t.me/neoaurora") }) {
                Icon(NeoIcons.Send, null, Modifier.size(16.dp)); Spacer(Modifier.width(8.dp)); Text("Channel")
            }
        }
        // Updates: checked on their own; this checks now and opens what's new.
        val context = androidx.compose.ui.platform.LocalContext.current
        val scope = rememberCoroutineScope()
        val update by dev.neoproject.neoray.ui.update.Updater.state.collectAsState()
        var checking by remember { mutableStateOf(false) }
        var result by remember { mutableStateOf("") }
        Spacer(Modifier.height(14.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                when {
                    update.available -> Lang.f("Neoray {0} is available", update.version)
                    result.isNotEmpty() -> result
                    else -> "Updates are checked on their own"
                },
                style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, modifier = Modifier.weight(1f),
            )
            TextButton(
                enabled = !checking,
                onClick = {
                    if (update.available) dev.neoproject.neoray.ui.update.Updater.sheetOpen.value = true
                    else scope.launch {
                        checking = true
                        val u = dev.neoproject.neoray.ui.update.Updater.check(context, force = true)
                        checking = false
                        result = when {
                            u.available -> ""
                            dev.neoproject.neoray.ui.update.Updater.lastCheckFailed -> "Couldn't reach GitHub. Connect and try again."
                            else -> "You have the latest version"
                        }
                    }
                },
            ) {
                if (checking) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp)
                else Text(if (update.available) "Update" else "Check for updates")
            }
        }
    }
}

// ═══════════════════════════════ Routing ═══════════════════════════════

@Composable
private fun NetworkTab(s: UiState, onSetting: (String, Any) -> Unit, onCall: suspend (String, JSONObject) -> JSONObject?, onApps: () -> Unit) {
    val r = s.routing
    val scope = rememberCoroutineScope()
    val privacy = s.mode == "Privacy"
    val smart = r.mode == "smart"
    Card("Where traffic goes") {
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            OptionTile("Everything", "All apps and sites use the VPN.", NeoIcons.Globe, !smart, Modifier.weight(1f)) { onSetting("routing", "global") }
            OptionTile("Skip local sites", "Sites of your country go direct.", MoreIcons.Split, smart, Modifier.weight(1f)) { onSetting("routing", "smart") }
        }
        if (privacy) {
            Spacer(Modifier.height(12.dp))
            Note("The Privacy profile sends everything through the VPN, whatever is set here.")
        }
        AnimatedVisibility(smart, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
            Column {
                Spacer(Modifier.height(18.dp))
                Eyebrow("Countries that go direct")
                Spacer(Modifier.height(12.dp))
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    r.regions.forEach { region ->
                        val on = region.code in r.countries
                        ChoicePill(region.name, on, if (on) NeoIcons.Check else null) {
                            val next = if (on) r.countries - region.code else r.countries + region.code
                            onSetting("directCountries", JSONArray(next))
                        }
                    }
                }
                Spacer(Modifier.height(14.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(
                        if (r.rulesReady) NeoIcons.Check else NeoIcons.Download, null, Modifier.size(16.dp),
                        tint = if (r.rulesReady) Neo.colors.good else Neo.colors.warn,
                    )
                    Spacer(Modifier.width(8.dp))
                    Text(
                        when {
                            r.downloading -> "Downloading country lists…"
                            r.rulesReady -> "Country lists ready" + (r.rulesAge?.let { " · $it" } ?: "")
                            else -> "Country lists not downloaded"
                        },
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, modifier = Modifier.weight(1f),
                    )
                    TextButton(onClick = { scope.launch { onCall("geoDownload", JSONObject()) } }, enabled = !r.downloading) {
                        if (r.downloading) CircularProgressIndicator(Modifier.size(14.dp), strokeWidth = 2.dp)
                        else Text(if (r.rulesReady) "Update" else "Download")
                    }
                }
            }
        }
    }
    Card("Apps") {
        val n = r.packages.size
        LinkRow(
            MoreIcons.Grid, "Which apps use the VPN",
            when {
                privacy || r.apps == "off" || n == 0 -> "All apps"
                r.apps == "skip" -> Lang.f("Skip the VPN: {0}", n)
                else -> Lang.f("Only these use the VPN: {0}", n)
            },
            onApps,
        )
    }
    Fold(
        NeoIcons.Route, "Custom rules",
        summary = when (val n = r.rules.size) {
            0 -> "Send a site direct, through the VPN, or block it"
            1 -> "1 rule"
            else -> "$n rules"
        },
    ) {
        r.rules.forEachIndexed { i, rule ->
            if (i > 0) FullWidthDivider()
            RuleRow(
                rule,
                onToggle = { scope.launch { onCall("toggleRule", json("id" to rule.id)) } },
                onDelete = { scope.launch { onCall("deleteRule", json("id" to rule.id)) } },
            )
        }
        if (r.rules.isNotEmpty()) Spacer(Modifier.height(12.dp))
        AddRule { match, value, action -> onCall("addRule", json("match" to match, "value" to value, "action" to action)) != null }
    }
    Fold(
        NeoIcons.Globe, "DNS",
        summary = "${presetName(RemotePresets, s.settings.remoteDns)} · direct: ${presetName(DirectPresets, s.settings.directDns)}",
    ) {
        Eyebrow("Through the VPN")
        Spacer(Modifier.height(12.dp))
        DnsPicker(RemotePresets, s.settings.remoteDns, "https://… or an IP") { onSetting("remoteDns", it) }
        Spacer(Modifier.height(20.dp))
        Eyebrow("For sites that go direct")
        Spacer(Modifier.height(12.dp))
        DnsPicker(DirectPresets, s.settings.directDns, "An IP, or https://…") { onSetting("directDns", it) }
        Spacer(Modifier.height(20.dp))
        Eyebrow("Addresses")
        Spacer(Modifier.height(12.dp))
        PillChoice(
            listOf("prefer_ipv4" to "Prefer IPv4", "prefer_ipv6" to "Prefer IPv6", "ipv4_only" to "IPv4 only"),
            { it.first == s.advanced.dnsStrategy }, { it.second }, { onSetting("dnsStrategy", it.first) },
        )
        Spacer(Modifier.height(8.dp))
        SwitchRow(NeoIcons.Sparkle, "FakeDNS", "Answers at once with stand-in addresses; the server looks them up.", s.advanced.fakeDns) { onSetting("fakeDns", it) }
    }
    Note("Changes here apply the next time you connect.")
}

private fun presetName(presets: List<Preset>, value: String) =
    presets.firstOrNull { it.value.equals(value, true) }?.label ?: value.removePrefix("https://").substringBefore('/')

private val MatchLabels = listOf("Suffix" to "Domain & subdomains", "Domain" to "Exact domain", "Keyword" to "Contains", "IpCidr" to "IP range")
private val ActionLabels = listOf("Direct" to "Direct", "Proxy" to "VPN", "Block" to "Block")

@Composable
private fun RuleRow(rule: Rule, onToggle: () -> Unit, onDelete: () -> Unit) {
    val (tone, label) = when (rule.action) {
        "Direct" -> Neo.colors.muted to "Direct"
        "Block" -> Neo.colors.bad to "Block"
        else -> Neo.colors.accentInk to "VPN"
    }
    Row(Modifier.fillMaxWidth().padding(vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.clip(CircleShape).background(tone.copy(alpha = 0.14f)).padding(horizontal = 10.dp, vertical = 4.dp)) {
            Text(label, style = MaterialTheme.typography.labelMedium, color = tone, fontWeight = FontWeight.SemiBold)
        }
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(rule.value, style = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace), maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(MatchLabels.firstOrNull { it.first == rule.match }?.second ?: rule.match, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
        }
        Switch(rule.enabled, { onToggle() })
        Box(Modifier.size(40.dp).clip(CircleShape).clickable(onClick = onDelete), contentAlignment = Alignment.Center) {
            Icon(NeoIcons.Trash, Lang.t("Delete rule"), Modifier.size(18.dp), tint = Neo.colors.muted)
        }
    }
}

@Composable
private fun AddRule(onAdd: suspend (String, String, String) -> Boolean) {
    var open by rememberSaveable { mutableStateOf(false) }
    var match by rememberSaveable { mutableStateOf("Suffix") }
    var action by rememberSaveable { mutableStateOf("Direct") }
    var value by rememberSaveable { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    Column(Modifier.animateContentSize()) {
        if (!open) {
            FilledTonalButton(onClick = { open = true }) {
                Icon(NeoIcons.Plus, null, Modifier.size(16.dp)); Spacer(Modifier.width(6.dp)); Text("Add a rule")
            }
        } else {
            Eyebrow("Match")
            Spacer(Modifier.height(8.dp))
            PillChoice(MatchLabels, { it.first == match }, { it.second }, { match = it.first })
            Spacer(Modifier.height(10.dp))
            OutlinedTextField(
                value, { value = it }, Modifier.fillMaxWidth(),
                label = { Text(if (match == "IpCidr") "IP range" else "Domain") },
                placeholder = { Text(if (match == "IpCidr") "10.0.0.0/8" else "example.ir", color = Neo.colors.faint) },
                singleLine = true, shape = RoundedCornerShape(16.dp),
                textStyle = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace),
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, autoCorrectEnabled = false),
            )
            Spacer(Modifier.height(10.dp))
            Eyebrow("Send it")
            Spacer(Modifier.height(8.dp))
            PillChoice(ActionLabels, { it.first == action }, { it.second }, { action = it.first })
            Spacer(Modifier.height(12.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(
                    onClick = {
                        scope.launch {
                            busy = true
                            try { if (onAdd(match, value.trim(), action)) { value = ""; open = false } } finally { busy = false }
                        }
                    },
                    enabled = value.isNotBlank() && !busy,
                ) { Text("Add rule") }
                TextButton(onClick = { open = false }) { Text("Cancel") }
            }
        }
    }
}

// ═══════════════════════════════ DNS ═══════════════════════════════

private data class Preset(val label: String, val value: String)

private val RemotePresets = listOf(
    Preset("Cloudflare", "https://1.1.1.1/dns-query"),
    Preset("Google", "https://8.8.8.8/dns-query"),
    Preset("Quad9", "https://9.9.9.9/dns-query"),
    Preset("AdGuard", "https://94.140.14.14/dns-query"),
)

private val DirectPresets = listOf(
    Preset("System", "local"),
    Preset("Shecan", "178.22.122.100"),
    Preset("Electro", "78.157.42.100"),
    Preset("Radar", "10.202.10.10"),
    Preset("Cloudflare", "1.1.1.1"),
    Preset("Google", "8.8.8.8"),
)

@Composable
private fun DnsPicker(presets: List<Preset>, value: String, hint: String, onPick: (String) -> Unit) {
    val known = presets.firstOrNull { it.value.equals(value, true) }
    var custom by rememberSaveable { mutableStateOf(known == null) }
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        presets.forEach { p -> ChoicePill(p.label, !custom && known == p) { custom = false; onPick(p.value) } }
        ChoicePill("Custom", custom, NeoIcons.Edit) { custom = true }
    }
    if (!custom && known != null) {
        Spacer(Modifier.height(8.dp))
        Text(known.value, style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace), color = Neo.colors.faint)
    }
    AnimatedVisibility(custom, enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut()) {
        SaveField(value.takeIf { known == null }.orEmpty(), hint) { onPick(it) }
    }
}

/** Saved when the field loses focus or Done is pressed, not on every key. */
@Composable
private fun SaveField(value: String, hint: String, onSave: (String) -> Unit) {
    var text by remember(value) { mutableStateOf(value) }
    fun commit() { if (text.isNotBlank() && text.trim() != value) onSave(text.trim()) }
    OutlinedTextField(
        value = text, onValueChange = { text = it },
        modifier = Modifier.fillMaxWidth().padding(top = 10.dp).onFocusChanged { if (!it.isFocused) commit() },
        placeholder = { Text(hint, color = Neo.colors.faint) }, singleLine = true,
        textStyle = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace),
        shape = RoundedCornerShape(16.dp),
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Done, autoCorrectEnabled = false),
        keyboardActions = KeyboardActions(onDone = { commit() }),
    )
}

// ═══════════════════════════════ Advanced ═══════════════════════════════

@Composable
private fun AdvancedTab(s: UiState, onSetting: (String, Any) -> Unit, onCall: suspend (String, JSONObject) -> JSONObject?) {
    val st = s.settings
    val on = listOfNotNull("Mux".takeIf { st.mux }, "Sniff".takeIf { st.sniff }, "IPv6".takeIf { st.ipv6 }, "Fragment".takeIf { st.fragment })
    Fold(NeoIcons.Layers, "Connection", if (on.isEmpty()) "Everything off" else Lang.f("On: {0}", on.joinToString(if (Lang.code == "fa") "، " else ", "))) {
        SwitchRow(NeoIcons.Layers, "Multiplex (mux)", "Fewer handshakes on VLESS, VMess, Trojan and Shadowsocks.", st.mux) { onSetting("mux", it) }
        FullWidthDivider()
        SwitchRow(NeoIcons.Route, "Sniff destination", "Reads real host names, for better routing.", st.sniff) { onSetting("sniff", it) }
        FullWidthDivider()
        SwitchRow(NeoIcons.Globe, "IPv6 in the tunnel", "Off blocks IPv6 entirely, which prevents IPv6 leaks.", st.ipv6) { onSetting("ipv6", it) }
        FullWidthDivider()
        SwitchRow(NeoIcons.Bolt, "Fragment TLS hello", "Helps on networks that block by server name.", st.fragment) { onSetting("fragment", it) }
        FullWidthDivider()
        SwitchRow(NeoIcons.ShieldCheck, "DNS leak test", "Part of the check after connecting; takes a few seconds.", st.dnsLeak) { onSetting("dnsLeak", it) }
    }
    val stackName = when (s.advanced.tunStack) { "system" -> "System"; "gvisor" -> "gVisor"; else -> "Mixed" }
    Fold(MoreIcons.Chip, "Tunnel", "$stackName stack · MTU ${s.advanced.mtu}") {
        Eyebrow("Network stack")
        Spacer(Modifier.height(12.dp))
        PillChoice(
            listOf("mixed" to "Mixed", "system" to "System", "gvisor" to "gVisor"),
            { it.first == s.advanced.tunStack }, { it.second }, { onSetting("tunStack", it.first) },
        )
        Spacer(Modifier.height(8.dp))
        Text(
            when (s.advanced.tunStack) {
                "system" -> "Fastest; some networks drop its UDP."
                "gvisor" -> "Most compatible; uses a little more battery."
                else -> "TCP by the system, UDP by gVisor. Best for most."
            },
            style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
        )
        Spacer(Modifier.height(20.dp))
        Eyebrow("MTU")
        Spacer(Modifier.height(12.dp))
        PillChoice(listOf(1280, 1400, 1500, 9000), { it == s.advanced.mtu }, { "$it" }, { onSetting("mtu", it) })
        Spacer(Modifier.height(8.dp))
        Text("Lower it if some sites load halfway. Core: ${s.routing.core}.", style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
    }
    DataFold(onCall)
    Note("Changes here apply the next time you connect.")
}

// ═══════════════════════════════ Data ═══════════════════════════════

private data class Wipe(val what: String, val title: String, val body: String, val confirm: String, val icon: ImageVector)

private val Wipes = listOf(
    Wipe("pings", "Clear ping results", "Forget every server's latency.", "Clear", NeoIcons.Activity),
    Wipe("rules", "Delete routing rules", "Removes all your custom rules.", "Delete rules", NeoIcons.Route),
    Wipe("settings", "Reset settings", "DNS, routing and every switch go back to how Neoray came. Servers stay.", "Reset", NeoIcons.Refresh),
    Wipe("servers", "Delete all servers", "Every server and subscription is removed. This can't be undone.", "Delete all", NeoIcons.Trash),
)

@Composable
private fun DataFold(onCall: suspend (String, JSONObject) -> JSONObject?) {
    val scope = rememberCoroutineScope()
    var ask by remember { mutableStateOf<Wipe?>(null) }
    Fold(MoreIcons.Database, "Clean up", "Ping results, rules, settings, servers") {
        Wipes.forEachIndexed { i, w ->
            if (i > 0) FullWidthDivider()
            val danger = w.what == "servers" || w.what == "settings"
            Row(Modifier.fillMaxWidth().clickable { ask = w }.padding(vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                IconBadge(w.icon, size = 36.dp, bg = if (danger) Neo.colors.badSoft else Neo.colors.tile, tint = if (danger) Neo.colors.bad else MaterialTheme.colorScheme.onSurface)
                Spacer(Modifier.width(16.dp))
                Column(Modifier.weight(1f)) {
                    Text(w.title, style = MaterialTheme.typography.titleSmall, color = if (danger) Neo.colors.bad else MaterialTheme.colorScheme.onSurface)
                    Text(w.body, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                }
            }
        }
    }
    ask?.let { w ->
        ConfirmDialog(Lang.f("{0}?", Lang.t(w.title)), w.body, w.confirm, onDismiss = { ask = null }) {
            scope.launch { onCall("reset", json("what" to w.what)) }
        }
    }
}

// ═══════════════════════════════ Pieces ═══════════════════════════════

@Composable
private fun Card(title: String, content: @Composable ColumnScope.() -> Unit) {
    NeoCard(contentPadding = PaddingValues(20.dp)) {
        Eyebrow(title)
        Spacer(Modifier.height(14.dp))
        content()
    }
}

@Composable
private fun Note(text: String) {
    Row(Modifier.padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(MoreIcons.Info, null, Modifier.size(14.dp), tint = Neo.colors.muted)
        Spacer(Modifier.width(6.dp))
        Text(text, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
    }
}

@Composable
private fun SwitchRow(icon: ImageVector, title: String, sub: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        Modifier.fillMaxWidth().clickable { onChange(!checked) }.padding(vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        IconBadge(icon, size = 36.dp)
        Spacer(Modifier.width(16.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            Text(sub, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
        }
        Spacer(Modifier.width(10.dp))
        Switch(checked, onChange)
    }
}

@Composable
private fun LinkRow(icon: ImageVector, title: String, sub: String, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClick = onClick).padding(vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        IconBadge(icon, size = 40.dp, bg = Neo.colors.glassAccent, tint = Neo.colors.accentInk)
        Spacer(Modifier.width(16.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            Text(sub, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
        }
        Icon(NeoIcons.ArrowRight, null, Modifier.size(18.dp), tint = Neo.colors.muted)
    }
}

@Composable
private fun ConfirmDialog(title: String, body: String, action: String, onDismiss: () -> Unit, onConfirm: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = { Text(body) },
        confirmButton = {
            TextButton(onClick = { onDismiss(); onConfirm() }) { Text(action, color = Neo.colors.bad) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
        containerColor = if (Neo.colors.isDark) Color(0xFF1A1A20) else Color(0xFFF8F6F2),
        shape = RoundedCornerShape(28.dp),
    )
}
