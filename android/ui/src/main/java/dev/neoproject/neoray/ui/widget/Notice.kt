package dev.neoproject.neoray.ui.widget

import android.app.Notification
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.widget.RemoteViews
import dev.neoproject.neoray.ui.R
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.common.bytes

/**
 * The VPN's notification. Closed: the place, the time connected and both speeds. Open: the
 * speeds with this session's totals, server and ping, address and provider, what is left of the plan.
 * The tunnel service shows it (NeoVpnService) and draws it again when [Glance] changes.
 */
internal object Notice {
    private const val SERVICE = "dev.neoproject.neoray.tunnel.NeoVpnService"
    private const val USER_STOP = "dev.neoproject.neoray.tunnel.USER_STOP" // TunnelContract.ACTION_USER_STOP
    private const val STATE_STARTED = 2
    private const val INDIGO = 0xFF5B5CF6.toInt()

    fun build(service: Context, channel: String, title: String, tunnelState: Int): Notification {
        Lang.ensure(service)
        val g = Glance.current(service)
        // The tunnel is up a moment before the core has checked it and says "on".
        val on = tunnelState == STATE_STARTED && g.on
        val b = builder(service, channel)
            .setSmallIcon(R.drawable.ic_stat_neoray)
            .setColor(INDIGO)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setCategory(Notification.CATEGORY_SERVICE)
            .setVisibility(Notification.VISIBILITY_PRIVATE)
            .setContentIntent(Taps.open(service))
        if (Build.VERSION.SDK_INT >= 31) b.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE)

        val stop = Intent(USER_STOP).setClassName(service, SERVICE)
        val stopIntent = PendingIntent.getService(service, 1, stop, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        if (g.state != "stopping") b.addAction(Notification.Action.Builder(null as Icon?, Lang.t(if (on) "Disconnect" else "Cancel"), stopIntent).build())

        if (!on) {
            b.setShowWhen(false)
                .setContentTitle(if (g.busy) g.status() else Lang.t("Connecting…"))
                .setContentText(g.server.ifEmpty { g.title() }.ifEmpty { title })
                .setProgress(0, 0, true)
            return b.build()
        }

        val heading = if (g.stage == "noNet") g.status() else "${Lang.t("Connected")} · ${g.title()}"
        if (g.places.size > 1) b.addAction(Notification.Action.Builder(null as Icon?, Lang.t("Change location"), Taps.pick(service)).build())
        flagBitmap(service, g.flag)?.let { b.setLargeIcon(it) }
        b.setContentTitle(heading)
            // Isolated, so the numbers keep their order in a Persian line.
            .setContentText("\u2066↓ ${rateText(g.traffic.down)}\u2069   \u2066↑ ${rateText(g.traffic.up)}\u2069")
            .setStyle(Notification.DecoratedCustomViewStyle())
            .setCustomBigContentView(open(service, g, heading))
        if (g.since > 0) b.setShowWhen(true).setWhen(g.since).setUsesChronometer(true) else b.setShowWhen(false)
        // On a lock screen that hides content: that the VPN is on, not where.
        b.setPublicVersion(
            builder(service, channel).setSmallIcon(R.drawable.ic_stat_neoray).setColor(INDIGO).setContentTitle(Lang.t("Connected")).build(),
        )
        return b.build()
    }

    private fun builder(context: Context, channel: String) =
        if (Build.VERSION.SDK_INT >= 26) Notification.Builder(context, channel)
        else @Suppress("DEPRECATION") Notification.Builder(context)

    private fun open(context: Context, g: Glance, heading: String) = RemoteViews(context.packageName, R.layout.w_notice).apply {
        direction(R.id.n_root)
        setTextViewText(R.id.n_title, heading)
        setTextViewText(R.id.n_down_label, "↓ ${Lang.t("Download")}")
        setTextViewText(R.id.n_up_label, "↑ ${Lang.t("Upload")}")
        setTextViewText(R.id.n_down, "\u2066${rateText(g.traffic.down)}\u2069")
        setTextViewText(R.id.n_up, "\u2066${rateText(g.traffic.up)}\u2069")
        setTextViewText(R.id.n_down_total, Lang.f("{0} total", "\u2066${bytes(g.traffic.downTotal)}\u2069"))
        setTextViewText(R.id.n_up_total, Lang.f("{0} total", "\u2066${bytes(g.traffic.upTotal)}\u2069"))
        row(R.id.n_row_server, R.id.n_server_label, R.id.n_server, "Server", listOf(g.server, if (g.ping > 0) dev.neoproject.neoray.ui.common.msText(g.ping) else ""))
        row(R.id.n_row_ip, R.id.n_ip_label, R.id.n_ip, "IP", listOf(g.ip))
        row(R.id.n_row_isp, R.id.n_isp_label, R.id.n_isp, "Provider", listOf(g.isp))
        row(
            R.id.n_row_plan, R.id.n_plan_label, R.id.n_plan, "Plan",
            listOf(
                if (g.planLeft.isEmpty()) "" else Lang.f("{0} left", "\u2066${g.planLeft}\u2069"),
                if (g.planDays < 0) "" else Lang.f("{0}d", g.planDays),
            ),
        )
    }

    /** A line with its label; without a value it isn't there at all. */
    private fun RemoteViews.row(row: Int, labelView: Int, valueView: Int, label: String, values: List<String>) {
        val shown = values.filter { it.isNotEmpty() }
        show(row, shown.isNotEmpty())
        setTextViewText(labelView, Lang.t(label))
        setTextViewText(valueView, shown.joinToString(" · ") { "\u2068$it\u2069" })
    }
}
