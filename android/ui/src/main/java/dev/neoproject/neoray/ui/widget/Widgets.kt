package dev.neoproject.neoray.ui.widget

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.PowerManager
import android.os.SystemClock
import android.widget.RemoteViews
import android.widget.RemoteViewsService
import dev.neoproject.neoray.bridge.Bridge
import dev.neoproject.neoray.ui.R
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.rateParts
import java.util.concurrent.Executors

/** One round power button: connect, disconnect, and where. */
class PowerWidget : NeoWidget()

/** Place, live speeds, time, and three places to switch to. */
class PanelWidget : NeoWidget()

/** Every place in a grid. */
class PlacesWidget : NeoWidget()

/** One row with a switch. */
class BarWidget : NeoWidget()

abstract class NeoWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val done = goAsync()
        Widgets.refresh(context) { done?.finish() }
    }

    override fun onAppWidgetOptionsChanged(context: Context, manager: AppWidgetManager, id: Int, options: Bundle) = Widgets.refresh(context)
}

/** Draws every placed widget from [Glance]. Drawing happens on one background thread. */
object Widgets {
    val all: List<Class<out NeoWidget>> = listOf(PowerWidget::class.java, PanelWidget::class.java, PlacesWidget::class.java, BarWidget::class.java)

    private const val SPEED_EVERY_MS = 2000L
    private val worker = Executors.newSingleThreadExecutor { Thread(it, "neoray-widgets").apply { isDaemon = true } }
    private var lastSpeed = 0L

    fun refresh(context: Context, then: () -> Unit = {}) {
        val app = context.applicationContext ?: context
        worker.execute {
            try {
                draw(app)
            } catch (e: RuntimeException) {
                android.util.Log.w("Neoray", "widgets", e)
            } finally {
                then()
            }
        }
    }

    /** A new state from the core (main thread). Speeds alone change every second: those are sent less often. */
    internal fun onGlance(context: Context, json: String) {
        val (before, now) = runCatching { Glance.accept(context, json) }.getOrNull() ?: return
        if (before == now) return
        if (before?.copy(traffic = now.traffic) != now) {
            refresh(context)
            ConnectTile.refresh()
            Bridge.refreshNotification()
            return
        }
        if (!isScreenOn(context)) return
        Bridge.refreshNotification()
        val t = SystemClock.elapsedRealtime()
        if (t - lastSpeed < SPEED_EVERY_MS) return
        lastSpeed = t
        worker.execute { runCatching { drawSpeeds(context, now) } }
    }

    private fun isScreenOn(context: Context) = (context.getSystemService(Context.POWER_SERVICE) as? PowerManager)?.isInteractive != false

    private fun ids(context: Context, manager: AppWidgetManager, type: Class<out NeoWidget>): IntArray =
        manager.getAppWidgetIds(ComponentName(context, type)) ?: IntArray(0)

    private fun draw(context: Context) {
        val manager = AppWidgetManager.getInstance(context) ?: return
        val placed = all.associateWith { ids(context, manager, it) }
        if (placed.values.all { it.isEmpty() }) return
        Lang.ensure(context)
        val g = Glance.current(context)
        placed.forEach { (type, ids) ->
            ids.forEach { id ->
                val views = when (type) {
                    PowerWidget::class.java -> power(context, g)
                    PanelWidget::class.java -> panel(context, g, manager.getAppWidgetOptions(id))
                    PlacesWidget::class.java -> places(context, g, id)
                    else -> bar(context, g)
                }
                manager.updateAppWidget(id, views)
            }
        }
        @Suppress("DEPRECATION")
        placed.getValue(PlacesWidget::class.java).takeIf { it.isNotEmpty() }?.let { manager.notifyAppWidgetViewDataChanged(it, R.id.w_grid) }
    }

