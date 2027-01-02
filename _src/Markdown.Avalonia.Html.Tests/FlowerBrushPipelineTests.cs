using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class FlowerBrushPipelineTests
{
    [Fact]
    public void 点击队长后优先识别选刀并仅在部队页继续点击()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "FlowerBrush.json")))!.AsObject();
        var click = pipeline["FB_ClickCaptainSlot"]!;
        var next = click["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Equal("FB_IsSwordSelect", next[0]);
        Assert.Equal("[JumpBack]IsLoadingFlower", next[1]);
        Assert.Equal("FB_ClickCaptainSlot", next[^2]);
        Assert.Equal("FB_DetectWhereAmI", next[^1]);
        Assert.True(JsonNode.DeepEquals(pipeline["FB_IsTeamSelect"]!["recognition"], click["recognition"]));
        Assert.Null(click["max_hit"]);
    }

    [Fact]
    public void 选刀后应先确认返回部队选择页面()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "FlowerBrush.json")))!.AsObject();
        var next = pipeline["FB_IsSwordSelect"]!["next"]!.AsArray();

        Assert.Equal("[JumpBack]IsLoadingFlower", next[0]!.GetValue<string>());
        Assert.Equal("FB_IsTeamSelectAfterSwordSelection", next[1]!.GetValue<string>());
        Assert.Equal("TemplateMatch", pipeline["FB_IsTeamSelectAfterSwordSelection"]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/troops/部队选择.png", pipeline["FB_IsTeamSelectAfterSwordSelection"]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(new[] { 556, 0, 170, 55 }, pipeline["FB_IsTeamSelectAfterSwordSelection"]!["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal("FB_ClickSortieNow", pipeline["FB_IsTeamSelectAfterSwordSelection"]!["next"]![2]!.GetValue<string>());
        Assert.Equal("未找到可选的上锁刀剑", pipeline["FB_CompleteCurrentTaskAfterNoLockedSword"]!["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public void 部队为空时应关闭提示并转入替换队长选刀()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "FlowerBrush.json")))!.AsObject();
        var postSortieNext = pipeline["FB_PostSortieHub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToList();
        var popup = pipeline["FB_NoMemberPopup"]!;

        Assert.Contains("FB_NoMemberPopup", postSortieNext);
        Assert.True(postSortieNext.IndexOf("FB_NoMemberPopup") < postSortieNext.IndexOf("FB_SortieSuccess"));
        Assert.Equal("OCR", popup["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("没有成员", popup["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("Click", popup["action"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { "FB_ClickCaptainSlot" }, popup["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(new[] { "FB_DetectWhereAmI" }, popup["on_error"]!.AsArray().Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void 新队长满疲劳时应结束刷花任务()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "FlowerBrush.json")))!.AsObject();
        var selectionNext = pipeline["FB_IsTeamSelectAfterSwordSelection"]!["next"]!.AsArray();
        var completionNode = pipeline["FB_CompleteCurrentTaskAfterAllEligibleSwordsRecovered"]!;
        var recognition = completionNode["recognition"]!;
        var allOf = recognition["param"]!["all_of"]!.AsArray();

        Assert.Equal("[JumpBack]IsLoadingFlower", selectionNext[0]!.GetValue<string>());
        Assert.Equal("FB_CompleteCurrentTaskAfterAllEligibleSwordsRecovered", selectionNext[1]!.GetValue<string>());
        Assert.Equal("And", recognition["type"]!.GetValue<string>());
        Assert.Equal(2, allOf.Count);
        Assert.Equal("FB_IsTeamSelectAfterSwordSelection", allOf[0]!.GetValue<string>());
        var fatigueRecognition = allOf[1]!["recognition"]!;
        Assert.Equal("OCR", fatigueRecognition["type"]!.GetValue<string>());
        Assert.Equal(new[] { 341, 191, 33, 18 }, fatigueRecognition["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(new[] { "100" }, fatigueRecognition["param"]!["expected"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.True(fatigueRecognition["param"]!["only_rec"]!.GetValue<bool>());
        Assert.Equal("CompleteCurrentTaskAction", completionNode["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal("符合条件的刀剑疲劳值均已恢复完毕", completionNode["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public void 队长满疲劳后应解除装备并返回替换队长流程()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "FlowerBrush.json")))!.AsObject();

        Assert.Equal("FB_ClickEquipmentSlotForUnequip", pipeline["FB_CheckCaptainFatigue"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("FB_ConfirmAutoUnequip", pipeline["FB_ClickEquipmentSlotForUnequip"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("全部卸装", pipeline["FB_ConfirmAutoUnequip"]!["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal(new[] { 702, 81, 96, 27 }, pipeline["FB_ConfirmAutoUnequip"]!["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.DoesNotContain("FB_ConfirmAutoUnequip", pipeline["FB_ClickEquipmentSlot"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        var leaveNext = pipeline["FB_LeaveEquipmentPageAfterUnequip"]!["next"]!.AsArray();
        Assert.Equal("FB_IsTeamSelectAfterUnequip", leaveNext[0]!.GetValue<string>());
        Assert.Equal("FB_LeaveEquipmentPageAfterUnequip", leaveNext[1]!.GetValue<string>());
        Assert.Equal("TemplateMatch", pipeline["FB_IsTeamSelectAfterUnequip"]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/troops/部队选择.png", pipeline["FB_IsTeamSelectAfterUnequip"]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(new[] { 556, 0, 170, 55 }, pipeline["FB_IsTeamSelectAfterUnequip"]!["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(
            new[] { "[Anchor]FB_AfterUnequip" },
            pipeline["FB_IsTeamSelectAfterUnequip"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void 刷花选刀应跳过不可选的上锁行()
    {
        var lockColumn = BuildBgraColumn(
            (109, 202, 227), (214, 220, 221),
            (109, 202, 227), (214, 220, 221));
        var selectButtonColumn = BuildBgraColumn(
            (190, 190, 190), (190, 190, 190),
            (8, 116, 211), (190, 190, 190));

        Assert.Equal(2, FlowerBrushSwordSelectionAction.FindFirstSelectableLockedRow(lockColumn, selectButtonColumn));
    }

    [Fact]
    public void 刷花选刀没有可选的上锁行时应返回空()
    {
        var lockColumn = BuildBgraColumn(
            (109, 202, 227), (214, 220, 221),
            (109, 202, 227), (214, 220, 221));
        var selectButtonColumn = BuildBgraColumn(
            (190, 190, 190), (190, 190, 190),
            (190, 190, 190), (190, 190, 190));

        Assert.Null(FlowerBrushSwordSelectionAction.FindFirstSelectableLockedRow(lockColumn, selectButtonColumn));
    }

    [Fact]
    public void 刷花选刀不应把未上锁但可选的行作为目标()
    {
        var lockColumn = BuildBgraColumn(
            (214, 220, 221), (214, 220, 221),
            (109, 202, 227), (214, 220, 221));
        var selectButtonColumn = BuildBgraColumn(
            (8, 116, 211), (190, 190, 190),
            (8, 116, 211), (190, 190, 190));

        Assert.Equal(2, FlowerBrushSwordSelectionAction.FindFirstSelectableLockedRow(lockColumn, selectButtonColumn));
    }

    private static byte[] BuildBgraColumn(params (byte Blue, byte Green, byte Red)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (var index = 0; index < pixels.Length; index++)
        {
            var offset = index * 4;
            bytes[offset] = pixels[index].Blue;
            bytes[offset + 1] = pixels[index].Green;
            bytes[offset + 2] = pixels[index].Red;
            bytes[offset + 3] = 255;
        }

        return bytes;
    }

    private static string FindRepositoryFile(params string[] pathParts)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine([directory.FullName, .. pathParts]);
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return path;
        }

        throw new DirectoryNotFoundException($"找不到仓库文件：{Path.Combine(pathParts)}");
    }
}
