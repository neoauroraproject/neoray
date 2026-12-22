package dev.neoproject.neoray.ui

import android.Manifest
import android.annotation.SuppressLint
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.util.Base64
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import dev.neoproject.neoray.ui.add.decodeQrFromImage
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.Core
import dev.neoproject.neoray.ui.core.CoreException
import dev.neoproject.neoray.ui.core.json
import dev.neoproject.neoray.ui.theme.NeorayTheme
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch

/**
 * The only activity. Owns everything that needs an Activity: the VPN permission, the
 * clipboard, pickers, share sheets; the screens get them as plain functions ([Actions]).
 */
class MainActivity : ComponentActivity() {

    /** Text the Add sheet should open with (a locked config that needs its password, say). */
    val addRequest = MutableStateFlow<String?>(null)

    private var pendingConnectId: String? = null

    private val vpnPermission = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        if (r.resultCode == RESULT_OK) startConnect(pendingConnectId)
        else Core.notify("Neoray needs VPN permission to connect", "Allow it when Android asks, then tap Connect again.")
    }

    private val notificationPermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    private val openFile = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> uri?.let(::importFile) }

    private val pickPhoto = registerForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
        if (uri != null) decodeQrFromImage(this, uri) { text ->
            if (text == null) Core.notify("No QR code found", "Try a sharper picture, or crop it around the code.")
            else importText(text)
        }
    }

    val actions = Actions(
        connect = ::toggle,
        paste = ::pasteFromClipboard,
        importText = { text, password, name -> importText(text, password, name) },
        pickFile = { openFile.launch(arrayOf("*/*")) },
        pickPhoto = { pickPhoto.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) },
        copy = { text -> copyText(text) },
        share = { text -> shareText(text) },
        openLink = { url -> runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url))) } },
        killSwitch = ::openVpnSettings,
    )

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        Core.attach()
        dev.neoproject.neoray.ui.common.Lang.init(this)
        setContent {
            val state by Core.state.collectAsStateWithLifecycle()
            val dark = when (state.advanced.theme) {
                "light" -> false
                "dark" -> true
                else -> isSystemInDarkTheme()
            }
            // Status and navigation bar icons follow the app's theme, not only the system's.
            val view = LocalView.current
            SideEffect {
                WindowCompat.getInsetsController(window, view).run {
                    isAppearanceLightStatusBars = !dark
                    isAppearanceLightNavigationBars = !dark
                }
            }
            NeorayTheme(dark = dark) {
                App(actions, addRequest)
            }
        }
        if (savedInstanceState == null) handleIntent(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    /** Links shared to the app or opened with it (vless://…, a .conf file) are imported and selected. */
    private fun handleIntent(intent: Intent?) {
        when (intent?.action) {
            Intent.ACTION_SEND -> {
                intent.getStringExtra(Intent.EXTRA_TEXT)?.let { importText(it) }
                    ?: intentStream(intent)?.let(::importFile)
            }
            Intent.ACTION_VIEW -> intent.data?.let { uri ->
                if (uri.scheme == "content" || uri.scheme == "file") importFile(uri) else importText(uri.toString())
            }
        }
    }

    @Suppress("DEPRECATION")
    private fun intentStream(intent: Intent): Uri? =
        if (Build.VERSION.SDK_INT >= 33) intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
        else intent.getParcelableExtra(Intent.EXTRA_STREAM)

    // ───────────── Connect ─────────────

    private fun toggle(id: String?) {
        val s = Core.state.value
        val busy = s.conn.state == ConnState.On || s.conn.state == ConnState.Connecting
        if (busy && (id == null || id == s.conn.liveId)) {
            lifecycleScope.launch { Core.tryCall("disconnect") }
            return
        }
        if (s.servers.isEmpty()) {
            Core.notify("Add a server first", "Paste a link or scan a QR code.")
            addRequest.value = ""
            return
        }
        val askedNotifications = askNotificationsOnce()
        val prepare = runCatching { VpnService.prepare(this) }.getOrNull()
        if (prepare != null) {
            pendingConnectId = id
            vpnPermission.launch(prepare)
        } else {
            // One system dialog at a time: not on the first connect, which asks for the VPN.
            if (!askedNotifications) askBatteryOnce()
            startConnect(id)
        }
    }

    private fun startConnect(id: String?) {
        lifecycleScope.launch { Core.tryCall("connect", json("id" to id)) }
    }

    /** True when Android's notification prompt was shown now (then the battery one waits for next time). */
    private fun askNotificationsOnce(): Boolean {
        if (Build.VERSION.SDK_INT < 33) return false
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) return false
        val prefs = getSharedPreferences("ui", MODE_PRIVATE)
        if (prefs.getBoolean("askedNotifications", false)) return false
        prefs.edit().putBoolean("askedNotifications", true).apply()
        notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        return true
    }

    /**
     * Battery savers stop background apps after a few minutes, and with them the VPN. Ask once
     * to be left out of that; Android shows its own yes/no dialog.
     */
    @SuppressLint("BatteryLife")
    private fun askBatteryOnce() {
        val prefs = getSharedPreferences("ui", MODE_PRIVATE)
        if (prefs.getBoolean("askedBattery", false)) return
        val power = getSystemService(POWER_SERVICE) as? PowerManager ?: return
        if (power.isIgnoringBatteryOptimizations(packageName)) return
        prefs.edit().putBoolean("askedBattery", true).apply()
        runCatching {
            startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
        }
    }

    private fun openVpnSettings() {
        val intent = Intent(Settings.ACTION_VPN_SETTINGS)
        runCatching { startActivity(intent) }.onFailure { runCatching { startActivity(Intent(Settings.ACTION_WIRELESS_SETTINGS)) } }
    }

    // ───────────── Import ─────────────

    /** Paste: whatever is copied is added at once and selected; a locked config asks for its password first. */
    private fun pasteFromClipboard() {
        val clip = getSystemService(ClipboardManager::class.java)?.primaryClip
        val text = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString()?.trim()
        if (text.isNullOrEmpty()) {
            Core.notify("The clipboard is empty", "Copy a server link, subscription or WireGuard config first.")
            return
        }
        importText(text)
    }

    /** Imports and selects; returns whether anything was added (the Add sheet closes on true). */
    private suspend fun importNow(text: String, password: String? = null, name: String? = null): Boolean {
        try {
            if (password == null) {
                val peek = Core.call("peek", json("text" to text))
                if (!peek.optBoolean("ok")) {
                    Core.notify(peek.optString("label").ifBlank { "Nothing Neoray can import" }, "Copy a server link, subscription or WireGuard config.")
                    return false
                }
                if (peek.optBoolean("needsPassword")) {
                    addRequest.value = text
                    return false
                }
            }
            val r = Core.call("import", json("text" to text, "password" to password, "name" to name, "select" to true))
            Core.notify(r.optString("title").ifBlank { "Added" }, r.optString("body"))
            return r.optInt("added") > 0
        } catch (e: CoreException) {
            Core.notify(e.message ?: "Couldn't add it")
            return false
        }
    }

    fun importText(text: String, password: String? = null, name: String? = null): kotlinx.coroutines.Deferred<Boolean> {
        val d = kotlinx.coroutines.CompletableDeferred<Boolean>()
        lifecycleScope.launch { d.complete(importNow(text, password, name)) }
        return d
    }

    private fun importFile(uri: Uri) {
        lifecycleScope.launch {
            val bytes = runCatching { contentResolver.openInputStream(uri)?.use { it.readBytes() } }.getOrNull()
            if (bytes == null || bytes.isEmpty()) {
                Core.notify("Couldn't read the file")
                return@launch
            }
            if (bytes.size > 4 * 1024 * 1024) {
                Core.notify("That file is too big to be a config")
                return@launch
            }
            val name = uri.lastPathSegment?.substringAfterLast('/') ?: "config"
            try {
                val r = Core.call("importFile", json("name" to name, "data" to Base64.encodeToString(bytes, Base64.NO_WRAP)))
                if (r.optBoolean("needsPassword")) addRequest.value = r.optString("text")
                else Core.notify(r.optString("title").ifBlank { "Added" }, r.optString("body"))
            } catch (e: CoreException) {
                Core.notify(e.message ?: "Couldn't import the file")
            }
        }
    }

    // ───────────── Share ─────────────

    private fun copyText(text: String) {
        getSystemService(ClipboardManager::class.java)?.setPrimaryClip(android.content.ClipData.newPlainText("Neoray", text))
        // Android 13+ shows its own "Copied" toast.
        if (Build.VERSION.SDK_INT < 33) Core.notify("Copied")
    }

    private fun shareText(text: String) {
        val send = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text)
        startActivity(Intent.createChooser(send, null))
    }
}

/** What the screens may ask the activity to do. */
class Actions(
    val connect: (id: String?) -> Unit,
    val paste: () -> Unit,
    val importText: (text: String, password: String?, name: String?) -> kotlinx.coroutines.Deferred<Boolean>,
    val pickFile: () -> Unit,
    val pickPhoto: () -> Unit,
    val copy: (String) -> Unit,
    val share: (String) -> Unit,
    val openLink: (String) -> Unit,
    val killSwitch: () -> Unit,
)
