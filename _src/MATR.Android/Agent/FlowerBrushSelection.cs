using System.Runtime.InteropServices;

internal static unsafe partial class Program
{
    private const string FlowerBrushSelectionNode = "MatrAndroidFlowerBrushSelect";
    private const int FlowerBrushMaxSwipes = 5;

    private static bool RegisterFlowerBrushActions() =>
        MaaAgentServerRegisterCustomAction(FlowerBrushSelectionNode, &SelectFlowerBrushSword, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte SelectFlowerBrushSword(nint context, long taskId, nint nodeName, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var screen = new FlowerBrushScreen(context);
            for (var swipe = 0; swipe <= FlowerBrushMaxSwipes; swipe++)
            {
                screen.Capture();
                if (screen.HasDamageWarning())
                {
                    Console.Error.WriteLine("[刷花选刀] 发现重伤警告，停止操作。");
                    return 0;
                }

                if (!screen.MatchesNode(FlowerBrushSelectionNode) ||
                    screen.MatchesText("[480,48,140,55]", "筛选") ||
                    screen.MatchesText("[540,592,200,66]", "确定") ||
                    !screen.MatchesText("[939,77,56,39]", "升序"))
                {
                    Console.Error.WriteLine("[刷花选刀] 未确认升序选刀列表，请检查筛选面板与排序。");
                    return 0;
                }

                var rowY = screen.FindTopLockedSelectableSword();
                if (rowY.HasValue)
                {
                    screen.Click(1208, rowY.Value);
                    return ConfirmFlowerBrushSelection(screen);
                }

                if (swipe < FlowerBrushMaxSwipes)
                    screen.ScrollList();
            }

            Console.Error.WriteLine("[刷花选刀] 初始画面和 5 次滚动后均无可选的上锁刀剑，结束任务。");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("[刷花选刀] 已停止。");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[刷花选刀] 选刀失败：{error.Message}");
            return 0;
        }
    }

    private static byte ConfirmFlowerBrushSelection(FlowerBrushScreen screen)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            screen.Capture();
            if (screen.HasDamageWarning())
            {
                Console.Error.WriteLine("[刷花选刀] 发现重伤警告，停止操作。");
                return 0;
            }

            if (screen.MatchesText("[561,1,160,49]", "部队选择"))
            {
                Console.Error.WriteLine(screen.MatchesText("[341,191,33,18]", "^100$", onlyRec: true)
                    ? "[刷花选刀] 已返回部队选择，队长疲劳值已达 100。"
                    : "[刷花选刀] 已返回部队选择。");
                return 1;
            }

            Thread.Sleep(150);
        }

        Console.Error.WriteLine("[刷花选刀] 点击后未确认返回部队选择，停止操作。");
        return 0;
    }
}
