package dev.neoproject.neoray.ui.common

import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** Room the floating tab bar takes at the bottom: scrolling pages end this far above the edge. */
val LocalNavInset = compositionLocalOf<Dp> { 0.dp }
