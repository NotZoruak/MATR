package com.aliothmoon.maafw.ui.tasks

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.systemGestureExclusion
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.theme.MaaMotion
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

// 可点区域，看得见的那条更细
private val HandleLongSide = 64.dp
private val HandleShortSide = 28.dp
private val HandleCornerPad = MaaDesignTokens.Spacing.xxl
private val CapsuleShortSide = CapsuleButtonSize + CapsulePadding * 2
private val CapsuleEdgeInset = MaaDesignTokens.Spacing.sm
private val CapsuleCornerPad = MaaDesignTokens.Spacing.md

private const val INTRO_AUTO_COLLAPSE_MS = 2500L
private const val AUTO_COLLAPSE_MS = 3000L
private const val IDLE_DIM_MS = 2500L
private const val IDLE_ALPHA = 0.42f

@Composable
internal fun currentCutoutSafeInsetsPx(): SafeInsetsPx {
    val density = LocalDensity.current
    val layoutDirection = LocalLayoutDirection.current
    val cutout = WindowInsets.displayCutout
    return SafeInsetsPx(
        left = cutout.getLeft(density, layoutDirection).toFloat(),
        top = cutout.getTop(density).toFloat(),
        right = cutout.getRight(density, layoutDirection).toFloat(),
        bottom = cutout.getBottom(density).toFloat(),
    )
}

private class DragCenterHolder(var center: FloatOffset = FloatOffset(0f, 0f))

