@file:OptIn(ExperimentalMaterial3Api::class)

package dev.neoproject.neoray.ui.update

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.unit.dp
import dev.neoproject.neoray.ui.common.Eyebrow
import dev.neoproject.neoray.ui.common.Text
import dev.neoproject.neoray.ui.common.Lang
import dev.neoproject.neoray.ui.theme.BrandMark
import dev.neoproject.neoray.ui.theme.Neo
import dev.neoproject.neoray.ui.theme.NeoIcons

/** "A new version is out": what changed, and one button that downloads and installs it. */
@Composable
fun UpdateSheet(u: UpdateState, current: String, onUpdate: () -> Unit, onDismiss: () -> Unit) {
    val c = Neo.colors
    ModalBottomSheet(
        onDismissRequest = { if (!u.downloading) onDismiss() },
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = if (c.isDark) Color(0xFF16161B) else Color(0xFFF7F5F1),
        shape = RoundedCornerShape(topStart = 32.dp, topEnd = 32.dp),
    ) {
        Column(
            Modifier.navigationBarsPadding().padding(start = 24.dp, end = 24.dp, bottom = 20.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                BrandMark(44.dp)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text(Lang.f("Neoray {0} is available", u.version), style = MaterialTheme.typography.titleLarge)
                    Text(Lang.f("You have {0}. Your servers and settings stay.", current), style = MaterialTheme.typography.bodySmall, color = c.muted)
                }
            }

            if (u.notes.isNotEmpty()) {
                Eyebrow("What's new")
                Column(
                    Modifier.fillMaxWidth().heightIn(max = 320.dp).clip(RoundedCornerShape(20.dp))
                        .background(if (c.isDark) Color.White.copy(alpha = 0.05f) else Color.White.copy(alpha = 0.7f))
                        .verticalScroll(rememberScrollState()).padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    u.notes.forEach { n ->
                        Row {
                            Box(Modifier.padding(top = 7.dp).size(6.dp).clip(CircleShape).background(MaterialTheme.colorScheme.primary))
                            Spacer(Modifier.width(10.dp))
                            Text(n, style = MaterialTheme.typography.bodyMedium)
                        }
                    }
                }
            }

            if (u.downloading || u.ready) {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    LinearProgressIndicator(
                        progress = { u.progress },
                        modifier = Modifier.fillMaxWidth().height(6.dp).clip(CircleShape),
                        strokeCap = StrokeCap.Round,
                    )
                    Text(
                        if (u.ready) "Downloaded. Android asks you to confirm the install." else Lang.f("Downloading… {0}%", (u.progress * 100).toInt()),
                        style = MaterialTheme.typography.bodySmall, color = c.muted,
                    )
                }
            }
            if (u.error.isNotEmpty()) {
                Text(u.error, style = MaterialTheme.typography.bodySmall, color = c.bad)
            }

            Row(verticalAlignment = Alignment.CenterVertically) {
                TextButton(onClick = onDismiss, enabled = !u.downloading) { Text("Later") }
                Spacer(Modifier.weight(1f))
                Button(onClick = onUpdate, enabled = !u.downloading, contentPadding = PaddingValues(horizontal = 22.dp, vertical = 12.dp)) {
                    Icon(NeoIcons.Download, null, Modifier.size(18.dp))
                    Spacer(Modifier.width(8.dp))
                    Text(if (u.ready) "Install" else if (u.error.isNotEmpty()) "Try again" else "Update now")
                }
            }
        }
    }
}
