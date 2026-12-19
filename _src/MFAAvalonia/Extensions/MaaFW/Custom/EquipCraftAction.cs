using System;
using System.Globalization;
using System.Linq;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MaaFramework.Binding.Interop.Native;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Decision = MFAAvalonia.Extensions.MaaFW.EquipCraftRun.Decision;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>从命中帧读取库存及收藏配方，只更新本任务的条件和开关。点击全部由流水线执行。</summary>
public sealed class EquipCraftAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(EquipCraftAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        ActionParamHelper.ThrowIfStopping(context);
        var run = MaaProcessor.ResolveByTasker(context.Tasker)?.ActiveEquipCraft;
        if (run == null)
            return false;

        var param = ActionParamHelper.Parse(args.ActionParam);
        var step = (string?)param["step"];
        if (step == "prepare")
            return run.Prepare();

        var patch = step switch
        {
            "inventory" => Inventory(run, ReadNumbers(args.RecognitionDetail?.Detail).SingleOrDefault()),
            "recipe" => Recipe(ReadNumbers(args.RecognitionDetail?.Detail)),
            null when args.NodeName == "EquipCraft" => Begin(run, param, MaaUtility.MaaVersion()),
            _ => Stop("刀装制作配置无效")
        };
        return context.OverridePipeline(patch.ToString(Formatting.None));
    }

    // 只取 And 第一层的 OCR，排除页面标题等嵌套识别结果。
    internal static string[] ReadNumbers(string? detail) =>
        JArray.Parse(detail ?? "[]").Where(item => (string?)item["algorithm"] == "OCR")
            .Select(item => (string?)item["detail"]?["best"]?["text"] ?? "").ToArray();

    internal static JObject Begin(EquipCraftRun run, JObject param, string version)
    {
        var core = version.TrimStart('v').Split('-', '+')[0];
        if (!Version.TryParse(core, out var runtime) || runtime < new Version(6, 1, 0))
            return Stop("自动制作刀装需要 MaaFramework 6.1.0-rc.1 或更高版本");

        var decision = run.Begin(param);
        if (decision == Decision.Invalid)
            return Stop("刀装制作配置无效");
        if (decision == Decision.Limit)
            return Stop("刀装制作次数已达上限");

        var patch = new JObject
        {
            ["EQC_Stop"] = Enabled(false),
            ["EQC_Prepare"] = Enabled(false),
            ["EQC_Success"] = Enabled(false)
        };
        for (var i = 1; i <= 5; ++i)
        {
            patch[$"EQC_Row{i}"] = Enabled(run.Row == i);
            patch[$"EQC_Empty{i}"] = Enabled(run.Row == i);
        }
        foreach (var name in new[] { "EQC_Charcoal", "EQC_Steel", "EQC_Coolant", "EQC_Stone" })
        {
            patch[name] = Ocr("condition", $"$1 > {run.Minimum}");
            patch[name + "Low"] = Ocr("condition", $"$1 <= {run.Minimum}");
        }
        return patch;
    }

    internal static JObject Inventory(EquipCraftRun run, string? inventory)
    {
        var decision = run.Observe(inventory);
        return decision switch
        {
            Decision.Success => new JObject { ["EQC_Success"] = Enabled(true) },
            Decision.Full => Stop("刀装位已满"),
            Decision.Insufficient => Stop("刀装位不足十连"),
            Decision.Single or Decision.Ten => new JObject
            {
                ["EQC_SameInventory"] = Ocr("expected", $"^{inventory}$"),
                ["EQC_Different"] = Ocr("expected", $"^(?!{inventory}$)[0-9]+/[0-9]+$"),
                ["EQC_Single"] = Enabled(decision == Decision.Single),
                ["EQC_Ten"] = Enabled(decision == Decision.Ten)
            },
            _ => Stop("所持刀装数量异常")
        };
    }

    internal static JObject Recipe(string[] values)
    {
        if (values.Length != 4)
            return Stop("无法识别刀装收藏配方");
        var patch = new JObject { ["EQC_Prepare"] = Enabled(true) };
        for (var i = 0; i < values.Length; ++i)
        {
            if (!EquipCraftRun.ReadNumber(values[i], out var amount) || amount is < 1 or > 999)
                return Stop("无法识别刀装收藏配方");
            var digits = amount.ToString("D3", CultureInfo.InvariantCulture);
            patch[$"EQC_Amount{i + 1}"] = Ocr("expected", $"^{digits}$");
        }
        return patch;
    }

    private static JObject Enabled(bool enabled) => new() { ["enabled"] = enabled };

    private static JObject Ocr(string key, string value) => new()
    {
        ["recognition"] = new JObject
        {
            ["type"] = "OCR",
            ["param"] = new JObject { [key] = value }
        }
    };

    private static JObject Stop(string reason) => new()
    {
        ["EQC_Stop"] = new JObject
        {
            ["enabled"] = true,
            ["action"] = JObject.FromObject(new
            {
                type = "Custom",
                custom_action = "CompleteCurrentTaskAction",
                custom_action_param = new { reason }
            })
        }
    };
}
