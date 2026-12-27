package com.aliothmoon.maafw.ui.honmaru

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Refresh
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
import androidx.compose.ui.semantics.Role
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
    var mask by rememberSaveable { mutableIntStateOf(15) }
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
                TrendCard("资源趋势", history, materials, palette, mask) { index ->
                    val next = mask xor (1 shl index)
                    if (next != 0) mask = next
                }
            }
            if (history.size > 1) {
                valuables.forEach { name ->
                    if (history.any { name in it.values }) {
                        item(key = name) { TrendCard(name, history, listOf(name), listOf(MaterialTheme.colorScheme.primary)) }
                    }
                }
            }
        }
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
    mask: Int = 1, onToggle: ((Int) -> Unit)? = null,
) {
    val scheme = MaterialTheme.colorScheme
    var selected by remember(history) { mutableIntStateOf(history.lastIndex) }
    val visible = names.indices.filter { mask and (1 shl it) != 0 }
    val values = remember(history, mask, names) {
        history.flatMap { point -> visible.mapNotNull { point.values[names[it]] } }
    }
    MaaCardSurface(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(title, Modifier.weight(1f), style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold)
                history.getOrNull(selected)?.let {
                    Text(it.displayTime(), style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
                }
            }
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
                val text = visible.joinToString("，") {
                    names[it] + history[selected].values[names[it]].amount()
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    val height = if (history.size == 1) 72.dp else if (onToggle != null) 154.dp else 108.dp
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
                        .pointerInput(positions) {
                            detectTapGestures { tap ->
                                selected = positions.indices.minBy { abs(positions[it] * size.width - tap.x) }
                            }
                        }) {
                        repeat(5) { row ->
                            val y = size.height * row / 4f
                            drawLine(scheme.outlineVariant, Offset(0f, y), Offset(size.width, y), 1.dp.toPx())
                        }
                        val x = positions[selected] * size.width
                        if (history.size > 1) drawLine(scheme.onSurface.copy(alpha = 0.25f),
                            Offset(x, 0f), Offset(x, size.height), 1.dp.toPx())
                        visible.forEach { line ->
                            var previous: Offset? = null
                            history.forEachIndexed { index, point ->
                                val value = point.values[names[line]]
                                if (value == null) {
                                    previous = null
                                } else {
                                    val ratio = if (high == low) 0.5f else (high - value).toFloat() / (high - low)
                                    val pos = Offset(positions[index] * size.width, ratio * size.height)
                                    previous?.let { drawLine(colors[line], it, pos, 2.dp.toPx(), StrokeCap.Round) }
                                    if (index == selected) {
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
            if (history.size > 1 && visible.size > 1 && values.isNotEmpty() && values.min() == values.max()) {
                Text("所选材料数值相同，曲线重合。", style = MaterialTheme.typography.bodySmall,
                    color = scheme.onSurfaceVariant)
            }
            if (history.isNotEmpty()) {
                if (onToggle == null) {
                    Text(history[selected].values[title].amount(), style = MaterialTheme.typography.titleMedium)
                } else {
                    names.indices.chunked(2).forEach { group ->
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            group.forEach { i ->
                                val active = i in visible
                                Row(Modifier.weight(1f).clip(RoundedCornerShape(10.dp))
                                    .background(if (active) colors[i].copy(alpha = 0.09f) else Color.Transparent)
                                    .toggleable(active, role = Role.Checkbox) { onToggle(i) }
                                    .heightIn(min = 44.dp).padding(horizontal = 8.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Box(Modifier.size(8.dp).background(if (active) colors[i] else scheme.outline, CircleShape))
                                    Text(names[i], style = MaterialTheme.typography.labelMedium)
                                    Text(if (active) history[selected].values[names[i]].amount() else "隐藏",
                                        Modifier.weight(1f), style = MaterialTheme.typography.labelMedium)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
