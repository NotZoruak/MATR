using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Helper;
using Avalonia;
using System.Runtime.InteropServices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>装备流程状态机（全包方案）：判断当前位 → 导航 → 刀装/马匹配置 → 循环，出口后返回</summary>
public class FormationEquipStateMachine : IMaaCustomAction
{
    public string Name { get; set; } = nameof(FormationEquipStateMachine);

    /// <summary>前一位编号 OCR 区域</summary>
    private static readonly int[] FrontRoi = [433, 10, 34, 31];

    /// <summary>后一位编号 OCR 区域</summary>
    private static readonly int[] BackRoi = [875, 10, 34, 30];

    /// <summary>下一个刀剑槽位导航按钮</summary>
    private static readonly int[] NextButton = [825, 15, 77, 22];

    /// <summary>刀装槽位点击位置（槽 1-3）</summary>
    private static readonly int[][] EquipSlotCoords =
    [
        [356, 145, 111, 44],
        [361, 245, 111, 44],
        [364, 346, 111, 44],
    ];

    /// <summary>刀装槽位是否存在的 OCR 区域（槽 1-3）</summary>
    private static readonly int[][] EquipSlotPresenceRois =
    [
        [290, 154, 24, 25],
        [290, 252, 24, 25],
        [290, 351, 24, 25],
    ];

    /// <summary>刀装区空槽位检测区域</summary>
    private static readonly int[] EquipAreaRoi = [322, 136, 57, 256];

    /// <summary>马匹区空槽位检测区域</summary>
    private static readonly int[] HorseAreaRoi = [607, 137, 55, 55];

    /// <summary>刀装列表确认 OCR 区域</summary>
    private static readonly int[] EquipListConfirmRoi = [844, 88, 83, 39];

    /// <summary>马匹槽位点击位置</summary>
    private static readonly int[] HorseSlotCoords = [648, 154, 57, 32];

    /// <summary>马匹列表确认 OCR 区域</summary>
    private static readonly int[] HorseListConfirmRoi = [855, 96, 36, 27];

    /// <summary>宝物槽位点击位置</summary>
    private static readonly int[] TreasureSlotCoords = [647, 336, 106, 56];

    /// <summary>宝物列表标题确认 OCR 区域</summary>
    private static readonly int[] TreasureListConfirmRoi = [860, 96, 49, 25];

    /// <summary>马匹与宝物列表中仅显示未装备筛选标记区域</summary>
    private static readonly int[] UnassignedFilterRoi = [1020, 97, 24, 24];

    /// <summary>宝物列表 OCR 区域</summary>
    private static readonly int[] TreasureListRoi = [950, 172, 131, 447];

    /// <summary>当前位识别的最大尝试次数（进入装备页与翻页瞬间可能读不到前后位编号）</summary>
    private const int SlotDetectAttempts = 3;

    /// <summary>装备页入口固定打开的部队位置（FC_OpenEquip 点击 1 号位装备按钮）</summary>
    private const int EntrySlot = 1;

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            var formation = FormationContext.For(context);
            if (formation.MemberSlots.Count == 0)
            {
                LoggerHelper.Error("[FormationEquipStateMachine] 无成员槽位，装备流程无法执行");
                return false;
            }

            int expectIndex = 0; // MemberSlots 下标
            bool navigated = false; // 是否已点过翻页按钮（入口页面固定为 1 号位）

