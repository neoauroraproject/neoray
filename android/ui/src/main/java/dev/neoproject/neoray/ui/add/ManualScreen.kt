@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.add

import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MenuAnchorType
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Switch
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.heightIn
import androidx.compose.ui.graphics.Color
import dev.neoproject.neoray.ui.common.ChoicePill
import dev.neoproject.neoray.ui.common.PillChoice
import dev.neoproject.neoray.ui.core.LinkParser
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.core.Fingerprints
import dev.neoproject.neoray.ui.core.ManualServer
import dev.neoproject.neoray.ui.core.Proto
import dev.neoproject.neoray.ui.core.SsMethods
import dev.neoproject.neoray.ui.core.Transports
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import kotlinx.coroutines.launch
import java.util.UUID

/** A stored server opened for editing: its link (or WireGuard config) and name. */
data class EditTarget(val id: String, val text: String, val name: String, val fromSubscription: Boolean)

/**
 * A server typed in by hand, or an existing one being edited. Saving turns the form into a
 * link: a new one is imported like a paste, an edited one replaces the stored server.
 * Links the form can't show fully are edited as text, so nothing in them is lost.
 */
@Composable
fun ManualScreen(
    onBack: () -> Unit,
    onSave: suspend (text: String, name: String?) -> Boolean,
    edit: EditTarget? = null,
    onDelete: (() -> Unit)? = null,
    onShare: (() -> Unit)? = null,
    onCopy: (() -> Unit)? = null,
) {
    val parsed = remember(edit) { edit?.let { LinkParser.parse(it.text, it.name) } }
    var m by remember(edit) { mutableStateOf(parsed ?: ManualServer()) }
    var raw by remember(edit) { mutableStateOf(edit?.text.orEmpty()) }
    var rawName by remember(edit) { mutableStateOf(edit?.name.orEmpty()) }
    // Editing as text: when asked, or when the form can't hold everything in the link.
    var asText by rememberSaveable(edit) { mutableStateOf(edit != null && parsed == null) }
    var showError by rememberSaveable { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val problem = if (asText) (if (raw.isBlank()) "Paste the server's link." else null) else m.problem()

    fun save() {
        if (problem != null) { showError = true; return }
        scope.launch {
            busy = true
            try {
                val ok = if (asText) onSave(raw.trim(), rawName.trim().ifEmpty { null }) else onSave(m.build(), m.name.trim().ifEmpty { null })
                if (ok) onBack()
            } finally {
                busy = false
            }
        }
    }

    Scaffold(
        containerColor = Color.Transparent,
        topBar = {
            TopAppBar(
                title = { Text(if (edit != null) "Edit server" else "Add a server") },
                navigationIcon = { IconButton(onClick = onBack) { Icon(NeoIcons.Back, Lang.t("Back")) } },
                actions = { TextButton(onClick = ::save, enabled = !busy) { Text("Save") } },
                colors = TopAppBarDefaults.topAppBarColors(containerColor = Color.Transparent),
            )
        },
    ) { pad ->
        Column(
            Modifier
                .fillMaxSize()
                .padding(pad)
                .imePadding()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 16.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (edit != null) EditHeader(edit, parsed != null, asText, { asText = it }, onCopy, onShare, onDelete)

            if (asText) {
                Section("Server") {
                    Field("Name", rawName, { rawName = it }, placeholder = "Keep the link's name")
                    OutlinedTextField(
                        value = raw, onValueChange = { raw = it },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 160.dp),
                        label = { Text("Link or config") },
                        shape = RoundedCornerShape(16.dp),
                        textStyle = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, autoCorrectEnabled = false),
                    )
                    Text(
                        "vless://, vmess://, trojan://, ss://, hy2://, tuic://, socks://, wireguard:// or a WireGuard .conf",
                        style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
                    )
                }
            }

            if (!asText) LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 4.dp)) {
                items(Proto.entries.toList()) { p ->
                    ChoicePill(p.title, m.proto == p) {
                        m = m.copy(
                            proto = p,
                            port = if (p == Proto.WireGuard) "51820" else if (m.proto == Proto.WireGuard) "443" else m.port,
                            security = if (p == Proto.VLESS) m.security else if (m.security == "reality") "tls" else m.security,
                        )
                    }
                }
            }

            if (!asText) FormSections(m) { m = it }

            AnimatedVisibility(showError && problem != null) {
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(horizontal = 4.dp)) {
                    Icon(NeoIcons.Info, null, Modifier.size(16.dp), tint = Neo.colors.bad)
                    Spacer(Modifier.width(6.dp))
                    Text(problem ?: "", style = MaterialTheme.typography.bodyMedium, color = Neo.colors.bad)
                }
            }

            Button(onClick = ::save, enabled = !busy, modifier = Modifier.fillMaxWidth().height(56.dp)) {
                if (busy) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = MaterialTheme.colorScheme.onPrimary)
                else Icon(NeoIcons.Check, null, Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text(if (edit != null) "Save changes" else "Save and select", style = MaterialTheme.typography.titleSmall)
            }
        }
    }
}

