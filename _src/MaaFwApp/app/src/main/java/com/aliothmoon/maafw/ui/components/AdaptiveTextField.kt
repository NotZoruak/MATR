package com.aliothmoon.maafw.ui.components

import android.text.InputType
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import com.aliothmoon.maafw.theme.MaaTheme
import com.aliothmoon.maafw.ui.LocalFloatingWindowContext
import com.aliothmoon.maafw.ui.rememberInputFocusManager

/**
 * 本地状态缓冲, 避免上游异步回写导致 TextField 光标跳转
 *
 * @see <a href="https://medium.com/androiddevelopers/effective-state-management-for-textfield-in-compose-d6e5b070fbe5">
 *   Effective state management for TextField in Compose</a>
 */
@Composable
private fun rememberBufferedTextState(
    externalValue: String,
    onExternalChange: (String) -> Unit
): Pair<String, (String) -> Unit> {
    var localValue by remember { mutableStateOf(externalValue) }
    var dirty by remember { mutableStateOf(false) }

    // 外部值变化且用户未在输入中 -> 同步（如初始加载、编程式重置）
    if (!dirty && localValue != externalValue) {
        localValue = externalValue
    }
    // 上游值追上本地值 -> 清除 dirty，恢复外部同步能力
    if (dirty && externalValue == localValue) {
        dirty = false
    }

    val onValueChange: (String) -> Unit = { newText ->
        dirty = true
        localValue = newText
        onExternalChange(newText)
    }

    return localValue to onValueChange
}

// 多行也限高，LazyColumn 里高度无约束
internal const val MULTI_LINE_MAX_LINES = 8

// 无界高度下 M3 输入框偶发测出数十万 px，外框 Constraints 越界闪退
internal fun Modifier.textFieldHeightCap(): Modifier = heightIn(max = 800.dp)

private fun maxLinesOf(singleLine: Boolean): Int = if (singleLine) 1 else MULTI_LINE_MAX_LINES

private fun KeyboardOptions.withDoneIfSingleLine(singleLine: Boolean): KeyboardOptions =
    if (singleLine && imeAction == ImeAction.Default) {
        copy(imeAction = ImeAction.Done)
    } else {
        this
    }

@Composable
fun ITextField(
    value: String,
    onValueChange: (String) -> Unit,
    modifier: Modifier = Modifier,
    label: String? = null,
    placeholder: String = "",
    singleLine: Boolean = true,
    enabled: Boolean = true,
    // radii.inner 就是 shapes.extraSmall 的来源，即 OutlinedTextFieldDefaults.shape 那一档；
    // 原先写死 8dp，同屏的 ITextFieldWithFocus 走主题档，换 Semi 主题后两者对不上
    shape: RoundedCornerShape = RoundedCornerShape(MaaTheme.style.radii.inner),
    supportingText: @Composable (() -> Unit)? = null,
    trailingIcon: @Composable (() -> Unit)? = null,
    outlineColor: Color? = null,
    onImeAction: (() -> Unit)? = null
) {
    val isInFloatingWindow = LocalFloatingWindowContext.current
    val (bufferedValue, bufferedOnChange) = rememberBufferedTextState(value, onValueChange)
    val inputFocusManager = rememberInputFocusManager()
    val handleImeDone: () -> Unit = {
        onImeAction?.invoke()
        inputFocusManager.clear()
    }

    if (isInFloatingWindow) {
        FloatWindowEditText(
            value = bufferedValue,
            onValueChange = bufferedOnChange,
            modifier = modifier.fillMaxWidth(),
            label = label,
            hint = placeholder,
            singleLine = singleLine,
            enabled = enabled,
            shape = shape,
            outlineColor = outlineColor ?: MaterialTheme.colorScheme.outline,
            trailingIcon = trailingIcon,
            onImeAction = handleImeDone,
            inputType = if (singleLine) InputType.TYPE_CLASS_TEXT else
                InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
        )
    } else {
        OutlinedTextField(
            value = bufferedValue,
            onValueChange = bufferedOnChange,
            modifier = modifier.fillMaxWidth().textFieldHeightCap(),
            label = label?.let { { Text(it) } },
            placeholder = { Text(placeholder) },
            singleLine = singleLine,
            maxLines = maxLinesOf(singleLine),
            enabled = enabled,
            shape = shape,
            supportingText = supportingText,
            trailingIcon = trailingIcon,
            colors = if (outlineColor != null) {
                OutlinedTextFieldDefaults.colors(
                    unfocusedBorderColor = outlineColor
                )
            } else {
                OutlinedTextFieldDefaults.colors()
            },
            keyboardOptions = KeyboardOptions.Default.withDoneIfSingleLine(singleLine),
            keyboardActions = if (singleLine) {
                KeyboardActions(onDone = { handleImeDone() })
            } else {
                KeyboardActions.Default
            }
        )
    }
}

@Composable
fun ITextFieldWithFocus(
    value: String,
    onValueChange: (String) -> Unit,
    onFocusLost: () -> Unit,
    modifier: Modifier = Modifier,
    label: String? = null,
    placeholder: String = "",
    singleLine: Boolean = true,
    enabled: Boolean = true,
    supportingText: @Composable (() -> Unit)? = null,
    inputFilter: ((String) -> Boolean)? = null,
    keyboardOptions: KeyboardOptions = KeyboardOptions.Default,
    inputType: Int? = null,
    visualTransformation: VisualTransformation = VisualTransformation.None,
    trailingIcon: @Composable (() -> Unit)? = null,
) {
    val isInFloatingWindow = LocalFloatingWindowContext.current
    val inputFocusManager = rememberInputFocusManager()
    val filteredOnChange: (String) -> Unit = if (inputFilter != null) {
        { text -> if (inputFilter(text)) onValueChange(text) }
    } else {
        onValueChange
    }
    val (bufferedValue, bufferedOnChange) = rememberBufferedTextState(value, filteredOnChange)
    val resolvedOptions = keyboardOptions.withDoneIfSingleLine(singleLine)
    val handleImeDone: () -> Unit = { inputFocusManager.clear() }

    if (isInFloatingWindow) {
        FloatWindowEditText(
            value = bufferedValue,
            onValueChange = bufferedOnChange,
            modifier = modifier.fillMaxWidth(),
            label = label,
            hint = placeholder,
            singleLine = singleLine,
            enabled = enabled,
            inputType = inputType
                ?: if (singleLine) InputType.TYPE_CLASS_TEXT
                else InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE,
            onImeAction = handleImeDone,
            onFocusChange = { hasFocus ->
                if (!hasFocus) {
                    onFocusLost()
                }
            }
        )
    } else {
        OutlinedTextField(
            value = bufferedValue,
            onValueChange = bufferedOnChange,
            modifier = modifier
                .fillMaxWidth()
                .textFieldHeightCap()
                .onFocusChanged { focusState ->
                    if (!focusState.isFocused) {
                        onFocusLost()
                    }
                },
            label = label?.let { { Text(it) } },
            placeholder = { Text(placeholder) },
            singleLine = singleLine,
            maxLines = maxLinesOf(singleLine),
            enabled = enabled,
            supportingText = supportingText,
            visualTransformation = visualTransformation,
            trailingIcon = trailingIcon,
            keyboardOptions = resolvedOptions,
            keyboardActions = if (singleLine) {
                KeyboardActions(onDone = { handleImeDone() })
            } else {
                KeyboardActions.Default
            },
        )
    }
}
