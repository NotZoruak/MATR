package com.aliothmoon.maafw.ui.honmaru

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.aliothmoon.maafw.runner.RunLogKind
import com.aliothmoon.maafw.runner.RunLogTaskEdge
import com.aliothmoon.maafw.runner.RunSessionLogStore
import com.aliothmoon.maafw.runner.RunSessionRecord
import com.aliothmoon.maafw.runner.groupRunLog
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.collect
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId
import java.util.Locale

data class WorkRecord(
    val taskName: String,
    val startedAt: Long,
    val endedAt: Long?,
    val status: WorkRecordStatus,
    val sortieCount: Int,
    val roundCount: Int,
    val resources: Map<String, Int>,
    val swordDrops: Map<String, Int>,
    val logistics: Map<String, Int>,
    val specialEvents: List<String>,
    val dispatchMaps: List<String> = emptyList(),
    val naibanResults: List<String> = emptyList(),
) {
    val gameDay: LocalDate get() = gameDayOf(startedAt)
    val durationMillis: Long get() = ((endedAt ?: startedAt) - startedAt).coerceAtLeast(0L)
}

enum class WorkRecordStatus { Succeeded, Failed, Interrupted }

data class TaskSummary(
    val name: String,
    val count: Int,
    val duration: Long,
    val rounds: Int,
    val resources: Map<String, Int>,
)

data class WorkReport(
    val categories: List<TaskSummary> = emptyList(),
    val dispatchMaps: Map<String, Int> = emptyMap(),
    val records: List<WorkRecord> = emptyList(),
    val totalDurationMillis: Long = 0,
    val totalRounds: Int = 0,
    val resources: Map<String, Int> = emptyMap(),
    val swordDrops: Map<String, Int> = emptyMap(),
    val logistics: Map<String, Int> = emptyMap(),
    val naibanSummary: String? = null,
)

data class WorkRecordsUiState(
    val loading: Boolean = true,
    val records: List<WorkRecord> = emptyList(),
    val selectedDay: LocalDate = gameDayOf(System.currentTimeMillis()),
    val selectedMonth: YearMonth = YearMonth.from(gameDayOf(System.currentTimeMillis())),
    val monthMode: Boolean = false,
    val report: WorkReport = WorkReport(),
) {
    val activeDays: Set<LocalDate> by lazy { records.map { it.gameDay }.toSet() }
}

class WorkRecordsViewModel(private val store: RunSessionLogStore) : ViewModel() {

    private val _uiState = MutableStateFlow(WorkRecordsUiState())
    val uiState: StateFlow<WorkRecordsUiState> = _uiState.asStateFlow()

    init {
        viewModelScope.launch(Dispatchers.IO) {
            store.reportChanges.collect {
                val records = store.list().flatMap { file ->
                    store.read(file.fileName).let(::buildRecords)
                }.sortedByDescending { it.startedAt }
                _uiState.update { old ->
                    val day = old.selectedDay
                    old.copy(
                        loading = false,
                        records = records,
                        selectedMonth = YearMonth.from(day),
                        report = createReport(records, day, old.monthMode, old.selectedMonth),
                    )
                }
            }
        }
    }

    fun selectToday() = selectDay(gameDayOf(System.currentTimeMillis()))

    fun selectDay(day: LocalDate) {
        _uiState.update { it.copy(selectedDay = day, selectedMonth = YearMonth.from(day), monthMode = false, report = createReport(it.records, day, false, YearMonth.from(day))) }
    }

    fun toggleMonthMode() {
        _uiState.update { it.copy(monthMode = !it.monthMode, report = createReport(it.records, it.selectedDay, !it.monthMode, it.selectedMonth)) }
    }

    fun moveMonth(delta: Long) {
        _uiState.update { it.forMonth(it.selectedMonth.plusMonths(delta)) }
    }

    fun selectMonth(month: YearMonth) {
        _uiState.update { it.forMonth(month) }
    }

