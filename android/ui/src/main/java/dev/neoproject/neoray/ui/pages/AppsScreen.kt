@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.pages

import dev.neoproject.neoray.ui.common.Lang
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.util.LruCache
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.NeoCard
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.core.ConnState
import dev.neoproject.neoray.ui.core.UiState
import dev.neoproject.neoray.ui.theme.MoreIcons
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.glass
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray

private data class AppEntry(val pkg: String, val label: String)

private val iconCache = LruCache<String, ImageBitmap>(200)

/** Every app with an icon in the launcher, except Neoray itself. */
private fun installedApps(context: Context): List<AppEntry> {
    val pm = context.packageManager
    return pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)
        .map { it.activityInfo.applicationInfo }
        .filter { it.packageName != context.packageName }
        .distinctBy { it.packageName }
        .map { AppEntry(it.packageName, pm.getApplicationLabel(it).toString()) }
        .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.label })
}

private fun loadIcon(context: Context, pkg: String): ImageBitmap? = iconCache.get(pkg) ?: runCatching {
    val d = context.packageManager.getApplicationIcon(pkg)
    val bmp = Bitmap.createBitmap(96, 96, Bitmap.Config.ARGB_8888)
    d.setBounds(0, 0, 96, 96)
    d.draw(Canvas(bmp))
    bmp.asImageBitmap().also { iconCache.put(pkg, it) }
}.getOrNull()

private val Modes = listOf(
    Triple("off", "All apps", "No difference between apps."),
    Triple("skip", "Chosen ones skip the VPN", "For bank apps, games or downloads."),
    Triple("only", "Only chosen ones use the VPN", "Everything else keeps your normal internet."),
)

