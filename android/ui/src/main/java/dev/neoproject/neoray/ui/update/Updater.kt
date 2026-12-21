package dev.neoproject.neoray.ui.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import dev.neoproject.neoray.ui.common.Lang
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/** A newer Android release on GitHub, and where its download is at. */
data class UpdateState(
    val version: String = "",
    val notes: List<String> = emptyList(),
    val apkUrl: String = "",
    val shaUrl: String = "",
    val downloading: Boolean = false,
    val progress: Float = 0f,
    val error: String = "",
    val ready: Boolean = false,
) {
    val available: Boolean get() = version.isNotEmpty()
}

/**
 * Checks GitHub for a newer Android build (tags android-vX.Y.Z; the Windows release is the one marked
 * Latest, so the list is scanned). Neoray's own traffic follows the phone: direct when disconnected,
 * through the tunnel when connected, so the check works both ways; a failed check is retried once the
 * VPN connects. Nothing downloads until the person taps Update.
 */
object Updater {
    private const val REPO = "neoauroraproject/neoray"
    const val AUTHORITY = "dev.neoproject.neoray.updates"

    private val _state = MutableStateFlow(UpdateState())
    val state: StateFlow<UpdateState> = _state

    /** The "what's new" sheet: opens once per version per run on its own, or when asked from Settings. */
    val sheetOpen = MutableStateFlow(false)
    private var shownFor = ""

    /** True when the last check could not reach GitHub (filtered network): retry after connecting. */
    @Volatile var lastCheckFailed = false
        private set
    @Volatile private var lastCheckAt = 0L
    private val gate = Mutex()

    suspend fun check(context: Context, force: Boolean = false): UpdateState = gate.withLock {
        val now = System.currentTimeMillis()
        if (!force && !lastCheckFailed && now - lastCheckAt < 6 * 3600_000L) return _state.value
        lastCheckAt = now
        withContext(Dispatchers.IO) {
            try {
                val body = get("https://api.github.com/repos/$REPO/releases?per_page=20")
                val releases = JSONArray(body)
                val current = currentVersion(context)
                for (i in 0 until releases.length()) {
                    val r = releases.getJSONObject(i)
                    if (r.optBoolean("draft") || r.optBoolean("prerelease")) continue
                    val tag = r.optString("tag_name")
                    if (!tag.startsWith("android-v")) continue
                    val assets = r.optJSONArray("assets") ?: JSONArray()
                    var apk = ""; var apkName = ""; var sha = ""
                    for (j in 0 until assets.length()) {
                        val a = assets.getJSONObject(j)
                        val name = a.optString("name")
                        if (name.endsWith(".apk", true) && apk.isEmpty()) { apk = a.optString("browser_download_url"); apkName = name }
                    }
                    for (j in 0 until assets.length()) {
                        val a = assets.getJSONObject(j)
                        if (a.optString("name").equals("$apkName.sha256", true)) sha = a.optString("browser_download_url")
                    }
                    if (apk.isEmpty()) continue
                    val version = tag.removePrefix("android-v")
                    lastCheckFailed = false
                    if (newer(version, current)) {
                        val keep = _state.value.takeIf { it.version == version }
                        _state.value = keep ?: UpdateState(version, parseNotes(r.optString("body")), apk, sha)
                        if (shownFor != version || force) { shownFor = version; sheetOpen.value = true }
                    }
                    return@withContext
                }
                lastCheckFailed = false
            } catch (_: Exception) {
                lastCheckFailed = true
            }
        }
        _state.value
    }

