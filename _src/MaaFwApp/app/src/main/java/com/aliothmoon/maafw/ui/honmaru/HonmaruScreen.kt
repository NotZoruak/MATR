package com.aliothmoon.maafw.ui.honmaru

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.outlined.ChevronLeft
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.TextButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.aliothmoon.maafw.ui.components.MaaCardSurface
import org.koin.androidx.compose.koinViewModel
import androidx.compose.foundation.layout.sizeIn
import java.time.LocalDate
import java.time.YearMonth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.width

@Composable
fun HonmaruScreen(
    modifier: Modifier = Modifier,
    viewModel: WorkRecordsViewModel = koinViewModel(),
    warehouseViewModel: WarehouseViewModel = koinViewModel(),
) {
    var tabIndex by rememberSaveable { mutableIntStateOf(0) }
    Column(modifier = modifier.fillMaxSize()) {
        HonmaruSegments(
            labels = listOf("仓库", "工作记录"),
            selectedIndex = tabIndex,
            modifier = Modifier.align(Alignment.CenterHorizontally)
                .padding(horizontal = 16.dp, vertical = 8.dp).widthIn(max = 420.dp).fillMaxWidth(),
        ) { tabIndex = it }
        when (tabIndex) {
            0 -> WarehouseScreen(viewModel = warehouseViewModel, modifier = Modifier.fillMaxSize())
            else -> WorkRecordsScreen(viewModel = viewModel, modifier = Modifier.fillMaxSize())
        }
    }
}

@Composable
private fun WarehouseScreen(viewModel: WarehouseViewModel, modifier: Modifier = Modifier) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    LazyColumn(
        modifier = modifier,
        contentPadding = androidx.compose.foundation.layout.PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        item {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth()) {
                Text("库存概览", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
                IconButton(onClick = viewModel::refresh) { Icon(Icons.Outlined.Refresh, contentDescription = "刷新") }
            }
        }
        if (state.loading) {
            item { Text("正在读取仓库数据…", color = MaterialTheme.colorScheme.onSurfaceVariant) }
        } else if (state.coreResources.isEmpty() && state.otherItems.isEmpty()) {
            item {
                MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(20.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        Icon(Icons.Outlined.Inventory2, contentDescription = null, modifier = Modifier.size(48.dp), tint = MaterialTheme.colorScheme.primary)
                        Spacer(Modifier.height(12.dp))
                        Text("尚未有仓库快照", style = MaterialTheme.typography.titleMedium)
                        Text("请在任务页执行一次“更新数据”，完成后这里会显示库存和资源趋势。", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        } else {
            item { WarehouseResourceCard(state) }
            if (state.otherItems.isNotEmpty()) item { WarehouseItemCard(state.otherItems) }
            if (state.history.isNotEmpty()) item { WarehouseHistoryCard(state.history) }
        }
    }
}

@Composable
private fun WarehouseResourceCard(state: WarehouseUiState) {
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Text("核心资源", style = MaterialTheme.typography.titleMedium)
            state.coreResources.entries.sortedBy { it.key }.forEach { (name, value) ->
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text(name)
                    Text(value.toString(), style = MaterialTheme.typography.titleMedium)
                }
            }
            state.updatedAt?.let { Text("最近更新：${formatWarehouseInstant(it)}", color = MaterialTheme.colorScheme.onSurfaceVariant, style = MaterialTheme.typography.labelSmall) }
        }
    }
}

@Composable
private fun WarehouseItemCard(items: Map<String, Int>) {
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text("其他物品", style = MaterialTheme.typography.titleMedium)
            items.entries.sortedBy { it.key }.forEach { (name, value) ->
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text(name)
                    Text(value.toString())
                }
            }
        }
    }
}

@Composable
private fun WarehouseHistoryCard(history: List<WarehouseSnapshotUi>) {
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text("资源趋势快照", style = MaterialTheme.typography.titleMedium)
            history.take(10).forEach { snapshot ->
                Text("${snapshot.displayTime()} · ${snapshot.values.entries.sortedBy { it.key }.joinToString("、") { "${it.key} ${it.value}" }}", style = MaterialTheme.typography.bodySmall)
            }
        }
    }
}

private fun formatWarehouseInstant(value: java.time.Instant): String =
    java.time.format.DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm")
        .withZone(java.time.ZoneId.systemDefault()).format(value)

