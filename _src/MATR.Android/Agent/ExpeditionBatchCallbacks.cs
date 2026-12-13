using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static readonly int[][] ExpeditionBatchTeamRois =
    [
        [166, 38, 159, 31],
        [166, 152, 159, 31],
        [166, 268, 159, 31],
        [166, 383, 159, 31],
        [166, 498, 159, 31]
    ];

    private static readonly int[][] ExpeditionBatchEraTargets =
    [
        [276, 188], [469, 178], [661, 183], [891, 190], [1078, 191]
    ];

    private static readonly int[][] ExpeditionBatchRegionTargets =
    [
        [173, 365], [487, 373], [767, 370], [1098, 368]
    ];

    private static readonly int[][] ExpeditionBatchTeamTargets =
    [
        [157, 93], [276, 94], [405, 91], [522, 89], [638, 91]
    ];

    private static readonly object ExpeditionBatchGate = new();
    private static int[] ExpeditionBatchCandidates = [];
    private static int ExpeditionBatchIndex;
    private static readonly int[] ExpeditionBatchEras = new int[5];
    private static readonly int[] ExpeditionBatchRegions = new int[5];

    internal static bool RegisterExpeditionBatchCallbacks() =>
        LogisticsRegisterAction("ExpeditionBatchAction", &ExpeditionBatchAction, 0) != 0 &&
        LogisticsRegisterRecognition("ExpeditionBatchRecognition", &ExpeditionBatchRecognition, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte ExpeditionBatchRecognition(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            using var parameterDocument = ReadJson(parameters);
            var mode = parameterDocument.RootElement.TryGetProperty("mode", out var modeElement) &&
                modeElement.ValueKind == JsonValueKind.String
                ? modeElement.GetString()
                : "scan";

            return mode switch
            {
                "scan" => ScanExpeditionBatch(context),
                "pending" => HasPendingExpeditionBatch() ? (byte)1 : (byte)0,
                "map" => VerifyExpeditionBatch(context, image, true),
                "team" => VerifyExpeditionBatch(context, image, false),
                _ => 0
            };
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓远征批次] 识别失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte ExpeditionBatchAction(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var parameterDocument = ReadJson(parameters);
            var stage = parameterDocument.RootElement.TryGetProperty("stage", out var stageElement) &&
                stageElement.ValueKind == JsonValueKind.String
                ? stageElement.GetString()
                : "map";

            if (!TryGetCurrentExpeditionTeam(out var team, out var era, out var region))
                return 0;

            var controller = LogisticsGetController(LogisticsGetTasker(context));
            if (controller == 0)
                return 0;

            if (stage == "team")
            {
                ClickExpeditionTarget(controller, ExpeditionBatchTeamTargets[team - 1]);
                // 提前设置完成事件的界面文案，只有实际完成派遣才显示。
                var flowerTarget = ExpeditionBatchTeamTargets[team - 1];
                // 刷花沿用本批次队伍，并用共享 pipeline 的颜色识别确认选队结果。
                var logPatch = $$$$"""{"E_LogDispatch":{"focus":{"Node.Action.Succeeded":"[远征派遣] 部队{{{{team}}}} → {{{{era}}}}-{{{{region}}}}"}},"E_FlowerTeamSelect":{"action":{"type":"Click","param":{"target":[{{{{flowerTarget[0]}}}},{{{{flowerTarget[1]}}}},1,1]}},"next":["E_FlowerConfirmTeam{{{{team}}}}","E_OpenTeamRecordForUse"]}}""";
                if (LogisticsOverridePipeline(context, logPatch) == 0)
                    return 0;
                Console.Error.WriteLine($"[安卓远征批次] 已点击部队{team}，等待选中校验。");
            }
            else if (stage == "complete")
            {
                lock (ExpeditionBatchGate)
                    ExpeditionBatchIndex++;
                Console.Error.WriteLine($"[安卓远征批次] 部队{team}派遣完成，剩余{ExpeditionBatchCandidates.Length - ExpeditionBatchIndex}队。");
            }
            else
            {
                // 与桌面端一致，点击配置矩形的中心。
                int[][] eraSizes = [[37, 39], [50, 40], [50, 35], [50, 36], [45, 34]];
                int[][] regionSizes = [[97, 96], [84, 113], [81, 115], [67, 79]];
                var eraTarget = ExpeditionBatchEraTargets[era - 1];
                var regionTarget = ExpeditionBatchRegionTargets[region - 1];
                ClickExpeditionTarget(controller, [eraTarget[0] + eraSizes[era - 1][0] / 2, eraTarget[1] + eraSizes[era - 1][1] / 2]);
                ClickExpeditionTarget(controller, [regionTarget[0] + regionSizes[region - 1][0] / 2, regionTarget[1] + regionSizes[region - 1][1] / 2]);
            }

            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓远征批次] 操作失败：{error.Message}");
            return 0;
        }
    }

    private static byte ScanExpeditionBatch(nint context)
    {
        var tasker = LogisticsGetTasker(context);
        var controller = LogisticsGetController(tasker);
        if (controller == 0)
            return 0;

        var image = LogisticsCreateImage();
        var detail = LogisticsCreateString();
        try
        {
            if (image == 0 || detail == 0 || !LogisticsCapture(tasker, controller, image))
                return 0;

            using var plan = ReadPlan(context);
            var candidates = new List<int>();
            var eras = new int[5];
            var regions = new int[5];
            for (var team = 1; team <= 5; team++)
            {
                if (!TryGetTeamMap(plan.RootElement, team, out var era, out var region))
                    continue;
                var text = ReadOcrText(context, tasker, image, detail, ExpeditionBatchTeamRois[team - 1]);
                if (text.Contains("机", StringComparison.Ordinal) ||
                    text.Contains("队员", StringComparison.Ordinal))
                {
                    candidates.Add(team);
                    eras[team - 1] = era;
                    regions[team - 1] = region;
                }
            }

            lock (ExpeditionBatchGate)
            {
                ExpeditionBatchCandidates = candidates.ToArray();
                ExpeditionBatchIndex = 0;
                Array.Copy(eras, ExpeditionBatchEras, eras.Length);
                Array.Copy(regions, ExpeditionBatchRegions, regions.Length);
            }
            Console.Error.WriteLine(candidates.Count == 0
                ? "[安卓远征批次] 未发现可派遣队伍。"
                : $"[安卓远征批次] 待派队伍：{string.Join("、", candidates)}");
            return candidates.Count > 0 ? (byte)1 : (byte)0;
        }
        finally
        {
            if (detail != 0)
                LogisticsDestroyString(detail);
            if (image != 0)
                LogisticsDestroyImage(image);
        }
    }

    private static string ReadOcrText(nint context, nint tasker, nint image, nint detail, int[] roi)
    {
        var id = LogisticsRunRecognition(context, "OCR", $$"""{"roi":[{{roi[0]}},{{roi[1]}},{{roi[2]}},{{roi[3]}}]}""", image);
        byte hit = 0;
        if (id <= 0 || LogisticsGetRecognitionDetail(tasker, id, 0, 0, &hit, null, detail, 0, 0) == 0 || hit == 0)
            return string.Empty;

        using var result = JsonDocument.Parse(Marshal.PtrToStringUTF8(LogisticsGetString(detail)) ?? "{}");
        if (!result.RootElement.TryGetProperty("filtered", out var lines) || lines.ValueKind != JsonValueKind.Array)
            return string.Empty;
        return string.Join("", lines.EnumerateArray()
            .Where(line => line.TryGetProperty("text", out _))
            .Select(line => line.GetProperty("text").GetString() ?? string.Empty));
    }

    private static bool TryGetCurrentExpeditionTeam(out int team, out int era, out int region)
    {
        lock (ExpeditionBatchGate)
        {
            team = ExpeditionBatchIndex < ExpeditionBatchCandidates.Length
                ? ExpeditionBatchCandidates[ExpeditionBatchIndex]
                : 0;
        }
        era = 0;
        region = 0;
        if (team is < 1 or > 5)
            return false;
        era = ExpeditionBatchEras[team - 1];
        region = ExpeditionBatchRegions[team - 1];
        return era is >= 1 and <= 5 && region is >= 1 and <= 4;
    }

    private static bool HasPendingExpeditionBatch()
    {
        lock (ExpeditionBatchGate)
            return ExpeditionBatchIndex < ExpeditionBatchCandidates.Length;
    }

    // 与桌面端使用同一组地图文字及队伍选中颜色校验，队列状态不能替代画面识别。
    private static byte VerifyExpeditionBatch(nint context, nint image, bool map)
    {
        if (!TryGetCurrentExpeditionTeam(out var team, out var era, out var region))
            return 0;
        var tasker = LogisticsGetTasker(context);
        // 识别回调中的画面由框架统一处理，不能用额外截图替换，否则可能因尺寸检查提前失败。
        if (image == 0)
            return 0;
        {
            if (map)
            {
                string[] numerals = ["一", "二", "三", "四", "五"];
                return Hit("OCR", $$"""{"roi":[808,87,30,31],"only_rec":true,"expected":"{{numerals[era - 1]}}"}""") &&
                    Hit("OCR", $$"""{"roi":[1022,87,30,31],"only_rec":true,"expected":"{{numerals[region - 1]}}"}""") ? (byte)1 : (byte)0;
            }
            int[] xs = [89, 210, 332, 453, 576];
            return Hit("ColorMatch", $$"""{"roi":[{{xs[team - 1]}},109,1,1],"lower":[179,179,179],"upper":[199,199,199],"count":1,"order_by":"Score"}""") ? (byte)1 : (byte)0;
        }

        bool Hit(string type, string parameters)
        {
            var id = LogisticsRunRecognition(context, type, parameters, image);
            byte hit = 0;
            var matched = id > 0 && LogisticsGetRecognitionDetail(tasker, id, 0, 0, &hit, null, 0, 0, 0) != 0 && hit != 0;
            Console.Error.WriteLine($"[安卓远征批次] 部队{team} {(map ? "地图文字" : "队伍选中颜色")}校验：{matched}，参数：{parameters}");
            return matched;
        }
    }

    private static void ClickExpeditionTarget(nint controller, int[] target)
    {
        var action = LogisticsPostClick(controller, target[0], target[1]);
        while (action > 0)
        {
            var status = LogisticsControllerStatus(controller, action);
            if (status == MaaStatusSucceeded)
                return;
            if (status is not (1000 or 2000))
                throw new InvalidOperationException("安卓点击远征目标失败。");
            Thread.Sleep(LogisticsStopPollMs);
        }
        throw new InvalidOperationException("安卓点击远征目标未提交。");
    }

    private static JsonDocument ReadPlan(nint context)
    {
        var buffer = LogisticsCreateString();
        if (buffer == 0 || LogisticsGetNodeData(context, "MatrAndroidExpeditionPlan", buffer) == 0)
            return JsonDocument.Parse("{}");
        try
        {
            return JsonDocument.Parse(Marshal.PtrToStringUTF8(LogisticsGetString(buffer)) ?? "{}");
        }
        finally
        {
            LogisticsDestroyString(buffer);
        }
    }

    private static JsonDocument ReadJson(nint pointer)
        => ReadCallbackOptions(pointer);

    private static bool TryGetTeamMap(JsonElement plan, int team, out int era, out int region)
    {
        era = 0;
        region = 0;
        if (plan.ValueKind != JsonValueKind.Object ||
            !plan.TryGetProperty("attach", out var attach) || attach.ValueKind != JsonValueKind.Object ||
            !attach.TryGetProperty($"team{team}", out var map) || map.ValueKind != JsonValueKind.Object)
            return false;
        return map.TryGetProperty("era", out var eraBox) && eraBox.ValueKind == JsonValueKind.Array &&
            map.TryGetProperty("region", out var regionBox) && regionBox.ValueKind == JsonValueKind.Array &&
            TryMapIndex(eraBox, ExpeditionBatchEraTargets, out era) &&
            TryMapIndex(regionBox, ExpeditionBatchRegionTargets, out region);
    }

    private static bool TryMapIndex(JsonElement box, int[][] targets, out int index)
    {
        index = 0;
        if (box.GetArrayLength() != 4 || !box[0].TryGetInt32(out var x) || !box[1].TryGetInt32(out var y))
            return false;
        for (var i = 0; i < targets.Length; i++)
            if (Math.Abs(x - targets[i][0]) < 20 && Math.Abs(y - targets[i][1]) < 20)
            {
                index = i + 1;
                return true;
            }
        return false;
    }
}
