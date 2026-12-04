using System;

using System.Collections.Generic;

using System.IO;

using System.Linq;

using System.Threading;

using MFAAvalonia.Helper;

using MFAAvalonia.Extensions.MaaFW;

using Newtonsoft.Json;

namespace MFAAvalonia.Services;

public sealed record HonmaruProfile(string Id, string Name, string? AccountUid = null);

/// <summary>管理独立档案索引；损坏的索引必须人工恢复，禁止以空索引覆盖。</summary>
public sealed class HonmaruProfileRegistry
{

    private static readonly object Gate = new();

    private readonly string _root;

    private readonly Func<string, bool>? _isBusy;

    private readonly AsyncLocal<string?> _scope = new();

    private Index _index;

    private string IndexPath => Path.Combine(_root, "honmaru", "profiles.json");

    public event Action? SelectedChanged;

    public event Action? ProfilesChanged;

    public HonmaruProfileRegistry(string configDirectory, Func<string, bool>? isBusy = null)
    {

        _root = Path.GetFullPath(configDirectory);

        _isBusy = isBusy;

        lock (Gate)
        {
            _index = ReadIndex();
        }

    }

    private Index ReadIndex()
    {

        if (!File.Exists(IndexPath)) return new Index();

        var value = JsonConvert.DeserializeObject<Index>(File.ReadAllText(IndexPath), new JsonSerializerSettings
        {
            ObjectCreationHandling = ObjectCreationHandling.Replace
        }
) ?? throw new InvalidDataException("本丸档案索引为空。");

        if (value.Version != 1 || value.Profiles == null || value.Bindings == null || value.Profiles.Any(p => p == null) || value.Profiles.Count == 0 || value.Profiles.Select(p => p.Id).Distinct().Count() != value.Profiles.Count || !value.Profiles.Any(p => p.Id == "default") || !value.Profiles.Any(p => p.Id == value.SelectedId)) throw new InvalidDataException("本丸档案索引无效。");

        foreach (var profile in value.Profiles)
        {
            ValidatePart(profile.Id);
            if (string.IsNullOrWhiteSpace(profile.Name)) throw new InvalidDataException("本丸名称为空。");
        }

        if (value.Profiles.Where(p => p.AccountUid != null).GroupBy(p => p.AccountUid).Any(g => g.Count() > 1) || value.Bindings.Values.Any(id => !value.Profiles.Any(p => p.Id == id))) throw new InvalidDataException("本丸绑定索引无效。");

        return value;

    }

