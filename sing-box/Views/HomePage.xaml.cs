using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace SingBoxConfigGUI.Views;

public sealed partial class HomePage : Page
{
    private List<ConfigFileItem> _configFiles = new();
    private bool _updatingConfigSelection;

    public HomePage()
    {
        this.InitializeComponent();
        this.Loaded += HomePage_Loaded;
        this.Unloaded += HomePage_Unloaded;
    }

    private void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        SingBoxService.Instance.StateChanged += OnServiceStateChanged;
        SettingsService.Instance.SettingsChanged += OnSettingsChanged;
        LoadConfigFiles();
        UpdateStateDisplay(SingBoxService.Instance.State);
        _ = LoadKernelVersionAsync();
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        SingBoxService.Instance.StateChanged -= OnServiceStateChanged;
        SettingsService.Instance.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(AppConfigModel config) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!IsLoaded) return;
        if (ModeComboBox.SelectedItem is not ConfigFileItem selected ||
            !string.Equals(selected.RelativePath, SettingsService.Instance.Config.ProxyMode, StringComparison.OrdinalIgnoreCase))
            LoadConfigFiles();
    });

    private void OnServiceStateChanged(ConnectionState state)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateStateDisplay(state);
        });
    }

    private void UpdateStateDisplay(ConnectionState state)
    {
        ConnectBtn.IsEnabled = state != ConnectionState.Disconnected || _configFiles.Count > 0;
        ConnectBtn.State = state;
        ApiEndpointText.Text = SingBoxService.Instance.ApiEndpoint;

        switch (state)
        {
            case ConnectionState.Connected:
                StatusTitleText.Text = "已连接";
                StatusTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
                StatusHintText.Text = "sing-box 内核正在运行，官方网络面板已就绪";

                ServiceStatusText.Text = "正在运行";
                ServiceStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
                ModeComboBox.IsEnabled = false;
                break;

            case ConnectionState.Connecting:
                StatusTitleText.Text = "正在连接...";
                StatusTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));
                StatusHintText.Text = "正在初始化代理内核并载入路由规则...";

                ServiceStatusText.Text = "正在启动...";
                ServiceStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));
                ModeComboBox.IsEnabled = false;
                break;

            case ConnectionState.Disconnecting:
                StatusTitleText.Text = "正在断开...";
                StatusTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
                StatusHintText.Text = "正在发送优雅中断信号并还原网络设置...";

                ServiceStatusText.Text = "正在停止...";
                ServiceStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
                ModeComboBox.IsEnabled = false;
                break;

            case ConnectionState.Disconnected:
            default:
                StatusTitleText.Text = "未连接";
                StatusTitleText.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
                StatusHintText.Text = _configFiles.Count == 0 ? "请先在「配置文件」导入订阅，或将 JSON 放入本地配置目录" : "点击上方按钮启动 sing-box 核心代理";

                ServiceStatusText.Text = "未运行";
                ServiceStatusText.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
                ModeComboBox.IsEnabled = true;
                break;
        }
    }

    private void LoadConfigFiles()
    {
        _updatingConfigSelection = true;
        try
        {
            _configFiles = FileHelper.ScanConfigFiles();
            var savedMode = SettingsService.Instance.Config.ProxyMode;
            if (File.Exists(SingBoxService.Instance.ResolveConfigFullPath(savedMode)) && !_configFiles.Exists(file => string.Equals(file.RelativePath, savedMode, StringComparison.OrdinalIgnoreCase)))
            {
                _configFiles.Add(new ConfigFileItem
                {
                    DisplayName = Path.GetFileName(savedMode),
                    RelativePath = savedMode,
                    FullPath = SingBoxService.Instance.ResolveConfigFullPath(savedMode)
                });
            }
            ModeComboBox.ItemsSource = _configFiles;
            int targetIdx = 0;
            for (int i = 0; i < _configFiles.Count; i++)
            {
                if (string.Equals(_configFiles[i].RelativePath, savedMode, StringComparison.OrdinalIgnoreCase))
                {
                    targetIdx = i;
                    break;
                }
            }

            if (_configFiles.Count > 0)
            {
                ModeComboBox.SelectedIndex = targetIdx;
                if (savedMode != _configFiles[targetIdx].RelativePath)
                    SettingsService.Instance.UpdateProxyMode(_configFiles[targetIdx].RelativePath);
            }
        }
        finally { _updatingConfigSelection = false; }
        UpdateStateDisplay(SingBoxService.Instance.State);
    }

    private async Task LoadKernelVersionAsync()
    {
        var ver = await SingBoxService.Instance.GetKernelVersionAsync();
        DispatcherQueue.TryEnqueue(() =>
        {
            var cleanVer = UpdateService.CleanVersionString(ver);
            if (string.IsNullOrEmpty(cleanVer) || ver.Contains("未知") || ver.Contains("未检测到"))
            {
                KernelVersionText.Text = "未检测到";
            }
            else
            {
                KernelVersionText.Text = $"v{cleanVer}";
            }
        });
    }

    public Task RefreshKernelVersionAsync() => LoadKernelVersionAsync();

    private void OpenProfiles_Click(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToProfiles();

    private void RefreshConfigs_Click(object sender, RoutedEventArgs e)
    {
        LoadConfigFiles();
    }

    private void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingConfigSelection && ModeComboBox.SelectedItem is ConfigFileItem item)
        {
            SettingsService.Instance.UpdateProxyMode(item.RelativePath);
        }
    }

    private void ConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SingBoxService.Instance.State == ConnectionState.Disconnected)
        {
            if (ModeComboBox.SelectedItem is ConfigFileItem item)
            {
                SingBoxService.Instance.Start(item.FullPath);
            }
            else if (_configFiles.Count > 0)
            {
                SingBoxService.Instance.Start(_configFiles[0].FullPath);
            }
        }
        else
        {
            SingBoxService.Instance.Stop();
        }
    }

    private void BtnOpenAppWebview_Click(object sender, RoutedEventArgs e)
    {
        MainWindow.CurrentInstance?.NavigateToWebPanel();
    }

    private void BtnOpenBrowser_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenUrlInBrowser(SingBoxService.Instance.DashboardUrl);
    }

    private void BtnCopyUrl_Click(object sender, RoutedEventArgs e)
    {
        var pkg = new DataPackage();
        pkg.SetText(SingBoxService.Instance.DashboardUrl);
        Clipboard.SetContent(pkg);
    }
}
