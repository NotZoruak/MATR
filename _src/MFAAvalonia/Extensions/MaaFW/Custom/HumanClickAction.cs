using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Helper;
using Newtonsoft.Json.Linq;
using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 拟人化点击动作。Pipeline 中的 Click 节点在任务提交前被
/// HumanizationPipeline 运行时转换成此动作，原始 target 通过
/// custom_action_param 传入；target 缺省时使用识别命中框，
/// 与原生 Click 的 target=true 语义一致。
/// </summary>
public class HumanClickAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(HumanClickAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            var json = ActionParamHelper.Parse(args.ActionParam);
            if (!TryResolveRect(json["target"], args, out var x, out var y, out var width, out var height))
            {
                LoggerHelper.Warning($"[拟人化] 节点 {args.NodeName} 无法解析点击区域，跳过点击");
                return false;
            }

            Humanization.HumanClick(context, x, y, width, height);
            return true;
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception ex)
        {
            LoggerHelper.Error($"[拟人化] 节点 {args.NodeName} 点击失败：{ex.Message}");
            return false;
        }
    }

    private static bool TryResolveRect(
        JToken? target, in RunArgs args, out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;
        if (target is JArray array)
        {
            if (array.Count == 4)
            {
                x = array[0].Value<int>();
                y = array[1].Value<int>();
                width = array[2].Value<int>();
                height = array[3].Value<int>();
                return width > 0 && height > 0;
            }
            if (array.Count == 2)
            {
                x = array[0].Value<int>();
                y = array[1].Value<int>();
                width = height = 1;
                return true;
            }
            return false;
        }

        // target 缺省或为 true：使用识别命中框，与原生 Click 一致
        var hitBox = args.RecognitionDetail?.HitBox;
        if (hitBox == null || hitBox.Width <= 0 || hitBox.Height <= 0)
            return false;
        x = hitBox.X;
        y = hitBox.Y;
        width = hitBox.Width;
        height = hitBox.Height;
        return true;
    }
}
