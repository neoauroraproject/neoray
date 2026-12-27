package dev.neoproject.neoray.ui.widget

import android.content.Context
import android.content.Intent
import android.net.VpnService
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.bridge.Bridge
import dev.neoproject.neoray.ui.common.Flag
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.common.pingColor
import dev.neoproject.neoray.ui.core.json
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.NeorayTheme

/**
 * The parts of a widget's or the notification's tap that need an activity, over whatever is on
 * screen: Android's VPN dialog, and the sheet of places behind "Change location".
 */
class PlacesActivity : ComponentActivity() {
    private var key: String? = null

    private val permission = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        if (r.resultCode == RESULT_OK) go()
        finish()
    }

    @OptIn(ExperimentalMaterial3Api::class)
    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        if (intent.action != ACTION_PICK) {
            key = intent.getStringExtra(Taps.EXTRA_KEY)
            if (savedInstanceState == null) connect() // else the dialog is already up
            return
        }
        Lang.ensure(this)
        val places = Glance.current(this).places
        setContent {
            NeorayTheme(dark = isSystemInDarkTheme()) {
                ModalBottomSheet(
                    onDismissRequest = ::finish,
                    sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = places.size <= 10),
                    containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
                ) {
                    Text("Change location", style = MaterialTheme.typography.titleLarge, modifier = Modifier.padding(start = 24.dp, end = 24.dp, bottom = 16.dp))
                    LazyVerticalGrid(
                        GridCells.Adaptive(150.dp),
                        contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = 32.dp),
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        items(places, key = { it.key }) { p -> PlaceTile(p) { key = p.key; connect() } }
                    }
                }
            }
        }
    }

    private fun connect() {
        val prepare = runCatching { VpnService.prepare(this) }.getOrNull()
        if (prepare != null) {
            permission.launch(prepare)
            return
        }
        go()
        finish()
    }

    private fun go() {
        Glance.setAllowed(this, true)
        val k = key
        if (k.isNullOrEmpty()) Bridge.call("glanceConnect", "{}") { _, _ -> }
        else Bridge.call("glancePlace", json("key" to k).toString()) { _, _ -> }
        Widgets.refresh(this)
    }

    companion object {
        private const val ACTION_PICK = "dev.neoproject.neoray.widget.PICK"
        private const val ACTION_CONNECT = "dev.neoproject.neoray.widget.CONNECT"

        internal fun pick(context: Context): Intent = Intent(context, PlacesActivity::class.java).setAction(ACTION_PICK).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

        /** Connects, after Android's dialog when it needs one; a null key means the selected server. */
        internal fun connect(context: Context, key: String?): Intent = Intent(context, PlacesActivity::class.java).setAction(ACTION_CONNECT)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).apply { if (!key.isNullOrEmpty()) putExtra(Taps.EXTRA_KEY, key) }
    }
}

@androidx.compose.runtime.Composable
private fun PlaceTile(p: PlaceItem, onClick: () -> Unit) {
    val shape = MaterialTheme.shapes.small
    val name = remember(p) { p.name() }
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 56.dp)
            .clip(shape)
            .background(if (p.here) Neo.colors.accentSoft else Neo.colors.tile)
            .then(if (p.here) Modifier.border(1.5.dp, Neo.colors.accentInk, shape) else Modifier)
            .clickable(onClick = onClick)
            .padding(horizontal = 12.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (p.key == "any") Icon(NeoIcons.Bolt, null, Modifier.size(28.dp).padding(3.dp), tint = Neo.colors.accentInk)
        else Flag(p.flag, 28.dp)
        Text(name, Modifier.weight(1f), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        when {
            p.here -> Icon(NeoIcons.Check, Lang.t("Connected"), Modifier.size(18.dp), tint = Neo.colors.accentInk)
            p.ping > 0 && p.key != "any" -> Text(dev.neoproject.neoray.ui.common.msText(p.ping), style = MaterialTheme.typography.labelMedium, color = pingColor(p.ping))
        }
    }
}
