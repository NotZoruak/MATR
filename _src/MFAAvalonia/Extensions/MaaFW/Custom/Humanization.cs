using MaaFramework.Binding;
using MFAAvalonia.Helper;
using System;
using System.Linq;
using System.Threading;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 拟人化操作层，模仿 OAS 的防检测拟人化：
/// 点击前随机延迟、坐标高斯化、真实按压时长、按压中微动、压力抖动。
/// MaaFramework 原生 Click 只做区域内高斯取点，节奏仍是固定延迟；
/// 本层把 Pipeline 的 Click 节点在运行时转换成 HumanClickAction，
/// 并接管 C# 侧 ClickWithProgress / SwipeWithProgress 的点击。
/// 全局选项「拟人化」可关闭，关闭后完全回到原生行为。
/// </summary>
public static class Humanization
{
    public const string OptionName = "拟人化";

    /// <summary>全局选项「拟人化」是否开启；选项缺失（旧资源）时默认开启。</summary>
    public static bool IsEnabled
    {
        get
        {
            var option = MaaProcessor.Interface?.GlobalSelectOptions?
                .FirstOrDefault(o => o.Name == OptionName);
            if (option == null)
                return true;
            if (option.SelectedCases != null)
                return option.SelectedCases.Contains("Yes");
            // switch 选项 cases 顺序为 Yes / No，未保存过时 Index 可能为空，按默认开启处理
            return option.Index == null || option.Index == 0;
        }
    }

    /// <summary>
    /// 点击前随机延迟：主体为 80~450ms 的右偏分布（真人反应时间），
    /// 约 3% 概率出现 600~1200ms 的长停顿（走神/看画面）。
    /// 上限刻意压在 1.2s 内，避免识别后画面已变化仍点旧位置。
    /// </summary>
    public static int NextPreClickDelayMs()
    {
        if (Random.Shared.NextDouble() < 0.03)
            return Random.Shared.Next(600, 1201);
        // 两个均匀分布取平均得到三角分布，再右偏拉长尾部
        var t = (Random.Shared.NextDouble() + Random.Shared.NextDouble()) / 2.0;
        return 80 + (int)(Math.Pow(t, 1.4) * 370);
    }

    /// <summary>按压时长：60~180ms，与 OAS 的 100~200ms 同量级，略快以免拖慢日常。</summary>
    public static int NextPressMs() => Random.Shared.Next(60, 181);

    /// <summary>
    /// 压力抖动。MaaFramework pressure 默认 1、实际范围由控制器决定；
    /// 本仓库 SmoothTouchMove 已使用 100，故在 30~90 内抖动是安全的。
    /// </summary>
    public static int NextPressure() => Random.Shared.Next(30, 91);

    /// <summary>在矩形内按高斯分布取点，越靠近中心概率越高，与 MaaFramework 原生 Click 一致。</summary>
    public static (int X, int Y) GaussianPoint(int x, int y, int width, int height)
    {
        return (GaussianAxis(x, width), GaussianAxis(y, height));
    }

    private static int GaussianAxis(int start, int length)
    {
        if (length <= 2)
            return start + length / 2;
        // Box-Muller 标准正态，标准差取 length/6，截断到矩形内
        var u1 = 1.0 - Random.Shared.NextDouble();
        var u2 = Random.Shared.NextDouble();
        var normal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        var offset = length / 2.0 + normal * (length / 6.0);
        return start + Math.Clamp((int)Math.Round(offset), 0, length - 1);
    }

    /// <summary>
    /// 在矩形区域内执行一次拟人化点击：
    /// 随机延迟 → 高斯落点 → TouchDown（压力抖动）→ 按压中微动 1~2px → TouchUp。
    /// </summary>
    public static void HumanClick<T>(T context, int x, int y, int width, int height) where T : IMaaContext
    {
        ActionParamHelper.SleepWithStopCheck(context, NextPreClickDelayMs());
        var (clickX, clickY) = GaussianPoint(x, y, width, height);
        var pressMs = NextPressMs();
        var pressure = NextPressure();

        context.TouchDownWithProgress(0, clickX, clickY, pressure);
        try
        {
            // 微动：按压中段手指自然漂移 1~2px，落点仍钳制在目标矩形内，
            // 避免在列表类界面被识别成滑动。
            var microDelay = pressMs / 2;
            Thread.Sleep(microDelay);
            var driftX = Math.Clamp(clickX + Random.Shared.Next(-2, 3), x, x + Math.Max(0, width - 1));
            var driftY = Math.Clamp(clickY + Random.Shared.Next(-2, 3), y, y + Math.Max(0, height - 1));
            if (driftX != clickX || driftY != clickY)
                context.TouchMoveWithProgress(0, driftX, driftY, NextPressure());
            Thread.Sleep(Math.Max(0, pressMs - microDelay));
        }
        finally
        {
            // 无论停止还是异常都必须抬起触点，避免模拟器残留按下状态
            try
            {
                context.TouchUpWithProgress(0);
            }
            catch (Exception ex)
            {
                LoggerHelper.Warning($"[拟人化] TouchUp 失败：{ex.Message}");
            }
        }
    }

    /// <summary>滑动时长抖动：±25%，下限 80ms。</summary>
    public static int JitterSwipeDuration(int duration)
    {
        var factor = 0.8 + Random.Shared.NextDouble() * 0.45;
        return Math.Max(80, (int)(duration * factor));
    }
}
