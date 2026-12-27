package dev.neoproject.neoray.ui.theme

import androidx.compose.foundation.background
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.unit.dp

// The look: a quiet neutral page and white cards with wide corners. No outlines, no gradients:
// the step from page to card is the edge. Same corners as the Windows app.

/** Corners: cards, tiles inside or between them, and text fields. Buttons and chips are pills. */
val CardShape = RoundedCornerShape(28.dp)
val RowShape = RoundedCornerShape(20.dp)
val FieldShape = RoundedCornerShape(14.dp)
val ControlShape = RoundedCornerShape(50)

/** An opaque surface. [raised] is for what floats over content. */
@Composable
fun Modifier.panel(shape: Shape, raised: Boolean = false, tint: Color = Color.Unspecified): Modifier {
    val c = Neo.colors
    val under = if (raised) shadow(16.dp, shape, ambientColor = Color.Black.copy(alpha = 0.25f), spotColor = Color.Black.copy(alpha = 0.25f)) else this
    return under.clip(shape).background(if (tint != Color.Unspecified) tint else c.card)
}
