using System.Runtime.InteropServices;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW.Custom;

static class Program
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
    private static bool Run(IMaaCustomAction action, FakeContext context) => action.Run(context, new RunArgs("{}"), new RunResults());
    private static void Main()
    {
        var target = new NewMixTargetSelectionAction();
        var locked = FakeContext.Targets(new NewMixTargetSlot(true, false, 7), new NewMixTargetSlot(true, true, null));
        Check(Run(target, locked), "锁刀目标读取成功");
        Check(NewMixTargetSelectionState.Current == new NewMixTargetSelectionPlan(NewMixTargetSelectionOutcome.Locked, 2), "按桌面顺序选择第二位锁刀");
        Check(locked.Clicks.SequenceEqual(new[] { (1216, 265) }), "锁刀选择坐标与桌面一致");
        var normal = FakeContext.Targets(new NewMixTargetSlot(true, false, 7), new NewMixTargetSlot(true, false, 6));
        Check(Run(target, normal) && NewMixTargetSelectionState.Current.Outcome == NewMixTargetSelectionOutcome.Normal, "未满七级目标进入普通选材");
        var completed = FakeContext.Targets(new NewMixTargetSlot(true, false, 7));
        Check(Run(target, completed) && NewMixTargetSelectionState.Current.Outcome == NewMixTargetSelectionOutcome.Completed && completed.Clicks.Count == 0, "全部满级时不点击目标");
        var empty = FakeContext.Targets();
        Check(Run(target, empty) && NewMixTargetSelectionState.Current.Outcome == NewMixTargetSelectionOutcome.NoSword && empty.Clicks.Count == 0, "首位空时转入桌面信箱分支");
        Console.WriteLine("目标选择：锁刀、普通、全满级、空列表通过。");

        var allowListFiltered = new[]
        {
            new NewMixTargetSlot(true, true, null, "名单外", false),
            new NewMixTargetSlot(true, false, 6, "名单内", true)
        };
        Check(NewMixTargetSelectionDecision.Decide(allowListFiltered)
            == new NewMixTargetSelectionPlan(NewMixTargetSelectionOutcome.Normal, 2), "名单模式跳过名单外刀剑");
        var allowedLocked = new[]
        {
            new NewMixTargetSlot(true, true, null, "名单外", true)
        };
        Check(NewMixTargetSelectionDecision.Decide(allowedLocked)
            == new NewMixTargetSelectionPlan(NewMixTargetSelectionOutcome.Locked, 1), "带锁刀剑不受乱舞等级限制");
        Console.WriteLine("许可名单：名单筛选与带锁刀剑规则通过。");

        var greedy = new MixGreedySelectionAction();
        var clear = FakeContext.Materials(30, 1);
        Check(Run(greedy, clear), "超额较多时清空重选成功");
        Check(clear.SelectedCount == 1 && clear.ClearClicks == 1 && clear.MaterialClicks == 1, "精确保留一把素材");
        var cancel = FakeContext.Materials(10, 3);
        Check(Run(greedy, cancel), "跨页取消超额素材成功");
        Check(cancel.SelectedCount == 3 && cancel.MaterialClicks == 7 && cancel.Pages > 0, "取消七把并逐次核对数量与行状态");
        var shortfall = FakeContext.Materials(2, 5);
        Check(Run(greedy, shortfall) && shortfall.SelectedCount == 2 && shortfall.MaterialClicks == 0, "素材不足时沿用桌面直接习合分支");
        var moving = FakeContext.Materials(30, 7, 5);
        moving.SimulateRebound = true;
        Check(Run(greedy, moving) && moving.SelectedCount == 22 && moving.MaterialClicks == 8
            && moving.Clicks[6] == (858, 332), "翻页回弹后应从稳定的已选行继续取消，保留22把");
        var unstable = FakeContext.Materials(30, 7, 5);
        unstable.SimulateRebound = true;
        unstable.KeepMoving = true;
        Check(!Run(greedy, unstable) && unstable.SelectedCount == 25 && unstable.MaterialClicks == 5,
            "翻页后行位置持续变化时不得再点击或提交");
        var failedSelectAll = FakeContext.Materials(30, 7, 5);
        failedSelectAll.IgnoreSelectAll = true;
        Check(Run(greedy, failedSelectAll) && failedSelectAll.SelectedCount == 22
            && failedSelectAll.MaterialClicks == 8 && failedSelectAll.Pages == 1
            && failedSelectAll.Clicks.Count(point => point == (1200, 480)) == 3,
            "前两次一键选择无效，第三次选中30把后停止点击并取消8把");
        var inconsistent = FakeContext.Materials(10, 3);
        inconsistent.HideSelectionCount = true;
        Check(!Run(greedy, inconsistent) && inconsistent.Clicks.Count == 1, "计数为零但有绿色勾选时禁止再次点击");
        var staleCount = FakeContext.Materials(30, 1);
        staleCount.StaleCounterAfterRowClick = true;
        Check(!Run(greedy, staleCount), "行状态变化但数量未确认时禁止继续");
        Console.WriteLine("素材选择：清空重选、跨页取消、素材不足、选择失败、计数异常通过。");
    }
}