@Composable
private fun EditHeader(
    edit: EditTarget,
    formOk: Boolean,
    asText: Boolean,
    onMode: (Boolean) -> Unit,
    onCopy: (() -> Unit)?,
    onShare: (() -> Unit)?,
    onDelete: (() -> Unit)?,
) {
    NeoCard(contentPadding = PaddingValues(16.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            ChoicePill("Form", !asText, NeoIcons.Sliders, enabled = formOk) { onMode(false) }
            ChoicePill("Link", asText, NeoIcons.Link) { onMode(true) }
        }
        if (!formOk) {
            Spacer(Modifier.height(10.dp))
            Text(
                "This link has options the form doesn't show, so it opens as text: edit it there and nothing is lost.",
                style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
            )
        }
        if (edit.fromSubscription) {
            Spacer(Modifier.height(10.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(NeoIcons.Info, null, Modifier.size(16.dp), tint = Neo.colors.warn)
                Spacer(Modifier.width(8.dp))
                Text(
                    "From a subscription: its next update brings back the provider's version.",
                    style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted,
                )
            }
        }
        Spacer(Modifier.height(12.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            onCopy?.let { SmallAction("Copy", NeoIcons.Copy, Modifier.weight(1f), it) }
            onShare?.let { SmallAction("Share", NeoIcons.Share, Modifier.weight(1f), it) }
            onDelete?.let { SmallAction("Delete", NeoIcons.Trash, Modifier.weight(1f), it, danger = true) }
        }
    }
}

@Composable
private fun SmallAction(text: String, icon: androidx.compose.ui.graphics.vector.ImageVector, modifier: Modifier, onClick: () -> Unit, danger: Boolean = false) {
    val fg = if (danger) Neo.colors.bad else MaterialTheme.colorScheme.onSurface
    Row(
        modifier
            .height(42.dp)
            .glass(CircleShape)
            .clickable(onClick = onClick),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.Center,
    ) {
        Icon(icon, null, Modifier.size(16.dp), tint = fg)
        Spacer(Modifier.width(6.dp))
        Text(text, style = MaterialTheme.typography.labelLarge, color = fg)
    }
}

@Composable
private fun FormSections(m: ManualServer, set: (ManualServer) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Section("Server") {
                Field("Name", m.name, { set(m.copy(name = it)) }, placeholder = "My server")
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Field("Address", m.address, { set(m.copy(address = it.trim())) }, Modifier.weight(1f), placeholder = "example.com or 1.2.3.4", keyboard = KeyboardType.Uri)
                    Field("Port", m.port, { set(m.copy(port = it.filter(Char::isDigit).take(5))) }, Modifier.width(104.dp), keyboard = KeyboardType.Number)
                }
            }

            when (m.proto) {
                Proto.VLESS, Proto.VMess -> Section("Account") {
                    Field("UUID", m.uuid, { set(m.copy(uuid = it.trim())) }, mono = true,
                        trailing = { TextButton(onClick = { set(m.copy(uuid = UUID.randomUUID().toString())) }) { Text("New") } })
                    if (m.proto == Proto.VLESS) Choice("Flow", m.flow.ifEmpty { "none" }, listOf("none", "xtls-rprx-vision")) {
                        set(m.copy(flow = if (it == "none") "" else it))
                    }
                }
                Proto.Trojan, Proto.Hysteria2 -> Section("Account") {
                    Field("Password", m.password, { set(m.copy(password = it)) }, secret = true)
                }
                Proto.Shadowsocks -> Section("Account") {
                    Choice("Method", m.method, SsMethods) { set(m.copy(method = it)) }
                    Field("Password", m.password, { set(m.copy(password = it)) }, secret = true)
                }
                Proto.TUIC -> Section("Account") {
                    Field("UUID", m.uuid, { set(m.copy(uuid = it.trim())) }, mono = true)
                    Field("Password", m.password, { set(m.copy(password = it)) }, secret = true)
                    Choice("Congestion control", m.congestion, listOf("bbr", "cubic", "new_reno")) { set(m.copy(congestion = it)) }
                }
                Proto.Socks -> Section("Account (optional)") {
                    Field("Username", m.username, { set(m.copy(username = it)) })
                    Field("Password", m.password, { set(m.copy(password = it)) }, secret = true)
                }
                Proto.WireGuard -> {
                    Section("Interface (this phone)") {
                        Field("Private key", m.privateKey, { set(m.copy(privateKey = it.trim())) }, mono = true, secret = true)
                        Field("Address", m.localAddress, { set(m.copy(localAddress = it.trim())) }, placeholder = "172.16.0.2/32, fd00::2/128")
                        Field("MTU", m.mtu, { set(m.copy(mtu = it.filter(Char::isDigit).take(5))) }, keyboard = KeyboardType.Number)
                    }
                    Section("Peer (the server)") {
                        Field("Public key", m.peerPublicKey, { set(m.copy(peerPublicKey = it.trim())) }, mono = true)
                        Field("Preshared key (optional)", m.presharedKey, { set(m.copy(presharedKey = it.trim())) }, mono = true, secret = true)
                        Field("Reserved (optional)", m.reserved, { set(m.copy(reserved = it.trim())) }, placeholder = "1,2,3")
                    }
                }
            }

            if (m.proto.hasTransport) Section("Transport") {
                Choice("Network", m.transport, Transports) { set(m.copy(transport = it)) }
                AnimatedVisibility(m.transport != "tcp" && m.transport != "grpc") {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Field("Path", m.path, { set(m.copy(path = it.trim())) }, placeholder = "/")
                        Field("Host header", m.host, { set(m.copy(host = it.trim())) }, keyboard = KeyboardType.Uri)
                    }
                }
                AnimatedVisibility(m.transport == "grpc") {
                    Field("Service name", m.serviceName, { set(m.copy(serviceName = it.trim())) })
                }
            }

            if (m.proto.hasTls) Section("Security") {
                val options = if (m.proto == Proto.VLESS) listOf("none", "tls", "reality") else listOf("none", "tls")
                PillChoice(options, { m.security == it }, { if (it == "none") "None" else it.uppercase() }, { set(m.copy(security = it)) })
                AnimatedVisibility(m.security != "none") {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Field("SNI", m.sni, { set(m.copy(sni = it.trim())) }, placeholder = "Server name", keyboard = KeyboardType.Uri)
                        Choice("Fingerprint", m.fingerprint, Fingerprints) { set(m.copy(fingerprint = it)) }
                        if (m.security == "reality") {
                            Field("Public key", m.publicKey, { set(m.copy(publicKey = it.trim())) }, mono = true)
                            Field("Short ID", m.shortId, { set(m.copy(shortId = it.trim())) }, mono = true)
                            Field("SpiderX (optional)", m.spiderX, { set(m.copy(spiderX = it.trim())) })
                        } else {
                            Field("ALPN (optional)", m.alpn, { set(m.copy(alpn = it.trim())) }, placeholder = "h2,http/1.1")
                            Toggle("Allow insecure certificates", m.allowInsecure) { set(m.copy(allowInsecure = it)) }
                        }
                    }
                }
            }

            if (m.proto == Proto.Hysteria2 || m.proto == Proto.TUIC) Section("TLS") {
                Field("SNI", m.sni, { set(m.copy(sni = it.trim())) }, keyboard = KeyboardType.Uri)
                if (m.proto == Proto.Hysteria2) Field("Obfuscation password (optional)", m.obfsPassword, { set(m.copy(obfsPassword = it)) }, secret = true)
                else Field("ALPN", m.alpn, { set(m.copy(alpn = it.trim())) }, placeholder = "h3")
                Toggle("Allow insecure certificates", m.allowInsecure) { set(m.copy(allowInsecure = it)) }
            }
    }
}