    private fun WorkRecordsUiState.forMonth(month: YearMonth): WorkRecordsUiState {
        val day = month.atDay(minOf(selectedDay.dayOfMonth, month.lengthOfMonth()))
        return copy(selectedMonth = month, selectedDay = day, report = createReport(records, day, monthMode, month))
    }

    private fun buildRecords(lines: List<RunSessionRecord>): List<WorkRecord> {
        val finished = lines.filterIsInstance<RunSessionRecord.Footer>().lastOrNull()
        val taskLines = lines.filterIsInstance<RunSessionRecord.Line>()
        return groupRunLog(taskLines).mapNotNull { group ->
            val startLine = group.start ?: return@mapNotNull null
            val start = startLine.task?.takeIf { it.edge == RunLogTaskEdge.Start } ?: return@mapNotNull null
            val end = group.end
            // 手动停止不写任务结束行，只有最后一个任务可以使用会话结束时间。
            val endedAt = end?.atMillis ?: finished?.endedAt?.takeIf {
                group.lines.lastOrNull() === taskLines.lastOrNull() || startLine === taskLines.lastOrNull()
            } ?: return@mapNotNull null
            val status = when (end?.task?.edge) {
                RunLogTaskEdge.Succeeded -> WorkRecordStatus.Succeeded
                RunLogTaskEdge.Failed -> WorkRecordStatus.Failed
                else -> WorkRecordStatus.Interrupted
            }
            val body = buildList {
                addAll(group.lines)
                if (end != null && end.task?.edge == RunLogTaskEdge.Failed) add(end)
            }
            val resources = linkedMapOf<String, Int>()
            val swordDrops = linkedMapOf<String, Int>()
            val logistics = linkedMapOf<String, Int>()
            val dispatchMaps = mutableListOf<String>()
            val specials = mutableListOf<String>()
            val naibanResults = mutableListOf<String>()
            var sortie = 0
            var rounds = 0
            val seen = HashMap<String, Long>()
            body.forEach { line ->
                // 统一界面与文件日志格式，让同一份内番报告共用去重规则。
                val text = line.text.trim().replaceFirst(NAIBAN_PREFIX, "[后勤] 内番结果 ")
                if (text.isEmpty()) return@forEach
                val previous = seen[text]
                if (previous != null && line.atMillis - previous <= 3_000) return@forEach
                seen[text] = line.atMillis
                val drop = ANDROID_DROP.matchEntire(text)
                if (drop != null) {
                    swordDrops.merge("${drop.groupValues[1]} ${drop.groupValues[2]}", 1, Int::plus)
                    return@forEach
                }
                val match = WORD_PATTERN.matchEntire(text) ?: run {
                    if (line.kind == RunLogKind.Warning || line.kind == RunLogKind.Error) specials += text
                    return@forEach
                }
                val action = match.groupValues[2]
                val detail = match.groupValues.getOrNull(3).orEmpty()
                when {
                    match.groupValues[1] == "后勤" && action == "内番结果" && detail.isNotBlank() ->
                        naibanResults += detail
                    action == "出阵" -> sortie++
                    action == "完成一圈" || action.startsWith("完成一圈（") -> rounds++
                    action == "资源点获取" -> parseAmounts(detail, resources)
                    action == "小判箱掉落" -> resources.merge("小判箱", 1, Int::plus)
                    action == "刀剑掉落" -> parseSwordDrop(detail, swordDrops)
                    action == "派遣远征" || match.groupValues[1] == "远征派遣" -> {
                        logistics.merge("派遣远征", 1, Int::plus)
                        DISPATCH_MAP.find(detail)?.value?.let { dispatchMaps += it }
                    }
                    match.groupValues[1] == "后勤" && action == "开始修复" ->
                        logistics.merge("修刀", 1, Int::plus)
                    line.kind == RunLogKind.Warning || line.kind == RunLogKind.Error -> specials += text
                }
            }
            WorkRecord(
                taskName = start.name,
                startedAt = startLine.atMillis,
                endedAt = endedAt,
                status = status,
                sortieCount = sortie,
                roundCount = rounds,
                resources = resources,
                swordDrops = swordDrops,
                logistics = logistics,
                specialEvents = specials,
                dispatchMaps = dispatchMaps,
                naibanResults = naibanResults,
            )
        }
    }

