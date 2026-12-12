$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$modelSources = foreach ($file in @('RuleSetBuilder.cs')) {
    $source = [IO.File]::ReadAllText((Join-Path $repoRoot "sing-box\Models\$file"))
    # Add-Type compiles one unit: wrap each file-scoped namespace while keeping its usings local.
    $source = $source.Replace('namespace SingBoxConfigGUI.Models;', '')
    "namespace SingBoxConfigGUI.Models {`n$source`n}"
}
# Add-Type does not execute the JsonSerializerContext source generator. These test-only
# primitive/format helpers provide equivalent DOM behavior; the model sources are unchanged.
$helper = @'
namespace SingBoxConfigGUI.Helpers
{
    using System.Text.Json;
    using System.Text.Json.Nodes;
    public static class JsonFormatHelper
    {
        public static JsonValue StringNode(string value) => JsonValue.Create(value)!;
        public static JsonValue IntNode(int value) => JsonValue.Create(value)!;
        public static JsonValue BoolNode(bool value) => JsonValue.Create(value)!;
        public static string ToPrettyString(this JsonNode? node) => node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "{}";
        public static T AotDeepClone<T>(this T node) where T : JsonNode => (T)node.DeepClone();
    }
}
'@
$checks = @'
namespace BuilderRegressionTests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Text.Json.Nodes;
    using SingBoxConfigGUI.Models;
    using SingBoxConfigGUI.Helpers;

    public static class Checks
    {
        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            var conditions = new List<(string field, List<JsonNode> values)>
            {
                ("domain_suffix", new List<JsonNode> { JsonFormatHelper.StringNode("example.com") }),
                ("domain_suffix", new List<JsonNode> { JsonFormatHelper.StringNode("example.net") }),
                ("port", new List<JsonNode> { JsonFormatHelper.IntNode(443) }),
                ("empty", new List<JsonNode>())
            };
            var rule = RuleSetBuilder.CollectDefaultRule(conditions, true);
            Assert(rule["domain_suffix"]!.AsArray().Count == 2, "Repeated condition fields must merge");
            Assert(rule["port"]![0]!.GetValue<int>() == 443 && rule["invert"]!.GetValue<bool>(), "Rule numeric and Boolean types must be preserved");
            Assert(!rule.ContainsKey("empty"), "Empty conditions must be omitted");
            var logical = RuleSetBuilder.CollectLogicalRule("and", new List<JsonObject> { rule }, true);
            var built = RuleSetBuilder.BuildRuleSet(new List<JsonObject> { logical });
            rule["domain_suffix"]!.AsArray()[0] = JsonFormatHelper.StringNode("changed.example");
            Assert(built["rules"]![0]!["rules"]![0]!["domain_suffix"]![0]!.GetValue<string>() == "example.com", "Rules and nested logical conditions must be deep-cloned");
            Assert(built["version"]!.GetValue<int>() == 5, "Rule-set schema version must remain 5");
            var json = RuleSetBuilder.BuildRuleSetJson(new List<JsonObject> { logical });
            var parsed = RuleSetBuilder.ValidateAndParse(json);
            Assert(parsed.Error == null && parsed.Rules.Count == 1, "Rule-set validation must accept generated logical rules");
            Assert(RuleSetBuilder.ValidateRuleSetJson(json) == "", "Generated rule-set JSON must pass validation");

            AssertNonGenericJsonArrayAdds(typeof(RuleSetBuilder));
        }

        // Inspect compiled calls, including collection initializer-generated Add calls.
        // This catches the precise overload responsible for IL2026/IL3050 regressions.
        private static void AssertNonGenericJsonArrayAdds(Type type)
        {
            var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.FieldType == typeof(OpCode))
                .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(opcode => opcode.Value);
            int checkedCalls = 0;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var bytes = method.GetMethodBody()?.GetILAsByteArray();
                if (bytes == null) continue;
                for (int offset = 0; offset < bytes.Length;)
                {
                    short code = bytes[offset++];
                    if (code == 0xfe) code = (short)(0xfe00 | bytes[offset++]);
                    var opcode = opcodes[code];
                    if (opcode.OperandType == OperandType.InlineMethod)
                    {
                        var target = method.Module.ResolveMethod(BitConverter.ToInt32(bytes, offset));
                        if (target?.DeclaringType == typeof(JsonArray) && target.Name == "Add")
                        {
                            checkedCalls++;
                            Assert(!target.IsGenericMethod, $"{type.Name}.{method.Name} must use JsonArray.Add(JsonNode), not Add<T>");
                        }
                    }
                    offset += opcode.OperandType switch
                    {
                        OperandType.InlineNone => 0,
                        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                        OperandType.InlineVar => 2,
                        OperandType.InlineI8 or OperandType.InlineR => 8,
                        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, offset),
                        _ => 4
                    };
                }
            }
            Assert(checkedCalls > 0, $"No JsonArray.Add calls inspected for {type.Name}");
        }
    }
}
'@
Add-Type -TypeDefinition ("#nullable enable`n" + ($modelSources -join "`n") + "`n" + $helper + "`n" + $checks)
[BuilderRegressionTests.Checks]::Run()
Write-Output 'PASS: numeric/Boolean types, logical rule cloning, round trips, and non-generic JsonArray.Add binding.'
