using Avalonia;
using Avalonia.Media.Imaging;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

#if !MATR_ANDROID_AGENT
using MFAAvalonia.Configuration;
using MFAAvalonia.Services;
using NewMixImageBuffer = MaaFramework.Binding.Buffers.IMaaImageBuffer;
#else
using NewMixImageBuffer = MaaFramework.Binding.MaaImageBuffer;
#endif

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>扫描习合目标列表，按乱舞锚点读取刀名和等级，并选择符合条件的刀剑。</summary>
public sealed class NewMixTargetSelectionAction : IMaaCustomAction
{
    private static readonly int[] MarkerSearchRoi = [500, 120, 180, 570];
    private static readonly int[] TargetScroll = [802, 634, 802, 128];
    private static readonly int[] BottomPanelRoi = [80, 624, 1170, 66];
    private const int MaxScrolls = 20;
    private const int ScanTimeoutMs = 20000;
    private const int ScanIntervalMs = 200;
    private const int LevelOcrAttempts = 3;
    private const int FullRowHeight = 95;
    private const int LevelOffsetY = 10;
    private const int NameOffsetY = 53;
    private const int SelectOffsetY = 37;
    private const byte UnlockedLower = 41;
    private const byte UnlockedUpper = 45;
    private const byte LockedR = 212;
    private const byte LockedG = 173;
    private const byte LockedB = 31;
    private const byte ColorTolerance = 2;

