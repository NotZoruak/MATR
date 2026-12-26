package com.aliothmoon.maafw.ui.tasks

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Keyboard
import androidx.compose.material.icons.rounded.CloseFullscreen
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Surface
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.AbsoluteAlignment
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.changedToUp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.theme.MaaDesignTokens
import kotlin.math.hypot

internal val CapsuleButtonSize = MaaDesignTokens.IconContainer.lg
internal val CapsulePadding = MaaDesignTokens.Spacing.xs

private val HandleVisualLong = 46.dp
private val HandleVisualShort = 12.dp
private val GripLong = 20.dp
private val GripShort = 3.dp

@Stable
internal class FloatingDragHandler(
    val onPressChange: (Boolean) -> Unit,
    val onDragStart: () -> Unit,
    val onDragDelta: (Float, Float) -> Unit,
    val onDragEnd: () -> Unit,
)

@Composable
internal fun CollapsedEdgeHandle(
    edge: DockEdge,
    dragHandler: FloatingDragHandler,
    onTap: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val expandLabel = stringResource(R.string.preview_controls_expand_cd)
    val currentOnTap by rememberUpdatedState(onTap)

    val alignment = when (edge) {
        DockEdge.TOP -> Alignment.TopCenter
        DockEdge.BOTTOM -> Alignment.BottomCenter
        DockEdge.LEFT -> AbsoluteAlignment.CenterLeft
        DockEdge.RIGHT -> AbsoluteAlignment.CenterRight
    }
    val visualPadding = when (edge) {
        DockEdge.TOP -> PaddingValues.Absolute(top = MaaDesignTokens.Spacing.xs)
        DockEdge.BOTTOM -> PaddingValues.Absolute(bottom = MaaDesignTokens.Spacing.xs)
        DockEdge.LEFT -> PaddingValues.Absolute(left = MaaDesignTokens.Spacing.xs)
        DockEdge.RIGHT -> PaddingValues.Absolute(right = MaaDesignTokens.Spacing.xs)
    }

    Box(
        modifier = modifier
            .semantics {
                contentDescription = expandLabel
                role = Role.Button
            }
            .tapOrDrag(dragHandler = dragHandler, onTap = { currentOnTap() }),
        contentAlignment = alignment,
    ) {
        Surface(
            modifier = Modifier
                .padding(visualPadding)
                .then(
                    if (edge.isHorizontal) Modifier.size(width = HandleVisualLong, height = HandleVisualShort)
                    else Modifier.size(width = HandleVisualShort, height = HandleVisualLong),
                ),
            shape = CircleShape,
            color = Color.Black.copy(alpha = 0.65f),
            border = BorderStroke(MaaDesignTokens.Border.overlay, Color.White.copy(alpha = 0.28f)),
        ) {
            Box(contentAlignment = Alignment.Center) {
                Box(
                    modifier = Modifier
                        .then(
                            if (edge.isHorizontal) Modifier.size(width = GripLong, height = GripShort)
                            else Modifier.size(width = GripShort, height = GripLong),
                        )
                        .clip(CircleShape)
                        .background(Color.White.copy(alpha = 0.88f)),
                )
            }
        }
    }
}

@Composable
internal fun ExpandedEdgeCapsule(
    edge: DockEdge,
    canInjectInput: Boolean,
    dragHandler: FloatingDragHandler,
    onExitFullscreen: () -> Unit,
    onToggleInputBar: () -> Unit,
    onCollapse: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val collapseLabel = stringResource(R.string.preview_controls_collapse_cd)
    val currentOnCollapse by rememberUpdatedState(onCollapse)

    val foldArrowRotation = when (edge) {
        DockEdge.TOP -> 0f
        DockEdge.RIGHT -> 90f
        DockEdge.BOTTOM -> 180f
        DockEdge.LEFT -> -90f
    }

    Surface(
        modifier = modifier
            // 拦截缝隙点击，防穿透到虚拟屏
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {},
        shape = RoundedCornerShape(MaaDesignTokens.CornerRadius.card),
        color = Color.Black.copy(alpha = 0.78f),
        border = BorderStroke(MaaDesignTokens.Border.overlay, Color.White.copy(alpha = 0.2f)),
    ) {
        val content: @Composable () -> Unit = {
            IconButton(
                onClick = onExitFullscreen,
                modifier = Modifier.size(CapsuleButtonSize),
            ) {
                Icon(
                    imageVector = Icons.Rounded.CloseFullscreen,
                    contentDescription = stringResource(R.string.tasks_preview_exit_fullscreen),
                    tint = Color.White.copy(alpha = 0.9f),
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }
            if (canInjectInput) {
                IconButton(
                    onClick = onToggleInputBar,
                    modifier = Modifier.size(CapsuleButtonSize),
                ) {
                    Icon(
                        imageVector = Icons.Default.Keyboard,
                        contentDescription = stringResource(R.string.preview_input_toggle_cd),
                        tint = Color.White.copy(alpha = 0.9f),
                        modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                    )
                }
            }
            Box(
                modifier = Modifier
                    .size(CapsuleButtonSize)
                    .semantics {
                        contentDescription = collapseLabel
                        role = Role.Button
                    }
                    .tapOrDrag(dragHandler = dragHandler, onTap = { currentOnCollapse() }),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = Icons.Rounded.KeyboardArrowUp,
                    contentDescription = null,
                    tint = Color.White.copy(alpha = 0.75f),
                    modifier = Modifier
                        .size(MaaDesignTokens.IconSize.md)
                        .graphicsLayer { rotationZ = foldArrowRotation },
                )
            }
        }

        if (edge.isHorizontal) {
            Row(
                modifier = Modifier.padding(CapsulePadding),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.Center,
            ) {
                content()
            }
        } else {
            Column(
                modifier = Modifier.padding(CapsulePadding),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.Center,
            ) {
                content()
            }
        }
    }
}

private fun Modifier.tapOrDrag(
    dragHandler: FloatingDragHandler,
    onTap: () -> Unit,
): Modifier = pointerInput(dragHandler) {
    val touchSlop = viewConfiguration.touchSlop
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        down.consume()
        dragHandler.onPressChange(true)
        var dragging = false
        var accX = 0f
        var accY = 0f
        try {
            while (true) {
                val event = awaitPointerEvent()
                val change = event.changes.firstOrNull { it.id == down.id } ?: break
                if (!change.pressed) {
                    // 排除 ACTION_CANCEL
                    val normalUp = change.changedToUp()
                    change.consume()
                    if (!dragging && normalUp) {
                        onTap()
                    }
                    break
                }
                val delta = change.positionChange()
                if (!dragging) {
                    accX += delta.x
                    accY += delta.y
                    if (hypot(accX, accY) > touchSlop) {
                        dragging = true
                        dragHandler.onDragStart()
                        dragHandler.onDragDelta(accX, accY)
                    }
                    change.consume()
                } else {
                    if (delta.x != 0f || delta.y != 0f) {
                        dragHandler.onDragDelta(delta.x, delta.y)
                    }
                    change.consume()
                }
            }
        } finally {
            dragHandler.onPressChange(false)
            if (dragging) {
                dragHandler.onDragEnd()
            }
        }
    }
}