    private void Mutate(Action<Index> change)
    {

        lock (Gate)
        {

            var next = ReadIndex();

            change(next);

            Directory.CreateDirectory(Path.GetDirectoryName(IndexPath)!);

            var temp = IndexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(temp, JsonConvert.SerializeObject(next, Formatting.Indented));
                File.Move(temp, IndexPath, true);
                _index = next;
            }

            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }

        }

    }

    public IReadOnlyList<HonmaruProfile> Profiles
    {
        get
        {
            lock (Gate) return _index.Profiles.ToArray();
        }
    }

    public string SelectedId
    {
        get
        {
            lock (Gate) return _index.SelectedId;
        }
    }

    public string CurrentId => _scope.Value ?? SelectedId;

    private void Require(string id)
    {
        ValidatePart(id);
        if (!_index.Profiles.Any(p => p.Id == id)) throw new ArgumentException("本丸档案不存在。", nameof(id));
    }

    public static void ValidatePart(string value)
    {

        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.Length > 120 || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))) throw new ArgumentException("路径标识只能包含英文字母、数字、点、下划线和连字符。");

    }

    public void Select(string id)
    {
        lock (Gate) Require(id);
        Mutate(i => i.SelectedId = id);
        SelectedChanged?.Invoke();
    }

    public HonmaruProfile Create(string name)
    {

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var profile = new HonmaruProfile(Guid.NewGuid().ToString("N"), name.Trim());

        Mutate(i => i.Profiles.Add(profile));
        ProfilesChanged?.Invoke();
        return profile;

    }

    public void Rename(string id, string name)
    {

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (Gate) Require(id);

        Mutate(i =>
        {
            var position = i.Profiles.FindIndex(p => p.Id == id);
            i.Profiles[position] = i.Profiles[position] with
            {
                Name = name.Trim()
            };
        });
        ProfilesChanged?.Invoke();

    }

    public void BindInstance(string instanceId, string id)
    {

        ValidatePart(instanceId);

        lock (Gate)
        {
            Require(id);
            if (_isBusy?.Invoke(instanceId) == true && GetBoundHonmaruId(instanceId) != id) throw new InvalidOperationException("实例运行或排队期间不能更改本丸绑定。");
            Mutate(i => i.Bindings[instanceId] = id);
        }

        ProfilesChanged?.Invoke();

    }

    public void UnbindInstance(string instanceId, string id)
    {
        ValidatePart(instanceId);
        lock (Gate)
        {
            Require(id);
            if (_isBusy?.Invoke(instanceId) == true && GetBoundHonmaruId(instanceId) == id) throw new InvalidOperationException("实例运行或排队期间不能更改本丸绑定。");
            Mutate(i =>
            {
                if (i.Bindings.GetValueOrDefault(instanceId) == id) i.Bindings.Remove(instanceId);
            });
        }
        ProfilesChanged?.Invoke();
    }

    public void UnbindAccount(string id)
    {
        lock (Gate)
        {
            Require(id);
            Mutate(i =>
            {
                var position = i.Profiles.FindIndex(p => p.Id == id);
                i.Profiles[position] = i.Profiles[position] with { AccountUid = null };
            });
        }
        ProfilesChanged?.Invoke();
    }

    public void Delete(string id)
    {
        string directory;
        string tombstone;
        lock (Gate)
        {
            Require(id);
            if (id == "default") throw new InvalidOperationException("默认本丸不能删除。");
            var instanceIds = _index.Bindings.Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray();
            if (instanceIds.Any(instanceId => _isBusy?.Invoke(instanceId) == true)) throw new InvalidOperationException("本丸绑定的实例运行或排队期间不能删除。");
            directory = Path.Combine(_root, "honmaru", id);
            tombstone = directory + ".deleting-" + Guid.NewGuid().ToString("N");
            var moved = false;
            try
            {
                if (Directory.Exists(directory)) { Directory.Move(directory, tombstone); moved = true; }
                Mutate(i =>
                {
                    i.Profiles.RemoveAll(profile => profile.Id == id);
                    foreach (var key in i.Bindings.Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray()) i.Bindings.Remove(key);
                    if (i.SelectedId == id) i.SelectedId = "default";
                });
            }
            catch
            {
                if (moved && Directory.Exists(tombstone) && !Directory.Exists(directory)) Directory.Move(tombstone, directory);
                throw;
            }
        }
        if (Directory.Exists(tombstone)) Directory.Delete(tombstone, true);
        ProfilesChanged?.Invoke();
        SelectedChanged?.Invoke();
    }

    public string GetBoundHonmaruId(string instanceId)
    {
        lock (Gate) return _index.Bindings.GetValueOrDefault(instanceId, "default");
    }

    public string? GetExplicitBoundHonmaruId(string instanceId)
    {
        lock (Gate) return _index.Bindings.GetValueOrDefault(instanceId);
    }

    public string GetDataDirectory(string id)
    {
        lock (Gate) Require(id);
        return Path.Combine(_root, "honmaru", id);
    }

    public string GetDraftPath(string fileName, string instanceId)
    {

        ValidatePart(fileName);
        ValidatePart(instanceId);

        return Path.Combine(GetDataDirectory(GetBoundHonmaruId(instanceId)), "drafts", instanceId, fileName);

    }

    public bool TryBindAccount(string id, string uid)
    {

        ArgumentException.ThrowIfNullOrWhiteSpace(uid);

        var success = false;

        lock (Gate)
        {

            Require(id);

            Mutate(i =>
            {
                var position = i.Profiles.FindIndex(p => p.Id == id);
                var existing = i.Profiles[position];
                if ((existing.AccountUid == null || existing.AccountUid == uid) && !i.Profiles.Any(p => p.Id != id && p.AccountUid == uid))
                {
                    i.Profiles[position] = existing with
                    {
                        AccountUid = uid
                    };
                    success = true;
                }
            });

        }

        if (success) ProfilesChanged?.Invoke();
        return success;

    }

    public IDisposable PushScope(string id)
    {
        lock (Gate) Require(id);
        var previous = _scope.Value;
        _scope.Value = id;
        return new Scope(() => _scope.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            restore();
        }
    }

    private sealed class Index
    {

        [JsonProperty(Required = Required.Always)]
        public int Version
        { get; set; } = 1;

        [JsonProperty(Required = Required.Always)]
        public List<HonmaruProfile> Profiles
        { get; set; } = [new("default", "默认本丸")];

        [JsonProperty(Required = Required.Always)]
        public string SelectedId
        { get; set; } = "default";

        [JsonProperty(Required = Required.Always)]
        public Dictionary<string, string> Bindings
        { get; set; } = new();

    }

}

public static class HonmaruProfileService
{

    private static readonly Lazy<HonmaruProfileRegistry> Registry = new(() =>
    {
        AppPaths.Initialize();
        return new(AppPaths.ConfigDirectory, id => HonmaruCollectionLeaseService.IsInstanceBusy(id) || MaaProcessorManager.IsInstanceCreated && MaaProcessorManager.Instance.TryGetInstance(id, out var processor) && (processor.IsTaskRunActive || processor.TaskQueue.Count > 0));
    });

    public static IReadOnlyList<HonmaruProfile> Profiles => Registry.Value.Profiles;

    public static string SelectedId => Registry.Value.SelectedId;

    public static string CurrentId => Registry.Value.CurrentId;

    public static event Action SelectedChanged
    {
        add => Registry.Value.SelectedChanged += value;
        remove => Registry.Value.SelectedChanged -= value;
    }

    public static event Action ProfilesChanged
    {
        add => Registry.Value.ProfilesChanged += value;
        remove => Registry.Value.ProfilesChanged -= value;
    }

    public static void Select(string id) => Registry.Value.Select(id);

    public static HonmaruProfile Create(string name) => Registry.Value.Create(name);

    public static void Rename(string id, string name) => Registry.Value.Rename(id, name);

    public static void BindInstance(string instanceId, string id) => Registry.Value.BindInstance(instanceId, id);

    public static void UnbindInstance(string instanceId, string id) => Registry.Value.UnbindInstance(instanceId, id);

    public static void UnbindAccount(string id) => Registry.Value.UnbindAccount(id);

    public static void Delete(string id) => Registry.Value.Delete(id);

    public static string GetBoundHonmaruId(string instanceId) => Registry.Value.GetBoundHonmaruId(instanceId);

    public static string? GetExplicitBoundHonmaruId(string instanceId) => Registry.Value.GetExplicitBoundHonmaruId(instanceId);

    public static string GetDataDirectory(string id) => Registry.Value.GetDataDirectory(id);

    public static string GetDraftPath(string fileName, string instanceId) => Registry.Value.GetDraftPath(fileName, instanceId);

    public static bool TryBindAccount(string id, string uid) => Registry.Value.TryBindAccount(id, uid);

    public static IDisposable PushScope(string id) => Registry.Value.PushScope(id);

}

