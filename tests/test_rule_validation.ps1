$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
# Compile the production parser directly; it has no WinUI or serializer-generator dependency.
$source = [IO.File]::ReadAllText((Join-Path $repoRoot 'sing-box\Helpers\RuleInputValidation.cs'))
$source = $source.Replace('namespace SingBoxConfigGUI.Helpers;', '')
$checks = @'
namespace RuleValidationRegressionTests
{
    using System;
    using System.Text.Json.Nodes;
    using SingBoxConfigGUI.Helpers;

    public static class Checks
    {
        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Reject(Action action, string expectedMessage)
        {
            try
            {
                action();
            }
            catch (FormatException ex)
            {
                Assert(ex.Message.Contains(expectedMessage, StringComparison.Ordinal),
                    $"Error should explain '{expectedMessage}', received: {ex.Message}");
                return;
            }
            throw new InvalidOperationException("Invalid rule input must fail instead of producing a fallback rule or string port.");
        }

        public static void Run()
        {
            var json = "{\"port\":[0,443,65535],\"invert\":true,\"domain_suffix\":[\"example.com\"]}";
            var rule = RuleInputValidation.ParseAdvancedRule(json);
            Assert(JsonNode.DeepEquals(rule, JsonNode.Parse(json)), "Advanced rule content must be preserved without rebuilding from the form.");
            Assert(RuleInputValidation.ParseAdvancedRule("{}").Count == 0, "An object must not be replaced by form fields.");
            foreach (var text in new[] { "", " ", "\r\n\t" })
                Reject(() => RuleInputValidation.ParseAdvancedRule(text), "不能为空");
            Reject(() => RuleInputValidation.ParseAdvancedRule("{\"port\":[443]"), "语法错误");
            Reject(() => RuleInputValidation.ParseAdvancedRule("{\"port\":}"), "语法错误");
            foreach (var text in new[] { "null", "[]", "[{}]", "443", "true", "\"example.com\"" })
                Reject(() => RuleInputValidation.ParseAdvancedRule(text), "必须是规则对象");

            foreach (var field in new[] { "port", "source_port" })
            {
                Assert(RuleInputValidation.ParsePort(field, "0") == 0, "uint16 port zero must remain supported.");
                Assert(RuleInputValidation.ParsePort(field, "443") == 443, "Valid ports must remain integers.");
                Assert(RuleInputValidation.ParsePort(field, "65535") == 65535, "The maximum uint16 port must remain supported.");
                foreach (var value in new[] { "abc", "443.0", "1e2", "-1", "65536", "2147483648", "80:443", "", " " })
                    Reject(() => RuleInputValidation.ParsePort(field, value), field);
                Reject(() => RuleInputValidation.ParsePort(field, "80:443"), field + "_range");
            }
        }
    }
}
'@
Add-Type -TypeDefinition ("#nullable enable`nnamespace SingBoxConfigGUI.Helpers {`n" + $source + "`n}`n" + $checks)
[RuleValidationRegressionTests.Checks]::Run()
Write-Output 'PASS: advanced JSON stays authoritative; malformed/non-object JSON is rejected; port/source_port accept only uint16 integers with useful errors.'
