using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SingBoxConfigGUI.Services;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
    Fatal
}

public class LogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string RawText { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public LogLevel Level { get; set; } = LogLevel.Info;
    public string TimeFormatted => Timestamp.ToString("HH:mm:ss");

    public string DisplayText => $"[{TimeFormatted}] [{Level.ToString().ToUpper()}] {Message}";
}

public class LogService
{
    private static readonly Lazy<LogService> _instance = new(() => new LogService());
    public static LogService Instance => _instance.Value;

    private readonly object _lock = new();
    private readonly List<LogEntry> _logs = new();
    private const int MaxCapacity = 2000;

    public event Action<LogEntry>? LogAdded;
    public event Action? LogsCleared;

    private LogService() { }

    public void AddLog(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;

        var entry = ParseEntry(rawText.Trim());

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
                sb.AppendLine($"[{log.TimeFormatted}] {log.RawText}");
            }
        }
        return sb.ToString();
    }

    public void ExportToFile(string filePath)
    {
        var text = GetPlainText();
        File.WriteAllText(filePath, text, Encoding.UTF8);
    }

    private static LogEntry ParseEntry(string text)
    {
        var entry = new LogEntry
        {
            Timestamp = DateTime.Now,
            RawText = text,
            Message = text,
            Level = LogLevel.Info
        };

        string lower = text.ToLowerInvariant();
        if (lower.Contains("fatal") || lower.Contains("panic"))
        {
            entry.Level = LogLevel.Fatal;
        }
        else if (lower.Contains("error") || lower.Contains("failed") || lower.Contains("err"))
        {
            entry.Level = LogLevel.Error;
        }
        else if (lower.Contains("warn") || lower.Contains("warning"))
        {
            entry.Level = LogLevel.Warn;
        }
        else if (lower.Contains("debug") || lower.Contains("trace"))
        {
            entry.Level = LogLevel.Debug;
        }
        else
        {
            entry.Level = LogLevel.Info;
        }

        return entry;
    }
}