@Composable
private fun Section(title: String, content: @Composable () -> Unit) {
    NeoCard(Modifier.animateContentSize(), contentPadding = PaddingValues(16.dp)) {
        Eyebrow(title)
        Spacer(Modifier.height(12.dp))
        Column(verticalArrangement = Arrangement.spacedBy(10.dp)) { content() }
    }
}

@Composable
private fun Field(
    label: String,
    value: String,
    onChange: (String) -> Unit,
    modifier: Modifier = Modifier.fillMaxWidth(),
    placeholder: String? = null,
    mono: Boolean = false,
    secret: Boolean = false,
    keyboard: KeyboardType = KeyboardType.Text,
    trailing: (@Composable () -> Unit)? = null,
) {
    var visible by remember { mutableStateOf(false) }
    OutlinedTextField(
        value = value, onValueChange = onChange, modifier = modifier,
        label = { Text(label) },
        placeholder = placeholder?.let { { Text(it, color = Neo.colors.faint) } },
        singleLine = true,
        shape = RoundedCornerShape(16.dp),
        textStyle = if (mono) MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace) else MaterialTheme.typography.bodyLarge,
        visualTransformation = if (secret && !visible) PasswordVisualTransformation() else VisualTransformation.None,
        keyboardOptions = KeyboardOptions(keyboardType = if (secret) KeyboardType.Password else keyboard, autoCorrectEnabled = false),
        trailingIcon = trailing ?: if (secret) ({
            IconButton(onClick = { visible = !visible }) { Icon(if (visible) NeoIcons.EyeOff else NeoIcons.Eye, Lang.t(if (visible) "Hide" else "Show")) }
        }) else null,
    )
}

@Composable
private fun Choice(label: String, value: String, options: List<String>, onPick: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    ExposedDropdownMenuBox(expanded = open, onExpandedChange = { open = it }) {
        OutlinedTextField(
            value = value, onValueChange = {}, readOnly = true, label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(open) },
            shape = RoundedCornerShape(16.dp),
            modifier = Modifier.fillMaxWidth().menuAnchor(MenuAnchorType.PrimaryNotEditable),
        )
        ExposedDropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            options.forEach { o ->
                DropdownMenuItem(text = { Text(o) }, onClick = { onPick(o); open = false },
                    trailingIcon = { if (o == value) Icon(NeoIcons.Check, null, tint = MaterialTheme.colorScheme.primary) })
            }
        }
    }
}

@Composable
private fun Toggle(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
        Switch(checked, onChange)
    }
}