@Composable
private fun WorkRecordsScreen(viewModel: WorkRecordsViewModel, modifier: Modifier = Modifier) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    val month = state.selectedMonth
    LazyColumn(
        modifier = modifier,
        contentPadding = androidx.compose.foundation.layout.PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        item {
            androidx.compose.foundation.layout.BoxWithConstraints(Modifier.fillMaxWidth()) {
                val available = maxWidth
                Row(
                    Modifier.horizontalScroll(rememberScrollState()).widthIn(min = available),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(month.toString(), style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold, maxLines = 1)
                    IconButton(onClick = { viewModel.moveMonth(-1) }, modifier = Modifier.width(38.dp)) {
                        Icon(Icons.Outlined.ChevronLeft, "上个月")
                    }
                    IconButton(onClick = { viewModel.moveMonth(1) }, modifier = Modifier.width(38.dp)) {
                        Icon(Icons.Outlined.ChevronRight, "下个月")
                    }
                    TextButton(onClick = viewModel::selectToday, modifier = Modifier.widthIn(min = 52.dp),
                        contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = 6.dp)) {
                        Text("今天", maxLines = 1)
                    }
                    HonmaruSegments(
                        listOf("日", "月"), if (state.monthMode) 1 else 0,
                        Modifier.width(86.dp), compact = true,
                    ) { viewModel.toggleMonthMode() }
                }
            }
        }
        item {
            if (state.monthMode) {
                MonthCalendar(state, viewModel::selectMonth)
            } else {
                CalendarCard(state, viewModel::selectDay)
            }
        }
        if (state.loading) {
            item { Text("正在读取运行日志…", color = MaterialTheme.colorScheme.onSurfaceVariant) }
        } else if (state.report.records.isEmpty()) {
            item { Text("暂无记录，仅统计已保留的运行日志。", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        } else {
            val report = state.report
            item { ReportOverview(state) }
            item { TaskReport(report) }
            item { ResourceReport(report) }
            if (report.swordDrops.isNotEmpty()) item { SwordReport(report.swordDrops) }
            item { LogisticsReport(report) }
        }
    }
}

