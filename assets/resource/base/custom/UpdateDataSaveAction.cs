using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using MFAAvalonia.Services;
using System;
using System.IO;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>将更新数据识别草稿提交到对应的正式配置。</summary>
public sealed class UpdateDataSaveAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(UpdateDataSaveAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var stage = ActionParamHelper.Parse(args.ActionParam)["stage"]?.ToObject<string>();
            var instanceId = ActionParamHelper.ResolveOwnerProcessor(context)?.InstanceId ?? "default";
            var honmaruId = HonmaruProfileService.GetBoundHonmaruId(instanceId);
            var draftFileName = stage switch
            {
                "warehouse" => "warehouse_scan.json",
                "swordbook" => "swordbook_scan.json",
                _ => null,
            };
            if (draftFileName == null)
            {
                LoggerHelper.Error("[更新数据] 保存阶段参数无效");
                return false;
            }

            var draftPath = HonmaruProfileService.GetDraftPath(draftFileName, instanceId);
            // 自定义回调可能来自原生线程，不能依赖任务启动时的 AsyncLocal 上下文自动传递。
            using var dataScope = HonmaruProfileService.PushScope(honmaruId);
            var saved = stage switch
            {
                "warehouse" => UpdateDataPersistenceService.TrySaveWarehouseDraft(draftPath),
                "swordbook" => UpdateDataPersistenceService.TrySaveSwordBookDraft(draftPath),
                _ => false,
            };
            if (!saved)
            {
                LoggerHelper.Error($"[更新数据] {(stage == "warehouse" ? "仓库" : "刀帐")}识别结果无效，未覆盖正式数据");
                return false;
            }

            LoggerHelper.Info($"[更新数据] {(stage == "warehouse" ? "仓库" : "刀帐")}数据已保存");
            return true;
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception exception)
        {
            LoggerHelper.Error($"[更新数据] 保存识别结果失败：{exception.Message}");
            return false;
        }
    }
}