@Composable
internal fun FullscreenPreviewControls(
    containerSize: IntSize,
    cutout: SafeInsetsPx,
    canInjectInput: Boolean,
    isInputBarVisible: Boolean,
    dock: FloatingDock,
    onDockChange: (FloatingDock) -> Unit,
    onExitFullscreen: () -> Unit,
    onToggleInputBar: () -> Unit,
) {
    if (containerSize.width <= 0 || containerSize.height <= 0) return

    val density = LocalDensity.current
    val scope = rememberCoroutineScope()

    var expanded by remember { mutableStateOf(true) }
    var isIntro by remember { mutableStateOf(true) }
    var isPressed by remember { mutableStateOf(false) }
    var isDragging by remember { mutableStateOf(false) }
    var dimmed by remember { mutableStateOf(false) }
    var interactionNonce by remember { mutableIntStateOf(0) }

    LaunchedEffect(isInputBarVisible) {
        if (isInputBarVisible) {
            expanded = false
            isIntro = false
        }
    }

    LaunchedEffect(expanded, isPressed, isDragging, isInputBarVisible, interactionNonce) {
        if (isInputBarVisible || isPressed || isDragging) {
            dimmed = false
            return@LaunchedEffect
        }
        if (expanded) {
            dimmed = false
            delay(if (isIntro) INTRO_AUTO_COLLAPSE_MS else AUTO_COLLAPSE_MS)
            isIntro = false
            expanded = false
        } else {
            dimmed = false
            delay(IDLE_DIM_MS)
            dimmed = true
        }
    }

    if (isInputBarVisible) return

    val buttonCount = if (canInjectInput) 3 else 2
    val capsuleLongSide = CapsuleButtonSize * buttonCount + CapsulePadding * 2
    val handleWidthDp = if (dock.edge.isHorizontal) HandleLongSide else HandleShortSide
    val handleHeightDp = if (dock.edge.isHorizontal) HandleShortSide else HandleLongSide
    val capsuleWidthDp = if (dock.edge.isHorizontal) capsuleLongSide else CapsuleShortSide
    val capsuleHeightDp = if (dock.edge.isHorizontal) CapsuleShortSide else capsuleLongSide
    val activeWidthDp = if (expanded) capsuleWidthDp else handleWidthDp
    val activeHeightDp = if (expanded) capsuleHeightDp else handleHeightDp

    val bounds = ContainerBoundsPx(
        width = containerSize.width.toFloat(),
        height = containerSize.height.toFloat(),
        cutout = cutout,
    )
    val activeWPx = with(density) { activeWidthDp.toPx() }
    val activeHPx = with(density) { activeHeightDp.toPx() }
    val edgeInsetPx = with(density) { if (expanded) CapsuleEdgeInset.toPx() else 0f }
    val cornerPadPx = with(density) {
        if (expanded) CapsuleCornerPad.toPx() else HandleCornerPad.toPx()
    }

    val targetTopLeft = resolveDockedTopLeft(
        dock = dock,
        bounds = bounds,
        itemWidthPx = activeWPx,
        itemHeightPx = activeHPx,
        edgeInsetPx = edgeInsetPx,
        cornerPadPx = cornerPadPx,
    )
    val targetCenter = FloatOffset(
        x = targetTopLeft.x + activeWPx / 2f,
        y = targetTopLeft.y + activeHPx / 2f,
    )

    val centerX = remember { Animatable(targetCenter.x) }
    val centerY = remember { Animatable(targetCenter.y) }
    var initialized by remember { mutableStateOf(false) }

    LaunchedEffect(targetCenter, isDragging) {
        if (isDragging) return@LaunchedEffect
        if (!initialized) {
            centerX.snapTo(targetCenter.x)
            centerY.snapTo(targetCenter.y)
            initialized = true
        } else {
            val animSpec = MaaMotion.enter<Float>(MaaMotion.DURATION_MEDIUM)
            launch { centerX.animateTo(targetCenter.x, animSpec) }
            launch { centerY.animateTo(targetCenter.y, animSpec) }
        }
    }

    // 同步记录拖拽中心，避开同帧异步 snapTo 读到旧值
    val dragHolder = remember { DragCenterHolder() }
    val latestBounds by rememberUpdatedState(bounds)
    val latestActiveSize by rememberUpdatedState(FloatOffset(activeWPx, activeHPx))
    val latestCornerPad by rememberUpdatedState(cornerPadPx)
    val latestOnDockChange by rememberUpdatedState(onDockChange)

    val dragHandler = remember {
        FloatingDragHandler(
            onPressChange = { pressed ->
                isPressed = pressed
                if (pressed) dimmed = false
            },
            onDragStart = {
                isIntro = false
                isDragging = true
                dimmed = false
                dragHolder.center = FloatOffset(centerX.value, centerY.value)
            },
            onDragDelta = { dx, dy ->
                val itemW = latestActiveSize.x
                val itemH = latestActiveSize.y
                val nextTopLeft = clampDragTopLeft(
                    x = dragHolder.center.x - itemW / 2f + dx,
                    y = dragHolder.center.y - itemH / 2f + dy,
                    bounds = latestBounds,
                    itemWidthPx = itemW,
                    itemHeightPx = itemH,
                )
                val nextCenter = FloatOffset(nextTopLeft.x + itemW / 2f, nextTopLeft.y + itemH / 2f)
                dragHolder.center = nextCenter
                scope.launch {
                    centerX.snapTo(nextCenter.x)
                    centerY.snapTo(nextCenter.y)
                }
            },
            onDragEnd = {
                isDragging = false
                val snapped = snapToNearestEdge(
                    center = dragHolder.center,
                    bounds = latestBounds,
                    itemWidthPx = latestActiveSize.x,
                    itemHeightPx = latestActiveSize.y,
                    cornerPadPx = latestCornerPad,
                )
                interactionNonce++
                latestOnDockChange(snapped)
            },
        )
    }

    val controlAlpha by animateFloatAsState(
        targetValue = if (dimmed && !isDragging && !isPressed) IDLE_ALPHA else 1f,
        animationSpec = tween(MaaMotion.DURATION_MEDIUM, easing = LinearEasing),
        label = "floating_controls_alpha",
    )

    val gestureExclusion = if (!dock.edge.isHorizontal) {
        Modifier.systemGestureExclusion()
    } else {
        Modifier
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .layout { measurable, constraints ->
                val placeable = measurable.measure(constraints.copy(minWidth = 0, minHeight = 0))
                layout(constraints.maxWidth, constraints.maxHeight) {
                    // placement 阶段读动画值免重测，place 避开 RTL 镜像
                    val clamped = clampDragTopLeft(
                        x = centerX.value - placeable.width / 2f,
                        y = centerY.value - placeable.height / 2f,
                        bounds = bounds,
                        itemWidthPx = placeable.width.toFloat(),
                        itemHeightPx = placeable.height.toFloat(),
                    )
                    placeable.place(clamped.x.roundToInt(), clamped.y.roundToInt())
                }
            },
    ) {
        AnimatedContent(
            targetState = expanded,
            modifier = Modifier.graphicsLayer { alpha = controlAlpha },
            contentAlignment = Alignment.Center,
            transitionSpec = {
                val enter = fadeIn(tween(MaaMotion.DURATION_SHORT, easing = LinearEasing)) +
                    scaleIn(initialScale = 0.88f, animationSpec = MaaMotion.enter(MaaMotion.DURATION_SHORT))
                val exit = fadeOut(tween(MaaMotion.DURATION_SHORT, easing = LinearEasing)) +
                    scaleOut(targetScale = 0.88f, animationSpec = MaaMotion.exit(MaaMotion.DURATION_SHORT))
                enter togetherWith exit using SizeTransform(clip = false)
            },
            label = "floating_controls_mode",
        ) { isExpanded ->
            if (!isExpanded) {
                CollapsedEdgeHandle(
                    edge = dock.edge,
                    modifier = Modifier
                        .size(width = handleWidthDp, height = handleHeightDp)
                        .then(gestureExclusion),
                    dragHandler = dragHandler,
                    onTap = {
                        isIntro = false
                        expanded = true
                        interactionNonce++
                    },
                )
            } else {
                ExpandedEdgeCapsule(
                    edge = dock.edge,
                    canInjectInput = canInjectInput,
                    modifier = Modifier
                        .size(width = capsuleWidthDp, height = capsuleHeightDp)
                        .then(gestureExclusion),
                    dragHandler = dragHandler,
                    onExitFullscreen = onExitFullscreen,
                    onToggleInputBar = {
                        isIntro = false
                        expanded = false
                        onToggleInputBar()
                    },
                    onCollapse = {
                        isIntro = false
                        expanded = false
                        interactionNonce++
                    },
                )
            }
        }
    }
}
