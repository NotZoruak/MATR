using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper.ValueType;
using System.Linq;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Models;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class InitialFormationTests
{
    private static List<MaaProcessor.NodeAndParam> BuildQueue(MaaInterface.MaaInterfaceTask task)
    {
        var drag = (DragItemViewModel)RuntimeHelpers.GetUninitializedObject(typeof(DragItemViewModel));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(DragItemViewModel).GetField("_interfaceItem", flags)!.SetValue(drag, task);
        typeof(DragItemViewModel).GetField("_name", flags)!.SetValue(drag, task.Name);
        var configuration = (InstanceConfiguration)RuntimeHelpers.GetUninitializedObject(typeof(InstanceConfiguration));
        typeof(InstanceConfiguration).GetField("_config", flags)!.SetValue(configuration, new Dictionary<string, object>
        {
            [ConfigurationKeys.FormationPresets] = new List<FormationPreset>
            {
                new() { Id = 1, Name = "极薙（编队＋记录）", UseGameFormationRecordOnly = true },
                new() { Id = 2, Name = "  ", SaveGameFormationRecordOnly = true }
            }
        });
        var processor = (MaaProcessor)RuntimeHelpers.GetUninitializedObject(typeof(MaaProcessor));
        typeof(MaaProcessor).GetField("<InstanceId>k__BackingField", flags)!.SetValue(processor, "首次编队队列测试");
        typeof(MaaProcessor).GetField("<InstanceConfiguration>k__BackingField", flags)!.SetValue(processor, configuration);
        return (List<MaaProcessor.NodeAndParam>)typeof(MaaProcessor)
            .GetMethod("BuildTaskAndParams", flags)!.Invoke(processor, [new List<DragItemViewModel> { drag }, 1L])!;
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1,2")]
    public void 独立编队开始与完成共用带预设备注的任务名(string ids)
    {
        var task = new MaaInterface.MaaInterfaceTask
        {
            Entry = "FormationConfig",
            Name = "自定编队",
            Option = [new() { Name = "FC_选择预设", Data = new() { ["preset_ids"] = ids } }]
        };
        var queue = BuildQueue(task);
        Assert.Equal("自定编队「极薙（编队＋记录）」", queue[0].Name);
        Assert.Equal("自定编队", task.Name);
        Assert.Equal(ids.Split(',').Length, queue.Count);
        if (queue.Count == 2) Assert.Equal("自定编队「预设2」", queue[1].Name);
    }

    [Fact]
    public void 首次编队每份预设确认成功后只输出一次完成日志()
    {
        var run = new InitialFormationRun([1, 2],
        [
            new() { Id = 1, Name = " 极薙 ", UseGameFormationRecordOnly = true },
            new() { Id = 2, Name = "  ", SaveGameFormationRecordOnly = true }
        ]);
        var logs = new List<string>();
        Assert.True(FormationConfigAction.CompletePreset(run, () => throw new InvalidOperationException(), logs.Add));
        Assert.Equal("[首次编队] 已完成「极薙」", Assert.Single(logs));
        Assert.False(FormationConfigAction.CompletePreset(run, () => false, logs.Add));
        Assert.False(run.Completed);
        Assert.Single(logs);
        Assert.True(FormationConfigAction.CompletePreset(run, () => true, logs.Add));
        Assert.True(run.Completed);
        Assert.False(FormationConfigAction.CompletePreset(run, () => true, logs.Add));
        Assert.Equal(new[] { "[首次编队] 已完成「极薙」", "[首次编队] 已完成「预设2」" }, logs);
    }

    [Theory]
    [InlineData("Sortie", "S_首次出阵前执行自定编队")]
    [InlineData("Activity", "A_首次出阵前执行自定编队")]
    public void 开启首次编队仍只生成作战本身的队列项(string entry, string name)
    {
        var definition = CurrentActivityTests.LoadDefinition();
        var task = definition.Task!.Single(item => item.Entry == entry).Clone();
        if (entry == "Activity")
        {
            task.Option!.Single(item => item.Name == ActivityTaskResolver.AutomaticOption).Index = 1;
            task.Option!.Single(item => item.Name == "选择活动").Index = 0;
        }
        var option = task.Option!.Single(item => item.Name == name);
        option.Index = 0;
        option.SubOptions = [new() { Name = "FC_选择预设", Data = new() { ["preset_ids"] = "2,1" } }];
        MaaProcessor.NodeAndParam Build() => Assert.Single(BuildQueue(task));
        var operation = Build();
        Assert.Equal(entry, operation.Entry);
        Assert.False(operation.IsContinuation);
        Assert.Equal(1, operation.InitialFormation!.Current!.Id);
        Assert.DoesNotContain("FormationConfigAction", operation.Param!);
        option.Index = 1;
        Assert.Null(Build().InitialFormation);
        if (entry == "Activity")
        {
            option.Index = 0;
            task.Option!.Single(item => item.Name == ActivityTaskResolver.AutomaticOption).Index = 0;
            var automatic = Build();
            Assert.Null(automatic.InitialFormation);
            Assert.NotNull(automatic.AutomaticActivityDefinition);
        }
    }

    [Fact]
    public void 自动识别只取实际活动勾选的预设()
    {
        var definition = CurrentActivityTests.LoadDefinition();
        var task = definition.Task!.Single(item => item.Entry == "Activity").Clone();
        foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(definition, option);
        ActivityTaskResolver.InitializeProfiles(task);
        const string name = "A_首次出阵前执行自定编队";
        var preset = task.InactiveActivityOptions!["EdoCastle"].Single(item => item.Name == name);
        preset.Index = 0;
        preset.SubOptions = [new() { Name = "FC_选择预设", Data = new() { ["preset_ids"] = "3,5" } }];
        var runtime = ActivityTaskResolver.CreateResolvedTask(task, "EdoCastle", definition);
        var active = runtime.Option!.Single(item => item.Name == name);
        Assert.Equal(0, active.Index);
        Assert.Equal("3,5", active.SubOptions!.Single().Data!["preset_ids"]);
        Assert.Equal(1, task.Option!.Single(item => item.Name == name).Index);
    }

    [Fact]
    public void 预设按列表顺序固定快照且仅在整组结束后跨周回跳过()
    {
        var first = new FormationPreset { Id = 2, Team = 3, Slots = [new() { Sword = "甲" }] };
        var second = new FormationPreset { Id = 1, SaveGameFormationRecordOnly = true };
        var run = new InitialFormationRun([1, 2], [first, second]);
        var other = new InitialFormationRun([1, 2], [first, second]);
        first.Slots[0].Sword = "乙";
        var original = """[{"SP_SelectTeam":{"enabled":true}}]""";
        var parameters = JArray.Parse(run.PrepareSubmission(original));
        Assert.True(JToken.DeepEquals(JArray.Parse(original)[0], parameters[0]));
        Assert.True(JToken.DeepEquals(JObject.Parse("""{"SP_InitialFormation":{"enabled":true}}"""), parameters[1]));
        Assert.Equal("甲", run.Current!.Slots[0].Sword);
        Assert.True(run.ConfirmPreset());
        Assert.Equal(1, run.Current!.Id);
        run.RestartIncomplete();
        Assert.Equal(2, run.Current!.Id);
        Assert.True(run.ConfirmPreset());
        run.PrepareSubmission(original);
        Assert.Equal(2, run.Current!.Id);
        Assert.True(run.ConfirmPreset());
        Assert.True(run.ConfirmPreset());
        Assert.True(run.Completed);
        Assert.Equal(original, run.PrepareSubmission(original));
        Assert.Null(run.Current);
        Assert.False(run.ConfirmPreset());
        Assert.Equal(2, other.Current!.Id);
    }

    [Fact]
    public void 预设缺失或后续预设无效时不执行第一份()
    {
        FormationPreset valid = new() { Id = 1, UseGameFormationRecordOnly = true };
        foreach (var run in new[]
        {
            new InitialFormationRun([], [valid]),
            new InitialFormationRun([1, 2], [valid]),
            new InitialFormationRun([1, 2], [valid, new() { Id = 2 }])
        })
        {
            Assert.NotNull(run.Error);
            Assert.Null(run.Current);
            Assert.False(run.ConfirmPreset());
            Assert.False(run.Completed);
        }
    }

    [Fact]
    public void 预设仅覆盖开关与操作参数且每份还原全部分支()
    {
        var use = new FormationPreset { Id = 1, Team = 2, RecordSlot = 5, UseGameFormationRecordOnly = true,
            ClearEquipmentBeforeFormation = true, ForceRecallExpeditionBeforeUsingRecord = true };
        var normal = new FormationPreset { Id = 2, Slots = [new() { Sword = "甲" }, new(), new() { Sword = "乙" }] };
        var save = new FormationPreset { Id = 3, Team = 4, RecordSlot = 1, SaveGameFormationRecordOnly = true,
            ForceRecallExpeditionBeforeUsingRecord = true, ClearEquipmentBeforeFormation = true };
        var config = JObject.FromObject(MaaProcessor.BuildFormationOverrides(use, true));
        Assert.True(config["FC_ClearFirst"]!["enabled"]!.Value<bool>());
        Assert.True(config["FC_UseAfterClear"]!["enabled"]!.Value<bool>());
        Assert.True(config["FC_StartRecall"]!["enabled"]!.Value<bool>());
        Assert.Equal(577, config["FC_UseRecord_Step2_SelectRecord"]!["action"]!["param"]!["target"]![1]!.Value<int>());
        config.Merge(JObject.FromObject(MaaProcessor.BuildFormationOverrides(normal, true)),
            new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
        Assert.True(config["FC_NextSlot3"]!["enabled"]!.Value<bool>());
        Assert.False(config["FC_NextSlot2"]!["enabled"]!.Value<bool>());
        Assert.True(config["FC_FinishWithoutSaving"]!["enabled"]!.Value<bool>());
        Assert.False(config["FC_StartRecall"]!["enabled"]!.Value<bool>());
        config.Merge(JObject.FromObject(MaaProcessor.BuildFormationOverrides(save, true)),
            new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
        Assert.True(config["FC_SaveOnly"]!["enabled"]!.Value<bool>());
        foreach (var key in new[] { "FC_UseOnly", "FC_ClearFirst", "FC_UseAfterClear", "FC_NextSlot3",
                     "FC_StartRecall", "FC_BackToHome", "FC_FinishAtTeamSelect" })
            Assert.False(config[key]!["enabled"]!.Value<bool>());
        Assert.Equal(144, config["FC_ClickRecordSlot"]!["action"]!["param"]!["target"]![1]!.Value<int>());
        foreach (var preset in new[] { use, normal, save })
        foreach (var initial in new[] { false, true })
        {
            var overrides = MaaProcessor.BuildFormationOverrides(preset, initial);
            Assert.All(overrides, pair =>
            {
                Assert.Null(pair.Value["next"]);
                Assert.False(pair.Key.StartsWith("SP_", StringComparison.Ordinal));
            });
            Assert.Equal(initial, overrides.ContainsKey("FC_InitialPresetDone"));
            Assert.Equal(!initial, overrides.ContainsKey("FormationConfig"));
        }
    }

    [Fact]
    public void 编队上下文按实例隔离()
    {
        var first = new FormationContext();
        var second = new FormationContext();
        first.Swords[0] = "甲";
        first.CurrentSlot = 4;
        second.Reset();
        Assert.Equal("甲", first.Swords[0]);
        Assert.Equal(4, first.CurrentSlot);
        Assert.Equal(0, second.CurrentSlot);
    }

    [Fact]
    public void 首次编队默认关闭并从选队页进入且确认选队页才交回原任务()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, ".git"))) root = root.Parent;
        JObject Read(string name) => JObject.Parse(File.ReadAllText(
            Path.Combine(root!.FullName, "assets", "resource", "base", "pipeline", name + ".json")));
        var start = Read("SortiePrepare")["SP_InitialFormation"]!;
        Assert.False(start["enabled"]!.Value<bool>());
        Assert.Equal("FC_IsTeamSelect", start["next"]!.Single().Value<string>());
        var fc = Read("FormationConfig");
        var finish = fc["FC_InitialPresetDone"]!;
        Assert.False(finish["enabled"]!.Value<bool>());
        Assert.Equal("TemplateMatch", fc["FC_IsTeamSelect"]!["recognition"]!["type"]!.Value<string>());
        Assert.Equal(
            "templates/Common/troops/部队选择.png",
            fc["FC_IsTeamSelect"]!["recognition"]!["param"]!["template"]!.Value<string>());
        Assert.Equal("OCR", finish["recognition"]!["type"]!.Value<string>());
        Assert.Equal("部队选择", finish["recognition"]!["param"]!["expected"]!.Value<string>());
        Assert.Equal("[Anchor]Hub", finish["next"]!.Single().Value<string>());
        foreach (var exit in new[] { "FC_FinishWithoutSaving", "FC_UseRecord_Step4", "FC_UseRecord_Step5", "FC_IsRecordSaveConfirm" })
            Assert.Contains("FC_InitialPresetDone", fc[exit]!["next"]!.Values<string>());
        Assert.Equal("FC_InterruptedAfterEquip", fc["FC_IsBackToFormation"]!["next"]![0]!.Value<string>());
        Assert.Equal("[Anchor]Hub", fc["FC_InterruptedAfterEquip"]!["next"]!.Single().Value<string>());
        Assert.Null(fc["FC_ExpeditionBlocked"]!["next"]);
        Assert.Null(fc["FC_SwordUnavailable"]!["next"]);
    }
}
