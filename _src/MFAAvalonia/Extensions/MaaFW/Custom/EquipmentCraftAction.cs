using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 直接补充刀装的跨节点计数。装备尝试超过上限说明库存已空，转去制作；
/// 制作最多尝试 2 次，超限停止任务防死循环。补充完成或制作成功后重置。
/// </summary>
public static class EquipmentSupplyState
{
    public const int MaxEquipAttempts = 8;
    public const int MaxCraftAttempts = 2;

    private static readonly object Lock = new();
    private static int _equipAttempts;
    private static int _craftAttempts;

    /// <summary>记一次装备尝试，返回是否已超上限（库存疑似已空）。</summary>
    public static bool RecordEquipAttempt()
    {
        lock (Lock)
        {
            _equipAttempts++;
            return _equipAttempts > MaxEquipAttempts;
        }
    }

    /// <summary>记一次制作尝试，返回是否已超上限。</summary>
    public static bool RecordCraftAttempt()
    {
        lock (Lock)
        {
            _craftAttempts++;
            return _craftAttempts > MaxCraftAttempts;
        }
    }

    public static void ResetEquipAttempts()
    {
        lock (Lock)
            _equipAttempts = 0;
    }

    public static void ResetAll()
    {
        lock (Lock)
        {
            _equipAttempts = 0;
            _craftAttempts = 0;
        }
    }
}

/// <summary>
/// 直接补充计数动作：部队选择页仍有缺刀装时每轮记一次，
/// 超过上限返回失败，pipeline 经 on_error 转入刀装制作链。
/// 参数 mode=reset 时重置全部计数（补充完成时用）。
/// </summary>
public sealed class DirectSupplyCountAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(DirectSupplyCountAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        var param = ActionParamHelper.Parse(args.ActionParam);
        if (string.Equals((string?)param["mode"], "reset", StringComparison.Ordinal))
        {
            EquipmentSupplyState.ResetAll();
            return true;
        }

        if (EquipmentSupplyState.RecordEquipAttempt())
        {
            var message = "[刀装补充] 自动装备多次仍缺刀装，库存疑似已空，转去刀装制作";
            LoggerHelper.Info(message);
            ActionParamHelper.ResolveOwnerProcessor(context)?.AddLog(message);
            return false;
        }
        return true;
    }
}

/// <summary>
/// 刀装制作动作。在刀装制作资源投入页执行：
/// 先 OCR 顶栏四种资源，任一低于工具页「刀装制作」设定的下限则失败；
/// 逐种材料点数字区、用数字键盘逐位输入配方（工具页自填）；
/// 输完 OCR 复核四种材料数字与配方一致才点制作按钮，不一致失败不制作；
/// 按设置点「十连制作」或「刀装制作」。制作尝试最多 2 次。
/// 坐标按 1280×720 截图估算，未经实机验证。
/// </summary>
public sealed class EquipmentCraftAction : IMaaCustomAction
{
    private static readonly string[] MaterialNames = ["木炭", "玉钢", "冷却材", "砥石"];
    // 材料数字区行中心 y（数字区 x685-905）
    private static readonly int[] MaterialRowY = [227, 347, 467, 587];
    private const int MaterialDigitX = 795;
    // 顶栏资源数字中心 x，y 约 25
    private static readonly int[] TopResourceX = [400, 560, 720, 870];
    // 数字键盘：列中心 x、行中心 y（1-9 九宫格 + 初始化/0/上限行）
    private static readonly int[] KeypadColX = [517, 640, 763];
    private static readonly int[] KeypadRowY = [280, 360, 440, 515];
    private const int KeypadConfirmX = 640;
    private const int KeypadConfirmY = 605;
    private const int CraftButtonX = 1035;
    private const int TenPullButtonX = 1185;
    private const int CraftButtonY = 620;

