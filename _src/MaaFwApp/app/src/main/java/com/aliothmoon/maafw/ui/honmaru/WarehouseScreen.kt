package com.aliothmoon.maafw.ui.honmaru

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Delete
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.aliothmoon.maafw.ui.components.MaaCardSurface
import java.time.Duration
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.abs

private val materials = listOf("木炭", "玉钢", "冷却材", "砥石")
private val valuables = listOf("委托符", "加速符", "小判")
private val periods = listOf("24小时", "7天", "30天", "全部")
private val hours = listOf(24L, 168L, 720L)
private val lightLines = listOf(Color(0xFF59677F), Color(0xFF00805B), Color(0xFF0077AD), Color(0xFF7852C7))
private val darkLines = listOf(Color(0xFFA9B7CF), Color(0xFF55CFA3), Color(0xFF6CBFE8), Color(0xFFB4A0FF))

private fun Int?.amount() = this?.let { String.format(Locale.US, "%,d", it) } ?: "—"

@Composable
internal fun WarehouseScreen(viewModel: WarehouseViewModel, modifier: Modifier = Modifier) {
    LifecycleResumeEffect(viewModel) {
        viewModel.refresh()
        onPauseOrDispose { }
    }
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    var period by rememberSaveable { mutableIntStateOf(3) }
    var pendingDelete by remember { mutableStateOf<Pair<WarehouseSnapshotUi, String>?>(null) }
    val requestDelete: (WarehouseSnapshotUi, String) -> Unit = { point, name -> pendingDelete = point to name }
    val context = androidx.compose.ui.platform.LocalContext.current
    LaunchedEffect(viewModel) {
        viewModel.errors.collect { android.widget.Toast.makeText(context, it, android.widget.Toast.LENGTH_LONG).show() }
    }
    val palette = if (MaterialTheme.colorScheme.surface.luminance() < 0.5f) darkLines else lightLines
    val history = remember(state.history, period) {
        val end = state.history.firstOrNull()?.recordedAt
        val start = hours.getOrNull(period)?.let { end?.minus(Duration.ofHours(it)) }
        state.history.asReversed().filter { start == null || it.recordedAt >= start }
    }
    LazyColumn(
        modifier = modifier, contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        item {
            MaaCardSurface(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(horizontal = 12.dp).padding(top = 16.dp)) {
                    when {
                        state.loading -> Text("正在读取仓库…")
                        state.coreResources.isEmpty() -> Text("运行「更新数据」后可查看核心资源和变化趋势。",
                            style = MaterialTheme.typography.bodyMedium)
                        else -> {
                            ResourceGrid(materials, state)
                            HorizontalDivider(Modifier.padding(vertical = 12.dp), color = MaterialTheme.colorScheme.outlineVariant)
                            ResourceGrid(valuables, state)
                        }
                    }
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        val time = state.history.firstOrNull()?.displayTime()
                        Text(time?.let { "更新于 $it" }.orEmpty(), Modifier.weight(1f),
                            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        IconButton(onClick = viewModel::refresh) {
                            Icon(Icons.Outlined.Refresh, "刷新库存", Modifier.size(20.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }
        if (state.coreResources.isNotEmpty()) {
            item {
                HonmaruSegments(periods, period, Modifier.fillMaxWidth(), compact = true) { period = it }
            }
            item {
                TrendCard("资源趋势", history, materials, palette, requestDelete)
            }
            valuables.forEach { name ->
                val samples = history.filter { name in it.values }
                if (samples.isNotEmpty()) {
                    item(key = name) {
                        TrendCard(name, samples, listOf(name), listOf(MaterialTheme.colorScheme.primary), requestDelete)
                    }
                }
            }
        }
    }
    pendingDelete?.let { (point, name) ->
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            title = { Text("删除此记录点？") },
            text = { Text("确定删除 ${point.detailTime()} 的$name（${point.values[name].amount()}）吗？其他资源不受影响。此操作无法撤销。") },
            confirmButton = {
                TextButton(onClick = {
                    viewModel.deletePoint(point, name)
                    pendingDelete = null
                }) { Text("删除") }
            },
            dismissButton = { TextButton(onClick = { pendingDelete = null }) { Text("取消") } },
        )
    }
}

@Composable
private fun ResourceGrid(names: List<String>, state: WarehouseUiState) {
    val scale = LocalDensity.current.fontScale
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val columns = when {
            maxWidth.value / scale >= names.size * 76 -> names.size
            maxWidth.value / scale >= 205 -> 2
            else -> 1
        }
        Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
            names.chunked(columns).forEach { group ->
                Row(Modifier.fillMaxWidth()) {
                    group.forEach { name ->
                        Column(Modifier.weight(1f).semantics(mergeDescendants = true) {},
                            horizontalAlignment = Alignment.CenterHorizontally) {
                            val icon = state.icons[name]
                            if (icon != null) {
                                Image(icon, contentDescription = name, modifier = Modifier.size(32.dp).clip(RoundedCornerShape(6.dp)))
                                Spacer(Modifier.height(8.dp))
                            } else {
                                Text(name, style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Text(state.coreResources[name].amount(), style = MaterialTheme.typography.bodySmall.copy(fontSize = 13.sp),
                                fontWeight = FontWeight.Normal)
                        }
                    }
                    repeat(columns - group.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

@Composable
private fun TrendCard(
    title: String, history: List<WarehouseSnapshotUi>, names: List<String>, colors: List<Color>,
    onDelete: (WarehouseSnapshotUi, String) -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    var anchor by remember(history) { mutableIntStateOf(-1) }
    var endpoint by remember(history) { mutableIntStateOf(-1) }
    val visible = names.indices
    val values = remember(history, names) {
        history.flatMap { point -> visible.mapNotNull { point.values[names[it]] } }
    }
    val selectable = remember(history, names) {
        history.indices.filter { index -> visible.any { names[it] in history[index].values } }
    }
    val selected = when {
        endpoint >= 0 -> listOf(minOf(anchor, endpoint), maxOf(anchor, endpoint))
        anchor >= 0 -> listOf(anchor)
        else -> selectable.takeLast(1)
    }
    MaaCardSurface(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            if (values.isEmpty()) {
                Text("此时段暂无记录", style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
            } else {
                val low = values.min()
                val high = values.max()
                val first = history.first().recordedAt.toEpochMilli()
                val span = history.last().recordedAt.toEpochMilli() - first
                val positions = remember(history) {
                    history.map { if (span == 0L) 0.5f else (it.recordedAt.toEpochMilli() - first).toFloat() / span }
                }
                val text = selected.joinToString("；") { index ->
                    val point = history[index]
                    point.displayTime() + visible.joinToString("，") { names[it] + point.values[names[it]].amount() }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    val height = if (history.size == 1) 72.dp else if (names.size > 1) 154.dp else 108.dp
                    Column(Modifier.height(height), verticalArrangement = Arrangement.SpaceBetween,
                        horizontalAlignment = Alignment.End) {
                        val labels = if (low == high) listOf(null, high, null) else listOf(high, low)
                        labels.forEach {
                            Text(if (it == null) "" else it.amount(), style = MaterialTheme.typography.labelSmall,
                                color = scheme.onSurfaceVariant)
                        }
                    }
                    Canvas(Modifier.weight(1f).height(height).padding(horizontal = 10.dp, vertical = 8.dp)
                        .semantics { contentDescription = "$title，$text" }
                        .pointerInput(history, selectable) {
                            detectTapGestures { tap ->
                                val hit = selectable.minBy { abs(positions[it] * size.width - tap.x) }
                                if (anchor < 0 || endpoint >= 0) {
                                    anchor = hit
                                    endpoint = -1
                                } else if (hit != anchor) {
                                    endpoint = hit
                                }
                            }
                        }) {
                        repeat(5) { row ->
                            val y = size.height * row / 4f
                            drawLine(scheme.outlineVariant, Offset(0f, y), Offset(size.width, y), 1.dp.toPx())
                        }
                        if (selected.size == 2) {
                            val left = positions[selected.first()] * size.width
                            val right = positions[selected.last()] * size.width
                            drawRect(scheme.primary.copy(alpha = 0.07f), Offset(left, 0f),
                                androidx.compose.ui.geometry.Size(right - left, size.height))
                        }
                        if (history.size > 1) selected.forEach { index ->
                            val x = positions[index] * size.width
                            drawLine(scheme.onSurface.copy(alpha = 0.35f),
                                Offset(x, 0f), Offset(x, size.height), 1.dp.toPx())
                        }
                        visible.forEach { line ->
                            var previous: Offset? = null
                            history.forEachIndexed { index, point ->
                                val value = point.values[names[line]]
                                if (value != null) {
                                    val ratio = if (high == low) 0.5f else (high - value).toFloat() / (high - low)
                                    val pos = Offset(positions[index] * size.width, ratio * size.height)
                                    previous?.let { drawLine(colors[line], it, pos, 2.dp.toPx(), StrokeCap.Round) }
                                    if (index in selected) {
                                        // 满仓时多个点可能完全重叠，用同心圆保留各材料的颜色。
                                        val inner = visible.count { it > line && point.values[names[it]] == value }
                                        drawCircle(colors[line], (3 + 2 * inner).dp.toPx(), pos)
                                    } else if (history.size <= 12 || previous == null) {
                                        drawCircle(colors[line], 2.dp.toPx(), pos)
                                    }
                                    previous = pos
                                }
                            }
                        }
                    }
                }
                if (history.size > 1) {
                    val format = DateTimeFormatter.ofPattern(if (span < 86400000L) "HH:mm" else "MM/dd")
                        .withZone(ZoneId.systemDefault())
                    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                        listOf(history.first(), history.last()).forEach {
                            Text(format.format(it.recordedAt), style = MaterialTheme.typography.labelSmall,
                                color = scheme.onSurfaceVariant)
                        }
                    }
                } else {
                    Text("仅有一次记录，再次更新后将显示折线。", style = MaterialTheme.typography.bodySmall,
                        color = scheme.onSurfaceVariant)
                }
            }
            if (history.size > 1 && names.size > 1 && values.isNotEmpty() && values.min() == values.max()) {
                Text("所选材料数值相同，曲线重合。", style = MaterialTheme.typography.bodySmall,
                    color = scheme.onSurfaceVariant)
            }
            if (history.isNotEmpty()) {
                if (selected.isNotEmpty()) {
                    TrendDetails(selected.map { history[it] }, visible, names, colors, onDelete)
                }
            }
        }
    }
}

private fun intervalText(duration: Duration): String {
    val days = duration.toDays()
    val prefix = if (days > 0) "${days}天" else ""
    return "$prefix${duration.toHours() % 24}小时${duration.toMinutes() % 60}分钟"
}

private fun changeText(start: Int?, end: Int?, duration: Duration): String {
    if (start == null || end == null) return "变化 —   平均速率 —"
    val delta = end.toLong() - start
    val change = if (delta == 0L) "0" else String.format(Locale.US, "%+,d", delta)
    val daily = duration.toDays() >= 1
    val seconds = duration.seconds + duration.nano / 1e9
    val rate = if (seconds <= 0) "无法计算" else {
        val average = delta * (if (daily) 86400.0 else 3600.0) / seconds
        val number = if (abs(average) < 0.005) "0.00" else String.format(Locale.US, "%+.2f", average)
        number + if (daily) "/天" else "/小时"
    }
    return "变化 $change   平均速率 $rate"
}

@Composable
private fun TrendDetails(
    points: List<WarehouseSnapshotUi>, visible: IntRange, names: List<String>, colors: List<Color>,
    onDelete: (WarehouseSnapshotUi, String) -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    val scroll = rememberScrollState()
    val scale = LocalDensity.current.fontScale
    val amountWidth = (points.maxOf { point ->
        names.maxOf { point.values[it].amount().length }
    }.coerceAtLeast(6) * 9 * scale).dp
    val showNames = names.size > 1
    val nameWidth = if (showNames) (names.maxOf { it.length } * 14 * scale).dp else 0.dp
    val duration = if (points.size == 2) Duration.between(points.first().recordedAt, points.last().recordedAt) else null
    Column(Modifier.fillMaxWidth().background(scheme.primary.copy(alpha = 0.05f), RoundedCornerShape(10.dp))
        .padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (duration != null) {
            Text("相隔 ${intervalText(duration)}", style = MaterialTheme.typography.labelLarge, color = scheme.primary)
        }
        visible.forEachIndexed { row, line ->
            val name = names[line]
            if (row > 0) HorizontalDivider(color = scheme.outlineVariant)
            points.forEachIndexed { index, point ->
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                    BoxWithConstraints(Modifier.weight(1f)) {
                        val available = maxWidth
                        val full = point.detailTime()
                        val time = if ((available - nameWidth).value / scale >= 130 ||
                            points.first().detailTime().take(4) != points.last().detailTime().take(4)) full else full.drop(5)
                        Row(Modifier.horizontalScroll(scroll).widthIn(min = available),
                            verticalAlignment = Alignment.CenterVertically) {
                            if (showNames) {
                                if (index == 0) {
                                    Text(name, Modifier.width(nameWidth), color = colors[line],
                                        style = MaterialTheme.typography.labelMedium, maxLines = 1)
                                } else {
                                    Spacer(Modifier.width(nameWidth))
                                }
                                Spacer(Modifier.width(4.dp))
                            }
                            Text(time, maxLines = 1,
                                style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
                        }
                    }
                    Text(point.values[name].amount(), Modifier.width(amountWidth), textAlign = TextAlign.End,
                        style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                    IconButton(onClick = { onDelete(point, name) }, enabled = name in point.values,
                        modifier = Modifier.size(36.dp)) {
                        Icon(Icons.Outlined.Delete, "删除$name ${point.detailTime()} 的记录点",
                            tint = if (name in point.values) scheme.error else scheme.outlineVariant)
                    }
                }
            }
            if (duration != null) {
                Text(changeText(points.first().values[name], points.last().values[name], duration),
                    style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
            }
        }
    }
}

private fun WarehouseSnapshotUi.detailTime(): String =
    DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss").withZone(ZoneId.systemDefault()).format(recordedAt)