    private fun drawSpeeds(context: Context, g: Glance) {
        if (!g.on) return
        val manager = AppWidgetManager.getInstance(context) ?: return
        val ids = ids(context, manager, PanelWidget::class.java)
        if (ids.isEmpty()) return
        manager.partiallyUpdateAppWidget(ids, RemoteViews(context.packageName, R.layout.w_panel).apply { speeds(g) })
    }

    // ── the four ──

    private fun power(context: Context, g: Glance) = card(context, g, R.layout.w_power).apply {
        powerButton(context, g)
        flag(context, R.id.w_flag, g.flag, g.servers > 0 && g.server.isEmpty())
        clock(g, R.id.w_time)
    }

    private fun bar(context: Context, g: Glance) = card(context, g, R.layout.w_bar).apply {
        setImageViewResource(R.id.w_power_icon, if (g.on) R.drawable.w_switch_on else if (g.busy) R.drawable.w_switch_busy else R.drawable.w_switch_off)
        setContentDescription(R.id.w_power, buttonText(g))
        setOnClickPendingIntent(R.id.w_power, Taps.toggle(context, g))
        flag(context, R.id.w_flag, g.flag, g.servers > 0 && g.server.isEmpty())
        clock(g, R.id.w_time)
    }

    private fun panel(context: Context, g: Glance, options: Bundle) = card(context, g, R.layout.w_panel).apply {
        powerButton(context, g)
        flag(context, R.id.w_flag, g.flag, g.servers > 0 && g.server.isEmpty())
        val server = g.server.takeIf { it.isNotEmpty() && it != g.title() && g.stage != "noNet" }
        setTextViewText(R.id.w_status, listOfNotNull(g.status(), server).joinToString(" · "))

        // Portrait: the launcher reports the height as the maximum. One extra row fits from two cells on.
        val height = options.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT, 0)
        val rows = if (height >= 180) 2 else if (height >= 140) 1 else 0
        val chips = if (rows == 2 || rows == 1 && !g.on) quickPlaces(g) else emptyList()
        show(R.id.w_stats, g.on && rows > 0)
        show(R.id.w_chips, chips.isNotEmpty())
        if (g.on) {
            speeds(g)
            clock(g, R.id.w_time)
        }
        CHIPS.forEachIndexed { i, (chip, flag, text) ->
            val p = chips.getOrNull(i)
            show(chip, p != null)
            if (p == null) return@forEachIndexed
            flag(context, flag, p.flag, p.key == "any", small = true)
            setTextViewText(text, if (p.key == "any") Lang.t("Fastest") else p.name())
            setContentDescription(chip, p.name())
            setOnClickPendingIntent(chip, Taps.place(context, p.key))
        }
    }

    private fun places(context: Context, g: Glance, id: Int) = RemoteViews(context.packageName, R.layout.w_places).apply {
        direction(android.R.id.background)
        powerButton(context, g)
        setTextViewText(R.id.w_title, if (g.on || g.connecting) g.title() else Lang.t("Locations"))
        setTextViewText(R.id.w_status, g.status())
        setOnClickPendingIntent(R.id.w_open, Taps.open(context))
        // The id makes the intent this widget's own: launchers keep one adapter per intent.
        val adapter = Intent(context, PlacesService::class.java).setData(Uri.parse("neoray-widget://places/$id"))
        @Suppress("DEPRECATION")
        setRemoteAdapter(R.id.w_grid, adapter)
        setTextViewText(R.id.w_empty, Lang.t("Add a server in Neoray first"))
        setEmptyView(R.id.w_grid, R.id.w_empty)
        setPendingIntentTemplate(R.id.w_grid, Taps.placeTemplate(context))
    }

    // ── parts ──

    private val CHIPS = listOf(
        Triple(R.id.w_chip0, R.id.w_chip_flag0, R.id.w_chip_text0),
        Triple(R.id.w_chip1, R.id.w_chip_flag1, R.id.w_chip_text1),
        Triple(R.id.w_chip2, R.id.w_chip_flag2, R.id.w_chip_text2),
    )

    /** The fastest anywhere, then the quickest other places. Nothing to choose with a single server. */
    private fun quickPlaces(g: Glance): List<PlaceItem> {
        val any = g.places.filter { it.key == "any" }
        val rest = g.places.filter { it.key != "any" && !it.here && it.flag != g.flag.ifEmpty { "-" } }.sortedBy { if (it.ping > 0) it.ping else Int.MAX_VALUE }
        return if (any.isEmpty()) emptyList() else (any + rest).take(CHIPS.size)
    }

    private val Glance.clockRuns get() = on && since > 0 && stage != "noNet"

    /** What every card shows: place and status; a tap beside the button opens the app. */
    private fun card(context: Context, g: Glance, layout: Int) =
        RemoteViews(context.packageName, layout).apply {
            direction(android.R.id.background)
            setTextViewText(R.id.w_title, g.title())
            setTextViewText(R.id.w_status, g.status())
            setOnClickPendingIntent(R.id.w_open, Taps.open(context))
        }

    private fun RemoteViews.powerButton(context: Context, g: Glance) {
        setImageViewResource(
            R.id.w_power_icon,
            when {
                g.busy -> R.drawable.w_power_busy
                g.on -> R.drawable.w_power_on
                else -> R.drawable.w_power_off
            },
        )
        show(R.id.w_spin, g.busy)
        setContentDescription(R.id.w_power, buttonText(g))
        setOnClickPendingIntent(R.id.w_power, Taps.toggle(context, g))
    }

    private fun buttonText(g: Glance) = Lang.t(if (g.on) "Disconnect" else if (g.connecting) "Cancel" else "Connect")

    private fun RemoteViews.clock(g: Glance, view: Int) {
        show(view, g.clockRuns)
        setChronometer(view, g.chronometerBase(), null, g.clockRuns)
    }

    private fun RemoteViews.speeds(g: Glance) {
        setTextViewText(R.id.w_down, rateText(g.traffic.down))
        setTextViewText(R.id.w_up, rateText(g.traffic.up))
    }
}

