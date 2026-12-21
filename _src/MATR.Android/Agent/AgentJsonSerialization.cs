using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    internal static JsonNode MatrCreateJsonStringNode(string value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(value);
            writer.Flush();
        }

        return JsonNode.Parse(buffer.WrittenSpan) ?? throw new JsonException("无法创建 JSON 字符串值。");
    }

    internal static string MatrSerializeJsonNode(JsonNode node)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            node.WriteTo(writer);
            writer.Flush();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
