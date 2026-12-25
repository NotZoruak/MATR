package com.aliothmoon.maafw.ui.tasks

internal enum class DockEdge {
    TOP,
    BOTTOM,
    LEFT,
    RIGHT,
    ;

    val isHorizontal: Boolean get() = this == TOP || this == BOTTOM
}

internal data class SafeInsetsPx(
    val left: Float = 0f,
    val top: Float = 0f,
    val right: Float = 0f,
    val bottom: Float = 0f,
)

internal data class ContainerBoundsPx(
    val width: Float,
    val height: Float,
    val cutout: SafeInsetsPx = SafeInsetsPx(),
)

internal data class FloatingDock(
    val edge: DockEdge = DockEdge.TOP,
    /** 沿贴靠边归一化位置 [0, 1] */
    val fraction: Float = 0.5f,
)

internal data class FloatOffset(
    val x: Float,
    val y: Float,
)

internal fun resolveDockedTopLeft(
    dock: FloatingDock,
    bounds: ContainerBoundsPx,
    itemWidthPx: Float,
    itemHeightPx: Float,
    edgeInsetPx: Float,
    cornerPadPx: Float,
): FloatOffset {
    val f = dock.fraction.coerceIn(0f, 1f)
    val cutout = bounds.cutout

    return when (dock.edge) {
        DockEdge.TOP, DockEdge.BOTTOM -> {
            val (minX, maxX) = trackRange(bounds.width, itemWidthPx, cutout.left, cutout.right, cornerPadPx)
            val (minY, maxY) = safeAxisRange(bounds.height, itemHeightPx, cutout.top, cutout.bottom)
            val rawY = if (dock.edge == DockEdge.TOP) cutout.top + edgeInsetPx
            else bounds.height - cutout.bottom - edgeInsetPx - itemHeightPx
            FloatOffset(
                x = minX + (maxX - minX) * f,
                y = rawY.coerceIn(minY, maxY),
            )
        }

        DockEdge.LEFT, DockEdge.RIGHT -> {
            val (minY, maxY) = trackRange(bounds.height, itemHeightPx, cutout.top, cutout.bottom, cornerPadPx)
            val (minX, maxX) = safeAxisRange(bounds.width, itemWidthPx, cutout.left, cutout.right)
            val rawX = if (dock.edge == DockEdge.LEFT) cutout.left + edgeInsetPx
            else bounds.width - cutout.right - edgeInsetPx - itemWidthPx
            FloatOffset(
                x = rawX.coerceIn(minX, maxX),
                y = minY + (maxY - minY) * f,
            )
        }
    }
}

internal fun snapToNearestEdge(
    center: FloatOffset,
    bounds: ContainerBoundsPx,
    itemWidthPx: Float,
    itemHeightPx: Float,
    cornerPadPx: Float,
): FloatingDock {
    if (bounds.width <= 0f || bounds.height <= 0f) return FloatingDock()
    val cutout = bounds.cutout
    val halfW = itemWidthPx / 2f
    val halfH = itemHeightPx / 2f

    val dTop = (center.y - halfH - cutout.top).coerceAtLeast(0f)
    val dBottom = (bounds.height - cutout.bottom - (center.y + halfH)).coerceAtLeast(0f)
    val dLeft = (center.x - halfW - cutout.left).coerceAtLeast(0f)
    val dRight = (bounds.width - cutout.right - (center.x + halfW)).coerceAtLeast(0f)

    val edge = listOf(
        DockEdge.TOP to dTop,
        DockEdge.RIGHT to dRight,
        DockEdge.BOTTOM to dBottom,
        DockEdge.LEFT to dLeft,
    ).minBy { it.second }.first

    val trackItemSize = maxOf(itemWidthPx, itemHeightPx)
    val (axisCenter, range) = if (edge.isHorizontal) {
        center.x to trackRange(bounds.width, trackItemSize, cutout.left, cutout.right, cornerPadPx)
    } else {
        center.y to trackRange(bounds.height, trackItemSize, cutout.top, cutout.bottom, cornerPadPx)
    }
    val (minPos, maxPos) = range
    val fraction = if (maxPos <= minPos) 0.5f
    else ((axisCenter - trackItemSize / 2f - minPos) / (maxPos - minPos)).coerceIn(0f, 1f)

    return FloatingDock(edge = edge, fraction = fraction)
}

internal fun clampDragTopLeft(
    x: Float,
    y: Float,
    bounds: ContainerBoundsPx,
    itemWidthPx: Float,
    itemHeightPx: Float,
): FloatOffset {
    val (minX, maxX) = safeAxisRange(bounds.width, itemWidthPx, bounds.cutout.left, bounds.cutout.right)
    val (minY, maxY) = safeAxisRange(bounds.height, itemHeightPx, bounds.cutout.top, bounds.cutout.bottom)
    return FloatOffset(x = x.coerceIn(minX, maxX), y = y.coerceIn(minY, maxY))
}

private fun safeAxisRange(
    total: Float,
    itemSize: Float,
    startInset: Float,
    endInset: Float,
): Pair<Float, Float> {
    val hardMin = startInset.coerceAtMost((total - itemSize).coerceAtLeast(0f))
    val hardMax = (total - endInset - itemSize).coerceAtLeast(hardMin)
    return hardMin to hardMax
}

private fun trackRange(
    total: Float,
    itemSize: Float,
    startInset: Float,
    endInset: Float,
    cornerPad: Float,
): Pair<Float, Float> {
    val (hardMin, hardMax) = safeAxisRange(total, itemSize, startInset, endInset)
    val mid = (hardMin + hardMax) / 2f
    val minPos = (hardMin + cornerPad).coerceAtMost(mid)
    val maxPos = (hardMax - cornerPad).coerceAtLeast(minPos)
    return minPos to maxPos
}