internal fun rateText(bytesPerSecond: Long): String = rateParts(bytesPerSecond).let { (n, unit) -> "$n $unit" }

/** Fills the grid of [PlacesWidget]. */
class PlacesService : RemoteViewsService() {
    override fun onGetViewFactory(intent: Intent): RemoteViewsFactory = Factory(applicationContext)

    private class Factory(private val context: Context) : RemoteViewsFactory {
        private var items: List<PlaceItem> = emptyList()

        override fun onCreate() {}

        override fun onDataSetChanged() {
            Lang.ensure(context)
            // Where you are comes first, then the fastest, then the rest as the core sorted them.
            items = Glance.current(context).places.sortedByDescending { it.here }
        }

        override fun onDestroy() {}
        override fun getCount() = items.size
        override fun getViewAt(position: Int): RemoteViews? {
            val p = items.getOrNull(position) ?: return null
            return RemoteViews(context.packageName, R.layout.w_place_item).apply {
                direction(R.id.w_item)
                setInt(R.id.w_item, "setBackgroundResource", if (p.here) R.drawable.w_tile_here else 0)
                flag(context, R.id.w_item_flag, p.flag, p.key == "any", small = true)
                setTextViewText(R.id.w_item_text, p.name())
                setTextViewText(R.id.w_item_ping, if (p.ping > 0) dev.neoproject.neoray.ui.common.msText(p.ping) else "")
                show(R.id.w_item_ping, p.ping > 0 && !p.here && p.key != "any")
                show(R.id.w_item_check, p.here)
                setOnClickFillInIntent(R.id.w_item, Intent().putExtra(Taps.EXTRA_KEY, p.key))
            }
        }

        override fun getLoadingView(): RemoteViews? = null
        override fun getViewTypeCount() = 1
        override fun getItemId(position: Int) = items.getOrNull(position)?.key.hashCode().toLong()
        override fun hasStableIds() = true
    }
}
