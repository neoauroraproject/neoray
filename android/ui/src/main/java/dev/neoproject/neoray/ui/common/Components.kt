package dev.neoproject.neoray.ui.common

import android.graphics.BitmapFactory
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.animation.core.tween
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.ripple
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.semantics.Role
import dev.neoproject.neoray.ui.theme.glass
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

/** Pressed controls shrink to this, over [PressSpec]: one value for every button. */
const val PressScale = 0.96f
val PressSpec: androidx.compose.animation.core.AnimationSpec<Float> =
    androidx.compose.animation.core.tween(150, easing = androidx.compose.animation.core.LinearOutSlowInEasing)

// ───────────────────────── Flags (the Windows app's PNGs, read from its folder) ─────────────────────────

private val flagCache = ConcurrentHashMap<String, Any>()
private val NoFlag = Any()

@Composable
fun rememberFlag(code: String?): ImageBitmap? {
    val context = LocalContext.current
    return remember(code) {
        val cc = code?.lowercase(Locale.ROOT)?.takeIf { it.length == 2 } ?: return@remember null
        val hit = flagCache.getOrPut(cc) {
            runCatching { context.assets.open("Flags/$cc.png").use { BitmapFactory.decodeStream(it).asImageBitmap() } }
                .getOrNull() ?: NoFlag
        }
        hit as? ImageBitmap
    }
}

/** A round flag; initials (or a globe) when the country is unknown. */
@Composable
fun Flag(code: String?, size: Dp, modifier: Modifier = Modifier, fallback: String? = null) {
    val bmp = rememberFlag(code)
    Box(
        modifier
            .size(size)
            .clip(CircleShape)
            .background(Neo.colors.tile)
            .border(1.dp, Color.Black.copy(alpha = 0.06f), CircleShape),
        contentAlignment = Alignment.Center,
    ) {
        when {
            bmp != null -> Image(bmp, null, Modifier.size(size), contentScale = ContentScale.Crop)
            fallback != null -> Text(
                fallback, style = MaterialTheme.typography.labelMedium,
                fontWeight = FontWeight.Bold, color = Neo.colors.muted,
                fontSize = (size.value * 0.3f).sp,
            )
            else -> Icon(NeoIcons.Globe, null, Modifier.size(size * 0.5f), tint = Neo.colors.muted)
        }
    }
}

// ───────────────────────── Ping ─────────────────────────

fun pingLevel(ms: Int?): Int = when {
    ms == null || ms <= 0 -> 0
    ms < 150 -> 4
    ms < 300 -> 3
    ms < 600 -> 2
    else -> 1
}

@Composable
fun pingColor(ms: Int?): Color = when (pingLevel(ms)) {
    4, 3 -> Neo.colors.good
    2 -> Neo.colors.warn
    1 -> Neo.colors.bad
    else -> if (ms == -1) Neo.colors.bad else Neo.colors.faint
}

fun pingText(ms: Int?, testing: Boolean = false): String = when {
    testing -> "…"
    ms == null || ms == 0 -> "—"
    ms < 0 -> "Timeout"
    else -> "$ms ms"
}

@Composable
fun SignalBars(ms: Int?, modifier: Modifier = Modifier, tint: Color = pingColor(ms)) {
    val level = pingLevel(ms)
    Row(modifier.height(14.dp), horizontalArrangement = Arrangement.spacedBy(2.dp), verticalAlignment = Alignment.Bottom) {
        for (i in 1..4) {
            val on by animateColorAsState(if (i <= level) tint else Neo.colors.line, label = "bar")
            Box(
                Modifier
                    .width(3.dp)
                    .height((3 + i * 3).dp)
                    .clip(RoundedCornerShape(2.dp))
                    .background(on),
            )
        }
    }
}

@Composable
fun PingChip(ms: Int?, testing: Boolean, modifier: Modifier = Modifier) {
    Row(modifier, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(
            pingText(ms, testing),
            style = MaterialTheme.typography.labelMedium,
            color = if (testing) Neo.colors.faint else pingColor(ms),
            fontWeight = FontWeight.SemiBold,
        )
        SignalBars(ms)
    }
}

// ───────────────────────── Containers ─────────────────────────

/** A frosted glass card on the gradient: large radius, bright rim, springy press when tappable. */
@Composable
fun NeoCard(
    modifier: Modifier = Modifier,
    onClick: (() -> Unit)? = null,
    color: Color = Color.Unspecified,
    contentPadding: PaddingValues = PaddingValues(20.dp),
    shape: Shape = RoundedCornerShape(28.dp),
    content: @Composable ColumnScope.() -> Unit,
) {
    if (onClick != null) {
        val interaction = remember { MutableInteractionSource() }
        val pressed by interaction.collectIsPressedAsState()
        val scale by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")
        Column(
            modifier
                .fillMaxWidth()
                .scale(scale)
                .glass(shape, tint = color)
                .clickable(interaction, indication = ripple(), onClick = onClick)
                .padding(contentPadding),
            content = content,
        )
    } else {
        Column(modifier.fillMaxWidth().glass(shape, tint = color).padding(contentPadding), content = content)
    }
}

