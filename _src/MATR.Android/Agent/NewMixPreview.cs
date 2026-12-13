using System.Globalization;
using System.Runtime.InteropServices;

internal static unsafe partial class Program
{
    private const string NewMixPreviewActionName = "MatrAndroidNewMixInspect";

    // 按 PC 的稀有度与乱舞等级需求表计算升到 7 级的用量。
    private static readonly int[][] NewMixMaterialNeeds =
    [
        [], [1, 8, 8, 8, 16, 16], [1, 7, 7, 7, 15, 15],
        [1, 5, 5, 5, 11, 11], [1, 3, 3, 3, 7, 7], [1, 2, 2, 2, 5, 5]
    ];

    private static bool RegisterNewMixPreviewActions() =>
        MaaAgentServerRegisterCustomAction(NewMixPreviewActionName, &InspectNewMix, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte InspectNewMix(nint context, long taskId, nint nodeName, nint name, nint parameters,
        long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            return RunNewMixPreview(context) ? (byte)1 : (byte)0;
        }
        catch (Exception error)
        {
            NewMixBlocked($"预演失败：{error.Message}");
            return 0;
        }
    }

    private static bool RunNewMixPreview(nint context)
    {
        var tasker = MaaContextGetTasker(context);
        var controller = tasker == 0 ? 0 : MaaTaskerGetController(tasker);
        if (controller == 0 || MaaTaskerStopping(tasker) != 0)
            return false;

        var detail = MaaStringBufferCreate();
        var image = MaaImageBufferCreate();
        try
        {
            if (detail == 0 || image == 0 || !TryReadNewMixAllowList(context, detail, out var allowedSwords))
                return NewMixBlocked("无法读取打包注入的固定许可名单。");

            var capture = MaaControllerPostScreencap(controller);
            if (capture <= 0 || MaaControllerWait(controller, capture) != MaaStatusSucceeded ||
                MaaControllerCachedImage(controller, image) == 0 ||
                MaaImageBufferWidth(image) != NewMixImageWidth || MaaImageBufferHeight(image) != NewMixImageHeight)
                return NewMixBlocked("无法取得 1280×720 截图。");

            var channels = MaaImageBufferType(image) switch
            {
                OpenCv8BitBgr => 3,
                OpenCv8BitBgra => 4,
                _ => 0
            };
            var pixels = (byte*)MaaImageBufferGetRawData(image);
            if (channels == 0 || pixels == null)
                return NewMixBlocked("截图像素格式无法用于取色。");

            var frame = new NewMixFrame(context, tasker, image, detail);
            var targetList = frame.ReadText(new(254, 90, 45, 25)) == "习合";
            var materials = frame.ReadText(new(328, 389, 55, 32)) == "成果";
            if (targetList == materials)
                return NewMixBlocked("无法唯一确认界面。请手动打开习合目标或素材页，关闭弹窗后再运行预演。");

            var inspected = targetList
                ? InspectNewMixTargets(frame, pixels, channels)
                : InspectNewMixMaterials(frame, pixels, channels, allowedSwords);
            if (!inspected || MaaTaskerStopping(tasker) != 0)
                return false;

            Console.Error.WriteLine("[安卓习合] 只读预演完成。确认弹窗与习合结果尚未验证，本次没有进行游戏输入。");
            return true;
        }
        finally
        {
            if (image != 0)
                MaaImageBufferDestroy(image);
            if (detail != 0)
                MaaStringBufferDestroy(detail);
        }
    }

    private static bool InspectNewMixTargets(NewMixFrame frame, byte* pixels, int channels)
    {
        var candidate = 0;
        var candidateLocked = false;
        for (var index = 0; index < NewMixLevelRois.Length; index++)
        {
            if (MaaTaskerStopping(frame.Tasker) != 0)
                return false;

            var marker = new NewMixRoi(88, 127 + 101 * index, 7, 8);
            var locked = NewMixHasColor(pixels, channels, marker, 212, 173, 31);
            var unlocked = NewMixHasColor(pixels, channels, marker, 43, 43, 43);
            var empty = NewMixHasColor(pixels, channels, marker, 220, 220, 220);
            if ((locked ? 1 : 0) + (unlocked ? 1 : 0) + (empty ? 1 : 0) != 1)
                return NewMixBlocked($"第 {index + 1} 位的锁状态或空位标记存在歧义。");

            if (index == 0 && empty)
            {
                Console.Error.WriteLine("[安卓习合] 首位为空，对应 PC 的收件箱分支。预演在此结束。");
                return true;
            }

            var level = unlocked ? ReadNewMixLevel(frame.ReadText(NewMixLevelRois[index])) : null;
            if (unlocked && level is null)
                return NewMixBlocked($"第 {index + 1} 位未上锁刀剑的乱舞等级无法确认。");

            if (candidate == 0 && (locked || level is < 7))
            {
                candidate = index + 1;
                candidateLocked = locked;
            }
        }

        Console.Error.WriteLine(candidate == 0
            ? "[安卓习合] 前六位没有待处理的习合目标。"
            : $"[安卓习合] 按 PC 顺序，第 {candidate} 位为{(candidateLocked ? "锁刀" : "未上锁")}候选。候选刀名与许可名单的匹配需在素材页复核。");
        return true;
    }

