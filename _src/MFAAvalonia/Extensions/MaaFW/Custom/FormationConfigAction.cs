using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.Models;
using MFAAvalonia.ViewModels.UsersControls;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>自定编队任务入口：读取任务参数中的预设编号，校验并固化本次执行上下文</summary>
public class FormationConfigAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(FormationConfigAction);

    /// <summary>确认当前预设完成后再写日志，末项还须成功关闭首次编队入口。</summary>
    internal static bool CompletePreset(InitialFormationRun run, Func<bool> disableEntry, Action<string> addLog)
    {
        var preset = run.Current;
        if (preset == null || (run.IsLastPreset && !disableEntry())) return false;
        if (!run.ConfirmPreset()) return false;
        addLog($"[首次编队] 已完成「{preset.GetDisplayName()}」");
        return true;
    }

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            var json = ActionParamHelper.Parse(args.ActionParam);
            var ownerProcessor = MaaProcessor.ResolveByTasker(context.Tasker);
            if (ownerProcessor == null || context.IsCancellationRequested) return false;

            FormationPreset? preset;
            var stage = json["stage"]?.Value<string>();
            if (stage != null)
            {
                var run = ownerProcessor.ActiveFormation;
                if (run == null) return false;
                if (stage == "interrupted")
                {
                    run.RestartIncomplete();
                    // 中断后退出装备页面时，不能将未完成的编成保存到记录槽。
                    return context.OverridePipeline("""{"FC_InterruptedAfterEquip":{"enabled":true}}""");
                }
                if (stage == "complete")
                    return CompletePreset(run,
                        () => context.OverridePipeline("""{"SP_InitialFormation":{"enabled":false}}"""),
                        message => ownerProcessor.AddLog(message));
                if (stage != "begin" || run.Current is not { } current)
                {
                    ownerProcessor.AddLog($"[首次编队] {run.Error ?? "预设状态异常"}，停止当前作战");
                    return false;
                }

                preset = current;
                var overrides = MaaProcessor.BuildFormationOverrides(preset, true);
                if (!context.OverridePipeline(Newtonsoft.Json.JsonConvert.SerializeObject(overrides)))
                    return false;
                // 同一作战内每份预设独立计数，保留重启次数限制。
                for (var slot = 1; slot <= 6; slot++)
                    context.ClearHitCount($"FC_FindSword{slot}");
                ownerProcessor.AddLog($"[首次编队] 正在执行「{preset.GetDisplayName()}」");
            }
            else
            {
                var presetId = json["preset_id"]?.Value<int>() ?? 0;
                var presets = ownerProcessor.InstanceConfiguration.GetValue<List<FormationPreset>>(ConfigurationKeys.FormationPresets, []);
                preset = presets?.FirstOrDefault(p => p.Id == presetId && presetId > 0);
                if (preset == null)
                {
                    LoggerHelper.Error($"[FormationConfig] 未选择预设或预设不存在，编号 {presetId}");
                    return false;
                }
            }

            var formation = ownerProcessor.Formation;
            preset.EnsureSlots();

            // 普通编成模式要求填写 1 号位；部队记录模式只操作已有部队记录，不读取预设成员。
            if (!preset.UseGameFormationRecordOnly && !preset.SaveGameFormationRecordOnly
                && string.IsNullOrWhiteSpace(preset.Slots[0].Sword))
            {
                LoggerHelper.Error("[FormationConfig] 预设 1 号位未配置刀剑，任务失败");
                return false;
            }

            // 固化本次执行上下文
            formation.Reset();
            formation.Team = preset.Team;
            formation.ClearEquipment = preset.ClearEquipmentBeforeFormation;
            formation.SaveRecord = preset.SaveGameFormationRecordAfterFormation;
            for (int i = 0; i < 6; i++)
            {
                if (!preset.UseGameFormationRecordOnly)
                {
                    formation.Swords[i] = preset.Slots[i].Sword?.Trim() ?? "";
                    formation.Equips[i] = (preset.Slots[i].Equip ?? "").Replace(" ", "");
                    formation.Horses[i] = string.IsNullOrWhiteSpace(preset.Slots[i].Horse) ? "无" : preset.Slots[i].Horse.Trim();
                    formation.Treasures[i] = FormationOptions.ToOcrTreasureName(preset.Slots[i].Treasure?.Trim());
                }
            }
            formation.MemberSlots = Enumerable.Range(1, 6)
                .Where(i => !preset.UseGameFormationRecordOnly && !string.IsNullOrEmpty(formation.Swords[i - 1]))
                .ToList();

            LoggerHelper.Info(
                $"[FormationConfig] 预设「{preset.GetDisplayName()}」Team={formation.Team} " +
                $"仅用记录={preset.UseGameFormationRecordOnly} " +
                $"成员位={string.Join(",", formation.MemberSlots)} " +
                $"卸装备={formation.ClearEquipment} 保存记录={formation.SaveRecord}");
            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[FormationConfig] 手动停止");
            return false;
        }
        catch (Exception e)
        {
            LoggerHelper.Error($"[FormationConfig] Error: {e.Message}");
            return false;
        }
    }
}
