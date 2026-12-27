package dev.neoproject.neoray.ui.common

import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.VisualTransformation
import dev.neoproject.neoray.ui.theme.FieldShape
import dev.neoproject.neoray.ui.theme.Neo
import androidx.compose.material3.OutlinedTextField as M3TextField

/** Material's text field in the app's colours: a quiet fill and a hairline, the accent when typing. */
@Composable
fun OutlinedTextField(
    value: String,
    onValueChange: (String) -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    readOnly: Boolean = false,
    textStyle: TextStyle = LocalTextStyle.current,
    label: @Composable (() -> Unit)? = null,
    placeholder: @Composable (() -> Unit)? = null,
    leadingIcon: @Composable (() -> Unit)? = null,
    trailingIcon: @Composable (() -> Unit)? = null,
    supportingText: @Composable (() -> Unit)? = null,
    isError: Boolean = false,
    visualTransformation: VisualTransformation = VisualTransformation.None,
    keyboardOptions: KeyboardOptions = KeyboardOptions.Default,
    keyboardActions: KeyboardActions = KeyboardActions.Default,
    singleLine: Boolean = false,
    maxLines: Int = if (singleLine) 1 else Int.MAX_VALUE,
    minLines: Int = 1,
    shape: Shape = FieldShape,
) = M3TextField(
    value, onValueChange, modifier, enabled, readOnly, textStyle, label, placeholder, leadingIcon, trailingIcon,
    supportingText = supportingText, isError = isError, visualTransformation = visualTransformation,
    keyboardOptions = keyboardOptions, keyboardActions = keyboardActions, singleLine = singleLine,
    maxLines = maxLines, minLines = minLines, shape = shape,
    colors = OutlinedTextFieldDefaults.colors(
        focusedContainerColor = Neo.colors.card, unfocusedContainerColor = Neo.colors.soft, disabledContainerColor = Neo.colors.soft,
        unfocusedBorderColor = Neo.colors.line, focusedBorderColor = MaterialTheme.colorScheme.primary, disabledBorderColor = Neo.colors.line,
    ),
)
