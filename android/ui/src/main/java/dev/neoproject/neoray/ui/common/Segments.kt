package dev.neoproject.neoray.ui.common

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.LinearOutSlowInEasing
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.theme.glassAccent

/**
 * Equal-width tabs in a glass track, the picked one on a raised pill that slides under it.
 * The pill is a circle inset 4 inside a circle, so its corners run parallel to the track's.
 * Tab switches are frequent, so the slide and the color change take 150 ms.
 */
@Composable
fun <T> SegmentedTabs(
    options: List<T>,
    selected: T,
    label: (T) -> String,
    onPick: (T) -> Unit,
    modifier: Modifier = Modifier,
    icon: ((T) -> ImageVector?)? = null,
) {
    val index = options.indexOf(selected).coerceAtLeast(0)
    val dark = Neo.colors.isDark
    BoxWithConstraints(modifier.fillMaxWidth().height(52.dp).glass(CircleShape).padding(4.dp)) {
        val w = maxWidth / options.size
        val x by animateDpAsState(w * index, tween(150, easing = LinearOutSlowInEasing), label = "segment")
        Box(
            Modifier
                .offset(x = x)
                .width(w)
                .fillMaxHeight()
                .shadow(if (dark) 0.dp else 6.dp, CircleShape, ambientColor = Color.Black.copy(alpha = 0.05f), spotColor = Color.Black.copy(alpha = 0.16f))
                .clip(CircleShape)
                .background(if (dark) Color.White.copy(alpha = 0.14f) else Color.White),
        )
        Row(Modifier.fillMaxSize()) {
            options.forEachIndexed { i, o ->
                val on = i == index
                val fg by animateColorAsState(if (on) MaterialTheme.colorScheme.onSurface else Neo.colors.muted, tween(150), label = "segfg")
                Row(
                    Modifier
                        .weight(1f)
                        .fillMaxHeight()
                        .clip(CircleShape)
                        .clickable(remember { MutableInteractionSource() }, indication = null, role = Role.Tab) { onPick(o) },
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.Center,
                ) {
                    icon?.invoke(o)?.let {
                        Icon(it, null, Modifier.size(17.dp), tint = if (on) Neo.colors.accentInk else fg)
                        Spacer(Modifier.width(7.dp))
                    }
                    Text(
                        label(o), style = MaterialTheme.typography.labelLarge, color = fg,
                        fontWeight = if (on) FontWeight.SemiBold else FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    )
                }
            }
        }
    }
}

/**
 * A group of options folded into one row: its name, what it is set to now, and a chevron.
 * Tapping opens the options under it. Keeps a screen short for people who never change them.
 */
@Composable
fun Fold(
    icon: ImageVector,
    title: String,
    summary: String,
    modifier: Modifier = Modifier,
    startOpen: Boolean = false,
    summaryColor: Color = Color.Unspecified,
    content: @Composable ColumnScope.() -> Unit,
) {
    var open by rememberSaveable(title) { mutableStateOf(startOpen) }
    val chevron by animateFloatAsState(if (open) 180f else 0f, tween(200), label = "fold")
    Column(modifier.fillMaxWidth().glass(RoundedCornerShape(28.dp))) {
        Row(
            Modifier.fillMaxWidth().clickable(role = Role.Button) { open = !open }.padding(horizontal = 20.dp, vertical = 18.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconBadge(icon, size = 40.dp, bg = Neo.colors.glassAccent, tint = Neo.colors.accentInk)
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleSmall)
                Spacer(Modifier.height(2.dp))
                Text(
                    summary, style = MaterialTheme.typography.bodySmall,
                    color = if (summaryColor != Color.Unspecified) summaryColor else Neo.colors.muted,
                    maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
            Spacer(Modifier.width(12.dp))
            Icon(NeoIcons.ChevronDown, if (open) "Close" else "Open", Modifier.size(20.dp).rotate(chevron), tint = Neo.colors.muted)
        }
        AnimatedVisibility(
            open,
            enter = expandVertically(tween(250)) + fadeIn(tween(200, 50)),
            exit = shrinkVertically(tween(200)) + fadeOut(tween(120)),
        ) {
            Column(Modifier.fillMaxWidth().padding(start = 20.dp, end = 20.dp, bottom = 20.dp)) {
                FullWidthDivider()
                Spacer(Modifier.height(12.dp))
                content()
            }
        }
    }
}