sealed class FakeContext : IMaaContext
{
    private readonly bool[] _selected = new bool[30];
    private readonly NewMixTargetSlot[] _slots = new NewMixTargetSlot[6];
    private bool _targetMode;
    private int _total;
    private int _need;
    private int _level = 6;
    private int _offset;
    public bool SimulateRebound { get; set; }
    private int _movingFrames;
    public bool KeepMoving { get; set; }
    private int PageTop => SimulateRebound && Pages > 0 ? 187 : 124;
    private int? _staleCounter;
    public List<(int, int)> Clicks { get; } = [];
    public int SelectedCount => _selected.Count(value => value);
    public int ClearClicks { get; private set; }
    public int MaterialClicks { get; private set; }
    public int Pages { get; private set; }
    public bool IgnoreSelectAll { get; set; }
    public bool HideSelectionCount { get; set; }
    public bool StaleCounterAfterRowClick { get; set; }

    public static FakeContext Targets(params NewMixTargetSlot[] slots)
    {
        var context = new FakeContext { _targetMode = true };
        slots.CopyTo(context._slots, 0);
        return context;
    }
    public static FakeContext Materials(int total, int need, int level = 6) => new() { _total = total, _need = need, _level = level };
    public void ThrowIfStopping() { }
    public MaaImageBuffer GetImage()
    {
        var bytes = new byte[1280 * 720 * 3];
        void Pixel(int x, int y, byte r, byte g, byte b)
        {
            var index = (y * 1280 + x) * 3;
            bytes[index] = b; bytes[index + 1] = g; bytes[index + 2] = r;
        }
        if (_targetMode)
        {
            for (var i = 0; i < 6; i++)
            {
                var slot = _slots[i];
                var color = !slot.HasSword ? (220, 220, 220) : slot.IsLocked ? (212, 173, 31) : (43, 43, 43);
                for (var y = 127 + 101 * i; y < 135 + 101 * i; y++)
                    for (var x = 88; x < 95; x++) Pixel(x, y, (byte)color.Item1, (byte)color.Item2, (byte)color.Item3);
            }
            var lastSword = Array.FindLastIndex(_slots, slot => slot.HasSword);
            if (lastSword < 5)
            {
                for (var y = 624; y < 690; y++)
                    for (var x = 80; x < 1250; x++) Pixel(x, y, 220, 220, 220);
            }
        }
        else
        {
            if (_level == 5) Pixel(246, 211, 178, 174, 172);
            else Pixel(246, 211, 101, 70, 23);
            var top = PageTop;
            if (_movingFrames > 0)
            {
                _movingFrames--;
                top = KeepMoving ? 127 + _movingFrames % 2 * 20 : 127;
            }
            for (var i = 0; i < Math.Min(5, _total - _offset); i++)
                for (var y = top + 101 * i; y < top + 90 + 101 * i && y < 684; y++)
                    if (_selected[_offset + i]) Pixel(1099, y, 145, 255, 67);
                    else Pixel(1099, y, 251, 250, 245);
            if (_offset + 5 >= _total) Pixel(1112, 686, 115, 114, 114);
        }
        var memory = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        return new MaaImageBuffer(1, new(1280, 720, 3, memory), () => Marshal.FreeHGlobal(memory));
    }
    public string GetText(int x, int y, int width, int height, MaaImageBuffer image)
    {
        if (_targetMode && x == 604)
            return _slots[Math.Clamp((y - 137) / 101, 0, 5)].Level?.ToString() ?? "";
        if (x == 415 && y == 299) return _level.ToString();
        if ((x == 427 && y == 340) || x == 431) return _need.ToString();
        if (x == 1148 && y == 315) return HideSelectionCount ? "0/30" : $"{_staleCounter ?? SelectedCount}/30";
        return "";
    }
    public MaaRecognitionDetail? RunRecognition(MaaNode node, MaaImageBuffer image)
    {
        if (!_targetMode)
            return null;

        var all = _slots
            .Select((slot, index) => (slot, index))
            .Where(item => item.slot.HasSword)
            .Select(item => $"{{\"text\":\"乱舞\",\"box\":[548,{147 + 101 * item.index},25,18]}}");
        var detail = $"{{\"all\":[{string.Join(",", all)}]}}";
        return new MaaRecognitionDetail(detail);
    }
    public void ClickWithProgress(int x, int y)
    {
        Clicks.Add((x, y));
        if (_targetMode) return;
        if (x >= 1145 && y >= 460)
        {
            if (IgnoreSelectAll && Clicks.Count <= 2) return;
            for (var i = 0; i < _total; i++) _selected[i] = true;
        }
        else if (x >= 1151 && y < 460)
        {
            ClearClicks++;
            Array.Clear(_selected);
        }
        else if (x == 858)
        {
            var index = _offset + (y - PageTop) / 101;
            if (StaleCounterAfterRowClick) _staleCounter = SelectedCount;
            _selected[index] = !_selected[index];
            MaterialClicks++;
        }
        else throw new InvalidOperationException($"测试收到未预期点击：{x},{y}");
    }
    public void TouchDownWithProgress(int contact, int x, int y, int pressure) { }
    public void TouchMoveWithProgress(int contact, int x, int y, int pressure) { }
    public void TouchUpWithProgress(int contact)
    {
        _offset += SimulateRebound ? 4 : 5;
        _movingFrames = KeepMoving ? 100 : SimulateRebound ? 2 : 0;
        Pages++;
    }
}
