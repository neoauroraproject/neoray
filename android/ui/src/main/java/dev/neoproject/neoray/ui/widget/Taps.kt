package dev.neoproject.neoray.ui.widget

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.net.VpnService
import android.os.Build
import android.os.Handler
import android.os.Looper
import dev.neoproject.neoray.bridge.Bridge
import dev.neoproject.neoray.ui.MainActivity
import dev.neoproject.neoray.ui.core.json
import java.util.concurrent.atomic.AtomicBoolean

/**
 * What a tap on a widget, the tile or the notification does. Normally a broadcast to
 * [TapReceiver], so nothing opens; when Android has to ask for the VPN first, [PlacesActivity]
 * asks, because only an activity can.
 */
internal object Taps {
    const val EXTRA_KEY = "key"
    const val ACTION_TOGGLE = "dev.neoproject.neoray.widget.TOGGLE"
    const val ACTION_PLACE = "dev.neoproject.neoray.widget.PLACE"
    private const val UPDATE = PendingIntent.FLAG_UPDATE_CURRENT
    private const val FIXED = UPDATE or PendingIntent.FLAG_IMMUTABLE
    private val TEMPLATE = UPDATE or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0

    fun openIntent(context: Context): Intent = Intent(context, MainActivity::class.java)
        .setAction(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

    fun open(context: Context): PendingIntent = PendingIntent.getActivity(context, 10, openIntent(context), FIXED)

    fun toggle(context: Context, g: Glance): PendingIntent = when {
        g.on || g.busy -> toggleNow(context)
        g.servers == 0 -> open(context)
        !Glance.allowed(context) -> PendingIntent.getActivity(context, 11, PlacesActivity.connect(context, null), FIXED)
        else -> toggleNow(context)
    }

    private fun toggleNow(context: Context) =
        PendingIntent.getBroadcast(context, 12, Intent(context, TapReceiver::class.java).setAction(ACTION_TOGGLE), FIXED)

    /** One place. The key is in the data too: extras alone don't make a different PendingIntent. */
    fun place(context: Context, key: String): PendingIntent {
        val data = Uri.fromParts("neoray-place", key, null)
        return if (Glance.allowed(context))
            PendingIntent.getBroadcast(context, 13, Intent(context, TapReceiver::class.java).setAction(ACTION_PLACE).setData(data).putExtra(EXTRA_KEY, key), FIXED)
        else PendingIntent.getActivity(context, 14, PlacesActivity.connect(context, key).setData(data), FIXED)
    }

    /** For a list: each row fills in its key. Mutable for that, so it names its target. */
    fun placeTemplate(context: Context): PendingIntent =
        if (Glance.allowed(context)) PendingIntent.getBroadcast(context, 15, Intent(context, TapReceiver::class.java).setAction(ACTION_PLACE), TEMPLATE)
        else PendingIntent.getActivity(context, 16, PlacesActivity.connect(context, ""), TEMPLATE)

    fun pick(context: Context): PendingIntent = PendingIntent.getActivity(context, 17, PlacesActivity.pick(context), FIXED)
}

class TapReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val key = intent.getStringExtra(Taps.EXTRA_KEY)
        val method = if (intent.action == Taps.ACTION_PLACE) "glancePlace" else "glanceToggle"
        if (intent.action == Taps.ACTION_PLACE && key.isNullOrEmpty()) return

        val g = Glance.current(context)
        val connecting = method == "glancePlace" || !(g.on || g.busy)
        // Asked at the tap, never while drawing: this takes the VPN over from another app.
        if (connecting && runCatching { VpnService.prepare(context) }.getOrNull() != null) {
            Glance.setAllowed(context, false)
            Widgets.refresh(context) // the next tap opens the dialog, should Android refuse this one
            runCatching { context.startActivity(PlacesActivity.connect(context, key)) }
            return
        }

        // Held until the core answered (choosing a server takes seconds), within a broadcast's time.
        val pending = goAsync()
        val finished = AtomicBoolean()
        val finish = Runnable { if (finished.compareAndSet(false, true)) pending.finish() }
        Handler(Looper.getMainLooper()).postDelayed(finish, 8000)
        Bridge.call(method, json("key" to (key ?: "")).toString()) { _, _ -> finish.run() }
    }
}

/**
 * Runs before Application.onCreate, so the widgets, the tile and the notification are connected to
 * the core whatever started the process. Not a real content provider.
 */
class GlanceInit : ContentProvider() {
    override fun onCreate(): Boolean {
        val app = context ?: return false
        Bridge.setNotificationFactory { service, channel, title, state -> Notice.build(service as Context, channel, title, state) }
        Bridge.setGlanceListener { Widgets.onGlance(app, it) }
        return true
    }

    override fun query(uri: Uri, p: Array<String>?, s: String?, a: Array<String>?, o: String?) = null
    override fun getType(uri: Uri): String? = null
    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun delete(uri: Uri, s: String?, a: Array<String>?) = 0
    override fun update(uri: Uri, v: ContentValues?, s: String?, a: Array<String>?) = 0
}