    /** Downloads the APK (verified against its .sha256 when the release has one), then opens the installer. */
    suspend fun downloadAndInstall(context: Context) {
        val s = _state.value
        if (!s.available || s.downloading) return
        if (s.ready) { install(context); return }
        _state.value = s.copy(downloading = true, progress = 0f, error = "")
        val file = apkFile(context, s.version)
        try {
            withContext(Dispatchers.IO) {
                file.parentFile?.mkdirs()
                val conn = open(s.apkUrl)
                val total = conn.contentLengthLong
                val digest = MessageDigest.getInstance("SHA-256")
                conn.inputStream.use { input ->
                    file.outputStream().use { out ->
                        val buf = ByteArray(64 * 1024)
                        var read = 0L
                        while (true) {
                            val n = input.read(buf)
                            if (n < 0) break
                            out.write(buf, 0, n)
                            digest.update(buf, 0, n)
                            read += n
                            if (total > 0) _state.value = _state.value.copy(progress = read.toFloat() / total)
                        }
                    }
                }
                if (s.shaUrl.isNotEmpty()) {
                    val want = get(s.shaUrl).trim().split(Regex("\\s+")).firstOrNull()?.lowercase().orEmpty()
                    val got = digest.digest().joinToString("") { "%02x".format(it) }
                    if (want.length == 64 && want != got) {
                        file.delete()
                        throw IllegalStateException("checksum")
                    }
                }
            }
            _state.value = _state.value.copy(downloading = false, progress = 1f, ready = true)
            install(context)
        } catch (e: Exception) {
            file.delete()
            _state.value = _state.value.copy(
                downloading = false, progress = 0f,
                error = if (e.message == "checksum") "The download was damaged. Try again."
                else "The download didn't finish. If GitHub is blocked on your network, connect and try again.",
            )
        }
    }

    /** Hands the APK to Android's installer; first asks for "install unknown apps" if Neoray lacks it. */
    fun install(context: Context) {
        val s = _state.value
        val file = apkFile(context, s.version)
        if (!file.exists()) { _state.value = s.copy(ready = false); return }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) {
            runCatching {
                context.startActivity(
                    Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                )
            }
            pendingInstall = true
            return
        }
        pendingInstall = false
        val uri = FileProvider.getUriForFile(context, AUTHORITY, file)
        runCatching {
            context.startActivity(
                Intent(Intent.ACTION_VIEW)
                    .setDataAndType(uri, "application/vnd.android.package-archive")
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK),
            )
        }
    }

    /** Back from the "install unknown apps" screen with permission: carry on with the install. */
    @Volatile var pendingInstall = false
        private set

    fun resumeInstall(context: Context) {
        if (!pendingInstall) return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) return
        install(context)
    }

    private fun apkFile(context: Context, version: String) = File(File(context.cacheDir, "updates"), "Neoray-$version.apk")

    @Suppress("DEPRECATION")
    fun currentVersion(context: Context): String =
        runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() ?: "0"

    private fun parts(v: String) = v.trim().removePrefix("v").substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }

    fun newer(remote: String, current: String): Boolean {
        val a = parts(remote); val b = parts(current)
        for (i in 0 until maxOf(a.size, b.size, 3)) {
            val x = a.getOrElse(i) { 0 }; val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }

    /**
     * The release notes' bullets for the sheet: the Persian list (inside dir="rtl") in Persian,
     * the other list otherwise; markdown stripped.
     */
    fun parseNotes(body: String): List<String> {
        val text = body.replace("\r\n", "\n")
        val rtlAt = text.indexOf("dir=\"rtl\"", ignoreCase = true)
        val part = when {
            rtlAt < 0 -> text
            Lang.isRtl -> text.substring(rtlAt).substringBefore("</div>")
            else -> text.substring(0, text.lastIndexOf('<', rtlAt).coerceAtLeast(0)) +
                text.substring(rtlAt).substringAfter("</div>", "")
        }
        return part.lines().map { it.trim() }
            .filter { it.startsWith("- ") || it.startsWith("* ") }
            .map { it.drop(2).replace("**", "").replace("`", "").trim() }
            .filter { it.isNotEmpty() }
            .take(8)
    }

    private fun open(url: String): HttpURLConnection {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.connectTimeout = 15_000
        conn.readTimeout = 30_000
        conn.instanceFollowRedirects = true
        conn.setRequestProperty("User-Agent", "Neoray-Android")
        conn.setRequestProperty("Accept", "application/vnd.github+json")
        if (conn.responseCode !in 200..299) throw IllegalStateException("HTTP ${conn.responseCode}")
        return conn
    }

    private fun get(url: String): String = open(url).inputStream.bufferedReader().use { it.readText() }
}
