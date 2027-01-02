using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MFAAvalonia.Models;

namespace MFAAvalonia.Services;

/// <summary>把日志事件流聚合为运行记录列表</summary>
public static class WorkRecordBuilder
{
    // 仅用于数据采集或不需要统计的辅助任务不属于玩家的实际工作内容，不生成工作记录。
    private static readonly HashSet<string> IgnoredTaskNames = ["刀帐自动识别", "习合", "习合搓糖", "唤醒本丸"];

    // 任务定义行：名称=[地下城] 入口=[Underground]（队列启动时批量打印，不代表任务开始）
    private static readonly Regex TaskDefRegex = new(
        @"名称=\[([^\]]+)\]\s+入口=\[([^\]]+)\](?:\s+实际活动=\[([^\]]+)\])?", RegexOptions.Compiled);

    private static readonly Regex CurrentActivityRegex = new(
        @"\[当前活动识别\]\s+任务=\[([^\]]+)\]\s+实际活动=\[([^\]]+)\]", RegexOptions.Compiled);

    // 只读取实例标记后紧邻的本丸标识，旧日志没有该字段。
    private static readonly Regex HonmaruRegex = new(
        @"\[inst=[^\]]+\]\[honmaru=([^\]]+)\]", RegexOptions.Compiled);

    // 以监控日志中的任务开始时间作为真正的任务执行起点。
    private static readonly Regex StartTaskRegex = new(
        @"开始任务[：:]\s*(.+?)\s*$", RegexOptions.Compiled);

    // 只有队列项整体完成才收尾，同一项的多轮「开始任务」仍归入同一记录。
    private static readonly Regex FinishedTaskRegex = new(
        @"任务(完成|失败)[：:]\s*(.+?)\s*$", RegexOptions.Compiled);

    // 队列结束：停止前状态：SUCCEEDED（可能连续多条，取最后一条为准）
    private static readonly Regex StopStatusRegex = new(
        @"停止前状态：([A-Z_]+)", RegexOptions.Compiled);

    // 词表行：[地下城] 出阵 / [后勤] 派遣远征 部队3已派遣至 4-3
    // 内容行开头可能有 [cfg=Default][src=Monitor] 等上下文块和 [Record][Special] 记录标记，先跳过后再捕获 [前缀] 行为词。
    // 前缀排除 = 与空白，避免 [cfg=Default] 等上下文块被误捕获为前缀。
    private static readonly Regex WordRegex = new(
        @"^(?:\[[a-zA-Z]+\s*=[^\]]*\]\s*)*(?:\[Record\]\s*)?(?:(?<special>\[Special\])\s*)?\[(?<prefix>[^\]\s=]+)\]\s+(?<action>\S+)(?:\s+(?<detail>.*))?$", RegexOptions.Compiled);

    // 只采集当前刷新剪影文案中的非目标刀剑。
    private static readonly Regex SkippedSilhouetteRegex = new(
        @"\[战术强化\]\s+当前剪影[：:]\s*(?<name>[^，,\r\n]+)[，,]\s*得分\s*.*非目标刀剑[，,]\s*刷新剪影\s*$",
        RegexOptions.Compiled);

    /// <summary>状态码 → 中文（NOT_STARTED 语义见 Build 中按是否执行过区分）</summary>
    public static readonly Dictionary<string, string> StatusMap = new()
    {
        ["SUCCEEDED"] = "成功",
        ["STOPPED"] = "手动停止",
        ["FAILED"] = "失败",
        ["NOT_STARTED"] = "未开始",
    };

    /// <summary>把事件流聚合为运行记录列表</summary>
    public static List<WorkRecord> Build(IEnumerable<LogEntry> entries)
    {
        var entryList = FillMissingInstanceIds(entries.ToList());
        var records = new List<WorkRecord>();
        // 按配置来源分组后各自流式解析。业务词条只要带有同一 cfg=，即可归入对应任务。
        // 无 cfg= 的行归入空组，保持旧日志的单配置行为。
        var configKeys = entryList
            .Select(GetGroupKey)
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // 部分旧版日志没有配置上下文。只有一个配置来源时，可以安全地把无来源行并入该配置。
        if (configKeys.Count == 1)
        {
            var configKey = configKeys[0]!;
            var singleConfigEntries = entryList
                .Where(entry => string.IsNullOrWhiteSpace(GetGroupKey(entry))
                    || string.Equals(GetGroupKey(entry), configKey, StringComparison.Ordinal))
                .OrderBy(entry => entry.Timestamp)
                .ToList();
            records.AddRange(BuildGroup(singleConfigEntries, configKey));
            return records;
        }

        foreach (var group in entryList.GroupBy(GetGroupKey))
            records.AddRange(BuildGroup(group, group.Key));
        return records;
    }

