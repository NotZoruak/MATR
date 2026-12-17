using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 阵形选择兜底动作。「选择阵形」选「不启用」时使用：先等游戏自动选择阵形，
/// 等待后若仍停留在阵形选择界面（敌方队形不明时游戏会等手动选择），
/// 主动点击默认阵形继续，避免卡死在阵形选择界面。
/// 参数：wait_ms 等待毫秒数（默认 4000），target 点击坐标 [x, y]（默认逆行阵），
/// repeat 点击次数（默认 2，每次点击前都会重新确认仍在阵形选择界面）。
/// </summary>
public sealed class FormationFallbackAction : IMaaCustomAction
{
    private static readonly int[] FormationTitleRoi = [570, 1, 139, 45];

    public string Name { get; set; } = nameof(FormationFallbackAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            var param = ActionParamHelper.Parse(args.ActionParam);
            var waitMs = param.Value<int?>("wait_ms") ?? 4000;
            var repeat = Math.Clamp(param.Value<int?>("repeat") ?? 2, 1, 3);
            var (targetX, targetY) = ParseTarget(param["target"] as JArray);

            // 先给游戏自动选择阵形留出时间，敌队形可判定时它会自行推进
            ActionParamHelper.SleepWithStopCheck(context, waitMs);

            var clicked = 0;
            for (var i = 0; i < repeat; i++)
            {
                if (!IsStillFormationSelect(context))
                    break;
                context.ClickWithProgress(targetX, targetY);
                clicked++;
                if (i + 1 < repeat)
                    ActionParamHelper.SleepWithStopCheck(context, 500);
            }

            if (clicked > 0)
            {
                var message = $"[阵形兜底] 等待 {waitMs}ms 后仍在阵形选择界面（敌方队形可能为不明），已点击默认阵形继续";
                LoggerHelper.Info(message);
                ActionParamHelper.ResolveOwnerProcessor(context)?.AddLog(message);
            }
            else
            {
                LoggerHelper.Info("[阵形兜底] 游戏自动选择阵形已推进，无需兜底点击");
            }
            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[阵形兜底] 手动停止");
            return false;
        }
        catch (Exception ex)
        {
            LoggerHelper.Error($"[阵形兜底] 失败：{ex.Message}");
            return false;
        }
    }

    private static (int X, int Y) ParseTarget(JArray? target)
    {
        if (target is { Count: >= 2 })
        {
            var x = target[0].Value<int>();
            var y = target[1].Value<int>();
            // target 为 [x, y, w, h] 区域时取中心
            if (target.Count >= 4)
            {
                x += target[2].Value<int>() / 2;
                y += target[3].Value<int>() / 2;
            }
            return (x, y);
        }
        return (1017, 421);
    }

    private static bool IsStillFormationSelect<T>(T context) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return false;

        var task = new MaaNode
        {
            Name = "FormationFallbackTitleCheck",
            Recognition = "TemplateMatch",
            Template = ["Common/阵形选择.png"],
            Roi = new List<int>(FormationTitleRoi),
            Threshold = new List<double> { 0.97 },
            GreenMask = true,
        };
        var detail = context.RunRecognition(task, image);
        var query = detail?.Detail == null
            ? null
            : JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
        return query?.Best?.Box is { Count: >= 4 };
    }
}