            while (true)
            {
                ActionParamHelper.ThrowIfStopping(context);

                int cur = DetectCurrentSlotWithRetry(context);
                if (cur < 0)
                {
                    // 队伍只有一名成员时页面前后位栏为空，读不到编号；入口固定是 1 号位的装备按钮，
                    // 因此首次进入且首位成员就在 1 号位时按该位继续配置。
                    if (!navigated && expectIndex == 0 && formation.MemberSlots[0] == EntrySlot)
                    {
                        LoggerHelper.Warning(
                            $"[FormationEquipStateMachine] 连续 {SlotDetectAttempts} 次读不到前后位编号，按入口 {EntrySlot} 号位继续配置");
                        cur = EntrySlot;
                    }
                    else
                    {
                        // 其余情况无法确认当前位：跳过剩余装备配置，由 FC_BackFromEquip 统一返回编成页，
                        // 避免落到 on_error 后反复识别同一画面而卡死。
                        LoggerHelper.Warning(
                            $"[FormationEquipStateMachine] 连续 {SlotDetectAttempts} 次无法判断当前刀剑槽位，跳过剩余装备配置（已配置 {expectIndex} 个成员）");
                        return true;
                    }
                }

                if (cur != formation.MemberSlots[expectIndex])
                {
                    // 未到位：导航到下一个槽位继续，并等待画面切换完成
                    ClickRect(context, NextButton);
                    navigated = true;
                    WaitNavAway(context, cur);
                    continue;
                }

                // 到位：配置该位装备，并确认刀装/马匹已装上（空则重装，最多 3 轮；因刀本身无此槽位而未装上的不重装）
                if (!ConfigureCurrent(context, cur, out bool slotMissing))
                    return false;
                for (int retry = 0; !slotMissing && retry < 3 && IsEquipEmpty(context, cur); retry++)
                {
                    LoggerHelper.Info($"[FormationEquipStateMachine] 第{cur}位刀剑男士装备确认未通过，重新配置（第 {retry + 1} 轮）");
                    if (!ConfigureCurrent(context, cur, out slotMissing))
                        return false;
                }

                expectIndex++;
                if (expectIndex >= formation.MemberSlots.Count)
                {
                    // 全部成员配置完成，由 FC_BackFromEquip 统一处理返回
                    LoggerHelper.Info("[FormationEquipStateMachine] 全部成员装备配置完成");
                    return true;
                }

                // 点导航前检查出口：后位为「一」表示当前已是最后一位，由 FC_BackFromEquip 统一处理返回
                if (IsBackOne(context))
                {
                    LoggerHelper.Info("[FormationEquipStateMachine] 后位为「一」，装备流程结束");
                    return true;
                }

                // 导航到下一个刀剑槽位，并等待画面切换完成
                ClickRect(context, NextButton);
                navigated = true;
                WaitNavAway(context, cur);
            }
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[FormationEquipStateMachine] 手动停止");
            return false;
        }
        catch (Exception e)
        {
            LoggerHelper.Error($"[FormationEquipStateMachine] Error: {e.Message}");
            return false;
        }
    }

    /// <summary>推算当前页为第几位：后位编号在成员列表中的前一个（环回）</summary>
    private int DetectCurrentSlot<T>(T context) where T : IMaaContext
    {
        var formation = FormationContext.For(context);
        using var image = context.GetImage();
        if (image == null)
            return -1;

        int front = FormationContext.ChineseNumToInt(context.GetText(FrontRoi[0], FrontRoi[1], FrontRoi[2], FrontRoi[3], image));
        int back = FormationContext.ChineseNumToInt(context.GetText(BackRoi[0], BackRoi[1], BackRoi[2], BackRoi[3], image));
        LoggerHelper.Info($"[FormationEquipStateMachine] 前位={front} 后位={back}");

        int idx = formation.MemberSlots.IndexOf(back);
        if (idx < 0)
            return -1;
        return formation.MemberSlots[(idx - 1 + formation.MemberSlots.Count) % formation.MemberSlots.Count];
    }

    /// <summary>带重试的当前位识别；连续读不到前后位编号时返回 -1，由调用方跳过装备配置</summary>
    private int DetectCurrentSlotWithRetry<T>(T context) where T : IMaaContext
    {
        for (int attempt = 0; attempt < SlotDetectAttempts; attempt++)
        {
            if (attempt > 0)
                ActionParamHelper.SleepWithStopCheck(context, 400);

            int cur = DetectCurrentSlot(context);
            if (cur >= 0)
                return cur;
        }
        return -1;
    }

    /// <summary>等待导航后的画面切换：OCR 前后位推算的当前位与导航前不同即视为切换完成（最多 3 秒，超时继续）</summary>
    private void WaitNavAway<T>(T context, int prevSlot) where T : IMaaContext
    {
        for (int i = 0; i < 10; i++)
        {
            ActionParamHelper.ThrowIfStopping(context);
            int cur = DetectCurrentSlot(context);
            if (cur >= 0 && cur != prevSlot)
            {
                LoggerHelper.Info($"[FormationEquipStateMachine] 导航完成：槽位 {prevSlot} → {cur}");
                return;
            }
            ActionParamHelper.SleepWithStopCheck(context, 300);
        }
        // 这是可恢复的识别等待超时，下一轮循环仍会重新确认当前槽位；不作为用户可见的特殊情况。
        LoggerHelper.Info("[FormationEquipStateMachine] 等待导航切换超时，继续流程");
    }

    /// <summary>OCR 后位编号是否为「一」</summary>
    private bool IsBackOne<T>(T context) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return false;
        string text = context.GetText(BackRoi[0], BackRoi[1], BackRoi[2], BackRoi[3], image);
        return text?.Trim() == "一";
    }

    /// <summary>检查当前位装备是否为空：刀装区 [322,136,57,256] 匹配 装备为空.png；马匹非「无」时马匹区 [607,137,55,55] 也匹配</summary>
    private bool IsEquipEmpty<T>(T context, int pos) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return true;

        if (MatchEquipEmpty(context, image, EquipAreaRoi))
            return true;
        if (FormationContext.For(context).Horses[pos - 1] != "无" && MatchEquipEmpty(context, image, HorseAreaRoi))
            return true;
        return false;
    }

    /// <summary>指定区域匹配 装备为空.png 模板</summary>
    private bool MatchEquipEmpty<T>(T context, IMaaImageBuffer image, int[] roi) where T : IMaaContext
    {
        var taskModel = new MaaNode
        {
            Name = "FormationEquipEmptyCheck",
            Recognition = "TemplateMatch",
#if MATR_ANDROID_AGENT
            Template = "templates/Common/equipment/装备为空.png",
            Threshold = 0.9,
            Roi = new List<int>(roi),
#else
            Template = ["templates/Common/equipment/装备为空.png"],
            Roi = new List<int>(roi),
            Threshold = new List<double> { 0.9 },
#endif
            GreenMask = true,
        };
        using var detail = context.RunRecognition(taskModel, image);
        return detail?.IsHit() == true;
    }

    /// <summary>配置当前位的刀装（0-3 槽）与马匹（非「无」）；slotMissing=true 表示存在无法完成的项（槽位不存在或目标不存在），调用方据此跳过重装</summary>
    private bool ConfigureCurrent<T>(T context, int pos, out bool slotMissing) where T : IMaaContext
    {
        var formation = FormationContext.For(context);
        slotMissing = false;
        bool configuredEquipment = false;
        formation.CurrentSlot = pos;
        LoggerHelper.Info($"[FormationEquipStateMachine] 配置第{pos}位刀剑男士的装备");

        // 刀装：按切分数量配置 0-3 个槽位
        var equipList = FormationContext.SplitEquip(formation.Equips[pos - 1]);
        for (int slot = 0; slot < equipList.Count && slot < 3; slot++)
        {
            if (!IsTextAt(context, EquipSlotPresenceRois[slot], "兵"))
            {
                slotMissing = true;
                LoggerHelper.Info($"[FormationEquipStateMachine] 第{pos}位刀剑男士没有第{slot + 1}个刀装槽，停止后续刀装配置");
                break;
            }

            if (!ClickEquipSlot(context, slot))
            {
                // 刀装列表持续未展开时由任务卡死监控处理
                slotMissing = true;
                break;
            }
            if (!FormationEquipSelectAction.SelectEquip(context, pos, slot + 1))
            {
                // 目标刀装不存在（列表已到底）：停止配置后续槽位，继续马匹流程
                slotMissing = true;
                LoggerHelper.Error($"[FormationEquipStateMachine] 第{pos}位刀剑男士的刀装槽{slot + 1} 未找到目标刀装，停止后续刀装配置");
                break;
            }
            configuredEquipment = true;
        }

        // 马匹：非「无」时配置
        if (!string.IsNullOrEmpty(formation.Horses[pos - 1]) && formation.Horses[pos - 1] != "无")
        {
            if (!ClickHorseSlot(context))
            {
                // 马匹列表打不开：跳过马匹配置，继续下一成员，避免流程卡死
                slotMissing = true;
                LoggerHelper.Error($"[FormationEquipStateMachine] 第{pos}位刀剑男士的马匹列表未确认，跳过马匹配置");
            }
            else if (!EnsureUnassignedFilter(context))
            {
                slotMissing = true;
                LoggerHelper.Error($"[FormationEquipStateMachine] 第{pos}位刀剑男士的马匹未装备筛选状态未能切换，跳过马匹配置");
            }
            else if (!FormationHorseSelectAction.SelectHorse(context, pos))
            {
                // 目标马匹不存在（列表已到底）：跳过马匹配置，继续下一成员，避免流程卡死
                slotMissing = true;
                LoggerHelper.Error($"[FormationEquipStateMachine] 第{pos}位刀剑男士未找到目标马匹「{formation.Horses[pos - 1]}」，跳过马匹配置");
            }
            else
            {
                configuredEquipment = true;
            }
        }

        // 宝物：马匹完成后，打开宝物页并确保只显示未装备宝物，再选择目标宝物
        if (!string.IsNullOrEmpty(formation.Treasures[pos - 1]))
        {
            if (!ClickTreasureSlot(context) || !EnsureUnassignedFilter(context)
                || !SelectTreasure(context, pos))
            {
                slotMissing = true;
                LoggerHelper.Error($"[FormationEquipStateMachine] 第{pos}位刀剑男士的宝物配置失败");
            }
            else
            {
                configuredEquipment = true;
            }
        }

        if (configuredEquipment)
            ActionParamHelper.SleepWithStopCheck(context, 500);

        return true;
    }

    /// <summary>持续点击指定刀装槽位，直到 OCR 确认刀装列表打开。</summary>
    private bool ClickEquipSlot<T>(T context, int index) where T : IMaaContext
    {
        var coords = EquipSlotCoords[index];
        while (true)
        {
            ActionParamHelper.ThrowIfStopping(context);
            ClickRect(context, coords, "FormationEquipStateMachine.OpenEquipList");

            if (IsTextAt(context, EquipListConfirmRoi, "刀装"))
            {
                ActionParamHelper.SleepWithStopCheck(context, 500);
                return true;
            }
        }
    }

    /// <summary>持续点击马匹槽位，直到 OCR 确认马匹列表打开。</summary>
    private bool ClickHorseSlot<T>(T context) where T : IMaaContext
    {
        while (true)
        {
            ActionParamHelper.ThrowIfStopping(context);
            ClickRect(context, HorseSlotCoords, "FormationEquipStateMachine.OpenHorseList");

            if (IsTextAt(context, HorseListConfirmRoi, "马"))
            {
                ActionParamHelper.SleepWithStopCheck(context, 500);
                return true;
            }
        }
    }

    /// <summary>持续点击宝物槽位，直到 OCR 确认宝物列表打开。</summary>
    private bool ClickTreasureSlot<T>(T context) where T : IMaaContext
    {
        while (true)
        {
            ActionParamHelper.ThrowIfStopping(context);
            ClickRect(context, TreasureSlotCoords, "FormationEquipStateMachine.OpenTreasureList");

            if (IsOnlyRecTextAt(context, TreasureListConfirmRoi, "宝物"))
            {
                ActionParamHelper.SleepWithStopCheck(context, 500);
                return true;
            }
        }
    }

    /// <summary>反复检查并点击筛选标记，直到马匹或宝物列表启用仅显示未装备筛选。</summary>
    private bool EnsureUnassignedFilter<T>(T context) where T : IMaaContext
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            ActionParamHelper.ThrowIfStopping(context);
            if (!IsSolidColor(context, UnassignedFilterRoi, [255, 255, 252]))
                return true;

            ClickRect(context, UnassignedFilterRoi);
            ActionParamHelper.SleepWithStopCheck(context, 500);
        }

        LoggerHelper.Error("[FormationEquipStateMachine] 马匹或宝物未装备筛选状态未能切换");
        return false;
    }

    /// <summary>在宝物列表中 OCR 查找目标并点击确定。</summary>
    private bool SelectTreasure<T>(T context, int pos) where T : IMaaContext
    {
        var target = FormationContext.For(context).Treasures[pos - 1];
        return ListOcrScan.ScanAndClick(
            context,
            target,
            TreasureListRoi,
            ListOcrScan.EquipScroll,
            (_, box) => ListOcrScan.ClickTargetAndConfirm(context, box, "FormationTreasureSelect"),
            "FormationTreasureSelect");
    }

    /// <summary>检查 ROI 内所有像素是否都等于指定 RGB 颜色。</summary>
    private static bool IsSolidColor<T>(T context, int[] roi, byte[] color) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image is not MaaImageBuffer imageBuffer || color.Length < 3)
            return false;

        using var bitmap = imageBuffer.ToBitmap();
        if (bitmap == null || roi.Length < 4 || roi[2] <= 0 || roi[3] <= 0
            || roi[0] < 0 || roi[1] < 0
            || roi[0] + roi[2] > bitmap.PixelSize.Width
            || roi[1] + roi[3] > bitmap.PixelSize.Height)
            return false;

        var pixelBytes = new byte[roi[2] * roi[3] * 4];
        var handle = GCHandle.Alloc(pixelBytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(
                new PixelRect(roi[0], roi[1], roi[2], roi[3]),
                handle.AddrOfPinnedObject(),
                pixelBytes.Length,
                roi[2] * 4);
        }
        finally
        {
            handle.Free();
        }

        for (var index = 0; index < pixelBytes.Length; index += 4)
        {
            if (pixelBytes[index + 2] != color[0]
                || pixelBytes[index + 1] != color[1]
                || pixelBytes[index] != color[2])
                return false;
        }
        return true;
    }

    /// <summary>指定区域 OCR 是否包含目标文本</summary>
    private bool IsTextAt<T>(T context, int[] roi, string expected) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return false;
        string text = context.GetText(roi[0], roi[1], roi[2], roi[3], image);
        return text?.Contains(expected, StringComparison.Ordinal) == true;
    }

    /// <summary>使用 MaaFramework 的 only_rec OCR 检查指定区域是否识别到目标文本。</summary>
    private static bool IsOnlyRecTextAt<T>(T context, int[] roi, string expected) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return false;

        var taskModel = new MaaNode
        {
            Name = "FormationTreasurePageConfirm",
            Recognition = "OCR",
            Expected = [expected],
            OnlyRec = true,
            Roi = new List<int>(roi),
        };
        using var detail = context.RunRecognition(taskModel, image);
        return detail?.IsHit() == true;
    }

    /// <summary>计算区域中心并点击</summary>
    private static void ClickRect<T>(T context, int[] coords, string? loopDetectionName = null) where T : IMaaContext
    {
        int cx = coords[0] + coords[2] / 2;
        int cy = coords[1] + coords[3] / 2;
        context.ClickWithProgress(cx, cy);
#if !MATR_ANDROID_AGENT
        if (loopDetectionName != null)
            ActionParamHelper.ResolveOwnerProcessor(context)?.RecordCustomActionClick(loopDetectionName, cx, cy);
#endif
    }
}
