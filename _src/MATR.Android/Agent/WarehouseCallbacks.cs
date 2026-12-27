using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaaFramework.Binding;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;

internal static unsafe partial class Program
{
    private const string WarehouseFileName = "warehouse.json";
    private const string WarehouseDraftFileName = "warehouse_scan.json";
    private const string UpdateDataStateFileName = "update-data-state.json";
    private static readonly int[][] WarehouseNameRois =
    [
        [64, 143, 540, 36], [655, 143, 540, 36],
        [64, 336, 540, 36], [655, 336, 540, 36],
        [64, 529, 540, 36], [655, 529, 540, 36],
    ];
    private static readonly int[][] WarehouseCountRois =
    [
        [170, 275, 100, 43], [760, 275, 100, 43],
        [170, 468, 100, 43], [760, 468, 100, 43],
        [170, 661, 100, 43], [760, 661, 100, 43],
    ];

    internal static bool RegisterWarehouseCallbacks() =>
        LogisticsRegisterAction("UpdateDataPrepareAction", &PrepareWarehouse, 0) != 0 &&
        LogisticsRegisterAction("UpdateDataWaitAction", &WaitForWarehouse, 0) != 0 &&
        LogisticsRegisterAction("WarehouseReadResourceAction", &ReadWarehouseResource, 0) != 0 &&
        LogisticsRegisterAction("WarehouseScanItemsAction", &ScanWarehouseItems, 0) != 0 &&
        LogisticsRegisterAction("UpdateDataSaveAction", &SaveWarehouse, 0) != 0 &&
        LogisticsRegisterAction("UpdateDataMarkSuccessAction", &MarkUpdateDataSuccess, 0) != 0 &&
        LogisticsRegisterRecognition("UpdateDataIntervalRecognition", &IsUpdateDataDue, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte PrepareWarehouse(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var stage = ReadStringParameter(parameters, "stage") ?? "warehouse";
            if (stage == "warehouse")
                WarehouseStore.SaveDraft(new WarehouseDocument());
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[仓库识别] 准备失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte WaitForWarehouse(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var milliseconds = ReadIntParameter(parameters, "milliseconds") ?? 1000;
            var binding = new AndroidMixContext(context);
            ActionParamHelper.SleepWithStopCheck(binding, Math.Max(0, milliseconds));
            return 1;
        }
        catch (MaaFramework.Binding.MaaStopException)
        {
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[更新数据] 等待失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte ReadWarehouseResource(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var resource = ReadStringParameter(parameters, "resource");
            var roi = ReadRoiParameter(parameters, "roi");
            if (string.IsNullOrWhiteSpace(resource) || roi is null)
                return 0;

            var binding = new AndroidMixContext(context);
            using var image = binding.GetImage();
            if (image is null)
                return 0;
            var text = binding.GetText(roi[0], roi[1], roi[2], roi[3], image);
            if (!TryParseCount(text, out var value))
            {
                Console.Error.WriteLine($"[仓库识别] {resource} OCR 数值无效：{text}");
                return 0;
            }

            var draft = WarehouseStore.LoadDraft();
            draft.CoreResources[resource] = value;
            WarehouseStore.SaveDraft(draft);
            Console.Error.WriteLine($"[仓库识别] {resource}：{value}");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[仓库识别] 资源读取失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte ScanWarehouseItems(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var binding = new AndroidMixContext(context);
            var draft = WarehouseStore.LoadDraft();
            draft.OtherItems.Clear();
            var kobanRoi = ReadRoiParameter(parameters, "koban_roi") ?? [977, 32, 189, 48];
            using (var kobanImage = binding.GetImage())
            {
                if (kobanImage is not null && TryParseCount(
                        binding.GetText(kobanRoi[0], kobanRoi[1], kobanRoi[2], kobanRoi[3], kobanImage),
                        out var koban))
                    draft.CoreResources["小判"] = koban;
            }
            var previousSignature = string.Empty;
            var unchangedPages = 0;

            for (var page = 0; page < 30; page++)
            {
                ActionParamHelper.ThrowIfStopping(binding);
                using var image = binding.GetImage();
                if (image is null)
                    return 0;

                var current = new List<string>();
                for (var index = 0; index < WarehouseNameRois.Length; index++)
                {
                    var nameText = binding.GetText(
                        WarehouseNameRois[index][0], WarehouseNameRois[index][1],
                        WarehouseNameRois[index][2], WarehouseNameRois[index][3], image)
                        .Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
                    var countText = binding.GetText(
                        WarehouseCountRois[index][0], WarehouseCountRois[index][1],
                        WarehouseCountRois[index][2], WarehouseCountRois[index][3], image);
                    if (string.IsNullOrWhiteSpace(nameText) || !TryParseCount(countText, out var count))
                        continue;
                    draft.OtherItems[nameText] = count;
                    current.Add($"{nameText}={count}");
                }

                var signature = string.Join("|", current);
                unchangedPages = signature == previousSignature ? unchangedPages + 1 : 0;
                if (unchangedPages >= 2)
                    break;
                previousSignature = signature;

                ListOcrScan.ScrollUp(binding, [656, 567, 656, 260]);
                ActionParamHelper.SleepWithStopCheck(binding, ListOcrScan.ScrollSettleMilliseconds);
            }

            draft.ResourceHistory.Add(new WarehouseSnapshot
            {
                RecordedAt = DateTimeOffset.Now,
                Values = new Dictionary<string, int>(draft.CoreResources, StringComparer.Ordinal),
            });
            WarehouseStore.SaveDraft(draft);
            return 1;
        }
        catch (MaaFramework.Binding.MaaStopException)
        {
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[仓库识别] 所持道具扫描失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte SaveWarehouse(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            if (ReadStringParameter(parameters, "stage") != "warehouse")
                return 1;
            var draft = WarehouseStore.LoadDraft();
            if (draft.CoreResources.Count == 0 && draft.OtherItems.Count == 0)
                return 0;

            var current = WarehouseStore.Load();
            draft.ResourceHistory.InsertRange(0, current.ResourceHistory);
            WarehouseStore.Save(draft);
            WarehouseStore.DeleteDraft();
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[仓库数据] 保存失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte MarkUpdateDataSuccess(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            WarehouseStore.SaveSuccess(DateTimeOffset.Now);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[仓库数据] 更新标记失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte IsUpdateDataDue(nint context, long taskId, nint node, nint name, nint parameters,
        nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            var interval = ReadStringParameter(parameters, "interval") ?? "每天";
            var state = WarehouseStore.LoadState();
            var now = DateTimeOffset.Now;
            var due = interval switch
            {
                "每次" => true,
                "每周" => state is null ||
                    ISOWeek.GetYear(state.Value.LocalDateTime.Date) != ISOWeek.GetYear(now.LocalDateTime.Date) ||
                    ISOWeek.GetWeekOfYear(state.Value.LocalDateTime.Date) != ISOWeek.GetWeekOfYear(now.LocalDateTime.Date),
                _ => state is null || state.Value.LocalDateTime.Date != now.LocalDateTime.Date,
            };
            if (due && roi is not null && outBox is not null)
                *outBox = *roi;
            return due ? (byte)1 : (byte)0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[更新数据] 间隔判断失败：{error.Message}");
            return 0;
        }
    }

    private static string? ReadStringParameter(nint parameters, string name)
    {
        using var json = ReadJson(parameters);
        return json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
    }

    private static int? ReadIntParameter(nint parameters, string name)
    {
        using var json = ReadJson(parameters);
        return json.RootElement.TryGetProperty(name, out var value) && value.TryGetInt32(out var result)
            ? result : null;
    }

    private static int[]? ReadRoiParameter(nint parameters, string name)
    {
        using var json = ReadJson(parameters);
        if (!json.RootElement.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 4)
            return null;
        return value.EnumerateArray().Select(item => item.GetInt32()).ToArray();
    }

    private static bool TryParseCount(string? text, out int value)
    {
        value = 0;
        var normalized = text?.Trim().Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace("，", string.Empty, StringComparison.Ordinal).Replace(".", string.Empty, StringComparison.Ordinal);
        if (normalized == "一")
        {
            value = 1;
            return true;
        }
        var digits = new string((normalized ?? string.Empty).Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out value) && value >= 0;
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(WarehouseDocument))]
    private sealed partial class WarehouseJsonContext : JsonSerializerContext { }

    internal sealed class WarehouseDocument
    {
        [JsonPropertyName("core_resources")]
        public Dictionary<string, int> CoreResources { get; set; } = new(StringComparer.Ordinal);
        [JsonPropertyName("other_items")]
        public Dictionary<string, int> OtherItems { get; set; } = new(StringComparer.Ordinal);
        [JsonPropertyName("resource_history")]
        public List<WarehouseSnapshot> ResourceHistory { get; set; } = [];
    }

    internal sealed class WarehouseSnapshot
    {
        [JsonPropertyName("recorded_at")]
        public DateTimeOffset RecordedAt { get; set; }
        [JsonPropertyName("values")]
        public Dictionary<string, int> Values { get; set; } = new(StringComparer.Ordinal);
    }

    private static class WarehouseStore
    {
        private static string PathFor(string name) => Path.Combine(AppPaths.LogsDirectory, name);
        internal static WarehouseDocument Load() => LoadFile(WarehouseFileName);
        internal static WarehouseDocument LoadDraft() => LoadFile(WarehouseDraftFileName);
        internal static void Save(WarehouseDocument value) => SaveFile(WarehouseFileName, value);
        internal static void SaveDraft(WarehouseDocument value) => SaveFile(WarehouseDraftFileName, value);
        internal static void DeleteDraft()
        {
            var path = PathFor(WarehouseDraftFileName);
            if (File.Exists(path)) File.Delete(path);
        }
        internal static void SaveSuccess(DateTimeOffset value)
        {
            var path = PathFor(UpdateDataStateFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, value.ToString("O", CultureInfo.InvariantCulture));
        }
        internal static DateTimeOffset? LoadState()
        {
            try
            {
                var path = PathFor(UpdateDataStateFileName);
                return File.Exists(path) && DateTimeOffset.TryParse(File.ReadAllText(path).Trim('"'), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var value) ? value : null;
            }
            catch { return null; }
        }
        private static WarehouseDocument LoadFile(string name)
        {
            try
            {
                var path = PathFor(name);
                if (!File.Exists(path)) return new WarehouseDocument();
                return JsonSerializer.Deserialize(File.ReadAllText(path), WarehouseJsonContext.Default.WarehouseDocument) ?? new WarehouseDocument();
            }
            catch { return new WarehouseDocument(); }
        }
        private static void SaveFile(string name, WarehouseDocument value)
        {
            var path = PathFor(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, WarehouseJsonContext.Default.WarehouseDocument));
            File.Move(temporary, path, true);
        }
    }
}