/** A round glass button with an icon; [accent] fills it indigo; [dot] marks a status. */
@Composable
fun GlassIconButton(
    icon: ImageVector,
    contentDescription: String?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    size: Dp = 44.dp,
    accent: Boolean = false,
    dot: Color? = null,
    enabled: Boolean = true,
) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")
    Box(modifier.size(size).scale(scale)) {
        Box(
            Modifier
                .fillMaxSize()
                .then(
                    if (accent) Modifier.clip(CircleShape).background(dev.neoproject.neoray.ui.theme.Brand.Beam)
                    else Modifier.glass(CircleShape),
                )
                .clickable(interaction, indication = ripple(bounded = true), enabled = enabled, role = Role.Button, onClick = onClick),
            contentAlignment = Alignment.Center,
        ) {
            Icon(
                icon, contentDescription, Modifier.size(size * 0.45f),
                tint = when {
                    accent -> Color.White
                    enabled -> MaterialTheme.colorScheme.onSurface
                    else -> Neo.colors.faint
                },
            )
        }
        if (dot != null) Box(
            Modifier
                .align(Alignment.TopEnd)
                .padding(top = 2.dp, end = 2.dp)
                .size(11.dp)
                .clip(CircleShape)
                .background(MaterialTheme.colorScheme.surface)
                .padding(2.dp)
                .clip(CircleShape)
                .background(dot),
        )
    }
}

/**
 * Pills to pick one of: the selected one is lit (indigo beam, white text), the rest are glass.
 * [scroll] puts them in a horizontal strip; otherwise they wrap.
 */
@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
@Composable
fun <T> PillChoice(
    options: List<T>,
    selected: (T) -> Boolean,
    label: (T) -> String,
    onPick: (T) -> Unit,
    modifier: Modifier = Modifier,
    icon: ((T) -> ImageVector?)? = null,
    scroll: Boolean = false,
    enabled: Boolean = true,
) {
    val pill: @Composable (T) -> Unit = { o -> ChoicePill(label(o), selected(o), icon?.invoke(o), enabled) { onPick(o) } }
    if (scroll) {
        androidx.compose.foundation.lazy.LazyRow(
            modifier, horizontalArrangement = Arrangement.spacedBy(8.dp),
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 2.dp),
        ) { items(options.size) { pill(options[it]) } }
    } else {
        androidx.compose.foundation.layout.FlowRow(
            modifier, horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp),
        ) { options.forEach { pill(it) } }
    }
}

@Composable
fun ChoicePill(text: String, selected: Boolean, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit) {
    val fg by animateColorAsState(
        when {
            selected -> Color.White
            enabled -> MaterialTheme.colorScheme.onSurface
            else -> Neo.colors.faint
        }, label = "pillfg",
    )
    val lit by animateFloatAsState(if (selected) 1f else 0f, tween(260), label = "lit")
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed) PressScale else 1f, PressSpec, label = "press")
    Row(
        Modifier
            .scale(scale)
            .height(40.dp)
            .glass(CircleShape)
            .drawBehind { if (lit > 0f) drawRect(dev.neoproject.neoray.ui.theme.Brand.Beam, alpha = lit) }
            .clickable(interaction, indication = null, enabled = enabled, role = Role.RadioButton, onClick = onClick)
            .padding(horizontal = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        if (icon != null) Icon(icon, null, Modifier.size(16.dp), tint = fg)
        Text(text, style = MaterialTheme.typography.labelLarge, color = fg, maxLines = 1)
    }
}

/** A small heading over a group of cards. */
@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier, action: (@Composable () -> Unit)? = null) {
    Row(modifier.fillMaxWidth().padding(start = 6.dp, top = 8.dp, bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, style = MaterialTheme.typography.titleSmall, color = Neo.colors.muted, modifier = Modifier.weight(1f))
        action?.invoke()
    }
}

@Composable
fun Eyebrow(text: String, modifier: Modifier = Modifier, color: Color = Neo.colors.muted) {
    Text(text, modifier, style = MaterialTheme.typography.labelMedium, color = color)
}

