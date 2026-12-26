package com.aliothmoon.maafw.ui.tasks

import android.view.KeyEvent
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Backspace
import androidx.compose.material.icons.automirrored.rounded.KeyboardReturn
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.max
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.theme.MaaDesignTokens

private val InputBarControlSize = 44.dp
private val InputBarMaxWidth = 640.dp

@Composable
internal fun virtualDisplayInputBarPadding(cutout: SafeInsetsPx): PaddingValues {
    val density = LocalDensity.current
    val cutoutLeft = with(density) { cutout.left.toDp() }
    val cutoutTop = with(density) { cutout.top.toDp() }
    val cutoutRight = with(density) { cutout.right.toDp() }
    return PaddingValues.Absolute(
        left = max(MaaDesignTokens.Spacing.lg, cutoutLeft + MaaDesignTokens.Spacing.lg),
        top = max(MaaDesignTokens.Spacing.md, cutoutTop),
        right = max(MaaDesignTokens.Spacing.lg, cutoutRight + MaaDesignTokens.Spacing.lg),
    )
}

@Composable
internal fun VirtualDisplayInputBar(
    onSendText: (text: String, onResult: (Boolean) -> Unit) -> Unit,
    onSendKey: (Int) -> Unit,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var text by remember { mutableStateOf("") }
    val focusRequester = remember { FocusRequester() }
    val keyboard = LocalSoftwareKeyboardController.current

    fun submit() {
        val sending = text
        if (sending.isEmpty()) return
        text = ""
        onSendText(sending) { sent -> if (!sent && text.isEmpty()) text = sending }
    }

    LaunchedEffect(Unit) {
        focusRequester.requestFocus()
        keyboard?.show()
    }

    Surface(
        modifier = modifier
            .widthIn(max = InputBarMaxWidth)
            .fillMaxWidth()
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {},
        shape = RoundedCornerShape(MaaDesignTokens.CornerRadius.card),
        color = Color.Black.copy(alpha = 0.82f),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = MaaDesignTokens.Spacing.md, vertical = MaaDesignTokens.Spacing.sm),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            BasicTextField(
                value = text,
                onValueChange = { text = it },
                singleLine = true,
                textStyle = MaterialTheme.typography.bodyLarge.copy(color = Color.White),
                cursorBrush = SolidColor(MaterialTheme.colorScheme.primary),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                keyboardActions = KeyboardActions(onSend = { submit() }),
                modifier = Modifier
                    .weight(1f)
                    .heightIn(min = InputBarControlSize)
                    .padding(horizontal = MaaDesignTokens.Spacing.sm)
                    .focusRequester(focusRequester),
                decorationBox = { innerTextField ->
                    Box(contentAlignment = Alignment.CenterStart) {
                        if (text.isEmpty()) {
                            Text(
                                text = stringResource(R.string.preview_input_placeholder),
                                style = MaterialTheme.typography.bodyLarge,
                                color = Color.White.copy(alpha = 0.45f),
                                maxLines = 1,
                            )
                        }
                        innerTextField()
                    }
                },
            )

            IconButton(
                onClick = { onSendKey(KeyEvent.KEYCODE_DEL) },
                modifier = Modifier.size(InputBarControlSize),
            ) {
                Icon(
                    imageVector = Icons.AutoMirrored.Rounded.Backspace,
                    contentDescription = stringResource(R.string.preview_input_backspace_cd),
                    tint = Color.White.copy(alpha = 0.85f),
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }

            IconButton(
                onClick = { onSendKey(KeyEvent.KEYCODE_ENTER) },
                modifier = Modifier.size(InputBarControlSize),
            ) {
                Icon(
                    imageVector = Icons.AutoMirrored.Rounded.KeyboardReturn,
                    contentDescription = stringResource(R.string.preview_input_enter_cd),
                    tint = Color.White.copy(alpha = 0.85f),
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }

            IconButton(
                onClick = { submit() },
                enabled = text.isNotEmpty(),
                modifier = Modifier.size(InputBarControlSize),
            ) {
                Icon(
                    imageVector = Icons.AutoMirrored.Rounded.Send,
                    contentDescription = stringResource(R.string.preview_input_send_cd),
                    tint = if (text.isNotEmpty()) MaterialTheme.colorScheme.primary
                    else Color.White.copy(alpha = 0.35f),
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }

            IconButton(
                onClick = onDismiss,
                modifier = Modifier.size(InputBarControlSize),
            ) {
                Icon(
                    imageVector = Icons.Default.Close,
                    contentDescription = stringResource(R.string.preview_input_close_cd),
                    tint = Color.White.copy(alpha = 0.75f),
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }
        }
    }
}
