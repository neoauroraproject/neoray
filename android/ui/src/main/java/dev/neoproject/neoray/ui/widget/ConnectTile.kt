package dev.neoproject.neoray.ui.widget

import android.app.PendingIntent
import android.graphics.drawable.Icon
import android.net.VpnService
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import dev.neoproject.neoray.bridge.Bridge
import dev.neoproject.neoray.ui.R
import dev.neoproject.neoray.ui.common.Lang

/** The switch in Android's quick settings, next to Wi-Fi: on or off, and where. */
class ConnectTile : TileService() {
    override fun onStartListening() {
        listening = this
        draw()
    }

    override fun onStopListening() {
        if (listening === this) listening = null
    }

    override fun onDestroy() {
        if (listening === this) listening = null
        super.onDestroy()
    }

    override fun onClick() {
        val g = Glance.current(this)
        val turnOff = g.on || g.busy
        if (!turnOff && (g.servers == 0 || runCatching { VpnService.prepare(this) }.getOrNull() != null)) {
            val intent = if (g.servers == 0) Taps.openIntent(this) else PlacesActivity.connect(this, null)
            if (Build.VERSION.SDK_INT >= 34) {
                startActivityAndCollapse(PendingIntent.getActivity(this, 18, intent, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE))
            } else {
                @Suppress("DEPRECATION", "StartActivityAndCollapseDeprecated")
                startActivityAndCollapse(intent)
            }
            return
        }
        Bridge.call("glanceToggle", "{}") { _, _ -> }
    }

    private fun draw() {
        val tile = qsTile ?: return
        Lang.ensure(this)
        val g = Glance.current(this)
        tile.state = if (g.on || g.connecting) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.icon = Icon.createWithResource(this, R.drawable.ic_stat_neoray)
        val line = if (g.on) g.title() else g.status()
        if (Build.VERSION.SDK_INT >= 29) {
            tile.label = "Neoray"
            tile.subtitle = line
        } else {
            tile.label = if (g.on || g.connecting) line else "Neoray"
        }
        tile.contentDescription = "Neoray, $line"
        tile.updateTile()
    }

    companion object {
        /** The tile while quick settings are open; Android starts listening again each time they open. */
        private var listening: ConnectTile? = null

        /** Main thread. */
        fun refresh() {
            listening?.draw()
        }
    }
}