    private static bool InspectNewMixMaterials(NewMixFrame frame, byte* pixels, int channels,
        HashSet<string> allowedSwords)
    {
        var target = frame.ReadText(new(293, 240, 140, 28));
        if (target is null || !allowedSwords.Contains(target))
            return NewMixBlocked("目标刀名无法确认或未列入固定许可名单。");

        var level = ReadNewMixLevel(frame.ReadText(new(415, 299, 20, 24)));
        if (level is null)
            return NewMixBlocked("目标乱舞等级无法确认。");
        if (level >= 7)
        {
            Console.Error.WriteLine($"[安卓习合] 「{target}」乱舞 {level} 级，已到 PC 普通选材的等级上限。");
            return true;
        }
        if (frame.ReadText(new(748, 385, 209, 46)) == "没有习合对象")
        {
            Console.Error.WriteLine($"[安卓习合] 「{target}」没有可用素材。");
            return true;
        }

        if (!TryReadNewMixSelectedCount(frame.ReadText(new(1148, 315, 109, 26)), out var selected))
            return NewMixBlocked("无法确认已选素材计数。");

        var rows = CountNewMixMaterialRows(pixels, channels);
        if (rows.Selected > selected)
            return NewMixBlocked($"可见已选行数 {rows.Selected} 大于总计数 {selected}/30。");

        var rarityPixel = pixels + (211 * NewMixImageWidth + 246) * channels;
        var rarity = (rarityPixel[2], rarityPixel[1], rarityPixel[0]) switch
        {
            (90, 90, 90) => 1,
            (178, 174, 172) => 2,
            (109, 86, 32) => 3,
            (186, 160, 85) => 4,
            (101, 70, 23) => 5,
            _ => 0
        };
        var nextNeedText = frame.ReadText(new(427, 340, 22, 21));
        nextNeedText ??= frame.ReadText(new(431, 342, 15, 17));
        if (rarity == 0 ||
            !int.TryParse(nextNeedText, NumberStyles.None, CultureInfo.InvariantCulture, out var nextNeed) ||
            nextNeed < 1 || nextNeed > NewMixMaterialNeeds[rarity][level.Value - 1])
            return NewMixBlocked("无法确认目标稀有度或下一级需求。");

        var required = CalculateNewMixMaterialNeed(rarity, level.Value, nextNeed);
        Console.Error.WriteLine($"[安卓习合] 「{target}」升至乱舞 7 级预计需要 {required} 把。"
            + $"当前计数 {selected}/30，可见完整行中已选 {rows.Selected}、未选 {rows.Unselected}。");
        Console.Error.WriteLine($"[安卓习合] {DescribeNewMixQuantityPlan(required, selected)}");
        Console.Error.WriteLine("[安卓习合] 选中标记只用于核对计数。仍缺素材逐行刀名、锁状态和目标锁状态的确认。");
        return true;
    }

    private static bool TryReadNewMixSelectedCount(string? text, out int count)
    {
        count = 0;
        var normalized = text?.Normalize(System.Text.NormalizationForm.FormKC).Replace(" ", "").Replace('∕', '/');
        return normalized is not null && normalized.EndsWith("/30", StringComparison.Ordinal) &&
            int.TryParse(normalized.AsSpan(0, normalized.Length - 3), NumberStyles.None,
                CultureInfo.InvariantCulture, out count) && count is >= 0 and <= 30;
    }

    private static int CalculateNewMixMaterialNeed(int rarity, int level, int nextNeed)
    {
        var required = nextNeed;
        for (var index = level; index < 6; index++)
            required += NewMixMaterialNeeds[rarity][index];
        return required;
    }

    private static string DescribeNewMixQuantityPlan(int required, int selected) => (selected - required) switch
    {
        _ when selected == 0 => "当前没有已选素材。",
        < 0 => "当前选中数量少于预计需求。",
        0 => "当前选中数量与预计需求一致。",
        > 15 => $"按 PC 数量规则应清空后重选，单批目标 {Math.Min(required, 30)} 把。",
        _ => $"按 PC 数量规则应取消 {selected - required} 把。"
    };

    private static (int Selected, int Unselected) CountNewMixMaterialRows(byte* pixels, int channels)
    {
        // 沿用 PC 素材列表边框的连续色带规则。完整行高为 80 至 98 像素。
        const int top = 124;
        const int bottom = top + 554;
        const int edge = 1099;
        var selected = 0;
        var unselected = 0;
        var start = top;
        var previous = -1;
        for (var y = top; y <= bottom; y++)
        {
            var state = -1;
            if (y < bottom)
            {
                var pixel = pixels + (y * NewMixImageWidth + edge) * channels;
                if (Math.Abs(pixel[2] - 145) <= 2 && Math.Abs(pixel[1] - 255) <= 2 && Math.Abs(pixel[0] - 67) <= 2)
                    state = 1;
                else if (pixel[2] == 251 && pixel[1] == 250 && pixel[0] == 245)
                    state = 0;
            }
            if (state == previous)
                continue;

            if (y - start is >= 80 and <= 98)
            {
                if (previous == 1)
                    selected++;
                else if (previous == 0)
                    unselected++;
            }
            start = y;
            previous = state;
        }
        return (selected, unselected);
    }

    private static bool NewMixBlocked(string reason)
    {
        Console.Error.WriteLine($"[安卓习合] 预演停止。{reason}");
        return false;
    }
}
