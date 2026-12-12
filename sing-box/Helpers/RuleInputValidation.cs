using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SingBoxConfigGUI.Helpers;

public static class RuleInputValidation
{
    public static JsonObject ParseAdvancedRule(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("高级 JSON 不能为空。请输入规则对象 {...}，或收起高级编辑后使用表单规则。");

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"高级 JSON 语法错误: {ex.Message}", ex);
        }

        return node as JsonObject
            ?? throw new FormatException("高级 JSON 必须是规则对象 {...}，不能为数组、标量或 null。");
    }

    public static int ParsePort(string field, string value)
    {
        // sing-box represents port and source_port as uint16, including zero.
        if (!ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
            throw new FormatException($"{field} 的值「{value}」无效。请输入 0–65535 的整数；端口范围请使用 {field}_range 字段。");
        return port;
    }
}
