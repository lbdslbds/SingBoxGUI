using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using SingBoxConfigGUI.Helpers;

namespace SingBoxConfigGUI.Models;

/// <summary>
/// 规则集构建逻辑
/// 对应 Python ruleset_view.py 中的 _build_ruleset_json / _validate_json
/// </summary>
public static class RuleSetBuilder
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 构建规则集 JsonObject { version: 5, rules: [...] }
    /// </summary>
    public static JsonObject BuildRuleSet(List<JsonObject> rules)
    {
        var arr = new JsonArray();
        foreach (var r in rules) arr.Add((JsonNode)r.AotDeepClone());
        return new JsonObject
        {
            ["version"] = JsonFormatHelper.IntNode(5),
            ["rules"] = arr,
        };
    }

    /// <summary>
    /// 构建规则集 JSON 字符串 { version: 5, rules: [...] }
    /// </summary>
    public static string BuildRuleSetJson(List<JsonObject> rules)
    {
        return BuildRuleSet(rules).ToPrettyString();
    }

    /// <summary>
    /// 校验并解析 JSON 规则集源码，返回 (错误信息?, 规则列表)
    /// </summary>
    public static (string? Error, List<JsonObject> Rules) ValidateAndParse(string jsonStr)
    {
        try
        {
            var node = JsonNode.Parse(jsonStr)?.AsObject();
            if (node == null) return ("JSON 根节点必须为对象", []);

            if (!node.TryGetPropertyValue("version", out var ver) || ver?.GetValue<int>() != 5)
                return ("\"version\" 必须为 5", []);

            if (!node.TryGetPropertyValue("rules", out var rulesNode) || rulesNode is not JsonArray rulesArr)
                return ("\"rules\" 必须为数组", []);

            var list = new List<JsonObject>();
            foreach (var item in rulesArr)
            {
                if (item is JsonObject obj)
                    list.Add(obj);
            }
            return (null, list);
        }
        catch (JsonException ex)
        {
            return ($"JSON 语法解析错误: {ex.Message}", []);
        }
    }

    /// <summary>
    /// 验证规则集 JSON，返回错误消息或空字符串
    /// </summary>
    public static string ValidateRuleSetJson(string jsonStr)
    {
        try
        {
            var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("version", out var ver) || ver.GetInt32() != 5)
                return "\"version\" 应为 5";

            if (!root.TryGetProperty("rules", out var rulesEl) || rulesEl.ValueKind != JsonValueKind.Array)
                return "\"rules\" 应为数组";

            return "";
        }
        catch (JsonException je)
        {
            return $"JSON 语法错误: {je.Message}";
        }
    }

    /// <summary>
    /// 收集 default 规则的 JSON 数据
    /// </summary>
    public static JsonObject CollectDefaultRule(List<(string field, List<JsonNode> values)> conditions, bool invert)
    {
        var rule = new JsonObject();
        foreach (var (field, values) in conditions)
        {
            if (values.Count == 0) continue;
            if (rule.ContainsKey(field))
            {
                // 合并同名字段
                var existing = rule[field];
                if (existing is JsonArray arr)
                {
                    foreach (var v in values) arr.Add(v.AotDeepClone());
                }
            }
            else
            {
                var arr = new JsonArray();
                foreach (var v in values) arr.Add(v.AotDeepClone());
                rule[field] = arr;
            }
        }
        if (invert) rule["invert"] = JsonFormatHelper.BoolNode(true);
        return rule;
    }

    /// <summary>
    /// 收集 logical 规则的 JSON 数据
    /// </summary>
    public static JsonObject CollectLogicalRule(string mode, List<JsonObject> subRules, bool invert)
    {
        var arr = new JsonArray();
        foreach (var sr in subRules) arr.Add((JsonNode)sr.AotDeepClone());
        var rule = new JsonObject
        {
            ["type"] = JsonFormatHelper.StringNode("logical"),
            ["mode"] = JsonFormatHelper.StringNode(mode),
            ["rules"] = arr,
        };
        if (invert) rule["invert"] = JsonFormatHelper.BoolNode(true);
        return rule;
    }
}