    private fun createReport(records: List<WorkRecord>, day: LocalDate, monthMode: Boolean, month: YearMonth): WorkReport {
        val selected = if (monthMode) records.filter { YearMonth.from(it.gameDay) == month } else records.filter { it.gameDay == day }
        val categories = selected.groupBy { it.taskName }.map { (name, runs) ->
            TaskSummary(name, runs.size, runs.sumOf { it.durationMillis }, runs.sumOf { it.roundCount },
                runs.flatMap { it.resources.entries }.groupingBy { it.key }.fold(0) { acc, item -> acc + item.value })
        }
        return WorkReport(
            categories = categories,
            dispatchMaps = selected.flatMap { it.dispatchMaps }.groupingBy { it }.eachCount().toSortedMap(),
            records = selected,
            naibanSummary = formatNaibanResults(selected.filter { it.endedAt != null }.flatMap { it.naibanResults }),
            totalDurationMillis = selected.sumOf { it.durationMillis },
            totalRounds = selected.sumOf { it.roundCount },
            resources = selected.flatMap { it.resources.entries }.groupingBy { it.key }.fold(0) { acc, item -> acc + item.value },
            swordDrops = selected.flatMap { it.swordDrops.entries }.groupingBy { it.key }.fold(0) { acc, item -> acc + item.value },
            logistics = selected.flatMap { it.logistics.entries }.groupingBy { it.key }.fold(0) { acc, item -> acc + item.value },
        )
    }

    private companion object {
        val ANDROID_DROP = Regex("""获得\s+([^\s「]+)「([^」]+)」""")
        val DISPATCH_MAP = Regex("""\d+-\d+""")
        val NAIBAN_PREFIX = Regex("""^\[内番结果]\s*""")
        val GROWTH = listOf("侦察", "生存", "打击", "防御", "机动", "冲力")
            .associateWith { Regex(it + """\+[1-9]\d*""") }

        fun formatNaibanResults(results: List<String>): String? {
            if (results.isEmpty()) return null
            // 每个正增长标记计一次，增长后达到上限也计入。
            val growth = GROWTH.mapNotNull { (attribute, pattern) ->
                val count = results.sumOf { pattern.findAll(it).count() }
                if (count > 0) "$attribute+$count" else null
            }
            return "内番结果：" + growth.joinToString(" ").ifEmpty { "无增长" }
        }

        val WORD_PATTERN = Regex("^\\[(.+?)]\\s*(\\S+)(?:\\s+(.+))?$")
        val AMOUNT_PATTERN = Regex("([^x×\\s]+)[x×]([0-9]+)")
        val ZONE: ZoneId = ZoneId.of("Asia/Shanghai")

        fun gameDayOf(millis: Long): LocalDate {
            val dateTime = Instant.ofEpochMilli(millis).atZone(ZONE)
            return if (dateTime.hour < 5) dateTime.toLocalDate().minusDays(1) else dateTime.toLocalDate()
        }

        fun parseAmounts(detail: String, target: MutableMap<String, Int>) {
            AMOUNT_PATTERN.findAll(detail).forEach { match ->
                target.merge(match.groupValues[1], match.groupValues[2].toInt(), Int::plus)
            }
        }

        fun parseSwordDrop(detail: String, target: MutableMap<String, Int>) {
            val parts = detail.trim().split(Regex("\\s+"), limit = 2)
            if (parts.size == 2) target.merge("${parts[0]} ${parts[1]}", 1, Int::plus)
        }
    }
}

internal fun formatDuration(millis: Long): String {
    val seconds = millis / 1000
    return String.format(Locale.ROOT, "%02d:%02d:%02d", seconds / 3600, seconds / 60 % 60, seconds % 60)
}

private fun gameDayOf(millis: Long): LocalDate =
    Instant.ofEpochMilli(millis).atZone(ZoneId.of("Asia/Shanghai")).let { if (it.hour < 5) it.toLocalDate().minusDays(1) else it.toLocalDate() }
