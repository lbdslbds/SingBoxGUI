using SingBoxConfigGUI.Services;

internal static class LogTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run(string root)
    {
        var logs = LogService.Instance;
        logs.Clear();
        const string body = "dashboard: updated";
        const string fatal = "start service: initialize cache-file: timeout";
        logs.AddLog("+0800 2026-12-16 14:06:15 \u001b[36mINFO\u001b[0m service/api[0]: " + body);
        logs.AddLog("[31mFATAL[0m[0009] " + fatal);
        logs.AddLog("-0330 2026-12-16 13:12:11 [36mINFO[0m network: updated default interface WLAN, index 11");
        logs.AddLog("DEBUG[12345] [\u001b[38;5;156m3487\u001b[0m 25ms] outbound/direct[work]: example.org:443");
        logs.AddLog("WARN[0000] [[38;5;79m22[0m 0ms] dns: lookup failed");
        logs.AddLog("[App] 配置文件: C:\\error\\fatal-debug.json");
        logs.AddLog("[Subscription] WARN 更新失败");
        logs.AddLog("panic: runtime error: index out of range [0]");
        logs.AddLog("INFO service/api[office]: tcp server started at 127.0.0.1:9090");
        logs.AddLog("unexpected line [0009] contains error and [36ms] data");
        logs.AddLog("\u001b[0m");

        var rows = logs.GetAllLogs();
        Check(rows.Count == 10, "ignore empty color codes");
        Check(rows[0].Level == LogLevel.Info && rows[0].TimeFormatted == "14:06:15" &&
            rows[0].Timestamp.Offset == TimeSpan.FromHours(8) && rows[0].SourceLabel.Trim() == "API" &&
            rows[0].Details.Contains("service/api[0]") && rows[0].Message == body, "timestamped API line");
        Check(rows[1].Level == LogLevel.Fatal && rows[1].ElapsedSeconds == 9 && rows[1].Message == fatal, "relative fatal line");
        Check(rows[2].Timestamp.Offset == TimeSpan.FromMinutes(-210) && rows[2].Source == "network", "literal SGR and signed offset");
        Check(rows[3].ElapsedSeconds == 12345 && rows[3].Message == "[3487 25ms] outbound/direct[work]: example.org:443", "connection ID");
        Check(rows[4].Message == "[22 0ms] dns: lookup failed", "connection ID without ESC");
        Check(rows[5].Level == LogLevel.Info && rows[5].Source == "[App]" && rows[5].Message.EndsWith("fatal-debug.json"), "path is not a level");
        Check(rows[6].Level == LogLevel.Warn && rows[6].Message == "更新失败", "GUI warning");
        Check(rows[7].Level == LogLevel.Panic && rows[7].Message.EndsWith("[0]"), "Go panic");
        Check(rows[8].SourceLabel.Contains("[office]") && rows[8].Message.EndsWith("127.0.0.1:9090"), "named service");
        Check(rows[9].Message == "unexpected line [0009] contains error and [36ms] data", "unrecognized line");
        Check(rows[0].Matches("SERVICE/api[0]") && rows[0].Matches("dashboard") && rows[1].Matches("fatal") &&
            !rows[0].Matches("[36m"), "search level, source and clean text");

        // Reuse the first visible position for different levels. A keyword may also match a file name.
        foreach (var (filter, first) in new[] { ("", rows[0]), ("fatal", rows[1]), ("PANIC", rows[7]),
                     ("[info]", rows[0]), ("[FATAL]", rows[1]), ("", rows[0]) })
        {
            Check(rows.First(row => row.Matches(filter)) == first, $"first row after filter '{filter}'");
        }
        Check(rows.Where(row => row.Matches("fatal")).Select(row => row.Level)
            .SequenceEqual([LogLevel.Fatal, LogLevel.Info]), "filtering preserves explicit levels and path matches");

        var copy = logs.GetPlainText();
        var file = Path.Combine(root, "logs.txt");
        logs.ExportToFile(file);
        Check(copy == File.ReadAllText(file) && !copy.Contains('\u001b') && !copy.Contains("[0m") &&
            copy.StartsWith("[2026-12-16 14:06:15 +08:00] [INFO] service/api[0]: " + body + Environment.NewLine) &&
            copy.Contains("[FATAL] " + fatal), "clean copy and export with diagnostic metadata");

        foreach (var level in new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Info, LogLevel.Warn,
                     LogLevel.Error, LogLevel.Fatal, LogLevel.Panic })
        {
            const string text = "failed error fatal panic warning debug trace";
            logs.Clear();
            logs.AddLog($"{level.ToString().ToUpperInvariant()}[0000] {text}");
            var entry = logs.GetAllLogs().Single();
            Check(entry.Level == level && entry.Message == text, $"respect explicit {level} over body");
        }
        logs.Clear();
        Console.WriteLine("PASS seven log levels, sing-box timestamps, colors, sources, search and export");
    }
}