/** Which apps go through the tunnel: all, all but the chosen ones, or only the chosen ones. */
@Composable
fun AppsScreen(s: UiState, onBack: () -> Unit, onSetting: (String, Any) -> Unit, onReconnect: () -> Unit) {
    val context = LocalContext.current
    val apps by produceState<List<AppEntry>?>(null) { value = withContext(Dispatchers.IO) { installedApps(context) } }
    // Kept here while the page is open: two quick taps must not overwrite each other through the core.
    var mode by rememberSaveable { mutableStateOf(s.routing.apps) }
    var chosen by rememberSaveable { mutableStateOf(ArrayList(s.routing.packages)) }
    val first = rememberSaveable { ArrayList(s.routing.packages) } // on top, and rows don't jump when ticked
    var query by rememberSaveable { mutableStateOf("") }
    var changed by rememberSaveable { mutableStateOf(false) }
    val privacy = s.mode == "Privacy"

    val shown = remember(apps, query) {
        val q = query.trim()
        apps.orEmpty().filter { q.isEmpty() || it.label.contains(q, true) || it.pkg.contains(q, true) }
            .sortedByDescending { it.pkg in first }
    }

    Scaffold(
        containerColor = Color.Transparent,
        topBar = {
            TopAppBar(
                title = { Text("Apps", style = MaterialTheme.typography.headlineMedium) },
                navigationIcon = { IconButton(onClick = onBack) { Icon(NeoIcons.Back, Lang.t("Back")) } },
                colors = TopAppBarDefaults.topAppBarColors(containerColor = Color.Transparent),
            )
        },
        bottomBar = {
            AnimatedVisibility(
                changed && !privacy && (s.conn.state == ConnState.On || s.conn.state == ConnState.Connecting),
                enter = expandVertically() + fadeIn(), exit = shrinkVertically() + fadeOut(),
            ) {
                Row(
                    Modifier
                        .fillMaxWidth()
                        .background(MaterialTheme.colorScheme.surface)
                        .windowInsetsPadding(WindowInsets.navigationBars)
                        .padding(horizontal = 20.dp, vertical = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text("Applies after you reconnect", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
                    Spacer(Modifier.width(12.dp))
                    Button(onClick = { changed = false; onReconnect() }) { Text("Reconnect") }
                }
            }
        },
    ) { pad ->
        LazyColumn(
            Modifier.fillMaxSize().padding(pad).imePadding(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp),
        ) {
            item(key = "#mode") {
                NeoCard(contentPadding = PaddingValues(vertical = 8.dp)) {
                    Modes.forEach { (id, title, body) ->
                        Row(
                            Modifier
                                .fillMaxWidth()
                                .selectable(mode == id, role = Role.RadioButton) {
                                    if (mode != id) { mode = id; changed = true; onSetting("appRouting", id) }
                                }
                                .padding(horizontal = 16.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(mode == id, onClick = null)
                            Spacer(Modifier.width(14.dp))
                            Column(Modifier.weight(1f)) {
                                Text(title, style = MaterialTheme.typography.titleSmall)
                                Text(body, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                            }
                        }
                    }
                }
                val note = when {
                    privacy -> "The Privacy profile sends everything through the VPN, whatever is set here."
                    mode != "off" && chosen.isEmpty() -> "Choose at least one app. Until then, all apps use the VPN."
                    else -> null
                }
                if (note != null) Row(Modifier.padding(start = 8.dp, end = 8.dp, top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(MoreIcons.Info, null, Modifier.size(14.dp), tint = Neo.colors.muted)
                    Spacer(Modifier.width(6.dp))
                    Text(note, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted)
                }
                Spacer(Modifier.height(16.dp))
            }
            if (mode != "off") {
                item(key = "#search") {
                    AppSearch(query) { query = it }
                    Spacer(Modifier.height(8.dp))
                }
                if (apps == null) item(key = "#wait") {
                    Box(Modifier.fillMaxWidth().padding(32.dp), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(Modifier.size(24.dp), strokeWidth = 2.dp)
                    }
                } else if (shown.isEmpty()) item(key = "#none") {
                    Text("No app with that name", style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted, modifier = Modifier.padding(16.dp))
                }
                items(shown, key = { it.pkg }) { app ->
                    AppRow(app, app.pkg in chosen) { on ->
                        val next = ArrayList(chosen).apply { if (on) add(app.pkg) else remove(app.pkg) }
                        chosen = next
                        changed = true
                        onSetting("routedPackages", JSONArray(next))
                    }
                }
            }
        }
    }
}

@Composable
private fun AppRow(app: AppEntry, on: Boolean, onChange: (Boolean) -> Unit) {
    val context = LocalContext.current
    val icon by produceState(iconCache.get(app.pkg), app.pkg) {
        if (value == null) value = withContext(Dispatchers.IO) { loadIcon(context, app.pkg) }
    }
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(18.dp))
            .toggleable(on, role = Role.Checkbox, onValueChange = onChange)
            .padding(horizontal = 8.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(40.dp)) { icon?.let { Image(it, null, Modifier.fillMaxSize()) } }
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            // AnnotatedString: an app's name is never translated.
            Text(AnnotatedString(app.label), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(AnnotatedString(app.pkg), style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Spacer(Modifier.width(8.dp))
        Checkbox(on, onCheckedChange = null)
    }
}

@Composable
private fun AppSearch(value: String, onChange: (String) -> Unit) {
    Row(
        Modifier.fillMaxWidth().height(52.dp).glass(CircleShape).padding(horizontal = 18.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NeoIcons.Search, null, Modifier.size(20.dp), tint = Neo.colors.muted)
        Spacer(Modifier.width(10.dp))
        Box(Modifier.weight(1f)) {
            if (value.isEmpty()) Text("Search apps", style = MaterialTheme.typography.bodyLarge, color = Neo.colors.faint)
            BasicTextField(
                value, onChange, singleLine = true,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = MaterialTheme.colorScheme.onSurface),
                cursorBrush = SolidColor(MaterialTheme.colorScheme.primary),
                modifier = Modifier.fillMaxWidth(),
            )
        }
    }
}
