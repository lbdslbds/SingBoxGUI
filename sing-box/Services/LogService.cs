using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SingBoxConfigGUI.Services;

public enum LogLevel
{
    Trace,
    Debug,
    Info,
    Warn,
    Error,
    Fatal,
    Panic
}

public sealed class LogEntry
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Source { get; init; } = "";
    public string Message { get; init; } = "";
    public long? ElapsedSeconds { get; init; }

    public string TimeFormatted => Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string LevelText => Level.ToString().ToUpperInvariant();
    public string SourceLabel => Source switch
    {
        "" => "",
        "service/api[0]" => "API  ",
        ['[', .., ']'] => Source[1..^1] + "  ",
        _ => Source + "  "
    };

    // Keep full source tags and startup timing available outside the compact list.
    private string TimeDetails => Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
        + (ElapsedSeconds is long seconds ? $" +{seconds}s" : "");
    public string Details => string.IsNullOrEmpty(Source) ? TimeDetails : $"{TimeDetails}\n{Source}";
    public string DisplayText => $"[{TimeDetails}] [{LevelText}] " + (Source switch
    {
        "" => Message,
        ['[', ..] => $"{Source} {Message}",
        _ => $"{Source}: {Message}"
    });

    public bool Matches(string filter) => string.IsNullOrEmpty(filter)
        || DisplayText.Contains(filter, StringComparison.OrdinalIgnoreCase);
}

public partial class LogService
{
    private static readonly Lazy<LogService> _instance = new(() => new LogService());
    public static LogService Instance => _instance.Value;

    private readonly object _lock = new();
    private readonly List<LogEntry> _logs = new();
    internal const int MaxCapacity = 2000;

    public event Action<LogEntry>? LogAdded;
    public event Action? LogsCleared;

    private LogService() { }

    public void AddLog(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;

        var text = AnsiColor().Replace(rawText, "").Trim();
        if (text.Length == 0) return;
        var entry = ParseEntry(text);

        lock (_lock)
        {
            if (_logs.Count >= MaxCapacity)
            {
                _logs.RemoveAt(0);
            }
            _logs.Add(entry);
        }

        LogAdded?.Invoke(entry);
    }

    public IReadOnlyList<LogEntry> GetAllLogs()
    {
        lock (_lock)
        {
            return _logs.ToArray();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _logs.Clear();
        }
        LogsCleared?.Invoke();
    }

    public string GetPlainText()
    {
        var sb = new StringBuilder();
        lock (_lock)
        {
            foreach (var log in _logs)
            {
                sb.AppendLine(log.DisplayText);
            }
        }
        return sb.ToString();
    }

    public void ExportToFile(string filePath)
    {
        var text = GetPlainText();
        File.WriteAllText(filePath, text, Encoding.UTF8);
    }

    // sing-box log/format.go colors both the level and connection ID. Some pipes
    // drop ESC, leaving literal SGR fragments around these fields.
    [GeneratedRegex(@"(?:\x1B\[|\x9B)[0-9;]*m")]
    private static partial Regex AnsiColor();

    [GeneratedRegex(@"^(?:(?<time>[+-]\d{4} \d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}) |(?<app>\[[A-Za-z]+\]) )?(?:\[[0-9;]+m)?(?<level>TRACE|DEBUG|INFO|WARN(?:ING)?|ERROR|FATAL|PANIC)(?:\[[0e]m)?(?:\[(?<seconds>\d{4,})\])?(?:\s+|:\s*|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LogHeader();

    [GeneratedRegex(@"^\[\[38;5;\d+m(\d+)\[0m ")]
    private static partial Regex PlainColorId();

    [GeneratedRegex(@"^(?<source>\[[A-Za-z]+\])\s+|^(?<source>service/api\[[^\]]+\]|network|router|dns|connection):\s+")]
    private static partial Regex LogSource();

    private static LogEntry ParseEntry(string text)
    {
        var timestamp = DateTimeOffset.Now;
        var level = LogLevel.Info;
        string source = "";
        long? elapsed = null;
        var header = LogHeader().Match(text);
        if (header.Success)
        {
            if (header.Groups["time"] is { Success: true } time &&
                !DateTimeOffset.TryParseExact(time.Value, "zzz yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp))
                return new LogEntry { Message = text };

            var label = header.Groups["level"].ValueSpan;
            level = label.Equals("warning", StringComparison.OrdinalIgnoreCase)
                ? LogLevel.Warn : Enum.Parse<LogLevel>(label, ignoreCase: true);
            if (long.TryParse(header.Groups["seconds"].ValueSpan, out long seconds))
                elapsed = seconds;
            source = header.Groups["app"].Value;
            text = PlainColorId().Replace(text[header.Length..], "[$1 ");
        }

        if (source.Length == 0 && LogSource().Match(text) is { Success: true } tag)
        {
            source = tag.Groups["source"].Value;
            text = text[tag.Length..];
        }

        return new LogEntry { Timestamp = timestamp, Level = level, Source = source, Message = text, ElapsedSeconds = elapsed };
    }
}