    /// <summary>优先使用实例 ID；旧日志没有实例 ID 时回退到资源配置名。</summary>
    private static string GetGroupKey(LogEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.InstanceId)
            ? entry.InstanceId!
            : entry.ConfigSource ?? "";

    /// <summary>
    /// 为没有 inst 上下文的业务日志补全实例 ID。
    /// 仅在配置唯一对应一个实例时补全，存在多个实例的旧日志不猜测归属。
    /// </summary>
    private static List<LogEntry> FillMissingInstanceIds(IReadOnlyList<LogEntry> entries)
    {
        // 只有配置在整个输入中唯一对应一个实例时才补全；并发日志不能按最近一行推断来源。
        var uniqueInstances = entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.ConfigSource)
                && !string.IsNullOrWhiteSpace(entry.InstanceId))
            .GroupBy(entry => entry.ConfigSource!, StringComparer.Ordinal)
            .Select(group => (Config: group.Key, Instances: group.Select(entry => entry.InstanceId!)
                .Distinct(StringComparer.Ordinal).ToList()))
            .Where(group => group.Instances.Count == 1)
            .ToDictionary(group => group.Config, group => group.Instances[0], StringComparer.Ordinal);
        var result = new List<LogEntry>(entries.Count);
        foreach (var entry in entries.OrderBy(entry => entry.Timestamp))
        {
            result.Add(string.IsNullOrWhiteSpace(entry.InstanceId)
                && !string.IsNullOrWhiteSpace(entry.ConfigSource)
                && uniqueInstances.TryGetValue(entry.ConfigSource, out var instanceId)
                    ? entry with { InstanceId = instanceId }
                    : entry);
        }

        return result;
    }

    /// <summary>单配置事件流的聚合主体。</summary>
    private static List<WorkRecord> BuildGroup(IEnumerable<LogEntry> entries, string configName)
    {
        var records = new List<WorkRecord>();
        var pending = new Queue<(string Name, string Entry)>(); // 已定义待执行的任务
        WorkRecord? current = null;
        var lastTime = DateTime.MinValue;
        // 短时间重复过滤：按记录与词条内容分别保存最近一次时间，避免交错日志互相覆盖
        var lastSeen = new Dictionary<(WorkRecord Record, string Key), DateTime>();
        // 小判箱重复过滤需要判断词条是否连续出现，因此额外保存记录内最后一条已接受内容
        var lastAcceptedKey = new Dictionary<WorkRecord, string>();
        // 行军误命中过滤：记录内最近一次返回本丸时间（见 MarchMisclickFilterSeconds）
        var lastReturnHomeTime = new Dictionary<WorkRecord, DateTime>();

        foreach (var entry in entries)
        {
            if (entry.Timestamp is null)
                continue;
            lastTime = entry.Timestamp.Value;

            const string marker = "[WorkFailure] ";
            var markerIndex = entry.Content.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex >= 0)
            {
                try
                {
                    var payload = entry.Content[(markerIndex + marker.Length)..];
                    if (current != null && System.Text.Json.JsonSerializer.Deserialize<string[]>(payload)
                        is [string name, string reason] && name == current.TaskName)
                        current.FailureReason = reason.ReplaceLineEndings(" ").Trim();
                }
                catch (System.Text.Json.JsonException)
                {
                    // 日志截断时仍按后续结束状态收尾。
                }
                continue;
            }

            var finished = FinishedTaskRegex.Match(entry.Content);
            if (finished.Success && current != null && finished.Groups[2].Value == current.TaskName)
            {
                current.EndTime = entry.Timestamp.Value;
                current.Status = current.HasInterrupt ? "中断" : finished.Groups[1].Value == "失败" ? "失败" : "成功";
                current = null;
                continue;
            }

            var resolvedActivity = CurrentActivityRegex.Match(entry.Content);
            if (resolvedActivity.Success)
            {
                if (current != null && current.TaskName == resolvedActivity.Groups[1].Value)
                    current.Entry = resolvedActivity.Groups[2].Value;
                continue;
            }

            // 1. 任务定义行：入待执行队列（批量打印，任务实际开始看「开始任务」行）
            var def = TaskDefRegex.Match(entry.Content);
            if (def.Success)
            {
                pending.Enqueue((def.Groups[1].Value, def.Groups[3].Success ? def.Groups[3].Value : def.Groups[2].Value));
                continue;
            }

            // 2. 任务轮次开始：开新记录（同名任务连跑多轮只算一条）
            var start = StartTaskRegex.Match(entry.Content);
            if (start.Success)
            {
                var name = start.Groups[1].Value;
                var owner = HonmaruRegex.Match(entry.Content);
                var honmaruId = owner.Success ? owner.Groups[1].Value : null;
                if (current != null && (current.TaskName != name || current.HonmaruId != honmaruId))
                {
                    // 任务切换：上一条收尾
                    if (current.EndTime == default)
                        current.EndTime = entry.Timestamp.Value;
                    // 新任务开始说明上一任务已正常完成；队列整体停止状态只会在最后统一输出。
                    current.Status = current.HasInterrupt ? "中断" : "成功";
                    current = null;
                }

                // 刀帐自动识别属于页面数据采集；忽略其后续日志，避免生成独立记录或污染上一项业务记录。
                if (IgnoredTaskNames.Contains(name))
                {
                    current = null;
                    continue;
                }

                if (current == null)
                {
                    // 从待执行队列取该任务的入口（按任务名匹配，未匹配则入口留空）
                    var entryName = "";
                    var keep = new Queue<(string Name, string Entry)>();
                    while (pending.Count > 0)
                    {
                        var p = pending.Dequeue();
                        if (p.Name == name && entryName == "")
                            entryName = p.Entry;
                        else
                            keep.Enqueue(p);
                    }
                    while (keep.Count > 0)
                        pending.Enqueue(keep.Dequeue());

                    current = new WorkRecord
                    {
                        TaskName = name,
                        ConfigName = configName,
                        HonmaruId = honmaruId,
                        Entry = entryName,
                        RunStartTime = entry.Timestamp.Value,
                        StartTime = entry.Timestamp.Value,
                        HasStarted = true,
                    };
                    records.Add(current);
                }
                // 同名任务新一轮：继续当前记录
                continue;
            }

            // 3. 队列结束：当前记录收尾并定状态（中断事件覆盖状态）
            var stop = StopStatusRegex.Match(entry.Content);
            if (stop.Success)
            {
                if (current != null && current.EndTime == default)
                    current.EndTime = entry.Timestamp.Value;
                if (current != null && StatusMap.TryGetValue(stop.Groups[1].Value, out var status))
                {
                    // NOT_STARTED 出现在「执行中停止」时（下一轮未开始）：有词条记录视为手动停止
                    var mapped = status;
                    if (status == "未开始" && current.HasRun)
                        mapped = "手动停止";
                    // 从未实际执行（无词条）的记录：NOT_STARTED/STOPPED 均视为「未开始」
                    if (!current.HasRun && mapped is "未开始" or "手动停止")
                        mapped = "未开始";
                    current.Status = current.HasInterrupt ? "中断" : mapped;
                    current.IsClosedByStopStatus = true;
                }
                current = null;
                continue;
            }

            // 4. 词表行：归入当前记录（含短时间重复过滤）
            if (current != null)
            {
                var word = WordRegex.Match(entry.Content);
                var target = word.Success
                    ? FindRecordForPrefix(word.Groups["prefix"].Value, records, current)
                    : current;
                if (target != null)
                    current = Accumulate(records, target, entry.Timestamp.Value, entry.Content, entry.Level,
                        lastSeen, lastAcceptedKey, lastReturnHomeTime);
            }
        }

        // 日志未出现停止状态（进程被杀/断电）时，最后记录以最后一条事件时间收尾
        if (current != null && current.EndTime == default)
            current.EndTime = lastTime;

        // 从未开始、未产生业务数据的任务不显示，避免快速启动/回本丸等空记录污染列表
        // 回本丸是流程任务，不是需要统计的业务任务；其中的返回本丸日志应归属于上一条出阵记录。
        records.RemoveAll(r => r.TaskName == "回本丸"
            || !r.HasStarted
            || r.Status == "未开始"
            || (!r.HasRun && r.Status is not ("失败" or "进行中")));

        foreach (var record in records)
        {
            // 闪退场景无停止前状态行时中断状态兜底：有中断词条但未走到收尾逻辑的记录统一标记为中断
            if (record.HasInterrupt)
                record.Status = "中断";
        }
        return records;
    }

    /// <summary>按词条前缀寻找对应任务，支持地下城与后勤并行运行。</summary>
    private static WorkRecord? FindRecordForPrefix(string prefix, List<WorkRecord> records, WorkRecord current)
    {
        // 出阵疲劳检测由刷花流程产生，打点本身不带任务名，归属到当前正在运行的任务记录。
        if (prefix == "出阵疲劳检测")
            return current;

        string[] taskEntries = prefix switch
        {
            "远征疲劳检测" or "远征计时" or "后勤计时" or "后勤" or "本丸后勤" => ["Expedition"],
            "地下城" or "大阪挖地" => ["Underground"],
            "合战场" or "常驻作战" => ["Sortie"],
            "联队战" or "海陆联队" => ["RegimentBattle"],
            "秘宝之里" or "花牌" => ["Hanapai"],
            "百鬼迎击" => ["Hyakki"],
            "百鬼强化" => ["HyakkiEnhance"],
            "战术强化" => ["TacticalTraining"],
            "江户潜入" => ["EdoCastle"],
            _ => [],
        };

        if (taskEntries.Length > 0)
        {
            var matchingByEntry = records.LastOrDefault(record =>
                record.HasStarted
                && record.HonmaruId == current.HonmaruId
                && taskEntries.Contains(record.Entry, StringComparer.Ordinal)
                && !record.IsClosedByStopStatus
                && !record.IsClosedByDailyBoundary);
            if (matchingByEntry != null)
                return matchingByEntry;
        }

        return current;
    }

    // 刀种展示顺序（用户指定）：短刀→胁差→打刀→太刀→大太刀→枪→薙刀→剑
    public static readonly string[] SwordTypeOrder = ["短刀", "胁差", "打刀", "太刀", "大太刀", "枪", "薙刀", "剑"];

    // 短时间重复过滤窗口（秒）：识别循环连续命中同一 node 会重复输出同一词表行，窗口内只计一次
    private const double RepeatFilterSeconds = 3;

    // 撤退信息过滤窗口（秒）：同一撤退原因在返回本丸过程中可能被多个 node 重复命中，窗口内只计一次
    private const double RetreatFilterSeconds = 30;

    // 行军误命中过滤窗口（秒）：撤退确认后回本丸的加载过渡期内行军按钮残留会误命中，窗口内的行军词条不计。
    private const double MarchMisclickFilterSeconds = 10;

    /// <summary>
    /// 跨过游戏日切换后，在首个完成回合处分成下一条记录。
    /// 切换前的完成回合归入上一个游戏日，新的记录从该回合完成时开始。
    /// </summary>
    private static WorkRecord SplitAtDailyBoundary(List<WorkRecord> records, WorkRecord record, DateTime time)
    {
        if (record.IsClosedByDailyBoundary || string.CompareOrdinal(
                DailyTaskCompletionService.GetGameDay(time), DailyTaskCompletionService.GetGameDay(record.StartTime)) <= 0)
            return record;

        record.EndTime = time;
        record.Status = record.HasInterrupt ? "中断" : "成功";
        record.IsClosedByDailyBoundary = true;

        var next = new WorkRecord
        {
            TaskName = record.TaskName,
            ConfigName = record.ConfigName,
            HonmaruId = record.HonmaruId,
            Entry = record.Entry,
            RunStartTime = record.RunStartTime ?? record.StartTime,
            StartTime = time,
            HasStarted = true,
        };
        records.Add(next);
        return next;
    }

    private static WorkRecord Accumulate(List<WorkRecord> records, WorkRecord record, DateTime time, string content, string level,
        Dictionary<(WorkRecord Record, string Key), DateTime> lastSeen,
        Dictionary<WorkRecord, string> lastAcceptedKey,
        Dictionary<WorkRecord, DateTime> lastReturnHomeTime)
    {
        var skippedSilhouette = SkippedSilhouetteRegex.Match(content);
        var match = WordRegex.Match(content);
        var action = match.Success ? match.Groups["action"].Value : "";
        var filterKey = skippedSilhouette.Success
            ? $"战术强化\u001F跳过剪影\u001F{skippedSilhouette.Groups["name"].Value.Trim()}"
            : match.Success
            ? $"{match.Groups["prefix"].Value}\u001F{action}\u001F{match.Groups["detail"].Value}"
            : content;
        var filterWindow = IsRetreatAction(action) ? RetreatFilterSeconds : RepeatFilterSeconds;

        // 小判箱弹窗会持续显示数秒，识别循环会连续产生多条相同日志。
        // 只要小判箱日志在事件流中连续出现，就视为同一次掉落，不受通用 3 秒窗口限制。
        if (match.Success
            && action == "小判箱掉落"
            && lastAcceptedKey.TryGetValue(record, out var lastKey)
            && lastKey == filterKey)
            return record;

        // 按内容独立过滤：普通词条使用3秒，撤退词条使用30秒；交错的其他内容不会重置窗口
        if (lastSeen.TryGetValue((record, filterKey), out var lastTime)
            && (time - lastTime).TotalSeconds <= filterWindow)
            return record;
        lastSeen[(record, filterKey)] = time;
        lastAcceptedKey[record] = filterKey;

        if (!match.Success)
            return record;
        var prefix = match.Groups["prefix"].Value;
        var detail = match.Groups["detail"].Value;
        var isSpecial = match.Groups["special"].Success;

        if (skippedSilhouette.Success)
        {
            record.SkippedSilhouettes.Add(skippedSilhouette.Groups["name"].Value.Trim());
            return record;
        }

        // 换队长拖拽的 OCR 保护日志仅用于排查，不作为用户可见的特殊情况。
        if (prefix == "DragCaptain" && action.StartsWith("无可用位置", StringComparison.Ordinal))
            return record;

        // 列表扫描的抖动兜底提示（见 ListOcrScan.ScanAndClick）一次扫描可能连刷多条，只用于排查，不作为用户可见的特殊情况。
        if (action.StartsWith("列表持续抖动", StringComparison.Ordinal))
            return record;

        // 系统计划任务同步告警只说明调度器跳过或更新任务，不属于当前工作记录的特殊情况。
        if (prefix == "计划任务")
            return record;

        if (prefix == "中断")
        {
            record.HasInterrupt = true;
            record.SpecialEvents.Add(new SpecialEvent(time, action));
            return record;
        }

        switch (action)
        {
            case "出阵":
                record.SortieCount++;
                break;
            case "点击行军":
                // 撤退确认后回本丸的加载过渡期内，行军按钮残留会误命中；此窗口内的行军不计。
                if (lastReturnHomeTime.TryGetValue(record, out var lastHome)
                    && (time - lastHome).TotalSeconds <= MarchMisclickFilterSeconds)
                    return record;
                record.MarchCount++;
                break;
            case "返回本丸":
                record.ReturnHomeCount++;
                lastReturnHomeTime[record] = time;
                break;
            case "完成一圈":
                record.RoundCount++;
                record = SplitAtDailyBoundary(records, record, time);
                break;
            case "刷花":
                if (prefix == "后勤")
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                else
                    record.FlowerBrushCount++;
                break;
            case "资源点获取":
                foreach (var part in detail.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    // 形如 木炭x20 / 玉钢x60
                    var idx = part.LastIndexOf('x');
                    if (idx <= 0 || !int.TryParse(part[(idx + 1)..], out var amount))
                        continue;
                    var name = part[..idx];
                    record.ResourceGains[name] = record.ResourceGains.GetValueOrDefault(name) + amount;
                    record.ResourceGainCounts[name] = record.ResourceGainCounts.GetValueOrDefault(name) + 1;
                }
                break;
            case "小判箱掉落":
                record.ResourceGains["小判箱"] = record.ResourceGains.GetValueOrDefault("小判箱") + 1;
                record.ResourceGainCounts["小判箱"] = record.ResourceGainCounts.GetValueOrDefault("小判箱") + 1;
                break;
            case "刀剑掉落":
                // 附加信息形如 太刀 狮子王（多空格）
                var parts = detail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    record.SwordDrops.Add(new SwordDrop(parts[0], parts[1]));
                break;
            case "派遣远征":
                // 附加信息形如 部队3已派遣至 4-3
                record.LogisticsCounts["派遣远征"] = record.LogisticsCounts.GetValueOrDefault("派遣远征") + 1;
                if (TryParseDispatch(detail, out var unit, out var map))
                    record.LogisticsDispatches.Add(new LogisticsDispatch(time, unit, map));
                break;
            case "内番结果":
                if (prefix == "后勤" && !string.IsNullOrWhiteSpace(detail))
                {
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                    record.LogisticsNaibanResults.Add(new LogisticsNaibanResult(time, detail.Trim()));
                }
                break;
            case "内番服":
                if (prefix == "后勤" && !string.IsNullOrWhiteSpace(detail))
                {
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                    record.LogisticsNaibanOutfits.Add(new LogisticsNaibanOutfit(time, detail.Trim()));
                }
                break;
            case "未显示内番服立绘":
                // 立绘没识别到也要留痕：否则安排过内番，后勤记录里却看不到任何内番相关内容
                if (prefix == "后勤")
                {
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                    record.LogisticsNaibanOutfits.Add(new LogisticsNaibanOutfit(time, string.Empty));
                }
                break;
            case "开始修复":
                if (prefix == "后勤" && TryParseRepair(detail, out var repair))
                {
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                    record.LogisticsRepairs.Add(repair with { Time = time });
                }
                break;
            case "补充刀装":
                if (prefix == "后勤")
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                else if (!isSpecial)
                    record.SpecialEvents.Add(new SpecialEvent(time, action));
                break;
            case "修复":
                if (level == "WRN" && !isSpecial)
                {
                    var repairDetail = string.IsNullOrWhiteSpace(detail) ? action : $"{action} {detail}";
                    record.SpecialEvents.Add(new SpecialEvent(time, repairDetail));
                }
                break;
            case "遭遇检非" when prefix == "重启游戏":
                if (!isSpecial)
                    record.SpecialEvents.Add(new SpecialEvent(time, "遭遇检非违使，重启游戏"));
                break;
            default:
                if ((prefix is "远征计时" or "后勤计时")
                    && (action is "倒计时结束" or "后勤倒计时结束"))
                {
                    const string logisticsAction = "倒计时结束";
                    record.LogisticsCounts[logisticsAction] = record.LogisticsCounts.GetValueOrDefault(logisticsAction) + 1;
                }
                else if (prefix == "后勤")
                {
                    record.LogisticsCounts[action] = record.LogisticsCounts.GetValueOrDefault(action) + 1;
                }
        else if (level == "WRN" && !isSpecial)
        {
            if (prefix == "RestartGameAction" && action == "ADB")
                return record;

            // 未标记的特殊情况只收 Warning 档词条；普通 Info 词条如命中王点/刷花不展示。
            var warningDescription = string.IsNullOrWhiteSpace(detail) ? action : $"{action} {detail}";
            record.SpecialEvents.Add(new SpecialEvent(time, warningDescription));
        }
                break;
        }

        if (isSpecial)
        {
            var specialDescription = string.IsNullOrWhiteSpace(detail) ? action : $"{action} {detail}";
            record.SpecialEvents.Add(new SpecialEvent(time, specialDescription));
        }

        return record;
    }

    private static bool IsRetreatAction(string action) => action is
        "重伤撤退"
        or "刀装破坏撤退"
        or "刀装近破坏撤退"
        or "疲劳撤退"
        or "道中撤退"
        or "队长重伤撤退"
        or "命中王点";

    private static bool TryParseDispatch(string detail, out string unit, out string map)
    {
        unit = "";
        map = "";
        // 例：部队3已派遣至 4-3
        var m = Regex.Match(detail, @"^(部队\d+)已派遣至\s*(\S+)$");
        if (!m.Success)
            return false;
        unit = m.Groups[1].Value;
        map = m.Groups[2].Value;
        return true;
    }

    private static bool TryParseRepair(string detail, out LogisticsRepair repair)
    {
        repair = default!;
        var match = Regex.Match(detail, @"^(\S+)\s+((?:\d+|未识别))/((?:\d+|未识别))/((?:\d+|未识别))/((?:\d+|未识别))$");
        if (!match.Success)
            return false;

        if (!TryParseRepairCost(match.Groups[2].Value, out var wood)
            || !TryParseRepairCost(match.Groups[3].Value, out var steel)
            || !TryParseRepairCost(match.Groups[4].Value, out var coolant)
            || !TryParseRepairCost(match.Groups[5].Value, out var whetstone))
            return false;

        repair = new LogisticsRepair(
            DateTime.MinValue,
            match.Groups[1].Value,
            wood,
            steel,
            coolant,
            whetstone);
        return true;
    }

    private static bool TryParseRepairCost(string value, out int cost)
    {
        if (value == "未识别")
        {
            cost = -1;
            return true;
        }

        return int.TryParse(value, out cost);
    }
}
