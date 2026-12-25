using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class DirectoryTitleTemplateTests
{
    [Fact]
    public void 目录页标题统一使用公共模板()
    {
        var nodes = new Dictionary<string, string[]>
        {
            ["DailyTask"] =
            [
                "DT_LoginRewardIsInMenu", "DT_LoginRewardClosePopupCheck", "DT_WarmGiftIsInMenu",
                "DT_WarmGiftLeaveShopCheck", "DT_MixIsInMenu", "DT_ForgeIsInMenu",
                "DT_DrillIsInMenu", "DT_RewardIsInMenu", "DT_MailIsInMenu", "DT_IsInMenu"
            ],
            ["Disassemble"] = ["D_DetectMenu"],
            ["EquipCraft"] = ["EQC_EnterCraftPage", "EQC_LeaveCraftPageSuccess"],
            ["Expedition"] =
            [
                "E_VerifyMenuDir", "E_StandaloneReturnHome", "E_StandaloneWaitMenu", "E_IsMenuDirectory"
            ],
            ["FormationConfig"] = ["FC_IsInMenu"],
            ["GoHome"] = ["G_IsInMenu"],
            ["NewMix"] = ["NM_IsInMenu"],
            ["TaskFlowerBrush"] = ["TF_VerifyMenuOpenedForEntry", "TF_VerifyMenuOpened"],
            ["TaskHakusanRepair"] = ["THR_NavigateIsInMenu", "THR_VerifyMenuOpened"],
            ["Underground"] = ["U_IsMenuDirectory"],
            ["UpdateData"] = ["UD_VerifyMenuDirectory"],
            ["WakeHome"] = ["WH_IsInMenu"],
        };
        var root = FindRepositoryRoot();
        var pipelineDirectory = Path.Combine(root, "assets", "resource", "base", "pipeline");
        foreach (var (file, names) in nodes)
        {
            var pipeline = JsonNode.Parse(File.ReadAllText(Path.Combine(pipelineDirectory, file + ".json")))!.AsObject();
            foreach (var name in names)
            {
                var recognition = pipeline[name]!["recognition"]!;
                Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                var param = recognition["param"]!;
                Assert.Equal(
                    "templates/Common/navigation/目录页面.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(
                    new[] { 599, 36, 80, 43 },
                    param["roi"]!.AsArray().Select(item => item!.GetValue<int>()).ToArray());
                Assert.False(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
            }
        }
        var templatePath = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "navigation", "目录页面.png");
        Assert.True(File.Exists(templatePath));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json"))) return directory.FullName;
        throw new DirectoryNotFoundException("找不到项目资源目录。");
    }
}
