@file:OptIn(ExperimentalLayoutApi::class)

package dev.neoproject.neoray.ui.home

import dev.neoproject.neoray.ui.theme.RowShape
import dev.neoproject.neoray.ui.theme.MoreIcons
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import dev.neoproject.neoray.ui.common.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.common.Lang
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.core.TimeZoneState
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons

internal fun zoneCity(id: String): String = id.substringAfterLast('/').replace('_', ' ')

/**
 * The phone's time zone is not the exit's. Android lets only system apps change it, so this
 * names the zone to pick and opens Date & time settings; Neoray checks again when you return.
 */
@Composable
internal fun TimeZoneWarning(tz: TimeZoneState, onFix: () -> Unit, modifier: Modifier = Modifier, shape: androidx.compose.ui.graphics.Shape = RowShape) {
    val c = Neo.colors
    Column(modifier.fillMaxWidth().clip(shape).background(c.warnSoft).padding(14.dp)) {
        Row {
            Icon(if (tz.blocked) MoreIcons.Ban else NeoIcons.Clock, null, Modifier.size(20.dp).padding(top = 1.dp), tint = c.warn)
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    if (tz.blocked) "Internet paused: time zone doesn't match" else "Time zone doesn't match",
                    style = MaterialTheme.typography.titleSmall,
                )
                Spacer(Modifier.height(2.dp))
                Text(
                    "Phone: ${tz.phone}  ·  Server: ${tz.exit}",
                    style = MaterialTheme.typography.bodySmall, color = c.muted,
                )
                Text(
                    Lang.f("Websites compare your clock with your IP. Turn off automatic time zone and pick {0}.", zoneCity(tz.exit)) +
                        if (tz.blocked) " " + Lang.t("The internet comes back once it matches.") else "",
                    style = MaterialTheme.typography.bodySmall, color = c.muted,
                )
            }
        }
        Spacer(Modifier.height(10.dp))
        Button(
            onClick = onFix,
            colors = ButtonDefaults.buttonColors(containerColor = c.warn, contentColor = if (c.isDark) Color(0xFF1A1206) else Color.White),
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
        ) {
            Icon(NeoIcons.Clock, null, Modifier.size(16.dp))
            Spacer(Modifier.width(6.dp))
            Text("Change time zone")
        }
    }
}
