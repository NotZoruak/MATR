using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.Helper.ValueType;
using MFAAvalonia.ViewModels.Other;
using MFAAvalonia.ViewModels.Pages;
using MFAAvalonia.ViewModels.UsersControls.Settings;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>
/// 任务加载器
/// </summary>
public class TaskLoader(MaaInterface? maaInterface, TaskQueueViewModel taskQueueViewModel)
{
    public const string NEW_SEPARATOR = "<|||>";
    public const string OLD_SEPARATOR = ":";
    public static readonly string[] DefaultTaskQueueEntries =
    [
        "Expedition",
        "WakeHome",
        "DailyTask",
        "Sortie",
        "Activity",
        "Disassemble",
        "NewMix",
    ];


    /// <summary>
    /// 加载任务列表
    /// </summary>
    public void LoadTasks(
        List<MaaInterface.MaaInterfaceTask> tasks,
        ObservableCollection<DragItemViewModel> tasksSource,
        ref bool firstTask,
        IList<DragItemViewModel>? oldDrags = null)
    {
        var instanceConfig = taskQueueViewModel.Processor.InstanceConfiguration;
        var legacyGlobalOptions = instanceConfig.GetValue(
            ConfigurationKeys.GlobalOptionItems,
            new List<MaaInterface.MaaInterfaceSelectOption>()) ?? [];

        var currentTasks = instanceConfig.GetValue(ConfigurationKeys.CurrentTasks, new List<string>());

        if (currentTasks.Any(t => t.Contains(OLD_SEPARATOR) && !t.Contains(NEW_SEPARATOR)))
        {
            currentTasks = currentTasks
                .Select(item =>
                {
                    var parts = item.Split(OLD_SEPARATOR, 2);
                    return parts.Length == 2 ? $"{parts[0]}{NEW_SEPARATOR}{parts[1]}" : item;
                })
                .Distinct()
                .ToList();
        }
        // 如果传入了 oldDrags（用户当前的任务列表），优先使用它来保留用户的顺序和 check 状态
        // 只有当 oldDrags 为空时，才从配置中读取
        List<DragItemViewModel> drags;
        if (oldDrags != null && oldDrags.Count > 0)
        {
            drags = oldDrags.ToList();
        }
        else
        {
            var items = instanceConfig.GetValue(ConfigurationKeys.TaskItems, new List<MaaInterface.MaaInterfaceTask>()) ?? new List<MaaInterface.MaaInterfaceTask>();
            if (items.Count == 0 && currentTasks.Count == 0)
            {
                var defaultEntries = DefaultTaskQueueEntries.ToHashSet(StringComparer.Ordinal);
                drags = DefaultTaskQueueEntries
                    .Select(entry => tasks.LastOrDefault(task => task.Entry == entry)?.Clone())
                    .Where(task => task != null)
                    .Select(task =>
                    {
                        task!.Check = false;
                        task.Option?.ForEach(option => SetDefaultOptionValue(maaInterface, option));
                        return new DragItemViewModel(task) { OwnerViewModel = taskQueueViewModel };
                    })
                    .ToList();

                currentTasks = tasks
                    .Where(task => !defaultEntries.Contains(task.Entry ?? string.Empty))
                    .Select(task => $"{task.Name}{NEW_SEPARATOR}{task.Entry}")
                    .ToList();
            }
            else
            {
                drags = items.Select(interfaceItem => new DragItemViewModel(interfaceItem) { OwnerViewModel = taskQueueViewModel }).ToList();
            }
        }

        // 旧活动继续使用独立入口；仅依据本实例的迁移备份恢复曾被自动转换的项。
        if (maaInterface != null && !instanceConfig.GetValue("ActivityPagesRestored", false) && Directory.Exists(AppPaths.BackupDirectory))
        {
            var originals = new List<MaaInterface.MaaInterfaceTask>();
            foreach (var backup in Directory.EnumerateFiles(AppPaths.BackupDirectory, $"activity-migration-{instanceConfig.InstanceId}-*.json").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var snapshot = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(backup));
                    foreach (var key in snapshot["CurrentTasks"]?.ToObject<List<string>>() ?? [])
                        if (ActivityOptionMigration.IsLegacyEntry(key.Split(NEW_SEPARATOR, 2).LastOrDefault()) && !currentTasks.Contains(key))
                            currentTasks.Add(key);
                    var saved = snapshot["TaskItems"];
                    if (saved != null) originals.AddRange(JsonConvert.DeserializeObject<List<MaaInterface.MaaInterfaceTask>>(saved.ToString(),
                        new JsonSerializerSettings { Converters = { new MFAAvalonia.Helper.Converters.MaaInterfaceSelectOptionConverter(false) } }) ?? []);
                }
                catch (Exception exception) { LoggerHelper.Warning($"读取活动恢复备份失败：{exception.Message}"); }
            }
            var beforeRestore = JsonConvert.SerializeObject(drags.Where(item => !item.IsResourceOptionItem).Select(item => item.InterfaceItem));
            var restoredAny = false;
            foreach (var item in drags.Where(item => item.InterfaceItem?.Entry == "Activity"))
            {
                var task = item.InterfaceItem!;
                var original = originals.FirstOrDefault(old => ActivityOptionMigration.IsLegacyEntry(old.Entry)
                    && task.DisplayNameOverride == (old.DisplayNameOverride ?? old.Name));
                if (original == null) continue;
                item.InterfaceItem = ActivityOptionMigration.RestoreOriginal(task, original.Entry!, maaInterface);
                restoredAny = true;
                var originalKey = $"{item.InterfaceItem.Name}{NEW_SEPARATOR}{item.InterfaceItem.Entry}";
                if (!currentTasks.Contains(originalKey)) currentTasks.Add(originalKey);
                originals.Remove(original);
            }
            if (restoredAny)
            {
                File.WriteAllText(Path.Combine(AppPaths.BackupDirectory, $"activity-pages-before-restore-{Guid.NewGuid():N}.json"), beforeRestore);
                instanceConfig.SetValues(new Dictionary<string, object>
                {
                    [ConfigurationKeys.TaskItems] = drags.Where(item => !item.IsResourceOptionItem).Select(item => item.InterfaceItem!).ToList(),
                    [ConfigurationKeys.CurrentTasks] = currentTasks,
                    ["ActivityPagesRestored"] = true
                });
            }
        }

        var hasCurrentExpeditionSettings = drags
            .Select(item => item.InterfaceItem)
            .Any(item => item?.Entry == "Expedition" && item.Option?.Any(option => option.Name == "远征") == true);

        if (firstTask)
        {
            InitializeResources();
            firstTask = false;
        }

        var (updateList, removeList) = SynchronizeTaskItems(ref currentTasks, drags, tasks);

        instanceConfig.SetValue(ConfigurationKeys.CurrentTasks, currentTasks);
        
        updateList.RemoveAll(d => removeList.Contains(d));

        var logisticsTask = updateList
            .Select(item => item.InterfaceItem)
            .FirstOrDefault(item => item?.Name == "后勤" && item.Entry == "Expedition");
        var migratedLongTermPlan = ExpeditionOptionMigration.MigrateLegacyLongTermPlan(
            legacyGlobalOptions,
            logisticsTask,
            hasCurrentExpeditionSettings);
        if (migratedLongTermPlan && logisticsTask?.Option?.FirstOrDefault(option => option.Name == "远征") is { } expeditionOption)
            SetDefaultOptionValue(maaInterface, expeditionOption);

        if ((migratedLongTermPlan || hasCurrentExpeditionSettings)
            && legacyGlobalOptions.Any(option => option.Name == "长期远征计划"))
        {
            instanceConfig.SetValue(
                ConfigurationKeys.GlobalOptionItems,
                legacyGlobalOptions.Where(option => option.Name != "长期远征计划").ToList());
        }

        // 同步保存 TaskItems，确保多实例 fallback 时 CurrentTasks 和 TaskItems 一致
        // 避免非默认实例通过 fallback 读到已更新的 CurrentTasks 但旧的 TaskItems，
        // 导致新任务被误判为"已删除"
        // interface 加载失败时 maaInterface?.Task 为 null，此时不保存以免清空配置
        // 注意：必须用 .ToList() 物化 LINQ 查询，否则存入 Config 字典的是懒惰 IEnumerable，
        // 后续 GetValue<List<T>> 无法通过类型转换读取，会返回空列表
        if (maaInterface?.Task != null)
        {
            instanceConfig.SetValue(ConfigurationKeys.TaskItems,
                updateList.Where(m => !m.IsResourceOptionItem).Select(m => m.InterfaceItem).ToList());
        }

        UpdateViewModels(updateList, tasks, tasksSource);

        // preset 是用户显式应用的快照，不是初始化默认值。全新实例继续使用 task.default_check；
        // 基于 preset 创建的实例由 MaaProcessorManager 在实例创建流程中显式应用对应 preset。
    }

    private void InitializeResources()
    {
        var allResources = maaInterface?.Resources.Values.Count > 0
            ? maaInterface.Resources.Values.ToList()
            :
            [
                new()
                {
                    Name = "Default",
                    Path = [MaaProcessor.ResourceBase]
                }
            ];

        // 获取当前控制器的名称
        var currentControllerName = GetCurrentControllerName();

        // 根据控制器过滤资源
        var filteredResources = FilterResourcesByController(allResources, currentControllerName);

        foreach (var resource in filteredResources)
        {
            resource.InitializeDisplayName();
            // 初始化资源的 SelectOptions
            InitializeResourceSelectOptions(resource, maaInterface, taskQueueViewModel.Processor.InstanceConfiguration);
        }
        taskQueueViewModel.CurrentResources = new ObservableCollection<MaaInterface.MaaInterfaceResource>(filteredResources);
        taskQueueViewModel.CurrentResource = taskQueueViewModel.Processor.InstanceConfiguration.GetValue(ConfigurationKeys.Resource, string.Empty);
        if (taskQueueViewModel.CurrentResources.Count > 0 && taskQueueViewModel.CurrentResources.All(r => r.Name != taskQueueViewModel.CurrentResource))
            taskQueueViewModel.CurrentResource = taskQueueViewModel.CurrentResources[0].Name ?? "Default";

        // 初始化 global_option 的 SelectOptions（同时填充 Interface.GlobalSelectOptions 供 MergeGlobalOptionParams 使用）
        InitializeGlobalSelectOptions();

        // 初始化当前控制器的 SelectOptions（供 MergeControllerOptionParams 使用）
        InitializeControllerSelectOptions();
    }

    /// <summary>
    /// 初始化 global_option 的 SelectOptions，并同步到 Interface.GlobalSelectOptions
    /// </summary>
    private void InitializeGlobalSelectOptions()
    {
        if (maaInterface == null || maaInterface.GlobalOption == null || maaInterface.GlobalOption.Count == 0)
        {
            if (maaInterface != null)
                maaInterface.GlobalSelectOptions = null;
            return;
        }

        var config = taskQueueViewModel.Processor.InstanceConfiguration;
        var savedGlobalOptions = config.GetValue(
            ConfigurationKeys.GlobalOptionItems,
            new List<MaaInterface.MaaInterfaceSelectOption>());
        var savedDict = savedGlobalOptions?.ToDictionary(o => o.Name ?? string.Empty)
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        var existingDict = maaInterface.GlobalSelectOptions?.ToDictionary(o => o.Name ?? string.Empty)
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        var legacyPackageName = savedDict.TryGetValue("卡死重启", out var legacyRestartOption)
            ? legacyRestartOption.SubOptions?.FirstOrDefault(o => o.Name == "目标应用")?.Data?.GetValueOrDefault("package_name")
            : null;
        var migratedClientPackage = ClientPackageSettings.MigrateLegacyPackageName(legacyPackageName);

        maaInterface.GlobalSelectOptions = maaInterface.GlobalOption.Select(optionName =>
        {
            if (savedDict.TryGetValue(optionName, out var saved))
            {
                var savedOption = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = saved.Name,
                    Index = saved.Index,
                    Data = saved.Data != null ? new Dictionary<string, string?>(saved.Data) : null,
                    SelectedCases = saved.SelectedCases != null ? new List<string>(saved.SelectedCases) : null,
                    SubOptions = saved.SubOptions != null ? CloneSubOptions(saved.SubOptions) : null,
                };
                SetDefaultOptionValue(maaInterface, savedOption);
                return savedOption;
            }
            if (existingDict.TryGetValue(optionName, out var existing))
            {
                SetDefaultOptionValue(maaInterface, existing);
                return existing;
            }
            if (optionName == "客户端类型" && !string.IsNullOrWhiteSpace(legacyPackageName))
            {
                var migratedOption = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = optionName,
                    Index = migratedClientPackage.Type == ClientPackageType.Other ? 1 : 0,
                    SubOptions = migratedClientPackage.Type == ClientPackageType.Other
                        ? [new MaaInterface.MaaInterfaceSelectOption
                        {
                            Name = "其它客户端包名",
                            Data = new Dictionary<string, string?>
                            {
                                ["package_name"] = migratedClientPackage.CustomPackageName,
                            },
                        }]
                        : null,
                };
                SetDefaultOptionValue(maaInterface, migratedOption);
                return migratedOption;
            }
            var opt = new MaaInterface.MaaInterfaceSelectOption { Name = optionName };
            SetDefaultOptionValue(maaInterface, opt);
            return opt;
        }).ToList();

        if (!string.IsNullOrWhiteSpace(legacyPackageName))
            config.SetValue(ConfigurationKeys.GlobalOptionItems, maaInterface.GlobalSelectOptions);
    }

    /// <summary>
    /// 初始化资源的 SelectOptions（从 Option 字符串列表转换为 MaaInterfaceSelectOption 列表）
    /// 只初始化顶级选项，子选项会在运行时由 UpdateSubOptions 动态创建
    /// 会保留已有的值并从配置中恢复保存的值
    /// </summary>
    public static void InitializeResourceSelectOptions(MaaInterface.MaaInterfaceResource resource, MaaInterface? maaInterface, InstanceConfiguration config)
    {
        if (resource.Option == null || resource.Option.Count == 0)
        {
            resource.SelectOptions = null;
            return;
        }

        // 收集所有子选项名称（这些选项不应该在顶级初始化）
        var subOptionNames = new HashSet<string>();
        foreach (var optionName in resource.Option)
        {
            if (maaInterface?.Option?.TryGetValue(optionName, out var interfaceOption) == true)
            {
                if (interfaceOption.Cases != null)
                {
                    foreach (var caseOption in interfaceOption.Cases)
                    {
                        if (caseOption.Option != null)
                        {
                            foreach (var subOptionName in caseOption.Option)
                            {
                                subOptionNames.Add(subOptionName);
                            }
                        }
                    }
                }
            }
        }

        // 获取已保存的配置
        var savedResourceOptions = config.GetValue(
            ConfigurationKeys.ResourceOptionItems,
            new Dictionary<string, List<MaaInterface.MaaInterfaceSelectOption>>());

        Dictionary<string, MaaInterface.MaaInterfaceSelectOption>? savedDict = null;
        if (savedResourceOptions.TryGetValue(resource.Name ?? string.Empty, out var savedOptions) && savedOptions != null)
        {
            savedDict = savedOptions.ToDictionary(o => o.Name ?? string.Empty);
        }

        // 保留已有的 SelectOptions 值
        var existingDict = resource.SelectOptions?.ToDictionary(o => o.Name ?? string.Empty)
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        // 只初始化顶级选项（不是子选项的选项）
        resource.SelectOptions = resource.Option
            .Where(optionName => !subOptionNames.Contains(optionName))
            .Select(optionName =>
            {
                // 配置文件中的值属于当前实例，应优先于 Interface 上其他实例留下的运行时状态。
                if (savedDict?.TryGetValue(optionName, out var savedOpt) == true)
                {
                    // 克隆保存的选项，避免引用问题
                    var clonedOpt = new MaaInterface.MaaInterfaceSelectOption
                    {
                        Name = savedOpt.Name,
                        Index = savedOpt.Index,
                        Data = savedOpt.Data != null ? new Dictionary<string, string?>(savedOpt.Data) : null,
                        SubOptions = savedOpt.SubOptions != null ? CloneSubOptions(savedOpt.SubOptions) : null,
                        SelectedCases = savedOpt.SelectedCases != null ? new List<string>(savedOpt.SelectedCases) : null,
                    };
                    SetDefaultOptionValue(maaInterface, clonedOpt);
                    return clonedOpt;
                }
                if (existingDict.TryGetValue(optionName, out var existingOpt))
                {
                    SetDefaultOptionValue(maaInterface, existingOpt);
                    return existingOpt;
                }
                // 最后创建新的并设置默认值
                var selectOption = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = optionName
                };
                SetDefaultOptionValue(maaInterface, selectOption);
                return selectOption;
            }).ToList();
    }

    /// <summary>
    /// 克隆子选项列表
    /// </summary>
    private static List<MaaInterface.MaaInterfaceSelectOption> CloneSubOptions(List<MaaInterface.MaaInterfaceSelectOption> subOptions)
    {
        return subOptions.Select(opt => new MaaInterface.MaaInterfaceSelectOption
        {
            Name = opt.Name,
            Index = opt.Index,
            Data = opt.Data != null ? new Dictionary<string, string?>(opt.Data) : null,
            SubOptions = opt.SubOptions != null ? CloneSubOptions(opt.SubOptions) : null,
            SelectedCases = opt.SelectedCases != null ? new List<string>(opt.SelectedCases) : null,
        }).ToList();
    }
    /// <summary>
    /// 获取当前控制器的名称
    /// </summary>
    public string? GetCurrentControllerName()
    {
        return GetControllerName(taskQueueViewModel.CurrentController, maaInterface);
    }

    public static string? GetControllerName(MaaControllerTypes currentControllerType, MaaInterface? maaInterface)
    {
        var controllerTypeKey = currentControllerType.ToJsonKey();

        // 从 interface 的 controller 配置中查找匹配的控制器
        var controller = maaInterface?.Controller?.Find(c =>
            c.Type != null && c.Type.Equals(controllerTypeKey, StringComparison.OrdinalIgnoreCase));

        return controller?.Name;
    }

    /// <summary>
    /// 根据控制器过滤资源
    /// </summary>
    /// <param name="resources">所有资源列表</param>
    /// <param name="controllerName">当前控制器名称</param>
    /// <returns>过滤后的资源列表</returns>
    public static List<MaaInterface.MaaInterfaceResource> FilterResourcesByController(
        List<MaaInterface.MaaInterfaceResource> resources,
        string? controllerName)
    {
        return resources.Where(r =>
        {
            // 如果资源没有指定 controller，则支持所有控制器
            if (r.Controller == null || r.Controller.Count == 0)
                return true;

            // 如果当前控制器名称为空，则显示所有资源
            if (string.IsNullOrWhiteSpace(controllerName))
                return true;

            // 检查资源是否支持当前控制器
            return r.Controller.Any(c =>
                c.Equals(controllerName, StringComparison.OrdinalIgnoreCase));
        }).ToList();
    }

    private (List<DragItemViewModel> updateList, List<DragItemViewModel> removeList) SynchronizeTaskItems(
        ref List<string> currentTasks,
        IList<DragItemViewModel> drags,
        List<MaaInterface.MaaInterfaceTask> tasks)
    {
        var instanceConfig = taskQueueViewModel.Processor.InstanceConfiguration;
        var presetKey = instanceConfig.GetValue(ConfigurationKeys.InstancePresetKey, string.Empty);
        var presetTaskNames = ResolvePresetTaskNames(presetKey);

        // 使用 HashSet 去重，解决 currentTasks 可能存在重复项的问题
        var currentTaskSet = new HashSet<string>(currentTasks);

        var removeList = new List<DragItemViewModel>();
        var updateList = new List<DragItemViewModel>();

        var taskDict = tasks
            .GroupBy(t => (t.Name, t.Entry))
            .ToDictionary(group => group.Key, group => group.Last());

        var taskByEntry = tasks
            .Where(t => !string.IsNullOrWhiteSpace(t.Entry))
            .GroupBy(t => t.Entry!)
            .ToDictionary(group => group.Key, group => group.Last());

        foreach (var oldItem in drags)
        {
            var key = (oldItem.InterfaceItem?.Name, oldItem.InterfaceItem?.Entry);

            if (taskDict.TryGetValue(key, out var exact))
            {
                UpdateExistingItem(oldItem, exact);
                updateList.Add(oldItem);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(oldItem.InterfaceItem?.Entry)
                && taskByEntry.TryGetValue(oldItem.InterfaceItem.Entry!, out var byEntry))
            {
                UpdateExistingItem(oldItem, byEntry, true);
                updateList.Add(oldItem);
                continue;
            }

            // 特殊任务（如倒计时、系统通知等）不在 interface 定义中，但需要保留
            if (!string.IsNullOrWhiteSpace(oldItem.InterfaceItem?.Entry)
                && AddTaskDialogViewModel.SpecialActionNames.Contains(oldItem.InterfaceItem.Entry!))
            {
                // 强制更新 Description 为当前的 i18n key，兼容旧版保存的文本格式
                oldItem.InterfaceItem.Description = AddTaskDialogViewModel.GetSpecialTaskDescription(oldItem.InterfaceItem.Entry!);
                updateList.Add(oldItem);
                continue;
            }

            removeList.Add(oldItem);
        }

        var existingKeys = new HashSet<string>(
            updateList.Select(item => $"{item.InterfaceItem?.Name}{NEW_SEPARATOR}{item.InterfaceItem?.Entry}"));

        // 计算用户手动删除的任务集合：
        // 在 currentTaskSet 中存在（用户见过）但不在 existingKeys 中（不在当前任务列表）的任务
        var deletedTaskKeys = new HashSet<string>(
            currentTaskSet.Where(key => !existingKeys.Contains(key)));

        // 用新的 HashSet 重建 currentTasks，确保无重复
        var newCurrentTasks = new HashSet<string>(existingKeys);
        // 保留已删除任务的记录，防止重启后被重新添加
        newCurrentTasks.UnionWith(deletedTaskKeys);

        foreach (var task in tasks)
        {
            var historyKey = $"{task.Name}{NEW_SEPARATOR}{task.Entry}";
            
            if (existingKeys.Contains(historyKey))
            {
                newCurrentTasks.Add(historyKey);
                continue;
            }
            
            // 用户之前见过并手动删除的任务，不再自动添回
            if (deletedTaskKeys.Contains(historyKey))
            {
                continue;
            }

            if (presetTaskNames != null
                && (string.IsNullOrWhiteSpace(task.Name) || !presetTaskNames.Contains(task.Name)))
            {
                continue;
            }
    
            // 真正的新任务：不在 existingKeys 中，也不在 deletedTaskKeys 中
            var clonedTask = task.Clone();
            var newItem = new DragItemViewModel(clonedTask) { OwnerViewModel = taskQueueViewModel };
            if (clonedTask.Option != null)
            {
                clonedTask.Option.ForEach(option => SetDefaultOptionValue(maaInterface, option));
            }
            updateList.Add(newItem);
            existingKeys.Add(historyKey);
            newCurrentTasks.Add(historyKey);
        }

        currentTasks = newCurrentTasks.ToList();
        return (updateList, removeList);
    }

    private HashSet<string>? ResolvePresetTaskNames(string? presetKey)
    {
        if (string.IsNullOrWhiteSpace(presetKey))
            return null;

        var preset = maaInterface?.Preset?.FirstOrDefault(p => string.Equals(p.Name, presetKey, StringComparison.Ordinal));
        if (preset?.Task == null)
            return new HashSet<string>(StringComparer.Ordinal);

        return preset.Task
            .Where(t => !string.IsNullOrWhiteSpace(t.Name))
            .Select(t => t.Name!)
            .ToHashSet(StringComparer.Ordinal);
    }


    private void UpdateExistingItem(DragItemViewModel oldItem, MaaInterface.MaaInterfaceTask newItem, bool updateName = false)
    {
        if (oldItem.InterfaceItem == null) return;
        if (updateName && oldItem.InterfaceItem.Entry != "Activity") oldItem.InterfaceItem.Name = newItem.Name;
        else if (oldItem.InterfaceItem.Name != newItem.Name) return;

        oldItem.InterfaceItem.Entry = newItem.Entry;
        oldItem.InterfaceItem.Label = newItem.Label;
        oldItem.InterfaceItem.PipelineOverride = newItem.PipelineOverride;
        oldItem.InterfaceItem.Description = newItem.Description;
        oldItem.InterfaceItem.Document = newItem.Document;
        oldItem.InterfaceItem.Repeatable = newItem.Repeatable;
        oldItem.InterfaceItem.Resource = newItem.Resource;
        oldItem.InterfaceItem.Controller = newItem.Controller;
        oldItem.InterfaceItem.Icon = newItem.Icon;

        // 更新图标
        oldItem.InterfaceItem.InitializeIcon();
        oldItem.ResolvedIcon = oldItem.InterfaceItem.ResolvedIcon;
        oldItem.HasIcon = oldItem.InterfaceItem.HasIcon;

        // 更新显示名称（保留自定义重命名/备注）
        oldItem.RefreshDisplayName();

        UpdateAdvancedOptions(oldItem, newItem);
        MigrateSortieRepeatCount(oldItem.InterfaceItem);
        ActivityTaskResolver.MigrateSelection(oldItem.InterfaceItem);
        UpdateOptions(oldItem, newItem);
        // 未选中的活动配置不会经过 UpdateOptions，也要在再次保存队列前迁移。
        if (oldItem.InterfaceItem.InactiveActivityOptions is { } profiles)
        {
            foreach (var profile in profiles.Values)
                if (profile.FirstOrDefault(o => o.Name == "A_补充刀装") is { } supply)
                    SetDefaultOptionValue(maaInterface, supply);
        }
        ActivityTaskResolver.InitializeProfiles(oldItem.InterfaceItem);

        // 更新 IsVisible 属性，确保设置图标的可见性正确
        oldItem.IsVisible = oldItem.InterfaceItem is { Advanced.Count: > 0 }
            || oldItem.InterfaceItem is { Option.Count: > 0 }
            || oldItem.InterfaceItem.Repeatable == true
            || !string.IsNullOrWhiteSpace(oldItem.InterfaceItem.Description)
            || oldItem.InterfaceItem.Document is { Count: > 0 };
    }

    /// <summary>
    /// 把合战场旧「异去_重复次数」下级选项里的轮数迁移到任务级重复次数。
    /// 旧版合战场不可重复，任务级次数恒为接口默认值，因此迁移时可以直接覆盖；
    /// 迁移后移除旧下级选项，避免下次启动再次覆盖用户在任务设置里填写的次数。
    /// </summary>
    private static void MigrateSortieRepeatCount(MaaInterface.MaaInterfaceTask? task)
    {
        if (task?.Option == null) return;
        if (!string.Equals(task.Entry, SortieRepeatCountMigration.SortieEntry, StringComparison.Ordinal)) return;

        var modeOption = task.Option.FirstOrDefault(option => option.Name == "过去/异去");
        if (modeOption?.SubOptions == null) return;

        var legacyOption = modeOption.SubOptions.FirstOrDefault(option => option.Name == "异去_重复次数");
        if (legacyOption == null) return;

        if (legacyOption.Data != null
            && legacyOption.Data.TryGetValue("repeat_count", out var legacyValue)
            && SortieRepeatCountMigration.TryResolve(task.Entry, legacyValue, out var repeatCount))
        {
            task.RepeatCount = repeatCount;
            LoggerHelper.Info($"[常驻作战] 轮数迁移：旧下级选项 {legacyValue} → 任务级重复次数 {repeatCount}");
        }

        modeOption.SubOptions.Remove(legacyOption);
    }


    private void UpdateAdvancedOptions(DragItemViewModel oldItem, MaaInterface.MaaInterfaceTask newItem)
    {
        if (newItem.Advanced != null)
        {
            var tempDict = oldItem.InterfaceItem?.Advanced?.ToDictionary(t => t.Name) ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectAdvanced>();
            var advanceds = JsonConvert.DeserializeObject<List<MaaInterface.MaaInterfaceSelectAdvanced>>(JsonConvert.SerializeObject(newItem.Advanced));
            oldItem.InterfaceItem!.Advanced = advanceds?.Select(opt =>
            {
                if (tempDict.TryGetValue(opt.Name ?? string.Empty, out var existing)) opt.Data = existing.Data;
                return opt;
            }).ToList();
        }
        else oldItem.InterfaceItem!.Advanced = null;
    }

    private void UpdateOptions(DragItemViewModel oldItem, MaaInterface.MaaInterfaceTask newItem)
    {
        if (newItem.Option != null)
        {
            var existingDict = new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>(StringComparer.Ordinal);
            foreach (var existingOption in oldItem.InterfaceItem?.Option ?? [])
            {
                var normalizedName = CheckboxOptionMigration.NormalizeName(existingOption.Name) ?? string.Empty;
                if (!existingDict.ContainsKey(normalizedName) || existingOption.Name == normalizedName)
                    existingDict[normalizedName] = existingOption;
            }

            var newOptions = new List<MaaInterface.MaaInterfaceSelectOption>();

            foreach (var newOpt in newItem.Option)
            {
                var optName = newOpt.Name ?? string.Empty;

                if (existingDict.TryGetValue(optName, out var existing))
                {
                    if (ExpeditionOptionMigration.MigrateLegacyNaibanSkipCondition(existing))
                        LoggerHelper.Info("[配置迁移] 已迁移内番耕作加成跳过条件");

                    // 保留原有对象，只更新必要的属性（如果interface 定义变了需要调整）
                    // 这样 UI 控件的事件处理器仍然引用同一个对象，用户的修改能正确反映
                    if ((maaInterface?.Option?.TryGetValue(optName, out var io) ?? false) && io.Cases is { Count: > 0 })
                    {
                        CheckboxOptionMigration.Apply(existing, io);
                        // 只有当 Index 超出范围时才调整
                        if (existing.Index.HasValue && existing.Index.Value >= io.Cases.Count)
                        {
                            existing.Index = io.Cases.Count - 1;
                        }
                    }
                    // 为旧配置补齐隐式默认值和默认子树，避免“界面默认显示第 0 项，
                    // 但模型里的 Index/SubOptions 实际还是空”的情况。
                    SetDefaultOptionValue(maaInterface, existing);
                    newOptions.Add(existing);
                }
                else
                {
                    // 新增的选项，创建新对象并设置默认值
                    var opt = new MaaInterface.MaaInterfaceSelectOption
                    {
                        Name = newOpt.Name,
                        Index = ResolveAddedOptionIndex(
                            optName,
                            newOpt.Index,
                            existingDict,
                            maaInterface),
                        Data = newOpt.Data != null ? new Dictionary<string, string?>(newOpt.Data) : null
                    };
                    SetDefaultOptionValue(maaInterface, opt);
                    newOptions.Add(opt);
                }
            }

            // 综合任务保留未知配置，后续升级仍可恢复用户数据。
            if (oldItem.InterfaceItem?.Entry == "Activity")
                newOptions.AddRange(existingDict.Values.Where(o => !newOptions.Any(n => n.Name == o.Name)));
            oldItem.InterfaceItem!.Option = newOptions;
        }
        else oldItem.InterfaceItem!.Option = null;
    }

    private static int? ResolveAddedOptionIndex(
        string optionName,
        int? proposedIndex,
        Dictionary<string, MaaInterface.MaaInterfaceSelectOption> existingOptions,
        MaaInterface? maaInterface)
    {
        const string recordSuffix = "_部队记录";
        if (proposedIndex.HasValue || !optionName.EndsWith(recordSuffix, StringComparison.Ordinal))
            return proposedIndex;

        var teamOptionName = string.Concat(
            optionName.AsSpan(0, optionName.Length - recordSuffix.Length),
            "_选择部队");
        if (!existingOptions.TryGetValue(teamOptionName, out var teamOption)
            || teamOption.Index is not int teamIndex)
        {
            return proposedIndex;
        }

        if (maaInterface?.Option?.TryGetValue(optionName, out var recordOption) == true
            && recordOption.Cases is { Count: > 0 } cases)
        {
            return Math.Clamp(teamIndex, 0, cases.Count - 1);
        }

        return teamIndex;
    }

    private List<MaaInterface.MaaInterfaceSelectOption> MergeSubOptions(List<MaaInterface.MaaInterfaceSelectOption> existingSubOptions)
    {
        return existingSubOptions.Select(subOpt =>
        {
            var newSubOpt = new MaaInterface.MaaInterfaceSelectOption
            {
                Name = subOpt.Name,
                Index = subOpt.Index,
                SelectedCases = subOpt.SelectedCases != null ? [.. subOpt.SelectedCases] : null,
                Data = subOpt.Data?.Count > 0 ? new Dictionary<string, string?>(subOpt.Data) : null
            };
            if ((maaInterface?.Option?.TryGetValue(subOpt.Name ?? string.Empty, out var sio) ?? false) && sio.Cases is { Count: > 0 })
            {
                CheckboxOptionMigration.Apply(newSubOpt, sio);
                if (!sio.IsCheckbox) newSubOpt.Index = Math.Min(subOpt.Index ?? 0, sio.Cases.Count - 1);
            }
            if (subOpt.SubOptions?.Count > 0) newSubOpt.SubOptions = MergeSubOptions(subOpt.SubOptions);
            return newSubOpt;
        }).ToList();
    }

    public static void SetDefaultOptionValue(MaaInterface? @interface, MaaInterface.MaaInterfaceSelectOption option)
    {
        SetDefaultOptionValue(@interface, option, new HashSet<string>(StringComparer.Ordinal));
    }

    private static void SetDefaultOptionValue(
        MaaInterface? @interface,
        MaaInterface.MaaInterfaceSelectOption option,
        HashSet<string> optionPath)
    {
        option.Name = CheckboxOptionMigration.NormalizeName(option.Name);
        if (!(@interface?.Option?.TryGetValue(option.Name ?? string.Empty, out var io) ?? false)) return;
        var hasName = !string.IsNullOrEmpty(option.Name);
        if (hasName && !optionPath.Add(option.Name!))
        {
            LoggerHelper.Warning($"检测到循环嵌套的 option，已跳过默认子选项展开：{string.Join(" -> ", optionPath)} -> {option.Name}");
            return;
        }

        try
        {
            ActivityGoalPtSettings.MigrateDateOptions(option);
            MigrateEquipmentSupply(@interface, option, optionPath);
            CheckboxOptionMigration.Apply(option, io);
            var defaultIndex = io.Cases?.FindIndex(c => c.Name == io.DefaultCase) ?? -1;
            if (defaultIndex != -1 && option.Index == null && !io.IsCheckbox)
            {
                option.Index = defaultIndex;
            }
            else if (!io.IsInput && !io.IsHotkey && !io.IsCheckbox && io.Cases is { Count: > 0 } && option.Index == null)
            {
                // 若未显式声明 default_case，UI 会按第 0 个 case 展示，
                // 数据层也需要同步落成 0，执行合并时才能命中默认分支。
                option.Index = 0;
            }
            if (io.IsInput && io.Inputs != null)
            {
                option.Data ??= new Dictionary<string, string?>();
                foreach (var input in io.Inputs)
                    if (!string.IsNullOrEmpty(input.Name) && !option.Data.ContainsKey(input.Name))
                        option.Data[input.Name] = input.Default ?? string.Empty;
            }
            if (io.IsHotkey && io.Hotkeys != null)
            {
                option.Data ??= new Dictionary<string, string?>();
                foreach (var hotkey in io.Hotkeys)
                    if (!string.IsNullOrEmpty(hotkey.Name) && !option.Data.ContainsKey(hotkey.Name))
                        option.Data[hotkey.Name] = hotkey.Default ?? string.Empty;
            }
            // checkbox 类型：从 DefaultCases 初始化 SelectedCases
            if (io.IsCheckbox)
            {
                CheckboxOptionMigration.Apply(option, io);
                option.SelectedCases ??= new List<string>(io.DefaultCases ?? new List<string>());
            }

            EnsureDefaultSubOptions(@interface, option, io, optionPath);
        }
        finally
        {
            if (hasName)
            {
                optionPath.Remove(option.Name!);
            }
        }
    }

    private static void MigrateEquipmentSupply(
        MaaInterface definition,
        MaaInterface.MaaInterfaceSelectOption supply,
        HashSet<string> optionPath)
    {
        const string suffix = "补充刀装";
        if (supply.Name?.EndsWith("_" + suffix, StringComparison.Ordinal) != true
            || supply.SubOptions is not { Count: > 0 } children) return;

        var prefix = supply.Name[..^suffix.Length];
        var methodName = prefix + "刀装补充方式";
        var fallback = children.FirstOrDefault(o => o.Name == prefix + "记录不足时自动装备刀装");
        if (fallback == null || definition.Option?.ContainsKey(methodName) != true) return;

        // 整体移动原开关及其远程刀装设置。即使补充刀装未勾选，也保留齿轮中的选择。
        var method = children.FirstOrDefault(o => o.Name == methodName);
        if (method == null)
        {
            method = new() { Name = methodName };
            children.Add(method);
        }
        method.SubOptions ??= [];
        if (!method.SubOptions.Any(o => o.Name == fallback.Name))
            method.SubOptions.Add(fallback);
        children.Remove(fallback);
        SetDefaultOptionValue(definition, method, optionPath);
    }

    private static void EnsureDefaultSubOptions(
        MaaInterface? @interface,
        MaaInterface.MaaInterfaceSelectOption option,
        MaaInterface.MaaInterfaceOption interfaceOption,
        HashSet<string> optionPath)
    {
        if (@interface?.Option == null || interfaceOption.Cases == null || interfaceOption.Cases.Count == 0)
            return;

        option.SubOptions ??= new List<MaaInterface.MaaInterfaceSelectOption>();

        IEnumerable<string> activeSubOptionNames = Array.Empty<string>();
        if (interfaceOption.IsCheckbox)
        {
            var selectedCases = option.SelectedCases ?? new List<string>();
            activeSubOptionNames = interfaceOption.Cases
                .Where(caseItem => !string.IsNullOrEmpty(caseItem.Name) && selectedCases.Contains(caseItem.Name!))
                .SelectMany(caseItem => caseItem.Option ?? Enumerable.Empty<string>());
        }
        else if (option.Index is int index && index >= 0 && index < interfaceOption.Cases.Count)
        {
            activeSubOptionNames = interfaceOption.Cases[index].Option ?? Enumerable.Empty<string>();
        }

        foreach (var subOptionName in activeSubOptionNames.Distinct())
        {
            if (string.IsNullOrEmpty(subOptionName))
            {
                continue;
            }

            if (optionPath.Contains(subOptionName))
            {
                LoggerHelper.Warning($"检测到循环嵌套的 option，已跳过默认子选项展开：{string.Join(" -> ", optionPath)} -> {subOptionName}");
                option.SubOptions.RemoveAll(o => o.Name == subOptionName);
                continue;
            }

            var subOption = option.SubOptions.FirstOrDefault(o => o.Name == subOptionName);
            if (subOption == null)
            {
                subOption = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = subOptionName
                };
                option.SubOptions.Add(subOption);
            }

            SetDefaultOptionValue(@interface, subOption, optionPath);
        }
    }

    private void UpdateViewModels(IList<DragItemViewModel> drags, List<MaaInterface.MaaInterfaceTask> tasks, ObservableCollection<DragItemViewModel> tasksSource)
    {
        // 克隆任务对象，避免多实例共享同一个 MaaInterfaceTask 对象
        var newItems = tasks.Select(t => new DragItemViewModel(t.Clone()) { OwnerViewModel = taskQueueViewModel }).ToList();
        foreach (var item in newItems)
        {
            if (item.InterfaceItem?.Option != null && !drags.Any())
                item.InterfaceItem.Option.ForEach(option => SetDefaultOptionValue(maaInterface, option));
        }

        // 检查当前资源是否有全局选项配置
        var currentResourceName = taskQueueViewModel.CurrentResource;
        var currentResource = taskQueueViewModel.CurrentResources
            .FirstOrDefault(r => r.Name == currentResourceName);

        // 创建最终的任务列表
        var finalItems = new List<DragItemViewModel>();

        // PI v2.8.0 setting：复用现有 option 渲染器生成独立设置分区。
        foreach (var setting in maaInterface?.Setting ?? [])
        {
            var settingItem = CreateSettingItem(setting, drags);
            if (settingItem != null) finalItems.Add(settingItem);
        }

        // MATR: 全局选项仅在设置区的“全局”页呈现，不能作为可执行任务显示。
        // 如果当前资源有 option 配置，在设置项后添加资源设置项。
        if (currentResource?.Option is {Count: > 0})
        {
            var resourceOptionItem = CreateResourceOptionItem(currentResource, drags);
            if (resourceOptionItem != null)
            {
                finalItems.Add(resourceOptionItem);
            }
        }

        // 如果当前控制器有 option 配置，在资源选项后添加控制器设置项
        var currentControllerObj = GetCurrentControllerObject();
        if (currentControllerObj?.Option is { Count: > 0 } && currentControllerObj.SelectOptions is { Count: > 0 })
        {
            var controllerOptionItem = CreateControllerOptionItem(currentControllerObj, drags);
            if (controllerOptionItem != null)
                finalItems.Add(controllerOptionItem);
        }

        // 添加普通任务项
        if (drags.Any())
        {
            // 过滤掉已存在的资源设置项，避免重复
            finalItems.AddRange(drags.Where(d => !d.IsResourceOptionItem));
        }

        // UI 线程更新集合，确保 TaskList 刷新
        DispatcherHelper.RunOnMainThread(() =>
        {
            tasksSource.Clear();
            foreach (var item in newItems) tasksSource.Add(item);

            taskQueueViewModel.TaskItemViewModels.Clear();
            foreach (var item in finalItems)
            {
                taskQueueViewModel.TaskItemViewModels.Add(item);
            }

            // 根据当前资源更新任务的可见性
            taskQueueViewModel.UpdateTasksForResource(currentResourceName);
        });
    }

    private DragItemViewModel? CreateSettingItem(MaaInterface.MaaInterfaceSetting setting, IList<DragItemViewModel>? existingDrags)
    {
        if (setting.Option is not { Count: > 0 }) return null;
        var syntheticName = $"__Setting__{setting.Name}";
        var existing = existingDrags?.FirstOrDefault(d => d.IsResourceOptionItem && d.ResourceItem?.Name == syntheticName);
        if (existing != null) return existing;

        var saved = taskQueueViewModel.Processor.InstanceConfiguration.GetValue(
            ConfigurationKeys.ResourceOptionItems,
            new Dictionary<string, List<MaaInterface.MaaInterfaceSelectOption>>());
        var savedOptions = saved.GetValueOrDefault(syntheticName)?.ToDictionary(x => x.Name ?? string.Empty);
        var options = setting.Option.Select(name =>
        {
            var value = savedOptions?.GetValueOrDefault(name) ?? new MaaInterface.MaaInterfaceSelectOption { Name = name };
            SetDefaultOptionValue(maaInterface, value);
            return value;
        }).ToList();
        var synthetic = new MaaInterface.MaaInterfaceResource
        {
            Name = syntheticName,
            Label = setting.Label ?? setting.Name,
            Description = setting.Description,
            Icon = setting.Icon,
            SelectOptions = options
        };
        synthetic.InitializeDisplayName();
        return new DragItemViewModel(synthetic)
        {
            OwnerViewModel = taskQueueViewModel,
            IsVisible = true,
            EnableSetting = setting.DefaultExpand ?? true
        };
    }

    /// <summary>
    /// 获取当前控制器对象
    /// </summary>
    private MaaInterface.MaaResourceController? GetCurrentControllerObject()
    {
        var controllerName = GetCurrentControllerName();
        if (string.IsNullOrWhiteSpace(controllerName)) return null;
        return maaInterface?.Controller?.Find(c =>
            c.Name != null && c.Name.Equals(controllerName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 初始化当前控制器的 SelectOptions，供 MergeControllerOptionParams 使用
    /// </summary>
    private void InitializeControllerSelectOptions()
    {
        var controller = GetCurrentControllerObject();
        if (controller?.Option == null || controller.Option.Count == 0)
        {
            if (controller != null) controller.SelectOptions = null;
            return;
        }

        var config = taskQueueViewModel.Processor.InstanceConfiguration;
        var savedOptions = config.GetValue(
            ConfigurationKeys.ControllerOptionItems,
            new Dictionary<string, List<MaaInterface.MaaInterfaceSelectOption>>());

        Dictionary<string, MaaInterface.MaaInterfaceSelectOption>? savedDict = null;
        if (savedOptions.TryGetValue(controller.Name ?? string.Empty, out var savedList) && savedList != null)
            savedDict = savedList.ToDictionary(o => o.Name ?? string.Empty);

        var existingDict = controller.SelectOptions?.ToDictionary(o => o.Name ?? string.Empty)
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        controller.SelectOptions = controller.Option.Select(optionName =>
        {
            if (savedDict?.TryGetValue(optionName, out var saved) == true)
            {
                var savedOption = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = saved.Name,
                    Index = saved.Index,
                    Data = saved.Data != null ? new Dictionary<string, string?>(saved.Data) : null,
                    SelectedCases = saved.SelectedCases != null ? new List<string>(saved.SelectedCases) : null,
                    SubOptions = saved.SubOptions != null ? CloneSubOptions(saved.SubOptions) : null,
                };
                SetDefaultOptionValue(maaInterface, savedOption);
                return savedOption;
            }
            if (existingDict.TryGetValue(optionName, out var existing))
            {
                SetDefaultOptionValue(maaInterface, existing);
                return existing;
            }
            var opt = new MaaInterface.MaaInterfaceSelectOption { Name = optionName };
            SetDefaultOptionValue(maaInterface, opt);
            return opt;
        }).ToList();
    }

    /// <summary>
    /// 创建控制器级别选项的置顶任务项
    /// </summary>
    private DragItemViewModel? CreateControllerOptionItem(MaaInterface.MaaResourceController controller, IList<DragItemViewModel>? existingDrags)
    {
        if (controller.SelectOptions == null || controller.SelectOptions.Count == 0)
            return null;

        var syntheticName = $"__ControllerOption__{controller.Name}";
        var existing = existingDrags?.FirstOrDefault(d =>
            d.IsResourceOptionItem && d.ResourceItem?.Name == syntheticName);
        if (existing != null)
            return existing;

        // Name 固定为 "__ControllerOption__{controllerName}"，由 DragItemViewModel 按 Name 处理 i18n 显示
        var syntheticResource = new MaaInterface.MaaInterfaceResource
        {
            Name = syntheticName,
            SelectOptions = controller.SelectOptions,
        };
        syntheticResource.InitializeDisplayName();

        var item = new DragItemViewModel(syntheticResource) { OwnerViewModel = taskQueueViewModel };
        item.IsVisible = true;
        return item;
    }

    /// <summary>
    /// 创建资源全局选项的任务项
    /// </summary>
    private DragItemViewModel? CreateResourceOptionItem(MaaInterface.MaaInterfaceResource resource, IList<DragItemViewModel>? existingDrags)
    {
        if (resource.Option == null || resource.Option.Count == 0)
            return null;

        // 从配置中加载已保存的资源选项
        var savedResourceOptions = taskQueueViewModel.Processor.InstanceConfiguration.GetValue(
            ConfigurationKeys.ResourceOptionItems,
            new Dictionary<string, List<MaaInterface.MaaInterfaceSelectOption>>());

        // 检查是否已经存在对应的资源设置项
        var existingResourceItem = existingDrags?.FirstOrDefault(d =>
            d.IsResourceOptionItem && d.ResourceItem?.Name == resource.Name);

        if (existingResourceItem != null)
        {
            // 更新已存在的资源设置项的 SelectOptions
            if (resource.SelectOptions != null && existingResourceItem.ResourceItem != null)
            {
                // 合并已保存的选项值
                MergeResourceSelectOptions(existingResourceItem.ResourceItem, resource);
            }
            return existingResourceItem;
        }

        // 如果配置中有保存的选项值，恢复它们
        if (savedResourceOptions.TryGetValue(resource.Name ?? string.Empty, out var savedOptions) && savedOptions != null)
        {
            // 恢复配置中保存的选项值到 resource.SelectOptions
            if (resource.SelectOptions != null)
            {
                var savedDict = savedOptions.ToDictionary(o => o.Name ?? string.Empty);
                foreach (var opt in resource.SelectOptions)
                {
                    if (savedDict.TryGetValue(opt.Name ?? string.Empty, out var savedOpt))
                    {
                        opt.Index = savedOpt.Index;
                        opt.Data = savedOpt.Data;
                        opt.SubOptions = savedOpt.SubOptions;
                        opt.SelectedCases = savedOpt.SelectedCases != null ? new List<string>(savedOpt.SelectedCases) : null;
                    }
                }
            }
        }

        // 创建新的资源设置项
        var resourceItem = new DragItemViewModel(resource) { OwnerViewModel = taskQueueViewModel };

        // 设置 IsVisible 为 true，因为资源设置项有选项需要显示
        resourceItem.IsVisible = true;

        return resourceItem;
    }

    /// <summary>
    /// 合并资源的 SelectOptions（保留用户已选择的值）
    /// </summary>
    private void MergeResourceSelectOptions(MaaInterface.MaaInterfaceResource existingResource, MaaInterface.MaaInterfaceResource newResource)
    {
        if (newResource.SelectOptions == null)
        {
            existingResource.SelectOptions = null;
            return;
        }

        var existingDict = existingResource.SelectOptions?.ToDictionary(o => o.Name ?? string.Empty)
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        existingResource.SelectOptions = newResource.SelectOptions.Select(newOpt =>
        {
            if (existingDict.TryGetValue(newOpt.Name ?? string.Empty, out var existingOpt))
            {
                // 保留用户选择的值
                if (existingOpt.Index.HasValue)
                    newOpt.Index = existingOpt.Index;
                if (existingOpt.Data?.Count > 0)
                    newOpt.Data = existingOpt.Data;
                if (existingOpt.SubOptions?.Count > 0)
                    newOpt.SubOptions = existingOpt.SubOptions;
            }
            return newOpt;
        }).ToList();
    }
}
