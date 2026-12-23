@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.add

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.IconBadge
import dev.neoproject.neoray.ui.core.Core
import dev.neoproject.neoray.ui.core.CoreException
import dev.neoproject.neoray.ui.core.json
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** What the core makes of a text: a link or list, a subscription, a locked config, a WireGuard file. */
data class Peek(val kind: String, val label: String, val needsPassword: Boolean, val ok: Boolean)

@Composable
fun AddSheet(
    initialText: String,
    onDismiss: () -> Unit,
    onPaste: () -> Unit,
    onScan: () -> Unit,
    onPhoto: () -> Unit,
    onFile: () -> Unit,
    onManual: () -> Unit,
    onImport: suspend (text: String, password: String?, name: String?) -> Boolean,
) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    var showText by remember { mutableStateOf(initialText.isNotEmpty()) }
    var text by remember { mutableStateOf(initialText) }
    var password by remember { mutableStateOf("") }
    var name by remember { mutableStateOf("") }
    var peek by remember { mutableStateOf<Peek?>(null) }
    var busy by remember { mutableStateOf(false) }

    // What the text is, as the user types (the core answers; debounced).
    LaunchedEffect(text) {
        if (text.isBlank()) { peek = null; return@LaunchedEffect }
        delay(250)
        peek = try {
            val r = Core.call("peek", json("text" to text))
            Peek(r.optString("kind"), r.optString("label"), r.optBoolean("needsPassword"), r.optBoolean("ok"))
        } catch (e: CoreException) {
            Peek("none", e.message ?: "", false, false)
        }
    }

    fun hideThen(action: () -> Unit) = scope.launch { sheet.hide() }.invokeOnCompletion { onDismiss(); action() }

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = sheet, containerColor = MaterialTheme.colorScheme.surfaceContainer) {
        Column(
            Modifier
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .windowInsetsPadding(WindowInsets.navigationBars)
                .imePadding()
                .padding(bottom = 16.dp)
                .animateContentSize(),
        ) {
            Text("Add servers", style = MaterialTheme.typography.headlineSmall)
            Spacer(Modifier.height(4.dp))
            Text(
                "A link, a list, a subscription, a JSON or WireGuard config, or a locked config: Neoray figures out which.",
                style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
            )
            Spacer(Modifier.height(20.dp))

            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Option(NeoIcons.Clipboard, "Paste", "From clipboard", Modifier.weight(1f), primary = true) { hideThen(onPaste) }
                Option(NeoIcons.Qr, "Scan QR", "With the camera", Modifier.weight(1f)) { hideThen(onScan) }
            }
            Spacer(Modifier.height(10.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Option(NeoIcons.Upload, "QR in a photo", "A screenshot", Modifier.weight(1f)) { hideThen(onPhoto) }
                Option(NeoIcons.File, "Import file", ".conf · .neoray · .txt", Modifier.weight(1f)) { hideThen(onFile) }
            }
            Spacer(Modifier.height(10.dp))
            Row2(NeoIcons.Edit, "Enter manually", "VLESS, VMess, Trojan, Shadowsocks, Hysteria2, TUIC, WireGuard") { hideThen(onManual) }
            Spacer(Modifier.height(8.dp))
            Row2(NeoIcons.Link, "Type or paste text", "A subscription URL, links, or a WireGuard [Interface] block") { showText = !showText }

            AnimatedVisibility(showText) {
                Column(Modifier.padding(top = 14.dp)) {
                    OutlinedTextField(
                        value = text, onValueChange = { text = it },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 120.dp),
                        placeholder = { Text("vless://…  ss://…  https://provider/sub  [Interface]…") },
                        textStyle = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                        shape = RoundedCornerShape(18.dp),
                    )
                    peek?.let { p ->
                        Row(Modifier.padding(top = 8.dp, start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                            Icon(
                                if (p.ok) NeoIcons.Check else NeoIcons.Info, null, Modifier.size(16.dp),
                                tint = if (p.ok) MaterialTheme.colorScheme.primary else Neo.colors.warn,
                            )
                            Spacer(Modifier.width(6.dp))
                            Text(p.label, style = MaterialTheme.typography.bodySmall, color = if (p.ok) Neo.colors.muted else Neo.colors.warn)
                        }
                    }
                    if (peek?.needsPassword == true) {
                        Spacer(Modifier.height(10.dp))
                        OutlinedTextField(
                            value = password, onValueChange = { password = it }, modifier = Modifier.fillMaxWidth(),
                            label = { Text("Password") }, singleLine = true, shape = RoundedCornerShape(18.dp),
                            visualTransformation = PasswordVisualTransformation(),
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                        )
                    }
                    if (peek?.kind == "subscription") {
                        Spacer(Modifier.height(10.dp))
                        OutlinedTextField(
                            value = name, onValueChange = { name = it }, modifier = Modifier.fillMaxWidth(),
                            label = { Text("Name (optional)") }, singleLine = true, shape = RoundedCornerShape(18.dp),
                        )
                    }
                    Spacer(Modifier.height(14.dp))
                    Button(
                        onClick = {
                            scope.launch {
                                busy = true
                                val ok = try {
                                    onImport(text, password.ifBlank { null }, name.ifBlank { null })
                                } finally {
                                    busy = false
                                }
                                if (ok) hideThen {}
                            }
                        },
                        enabled = peek?.ok == true && !busy && (peek?.needsPassword != true || password.isNotBlank()),
                        modifier = Modifier.fillMaxWidth().height(52.dp),
                    ) {
                        if (busy) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = MaterialTheme.colorScheme.onPrimary)
                        else Icon(NeoIcons.Plus, null, Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(if (peek?.kind == "subscription") "Add subscription" else "Add servers")
                    }
                }
            }
        }
    }
}

@Composable
private fun Option(icon: ImageVector, title: String, sub: String, modifier: Modifier, primary: Boolean = false, onClick: () -> Unit) {
    val bg = if (primary) MaterialTheme.colorScheme.primary else Neo.colors.soft
    val fg = if (primary) MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onSurface
    Column(
        modifier
            .clip(RoundedCornerShape(24.dp))
            .background(bg)
            .clickable(onClick = onClick)
            .padding(16.dp),
    ) {
        IconBadge(
            icon, size = 40.dp,
            bg = if (primary) androidx.compose.ui.graphics.Color.White.copy(alpha = 0.18f) else MaterialTheme.colorScheme.surfaceContainer,
            tint = fg,
        )
        Spacer(Modifier.height(14.dp))
        Text(title, style = MaterialTheme.typography.titleSmall, color = fg)
        Text(sub, style = MaterialTheme.typography.bodySmall, color = fg.copy(alpha = 0.7f), maxLines = 1)
    }
}

@Composable
private fun Row2(icon: ImageVector, title: String, sub: String, onClick: () -> Unit) {
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(20.dp))
            .background(Neo.colors.soft)
            .clickable(onClick = onClick)
            .padding(14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        IconBadge(icon, size = 40.dp, bg = MaterialTheme.colorScheme.surfaceContainer)
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            Text(sub, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 2)
        }
        Icon(NeoIcons.ArrowRight, null, Modifier.size(18.dp), tint = Neo.colors.muted)
    }
}
