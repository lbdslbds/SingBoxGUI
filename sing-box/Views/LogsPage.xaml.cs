using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.ApplicationModel.DataTransfer;

namespace SingBoxConfigGUI.Views;

// The compiled template updates both properties together when a ListView row is reused.
public sealed record LogRow(LogEntry Entry, Style BadgeStyle)
{
    public override string ToString() => Entry.DisplayText;
}

public sealed partial class LogsPage : Page
{
    private readonly Dictionary<LogLevel, Style> _badgeStyles;
    private readonly ObservableCollection<LogRow> _displayedLogs = new();
    private string _currentFilter = string.Empty;

    public LogsPage()
    {
        this.InitializeComponent();
        _badgeStyles = Enum.GetValues<LogLevel>().ToDictionary(level => level, level => (Style)Resources[$"Log{level}"]);
        LogListView.ItemsSource = _displayedLogs;

        this.Loaded += LogsPage_Loaded;
        this.Unloaded += LogsPage_Unloaded;
    }

    private void LogsPage_Loaded(object sender, RoutedEventArgs e)
    {
        LogService.Instance.LogAdded += OnLogAdded;
        LogService.Instance.LogsCleared += OnLogsCleared;

        ReloadLogs();
    }

    private void LogsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        LogService.Instance.LogAdded -= OnLogAdded;
        LogService.Instance.LogsCleared -= OnLogsCleared;
    }

    private void ReloadLogs()
    {
        _displayedLogs.Clear();
        foreach (var entry in LogService.Instance.GetAllLogs())
            AddIfMatched(entry);

        if (AutoScrollSwitch.IsOn) ScrollToBottom();
    }

    private bool AddIfMatched(LogEntry entry)
    {
        if (!entry.Matches(_currentFilter)) return false;
        _displayedLogs.Add(new LogRow(entry, _badgeStyles[entry.Level]));
        if (_displayedLogs.Count > LogService.MaxCapacity)
            _displayedLogs.RemoveAt(0);
        return true;
    }

    private void OnLogAdded(LogEntry entry)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AddIfMatched(entry) && AutoScrollSwitch.IsOn)
                ScrollToBottom();
        });
    }

    private void OnLogsCleared()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _displayedLogs.Clear();
        });
    }

    private void ScrollToBottom()
    {
        if (_displayedLogs.Count > 0)
        {
            LogListView.ScrollIntoView(_displayedLogs[^1]);
        }
    }

    private void FilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _currentFilter = FilterTextBox.Text.Trim();
        ReloadLogs();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        var text = LogService.Instance.GetPlainText();
        if (!string.IsNullOrEmpty(text))
        {
            var pkg = new DataPackage();
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
        }
    }

    private async void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance != null)
        {
            var path = await FileHelper.PickSaveFile(MainWindow.CurrentInstance, "文本文件 (*.txt)", "*.txt", $"sing-box-logs-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            if (!string.IsNullOrEmpty(path))
            {
                LogService.Instance.ExportToFile(path);
            }
        }
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        LogService.Instance.Clear();
    }
}
