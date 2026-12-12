using System;
using System.IO;
using System.Buffers;
using System.Threading;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SingBoxConfigGUI.Helpers;

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(JsonValue))]
internal partial class CoreAotJsonContext : JsonSerializerContext
{
}

public static class JsonFormatHelper
{
    // JsonValue.Create(value) uses JsonSerializerOptions.Default internally.
    // Native AOT replaces that default resolver with EmptyJsonTypeInfoResolver,
    // so primitive values must be created with generated JsonTypeInfo explicitly.
    public static JsonValue StringNode(string value) =>
        JsonValue.Create(value, CoreAotJsonContext.Default.String)!;

    public static JsonValue IntNode(int value) =>
        JsonValue.Create(value, CoreAotJsonContext.Default.Int32)!;

    public static JsonValue BoolNode(bool value) =>
        JsonValue.Create(value, CoreAotJsonContext.Default.Boolean)!;

    // Keep at most one idle writer. Detach the previous document buffer before returning it.
    private static Utf8JsonWriter? _spare;

    private static string Render(JsonNode? node, JsonDocument? document, bool indent)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var options = new JsonWriterOptions { Indented = indent };
        var writer = Interlocked.Exchange(ref _spare, null);
        if (writer == null) writer = new Utf8JsonWriter(buffer, options);
        else writer.Reset(buffer, options);
        try
        {
            if (document != null) document.WriteTo(writer);
            else writer.WriteJsonNode(node);
            writer.Flush();
            writer.Reset(Stream.Null, default);
            var text = Encoding.UTF8.GetString(buffer.WrittenSpan);
            if (Interlocked.CompareExchange(ref _spare, writer, null) != null) writer.Dispose();
            return text;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    public static string ToPrettyString(this JsonNode? node) => node == null ? "{}" : Render(node, null, true);
    public static string ToPrettyString(this JsonDocument doc) => Render(null, doc, true);

    public static T AotDeepClone<T>(this T node) where T : JsonNode =>
        node == null ? null! : (T)JsonNode.Parse(Render(node, null, false))!;

    public static void WriteJsonNode(this Utf8JsonWriter writer, JsonNode? node)
    {
        if (node == null)
        {
            writer.WriteNullValue();
            return;
        }

        if (node is JsonObject obj)
        {
            writer.WriteStartObject();
            foreach (var kvp in obj)
            {
                writer.WritePropertyName(kvp.Key);
                writer.WriteJsonNode(kvp.Value);
            }
            writer.WriteEndObject();
        }
        else if (node is JsonArray arr)
        {
            writer.WriteStartArray();
            foreach (var item in arr)
            {
                writer.WriteJsonNode(item);
            }
            writer.WriteEndArray();
        }
        else if (node is JsonValue val)
        {
            // JsonElement 优先：从 JsonDocument.Parse 得到的值
            if (val.TryGetValue<JsonElement>(out var elem))
            {
                elem.WriteTo(writer);
            }
            // string
            else if (val.TryGetValue<string>(out var str))
            {
                writer.WriteStringValue(str);
            }
            // bool（必须在数字之前，否则 true/false 可能被误匹配为 int）
            else if (val.TryGetValue<bool>(out var b))
            {
                writer.WriteBooleanValue(b);
            }
            // int 放在 long 前面：JsonNode 隐式转换 node["k"] = 123 内部存储的是 int
            else if (val.TryGetValue<int>(out var i))
            {
                writer.WriteNumberValue(i);
            }
            else if (val.TryGetValue<long>(out var l))
            {
                writer.WriteNumberValue(l);
            }
            else if (val.TryGetValue<float>(out var f))
            {
                writer.WriteNumberValue(f);
            }
            else if (val.TryGetValue<double>(out var d))
            {
                writer.WriteNumberValue(d);
            }
            else
            {
                // 安全 fallback：用 ToJsonString() 生成原始 JSON 文本再写入，
                // 不依赖 TypeInfoResolver，在 Native AOT 下完全安全
                writer.WriteRawValue(val.ToJsonString());
            }
        }
    }
}
