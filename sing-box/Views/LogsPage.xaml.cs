using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.ApplicationModel.DataTransfer;

namespace SingBoxConfigGUI.Views;

public sealed partial class LogsPage : Page
{
    private readonly ObservableCollection<LogEntry> _displayedLogs = new();
    private string _currentFilter = string.Empty;

    public LogsPage()
    {
        this.InitializeComponent();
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
        var all = LogService.Instance.GetAllLogs();
        foreach (var log in all)
        {
            if (MatchesFilter(log))
            {
                _displayedLogs.Add(log);
            }
        }

        ScrollToBottom();
    }

    private void OnLogAdded(LogEntry entry)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (MatchesFilter(entry))
            {
                _displayedLogs.Add(entry);
                if (_displayedLogs.Count > 2000)
                {
                    _displayedLogs.RemoveAt(0);
                }

                if (AutoScrollSwitch.IsOn)
                {
                    ScrollToBottom();
                }
            }
        });
    }

    private void OnLogsCleared()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _displayedLogs.Clear();
        });
    }

    private bool MatchesFilter(LogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_currentFilter)) return true;
        return entry.RawText.Contains(_currentFilter, StringComparison.OrdinalIgnoreCase);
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