@Composable
private fun CalendarCard(state: WorkRecordsUiState, onDaySelected: (LocalDate) -> Unit) {
    val month = state.selectedMonth
    val offset = month.atDay(1).dayOfWeek.value - 1
    val first = month.atDay(1).minusDays(offset.toLong())
    val weeks = (offset + month.lengthOfMonth() + 6) / 7
    val colors = MaterialTheme.colorScheme
    val weekdays = "一二三四五六日"
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 8.dp, vertical = 12.dp)) {
            Row(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
                weekdays.forEach {
                    Text("周$it", Modifier.weight(1f), textAlign = TextAlign.Center,
                        style = MaterialTheme.typography.labelMedium, color = colors.onSurfaceVariant)
                }
            }
            repeat(weeks) { week ->
                Row(Modifier.fillMaxWidth()) {
                    repeat(7) { column ->
                        val day = first.plusDays((week * 7 + column).toLong())
                        val selected = day == state.selectedDay
                        val active = day in state.activeDays
                        val inMonth = YearMonth.from(day) == month
                        val ink = when {
                            selected -> colors.onPrimary
                            inMonth -> colors.onSurface
                            else -> colors.onSurfaceVariant
                        }
                        Box(
                            Modifier.weight(1f).clip(RoundedCornerShape(12.dp))
                                .selectable(selected) { onDaySelected(day) }
                                .semantics {
                                    contentDescription = "${day.year}年${day.monthValue}月${day.dayOfMonth}日，周${weekdays[column]}" +
                                        if (active) "，有记录" else ""
                                }
                                .heightIn(min = 44.dp).padding(vertical = 6.dp),
                            contentAlignment = Alignment.Center,
                        ) {
                            Box(
                                Modifier.sizeIn(minWidth = 32.dp, minHeight = 32.dp)
                                    .background(if (selected) colors.primary else Color.Transparent, CircleShape),
                                contentAlignment = Alignment.Center,
                            ) {
                                Text(day.dayOfMonth.toString(), color = ink,
                                    style = if (inMonth) MaterialTheme.typography.bodyMedium else MaterialTheme.typography.bodySmall,
                                    fontWeight = if (selected || active) FontWeight.Bold else FontWeight.Normal)
                            }
                            if (active) {
                                Box(Modifier.align(Alignment.BottomCenter).offset(y = 5.dp)
                                    .size(4.dp).background(colors.primary, CircleShape))
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun MonthCalendar(state: WorkRecordsUiState, onSelect: (YearMonth) -> Unit) {
    val colors = MaterialTheme.colorScheme
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp).selectableGroup(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            repeat(4) { row ->
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    repeat(3) { column ->
                        val month = state.selectedMonth.withMonth(row * 3 + column + 1)
                        val selected = month == state.selectedMonth
                        Column(
                            Modifier.weight(1f).clip(RoundedCornerShape(12.dp))
                                .background(if (selected) colors.primary else Color.Transparent)
                                .selectable(selected, role = Role.RadioButton) { onSelect(month) }
                                .padding(vertical = 10.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            Text("${month.monthValue}月", style = MaterialTheme.typography.titleMedium,
                                color = if (selected) colors.onPrimary else colors.onSurface)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun HonmaruSegments(
    labels: List<String>,
    selectedIndex: Int,
    modifier: Modifier = Modifier,
    compact: Boolean = false,
    onSelect: (Int) -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    Row(modifier.selectableGroup().background(colors.onSurface.copy(alpha = 0.07f), RoundedCornerShape(14.dp))
        .padding(3.dp)) {
        labels.forEachIndexed { index, label ->
            val selected = index == selectedIndex
            Box(
                Modifier.weight(1f).clip(RoundedCornerShape(11.dp))
                    .background(if (selected) colors.primary else Color.Transparent)
                    .selectable(selected, role = Role.Tab) { if (!selected) onSelect(index) }
                    .heightIn(min = if (compact) 38.dp else 42.dp).padding(vertical = 4.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(label, style = if (compact) MaterialTheme.typography.labelLarge else MaterialTheme.typography.titleMedium,
                    fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
                    color = if (selected) colors.onPrimary else colors.onSurfaceVariant)
            }
        }
    }
}

@Composable
private fun ReportSection(title: String, content: @Composable () -> Unit) {
    MaaCardSurface(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
            content()
        }
    }
}

@Composable
private fun ReportOverview(state: WorkRecordsUiState) {
    val report = state.report
    val title = if (state.monthMode) {
        "${state.selectedMonth} 月报 · 活跃 ${report.records.map { it.gameDay }.toSet().size} 天"
    } else {
        "${state.selectedDay} 日报"
    }
    ReportSection(title) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            listOf(
                "已结束运行" to "${report.records.size} 次",
                "运行时长" to formatDuration(report.totalDurationMillis),
                "完成圈数" to "${report.totalRounds} 圈",
            ).forEach { (label, value) ->
                Column(Modifier.weight(if (label == "运行时长") 1.3f else 1f)) {
                    Text(label, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Text(value, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                }
            }
        }
    }
}

@Composable
private fun TaskReport(report: WorkReport) {
    ReportSection("任务分类") {
        ReportTableRow("任务", listOf("运行次数", "运行时长", "完成圈数"), heading = true)
        report.categories.forEach { task ->
            ReportTableRow(task.name, listOf(task.count.toString(), formatDuration(task.duration), task.rounds.toString()))
        }
    }
}

@Composable
private fun ReportTableRow(label: String, values: List<String>, heading: Boolean = false) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        val style = if (heading) MaterialTheme.typography.labelMedium else MaterialTheme.typography.bodySmall
        Text(label, Modifier.weight(1.35f), style = style)
        values.forEachIndexed { index, value ->
            Text(value, Modifier.weight(if (index == 1) 1.35f else 1f), style = style, textAlign = TextAlign.End)
        }
    }
}

private val resourceOrder = listOf("木炭", "玉钢", "冷却材", "砥石", "委托符", "加速符", "小判", "小判箱")
private val swordOrder = listOf("短刀", "胁差", "打刀", "太刀", "大太刀", "枪", "薙刀", "剑")

@Composable
private fun ResourceReport(report: WorkReport) {
    ReportSection("资源收获") {
        val names = report.resources.keys.sortedBy { resourceOrder.indexOf(it).takeIf { n -> n >= 0 } ?: Int.MAX_VALUE }
        if (names.isEmpty()) EmptyReport("暂无资源收获")
        // 每组最多三列资源，窄屏也能直接对照各任务来源。
        names.chunked(3).forEach { columns ->
            ReportTableRow("来源", columns, heading = true)
            ReportTableRow("合计", columns.map { report.resources.getValue(it).toString() })
            report.categories.filter { task -> columns.any { it in task.resources } }.forEach { task ->
                ReportTableRow(task.name, columns.map { task.resources[it]?.toString() ?: "—" })
            }
        }
    }
}

@Composable
private fun SwordReport(drops: Map<String, Int>) {
    ReportSection("刀剑掉落（×${drops.values.sum()}）") {
        val groups = drops.entries.groupBy { it.key.substringBefore(' ') }
        groups.keys.sortedBy { swordOrder.indexOf(it).takeIf { n -> n >= 0 } ?: Int.MAX_VALUE }.forEach { type ->
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(type, style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Text(groups.getValue(type).joinToString("，") { "${it.key.substringAfter(' ')} ×${it.value}" },
                    style = MaterialTheme.typography.bodyMedium)
            }
        }
    }
}

@Composable
private fun LogisticsReport(report: WorkReport) {
    ReportSection("后勤记录") {
        if (report.logistics.isEmpty() && report.naibanSummary == null) EmptyReport("暂无后勤记录")
        report.logistics.forEach { (name, count) ->
            Text("$name ×$count", style = MaterialTheme.typography.bodyMedium)
            if (name == "派遣远征" && report.dispatchMaps.isNotEmpty()) {
                Text(report.dispatchMaps.entries.joinToString("    ") { "${it.key} ×${it.value}" },
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        report.naibanSummary?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
    }
}

@Composable
private fun EmptyReport(message: String) {
    Text(message, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
}
