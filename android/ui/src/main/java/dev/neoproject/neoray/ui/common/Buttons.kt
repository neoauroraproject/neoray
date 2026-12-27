package dev.neoproject.neoray.ui.common

import dev.neoproject.neoray.ui.theme.Neo
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.RowScope
import androidx.compose.material3.ButtonColors
import androidx.compose.material3.ButtonDefaults
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Shape
import dev.neoproject.neoray.ui.theme.ControlShape
import androidx.compose.material3.Button as M3Button
import androidx.compose.material3.FilledTonalButton as M3FilledTonalButton
import androidx.compose.material3.OutlinedButton as M3OutlinedButton

// Pills. The main button of a page or sheet is black (white in dark); the accent stays for the round
// button beside the tabs, progress and switches.

@Composable
fun Button(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    shape: Shape = ControlShape,
    colors: ButtonColors = ButtonDefaults.buttonColors(containerColor = Neo.colors.ink, contentColor = Neo.colors.onInk),
    contentPadding: PaddingValues = ButtonDefaults.ContentPadding,
    content: @Composable RowScope.() -> Unit,
) = M3Button(onClick, modifier, enabled, shape, colors, contentPadding = contentPadding, content = content)

@Composable
fun FilledTonalButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    content: @Composable RowScope.() -> Unit,
) = M3FilledTonalButton(
    onClick, modifier, enabled, ControlShape,
    ButtonDefaults.filledTonalButtonColors(containerColor = Neo.colors.tile, contentColor = Neo.colors.ink), content = content,
)

@Composable
fun OutlinedButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    content: @Composable RowScope.() -> Unit,
) = M3OutlinedButton(onClick, modifier, enabled, ControlShape, content = content)