/** A small rounded label: neutral, accent, good (green), warn or bad. */
@Composable
fun Pill(text: String, tone: String = "neutral", icon: ImageVector? = null, modifier: Modifier = Modifier) {
    val c = Neo.colors
    val (bg, fg) = when (tone) {
        "good" -> c.goodSoft to c.good
        "accent" -> c.accentSoft to c.accentInk
        "warn" -> c.warnSoft to c.warn
        "bad" -> c.badSoft to c.bad
        "ink" -> c.ink to c.onInk
        else -> (if (c.isDark) Color.White.copy(alpha = 0.08f) else Color.White.copy(alpha = 0.7f)) to MaterialTheme.colorScheme.onSurface
    }
    Row(
        modifier
            .clip(CircleShape)
            .background(bg)
            .padding(horizontal = 10.dp, vertical = 5.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(5.dp),
    ) {
        if (icon != null) Icon(icon, null, Modifier.size(13.dp), tint = fg)
        Text(text, style = MaterialTheme.typography.labelMedium, color = fg, fontWeight = FontWeight.SemiBold, maxLines = 1)
    }
}

@Composable
fun IconBadge(icon: ImageVector, modifier: Modifier = Modifier, size: Dp = 40.dp, bg: Color = Neo.colors.tile, tint: Color = MaterialTheme.colorScheme.onSurface) {
    Box(modifier.size(size).clip(CircleShape).background(bg), contentAlignment = Alignment.Center) {
        Icon(icon, null, Modifier.size(size * 0.48f), tint = tint)
    }
}

/** A big centred message for an empty page. */
@Composable
fun EmptyState(icon: ImageVector, title: String, body: String, modifier: Modifier = Modifier, actions: @Composable ColumnScope.() -> Unit = {}) {
    Column(modifier.padding(32.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        IconBadge(icon, size = 72.dp, bg = Neo.colors.accentSoft, tint = MaterialTheme.colorScheme.primary)
        Spacer(Modifier.height(20.dp))
        Text(title, style = MaterialTheme.typography.titleLarge)
        Spacer(Modifier.height(6.dp))
        Text(
            body, style = MaterialTheme.typography.bodyMedium, color = Neo.colors.muted,
            textAlign = androidx.compose.ui.text.style.TextAlign.Center,
        )
        Spacer(Modifier.height(24.dp))
        actions()
    }
}

@Composable
fun TwoLine(title: String, subtitle: String?, modifier: Modifier = Modifier, titleColor: Color = MaterialTheme.colorScheme.onSurface) {
    Column(modifier) {
        Text(title, style = MaterialTheme.typography.titleSmall, color = titleColor, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (!subtitle.isNullOrEmpty())
            Text(subtitle, style = MaterialTheme.typography.bodySmall, color = Neo.colors.muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
fun FullWidthDivider(modifier: Modifier = Modifier) {
    Box(modifier.fillMaxWidth().height(1.dp).background(Neo.colors.line))
}

// ───────────────────────── Formatting ─────────────────────────

fun bytes(n: Long): String = when {
    n >= 1L shl 40 -> String.format(Locale.US, "%.2f TB", n / (1L shl 40).toDouble())
    n >= 1L shl 30 -> String.format(Locale.US, "%.2f GB", n / (1L shl 30).toDouble())
    n >= 1L shl 20 -> String.format(Locale.US, "%.1f MB", n / (1L shl 20).toDouble())
    n >= 1L shl 10 -> String.format(Locale.US, "%.1f KB", n / 1024.0)
    else -> "$n B"
}

/** A rate split into number and unit, for big numbers with a small unit beside them. */
fun rateParts(bps: Long): Pair<String, String> = when {
    bps >= 1L shl 20 -> String.format(Locale.US, "%.1f", bps / (1L shl 20).toDouble()) to "MB/s"
    bps >= 1L shl 10 -> String.format(Locale.US, "%.0f", bps / 1024.0) to "KB/s"
    else -> "$bps" to "B/s"
}

fun elapsed(sinceMs: Long, nowMs: Long): String {
    val s = ((nowMs - sinceMs) / 1000).coerceAtLeast(0)
    return String.format(Locale.US, "%02d:%02d:%02d", s / 3600, (s / 60) % 60, s % 60)
}

private val IpPattern = Regex("\\b(?:\\d{1,3}\\.){3}\\d{1,3}\\b|\\b(?:[0-9a-fA-F]{1,4}:){2,7}[0-9a-fA-F]{0,4}\\b")

/** Hides IP addresses in a text (phone screenshots get shared). */
fun maskIps(text: String, reveal: Boolean): String = if (reveal) text else text.replace(IpPattern, "•••.•••.•••.•••")

/** Segmented buttons with an unmistakable selection: indigo tint, indigo text. */
@OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)
@Composable
fun segmentColors() = androidx.compose.material3.SegmentedButtonDefaults.colors(
    activeContainerColor = Neo.colors.accentSoft,
    activeContentColor = MaterialTheme.colorScheme.primary,
    activeBorderColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.5f),
    inactiveContainerColor = Color.Transparent,
    inactiveContentColor = MaterialTheme.colorScheme.onSurface,
    inactiveBorderColor = Neo.colors.line,
)
