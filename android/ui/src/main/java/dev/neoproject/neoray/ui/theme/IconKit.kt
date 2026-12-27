package dev.neoproject.neoray.ui.theme

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** A 24 × 24 line icon in the Windows style: 1.7 strokes, round ends. Tinted by Icon(). [mirror]: points the other way in right-to-left languages. */
internal fun strokeIcon(name: String, pathData: String, mirror: Boolean = false): ImageVector =
    ImageVector.Builder(name = name, defaultWidth = 24.dp, defaultHeight = 24.dp, viewportWidth = 24f, viewportHeight = 24f, autoMirror = mirror)
        .addPath(
            pathData = PathParser().parsePathString(pathData).toNodes(),
            stroke = SolidColor(Color.Black),
            strokeLineWidth = 1.8f,
            strokeLineCap = StrokeCap.Round,
            strokeLineJoin = StrokeJoin.Round,
        )
        .build()

/** The Neoray mark, as the app icon draws it: cyan-to-violet tile, white N and sparkle. */
@Composable
fun BrandMark(size: Dp, modifier: Modifier = Modifier) {
    val n = remember { PathParser().parsePathString(NeoLogo.GLYPH_N).toPath() }
    val sparkle = remember { PathParser().parsePathString(NeoLogo.SPARKLE).toPath() }
    Box(
        modifier
            .size(size)
            .clip(RoundedCornerShape(size * 0.25f))
            .background(Brand.Logo),
    ) {
        Canvas(Modifier.size(size)) {
            scale(this.size.width / 256f, this.size.height / 256f, pivot = androidx.compose.ui.geometry.Offset.Zero) {
                drawPath(n, Color.White, style = Stroke(width = 30f, cap = StrokeCap.Round, join = StrokeJoin.Round))
                drawPath(sparkle, Color.White)
            }
        }
    }
}