    public string Name { get; set; } = nameof(EquipmentCraftAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            if (EquipmentSupplyState.RecordCraftAttempt())
            {
                Log(context, "[刀装制作] 制作尝试已达上限，停止补充");
                return false;
            }

            var recipe = new[]
            {
                Math.Clamp(ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftCharcoal, 50), 10, 999),
                Math.Clamp(ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftSteel, 50), 10, 999),
                Math.Clamp(ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftCoolant, 50), 10, 999),
                Math.Clamp(ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftWhetstone, 50), 10, 999),
            };
            var tenPull = ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftTenPull, true);
            var floor = ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftResourceFloor, 10000);

            // 资源下限检查：OCR 顶栏四种资源，识别不到按不通过处理，避免盲目消耗
            for (var i = 0; i < 4; i++)
            {
                var owned = ReadNumber(context, [TopResourceX[i] - 65, 8, 130, 36]);
                if (!owned.HasValue || owned.Value < floor)
                {
                    Log(context, $"[刀装制作] {MaterialNames[i]} 现有 {(owned.HasValue ? owned.Value.ToString() : "未识别")}，低于下限 {floor}，不制作");
                    return false;
                }
            }

            // 逐种材料输入配方
            for (var i = 0; i < 4; i++)
            {
                context.ClickWithProgress(MaterialDigitX, MaterialRowY[i]);
                ActionParamHelper.SleepWithStopCheck(context, 600);
                foreach (var digit in recipe[i].ToString("D3"))
                {
                    var (x, y) = DigitKey(digit - '0');
                    context.ClickWithProgress(x, y);
                    ActionParamHelper.SleepWithStopCheck(context, 250);
                }
                context.ClickWithProgress(KeypadConfirmX, KeypadConfirmY);
                ActionParamHelper.SleepWithStopCheck(context, 600);
            }

            // OCR 复核四种材料数字与配方一致（整行读不到时逐位读三格数字）
            for (var i = 0; i < 4; i++)
            {
                var shown = ReadNumber(context, [685, MaterialRowY[i] - 45, 220, 90]);
                if (shown != recipe[i] && !VerifyDigits(context, MaterialRowY[i], recipe[i]))
                {
                    Log(context, $"[刀装制作] {MaterialNames[i]} 输入复核不一致：界面 {(shown.HasValue ? shown.Value.ToString() : "未识别")}，配方 {recipe[i]}，不制作");
                    return false;
                }
            }

            context.ClickWithProgress(tenPull ? TenPullButtonX : CraftButtonX, CraftButtonY);
            ActionParamHelper.SleepWithStopCheck(context, 1500);
            EquipmentSupplyState.ResetEquipAttempts();
            Log(context, $"[刀装制作] 已按配方 {string.Join("/", recipe)} {(tenPull ? "十连制作" : "制作")}刀装");
            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[刀装制作] 手动停止");
            return false;
        }
        catch (Exception ex)
        {
            LoggerHelper.Error($"[刀装制作] 失败：{ex.Message}");
            return false;
        }
    }

    private static (int X, int Y) DigitKey(int digit)
    {
        if (digit == 0)
            return (KeypadColX[1], KeypadRowY[3]);
        var index = digit - 1;
        return (KeypadColX[index % 3], KeypadRowY[index / 3]);
    }


    // 逐位复核：三格数字分别 OCR，与配方三位数逐位比对
    private static bool VerifyDigits<T>(T context, int rowY, int recipe) where T : IMaaContext
    {
        var expected = recipe.ToString("D3");
        int[] cellX = [688, 763, 838];
        for (var d = 0; d < 3; d++)
        {
            var shown = ReadNumber(context, [cellX[d], rowY - 45, 72, 90]);
            if (shown != expected[d] - '0')
                return false;
        }
        return true;
    }

    private static int? ReadNumber<T>(T context, int[] roi) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return null;
        var node = new MaaNode
        {
            Name = "EquipmentCraftOcr",
            Recognition = "OCR",
            OnlyRec = true,
            Roi = new List<int>(roi),
        };
        var detail = context.RunRecognition(node, image);
        if (string.IsNullOrWhiteSpace(detail?.Detail))
            return null;
        var text = JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail)?.Best?.Text;
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var digits = new string(text.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : null;
    }

    private static void Log<T>(T context, string message) where T : IMaaContext
    {
        LoggerHelper.Info(message);
        ActionParamHelper.ResolveOwnerProcessor(context)?.AddLog(message);
    }
}
