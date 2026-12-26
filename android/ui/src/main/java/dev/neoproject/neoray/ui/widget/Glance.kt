package dev.neoproject.neoray.ui.widget

import android.content.Context
import dev.neoproject.neoray.ui.core.map
import org.json.JSONObject

/** A place to pick: "any" (the fastest anywhere), "c:de" (the fastest there) or "s:id" (one server). */
data class PlaceItem(val key: String, val flag: String, val label: String, val here: Boolean, val ping: Int)

data class GlanceTraffic(val down: Long = 0, val up: Long = 0, val downTotal: Long = 0, val upTotal: Long = 0)

/**
 * What the widgets, the quick settings tile and the notification show. Written by the C# core
 * (MobileViewModel.Glance.cs, same field names); the last one is kept for the time until the core
 * has loaded.
 */
data class Glance(
    val state: String = "off", // off | connecting | on | stopping | error
    val stage: String = "",
    val message: String = "",
    val since: Long = 0,
    val ping: Int = 0,
    val server: String = "",
    val proto: String = "",
    val flag: String = "",
    val country: String = "",
    val city: String = "",
    val ip: String = "",
    val isp: String = "",
    val servers: Int = 0,
    val traffic: GlanceTraffic = GlanceTraffic(),
    /** Data left in the subscription ("12.4 GB"), empty when it has no limit. */
    val planLeft: String = "",
    /** Days left in the subscription, -1 when it has no end. */
    val planDays: Int = -1,
    val places: List<PlaceItem> = emptyList(),
) {
    val on: Boolean get() = state == "on"
    val connecting: Boolean get() = state == "connecting"

    /** On its way up or down: the ring turns. */
    val busy: Boolean get() = connecting || state == "stopping"

    companion object {
        private const val PREFS = "neoray_glance"

        /** From the running core; null until it has loaded. */
        @Volatile
        private var live: Glance? = null

        /**
         * The state to draw. Before the core has spoken the VPN can't be running in this process, so
         * a stored "connected" (from before a reboot, say) is never shown as such.
         */
        fun current(context: Context): Glance = live ?: stored(context)

        private fun stored(context: Context): Glance {
            val json = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString("last", null) ?: return Glance()
            val g = runCatching { parse(json) }.getOrNull() ?: return Glance()
            return g.copy(
                state = "off", stage = "", message = "", since = 0, ping = 0, city = "", ip = "", isp = "",
                traffic = GlanceTraffic(), places = g.places.map { it.copy(here = false) },
            )
        }

        /** Takes a new state from the core and returns it with the one before. */
        fun accept(context: Context, json: String): Pair<Glance?, Glance> {
            val before = live
            val now = parse(json)
            live = now
            if (before?.copy(traffic = now.traffic) != now) {
                val edit = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString("last", json)
                // The core reached the tunnel, so Android's VPN permission is there.
                if (now.on) edit.putBoolean("allowed", true)
                edit.apply()
            }
            return before to now
        }

        /**
         * Whether a tap can connect without Android's VPN dialog. Remembered, not asked:
         * VpnService.prepare() would end another app's VPN just to draw a widget.
         */
        fun allowed(context: Context): Boolean = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean("allowed", false)

        fun setAllowed(context: Context, value: Boolean) =
            context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("allowed", value).apply()

        fun parse(json: String): Glance {
            val o = JSONObject(json)
            val t = o.optJSONObject("traffic")
            val plan = o.optJSONObject("plan")
            return Glance(
                state = o.optString("state", "off"), stage = o.optString("stage"), message = o.optString("message"),
                since = o.optLong("since"), ping = o.optInt("ping"), server = o.optString("server"), proto = o.optString("proto"),
                flag = o.optString("flag"), country = o.optString("country"), city = o.optString("city"),
                ip = o.optString("ip"), isp = o.optString("isp"), servers = o.optInt("servers"),
                traffic = if (t == null) GlanceTraffic()
                else GlanceTraffic(t.optLong("down"), t.optLong("up"), t.optLong("downTotal"), t.optLong("upTotal")),
                planLeft = plan?.optString("left") ?: "", planDays = plan?.optInt("days", -1) ?: -1,
                places = o.optJSONArray("places").map {
                    PlaceItem(it.optString("key"), it.optString("flag"), it.optString("label"), it.optBoolean("here"), it.optInt("ping"))
                },
            )
        }
    }
}
