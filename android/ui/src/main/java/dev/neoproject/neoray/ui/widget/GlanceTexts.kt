package dev.neoproject.neoray.ui.widget

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.SystemClock
import android.util.LruCache
import android.view.View
import android.widget.RemoteViews
import dev.neoproject.neoray.ui.R
import dev.neoproject.neoray.ui.common.Lang

// The words and flags that widgets, tile and notification share, in the app's own language.

/** Where the connection is or would go: a country, else the server's name. */
internal fun Glance.title(): String = when {
    country.isNotEmpty() -> Lang.country(country)
    server.isNotEmpty() -> server
    servers == 0 -> Lang.t("Add a server")
    else -> Lang.t("Fastest server")
}

internal fun Glance.status(): String = Lang.t(
    when (state) {
        "on" -> if (stage == "noNet") "No internet through this server" else "Connected"
        "connecting" -> if (stage == "reconnect") "Reconnecting…" else "Connecting…"
        "stopping" -> "Disconnecting…"
        "error" -> "Couldn't connect"
        else -> "Not connected"
    },
)

internal fun PlaceItem.name(): String = when {
    key == "any" -> Lang.t("Fastest server")
    key.startsWith("c:") -> Lang.country(label)
    else -> label
}

/** For [android.widget.Chronometer]: when the connection began, on the clock it counts with. */
internal fun Glance.chronometerBase(): Long = SystemClock.elapsedRealtime() - (System.currentTimeMillis() - since).coerceAtLeast(0)

private val flags = LruCache<String, Bitmap>(64)

internal fun flagBitmap(context: Context, code: String): Bitmap? {
    if (code.length != 2) return null
    flags.get(code)?.let { return it }
    return runCatching { context.assets.open("Flags/$code.png").use { BitmapFactory.decodeStream(it) } }.getOrNull()
        ?.also { flags.put(code, it) }
}

/** @param small beside a word: the bolt alone, without its round plate. */
internal fun RemoteViews.flag(context: Context, view: Int, code: String, fastest: Boolean, small: Boolean = false) {
    val bitmap = flagBitmap(context, code)
    if (bitmap != null) setImageViewBitmap(view, bitmap)
    else setImageViewResource(view, if (fastest && small) R.drawable.w_ic_bolt else if (fastest) R.drawable.w_badge_bolt else R.drawable.w_badge_globe)
}

internal fun RemoteViews.show(view: Int, visible: Boolean) = setViewVisibility(view, if (visible) View.VISIBLE else View.GONE)

/** Right to left follows the app's language, not the launcher's. */
internal fun RemoteViews.direction(root: Int) =
    setInt(root, "setLayoutDirection", if (Lang.isRtl) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR)
