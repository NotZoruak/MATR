using System.Text.Json;

namespace Newtonsoft.Json.Linq
{
    // 仅实现共享识别器读取的参数字段，不引入反射序列化。
    public class JToken(JsonElement value)
    {
        protected JsonElement Value = value;
        public static explicit operator string?(JToken? token) => token?.Value.ValueKind == JsonValueKind.String ? token.Value.GetString() : null;
        public static explicit operator int?(JToken? token) => token?.Value.ValueKind == JsonValueKind.Number && token.Value.TryGetInt32(out var number) ? number : null;
        public T ToObject<T>() => typeof(T) == typeof(int[]) && Value.ValueKind == JsonValueKind.Array
            ? (T)(object)Value.EnumerateArray().Select(item => item.GetInt32()).ToArray()
            : throw new NotSupportedException("仅支持识别区域整数数组。");
    }
    public sealed class JArray(JsonElement value) : JToken(value) { public int Count => Value.GetArrayLength(); }
    public sealed class JObject : JToken
    {
        public JObject(string? json) : base(Read(json)) { }
        private static JsonElement Read(string? json)
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) || json.Trim() == "null" ? "{}" : json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("识别参数必须是对象。");
            return document.RootElement.Clone();
        }
        public JToken? this[string key] => Value.TryGetProperty(key, out var field)
            ? field.ValueKind == JsonValueKind.Array ? new JArray(field) : new JToken(field) : null;
    }
}

namespace MFAAvalonia.Extensions.MaaFW
{
    public static class MaaInterface
    {
        public sealed class MaaInterfaceSelectOption
        {
            public string? Name { get; set; }
            public int Index { get; set; }
            public List<string>? SelectedCases { get; set; }
            public List<MaaInterfaceSelectOption> SubOptions { get; set; } = [];
            public Dictionary<string, string>? Data { get; set; }
        }
    }
    public sealed record PortableActivityTask(List<MaaInterface.MaaInterfaceSelectOption> Options);
    public interface IPortableActivityContext
    {
        PortableActivityTask ActivityTask { get; }
        void AddLog(string message);
    }
    public sealed class PortableActivityProcessor(IPortableActivityContext context)
    {
        public PortableActivityTask GetActiveTaskDefinition() => context.ActivityTask;
        public void AddLog(string message, bool writeToFileLog = false) => context.AddLog(message);
    }
    public static class MaaProcessor
    {
        public static PortableActivityProcessor? ResolveByTasker(object tasker)
            => tasker is IPortableActivityContext context ? new(context) : null;
    }
}
namespace MFAAvalonia.Helper
{
    public static class ActivityTaskResolver
    {
        public static IEnumerable<MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceSelectOption> GetActiveOptions(
            MFAAvalonia.Extensions.MaaFW.PortableActivityTask? task) => task?.Options ?? [];
    }
    public static class AppPaths
    {
        // MaaFwApp 以当前 PI 根目录作为 Agent 工作目录。
        public static string ResourceDirectory => Path.Combine(Environment.CurrentDirectory, "resource");
    }
}