    public string Name { get; set; } = nameof(NewMixTargetSelectionAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var parameters = ActionParamHelper.Parse(args.ActionParam);
            var onlyAllowed = (bool?)parameters["only_allowed"] ?? false;
            var includeLocked = onlyAllowed && (bool?)parameters["include_locked"] == true;
            var allowList = ResolveAllowList(context, onlyAllowed);
            var seenSword = false;
            string? previousPageSignature = null;

            for (var scrollCount = 0; scrollCount <= MaxScrolls; scrollCount++)
            {
                ActionParamHelper.ThrowIfStopping(context);
                var page = ReadPageUntilConfirmed(context, onlyAllowed, includeLocked, allowList);
                if (page.Rows.Count > 0)
                    seenSword = true;

                LoggerHelper.Info($"[新习合] 当前页识别到 {page.Rows.Count} 把刀剑，滚动到底={page.IsAtBottom}，许可名单限制={onlyAllowed}，包含名单外上锁刀剑={includeLocked}");
                var plan = NewMixTargetSelectionDecision.Decide(page.Rows);
                if (plan.Outcome is NewMixTargetSelectionOutcome.Locked or NewMixTargetSelectionOutcome.Normal)
                {
                    NewMixTargetSelectionState.Current = plan;
                    var row = page.Rows[plan.Position - 1];
                    context.ClickWithProgress(1216, row.RowTop + SelectOffsetY);
                    LoggerHelper.Info($"[新习合] 选择第 {plan.Position} 行「{row.Name ?? "未读取刀名"}」，点击 ({1216},{row.RowTop + SelectOffsetY})");
                    return true;
                }

                if (page.Rows.Count == 0)
                {
                    var outcome = seenSword ? NewMixTargetSelectionOutcome.Completed : NewMixTargetSelectionOutcome.NoSword;
                    NewMixTargetSelectionState.Current = new(outcome, 0);
                    LoggerHelper.Info($"[新习合] 当前页没有可识别刀剑，结果={outcome}");
                    return true;
                }

                if (page.IsAtBottom || page.Signature == previousPageSignature)
                {
                    NewMixTargetSelectionState.Current = new(NewMixTargetSelectionOutcome.Completed, 0);
                    LoggerHelper.Info("[新习合] 已确认习合目标列表到底，当前页没有符合条件的刀剑");
                    return true;
                }

                if (scrollCount == MaxScrolls)
                {
                    NewMixTargetSelectionState.Current = new(NewMixTargetSelectionOutcome.Unreadable, 0);
                    LoggerHelper.Warning("[新习合] 习合目标列表滚动次数超过上限，停止选择");
                    return false;
                }

                previousPageSignature = page.Signature;
                LoggerHelper.Info($"[新习合] 当前页没有符合条件的刀剑，执行 L 形上滑 ({scrollCount + 1}/{MaxScrolls})");
                ListOcrScan.ScrollUp(context, TargetScroll);
                ActionParamHelper.SleepWithStopCheck(context, ListOcrScan.ScrollSettleMilliseconds);
            }

            NewMixTargetSelectionState.Current = new(NewMixTargetSelectionOutcome.Unreadable, 0);
            return false;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[新习合] 手动停止目标扫描");
            return false;
        }
        catch (Exception e)
        {
            NewMixTargetSelectionState.Current = new(NewMixTargetSelectionOutcome.Unreadable, 0);
            LoggerHelper.Error($"[新习合] 目标扫描异常：{e.Message}");
            return false;
        }
    }

    private static IReadOnlyCollection<string> ResolveAllowList<T>(T context, bool onlyAllowed) where T : IMaaContext
    {
        if (!onlyAllowed)
            return [];

#if MATR_ANDROID_AGENT
        LoggerHelper.Warning("[新习合] 当前运行环境未提供习合许可名单，跳过许可名单模式");
        return [];
#else
        var configuration = ActionParamHelper.ResolveOwnerProcessor(context)?.InstanceConfiguration
            ?? ConfigurationManager.CurrentInstance;
        return SwordAllowListService.GetOrInitialize(configuration);
#endif
    }

    private static PageScan ReadPageUntilConfirmed<T>(T context, bool onlyAllowed, bool includeLocked, IReadOnlyCollection<string> allowList)
        where T : IMaaContext
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            ActionParamHelper.ThrowIfStopping(context);
            try
            {
                var page = ReadPage(context, onlyAllowed, includeLocked, allowList);
                if (page.Rows.Count > 0 || page.IsAtBottom)
                    return page;

                throw new InvalidOperationException("当前页未识别到完整刀剑行，且尚未确认列表到底");
            }
            catch (InvalidOperationException e)
            {
                var remaining = ScanTimeoutMs - timer.ElapsedMilliseconds;
                if (remaining <= 0)
                    throw new TimeoutException($"习合目标扫描超过 20 秒：{e.Message}", e);

                LoggerHelper.Warning($"[新习合] {e.Message}，重新扫描");
                ActionParamHelper.SleepWithStopCheck(context, (int)Math.Min(ScanIntervalMs, remaining));
            }
        }
    }

    private static PageScan ReadPage<T>(T context, bool onlyAllowed, bool includeLocked, IReadOnlyCollection<string> allowList)
        where T : IMaaContext
    {
        using var image = context.GetImage();
        using var bitmap = image?.ToBitmap();
        if (image == null || bitmap == null)
            throw new InvalidOperationException("无法获取习合目标列表截图");

        var query = ListOcrScan.OcrAll(context, image, MarkerSearchRoi);
        var anchors = query?.All
            .Where(item => item.Text?.Contains("乱舞", StringComparison.Ordinal) == true)
            .Where(item => item.Box is { Count: >= 4 })
            .OrderBy(item => item.Box![1])
            .ToList() ?? [];

        var rows = new List<NewMixTargetSlot>();
        int? lastAnchorY = null;
        foreach (var anchor in anchors)
        {
            var box = anchor.Box!;
            if (box[0] < MarkerSearchRoi[0] || box[0] > MarkerSearchRoi[0] + MarkerSearchRoi[2]
                || box[1] < MarkerSearchRoi[1] || box[1] >= MarkerSearchRoi[1] + MarkerSearchRoi[3])
                continue;

            var rowTop = box[1] - 20;
            if (rowTop < 120 || rowTop + FullRowHeight > bitmap.PixelSize.Height)
                continue;
            if (lastAnchorY.HasValue && box[1] - lastAnchorY.Value < 20)
                continue;
            lastAnchorY = box[1];

            var markerRoi = new[] { 88, rowTop, 8, 9 };
            var isLocked = ContainsColor(bitmap, markerRoi, LockedR, LockedG, LockedB, ColorTolerance);
            var isUnlocked = ContainsGray(bitmap, markerRoi, UnlockedLower, UnlockedUpper);
            if ((isLocked ? 1 : 0) + (isUnlocked ? 1 : 0) != 1)
                throw new InvalidOperationException($"第 {rows.Count + 1} 行锁定状态无法确认：上锁={isLocked}，未上锁={isUnlocked}");

            int? level = null;
            if (!isLocked)
            {
                level = TryReadLevel(query, box[1]);
                if (!level.HasValue)
                    level = TryReadLevel(context, image, rowTop + LevelOffsetY);
                if (!level.HasValue)
                    throw new InvalidOperationException($"第 {rows.Count + 1} 行乱舞等级无法识别");
            }

            string? swordName = null;
            var isAllowed = true;
            if (onlyAllowed && !(includeLocked && isLocked))
            {
                swordName = ReadSwordName(context, image, rowTop + NameOffsetY);
                isAllowed = SwordNameMatcher.FindMatchedName(swordName, allowList) != null;
            }

            var row = new NewMixTargetSlot(true, isLocked, level, swordName, isAllowed, rowTop);
            rows.Add(row);
            LoggerHelper.Info($"[新习合] 行={rows.Count}，刀名={swordName ?? "未读取"}，上锁={isLocked}，乱舞={level}，许可={isAllowed}");
        }

        var hasBottomEmptyPanel = HasBottomEmptyPanel(bitmap);
        // OCR 暂时没有读到乱舞时，不能仅凭滚动条把加载中的页面判定为到底。
        // 有完整行时才使用滚动条；没有行时只接受底部大块纯色作为到底依据。
        var isAtBottom = anchors.Count > 0
            ? IsScrollBarAtBottom(bitmap) || hasBottomEmptyPanel
            : hasBottomEmptyPanel;
        var signature = string.Join("|", rows.Select(row => $"{row.RowTop}:{row.Name}:{row.Level}:{row.IsLocked}:{row.IsAllowed}"));
        return new PageScan(rows, isAtBottom, signature);
    }

    private static int? TryReadLevel(MaaExtensions.RecognitionQuery? query, int markerY)
    {
        var result = query?.All?
            .Where(item => item.Box is { Count: >= 4 } && !string.IsNullOrWhiteSpace(item.Text))
            .Where(item => Math.Abs(item.Box![1] - markerY) <= 12)
            .OrderBy(item => Math.Abs(item.Box![1] - markerY))
            .Select(item => Regex.Match(item.Text!, @"(?<!\d)[0-7](?!\d)"))
            .FirstOrDefault(match => match.Success);

        return result is { Success: true } && int.TryParse(result.Value, out var level)
            ? level
            : null;
    }

    private static int? TryReadLevel<T>(T context, NewMixImageBuffer image, int y) where T : IMaaContext
    {
        var roi = new[] { 604, y, 68, 38 };
        for (var attempt = 0; attempt < LevelOcrAttempts; attempt++)
        {
            ActionParamHelper.ThrowIfStopping(context);
            var text = ReadOnlyRecText(context, image, roi);
            var match = Regex.Match(text ?? string.Empty, "\\d+");
            if (!match.Success)
            {
                text = context.GetText(roi[0], roi[1], roi[2], roi[3], image);
                match = Regex.Match(text ?? string.Empty, "\\d+");
            }
            if (int.TryParse(match.Value, out var level))
                return level;
            if (attempt < LevelOcrAttempts - 1)
                ActionParamHelper.SleepWithStopCheck(context, 100);
        }

        return null;
    }

    private static string? ReadSwordName<T>(T context, NewMixImageBuffer image, int y) where T : IMaaContext
    {
        var roi = new[] { 160, y, 250, 36 };
        var text = (ReadOnlyRecText(context, image, roi)
            ?? context.GetText(roi[0], roi[1], roi[2], roi[3], image))?.Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? ReadOnlyRecText<T>(T context, NewMixImageBuffer image, int[] roi)
        where T : IMaaContext
    {
        var node = new MaaNode
        {
            Name = "NewMixTargetTextOcr",
            Recognition = "OCR",
            OnlyRec = true,
            Roi = new List<int>(roi),
        };
        var detail = context.RunRecognition(node, image);
        var query = string.IsNullOrWhiteSpace(detail?.Detail)
            ? null
            : Newtonsoft.Json.JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
        return query?.Best?.Text
            ?? query?.All?.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Text))?.Text;
    }

    private static bool IsScrollBarAtBottom(Bitmap bitmap)
    {
        var roi = new[] { 1258, 122, 11, 568 };
        var bytes = CopyPixels(bitmap, roi);
        var runStart = -1;
        var runEnd = -1;
        for (var y = 0; y < roi[3]; y++)
        {
            var whitePixels = 0;
            for (var x = 0; x < roi[2]; x++)
            {
                var index = (y * roi[2] + x) * 4;
                if (IsNearColor(bytes[index + 2], bytes[index + 1], bytes[index], 243, 3))
                    whitePixels++;
            }

            if (whitePixels >= 5)
            {
                if (runStart < 0)
                    runStart = y;
                runEnd = y;
            }
            else if (runStart >= 0)
            {
                break;
            }
        }

        return runStart >= 0 && runEnd >= roi[3] - 15;
    }

    private static bool HasBottomEmptyPanel(Bitmap bitmap)
    {
        var bytes = CopyPixels(bitmap, BottomPanelRoi);
        var total = 0;
        var matches = 0;
        for (var y = 0; y < BottomPanelRoi[3]; y += 4)
        {
            for (var x = 0; x < BottomPanelRoi[2]; x += 4)
            {
                var index = (y * BottomPanelRoi[2] + x) * 4;
                total++;
                if (IsNearColor(bytes[index + 2], bytes[index + 1], bytes[index], 220, 3))
                    matches++;
            }
        }

        return total > 0 && matches * 100 >= total * 90;
    }

    private static bool ContainsGray(Bitmap bitmap, int[] roi, byte lower, byte upper)
        => ContainsColor(bitmap, roi, lower, lower, lower, upper, upper, upper);

    private static bool ContainsColor(Bitmap bitmap, int[] roi, byte red, byte green, byte blue, byte tolerance)
        => ContainsColor(
            bitmap,
            roi,
            (byte)Math.Max(0, red - tolerance),
            (byte)Math.Max(0, green - tolerance),
            (byte)Math.Max(0, blue - tolerance),
            (byte)Math.Min(255, red + tolerance),
            (byte)Math.Min(255, green + tolerance),
            (byte)Math.Min(255, blue + tolerance));

    private static bool ContainsColor(Bitmap bitmap, int[] roi, byte lowerR, byte lowerG, byte lowerB, byte upperR, byte upperG, byte upperB)
    {
        var bytes = CopyPixels(bitmap, roi);
        for (var index = 0; index < bytes.Length; index += 4)
        {
            var blue = bytes[index];
            var green = bytes[index + 1];
            var red = bytes[index + 2];
            if (red >= lowerR && red <= upperR && green >= lowerG && green <= upperG && blue >= lowerB && blue <= upperB)
                return true;
        }

        return false;
    }

    private static byte[] CopyPixels(Bitmap bitmap, int[] roi)
    {
        if (roi[0] < 0 || roi[1] < 0 || roi[2] <= 0 || roi[3] <= 0
            || roi[0] + roi[2] > bitmap.PixelSize.Width || roi[1] + roi[3] > bitmap.PixelSize.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(roi), "习合目标识别区域超出截图范围");
        }

        var bytes = new byte[roi[2] * roi[3] * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(roi[0], roi[1], roi[2], roi[3]), handle.AddrOfPinnedObject(), bytes.Length, roi[2] * 4);
        }
        finally
        {
            handle.Free();
        }

        return bytes;
    }

    private static bool IsNearColor(byte red, byte green, byte blue, byte target, byte tolerance)
        => Math.Abs(red - target) <= tolerance
            && Math.Abs(green - target) <= tolerance
            && Math.Abs(blue - target) <= tolerance;

    private sealed record PageScan(List<NewMixTargetSlot> Rows, bool IsAtBottom, string Signature);
}
