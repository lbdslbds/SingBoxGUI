using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.UI;

namespace SingBoxConfigGUI.Views;

public sealed partial class SettingsPage : Page
{
    private bool _isInitializing = true;

    public SettingsPage()
    {
        this.InitializeComponent();
        this.Loaded += SettingsPage_Loaded;
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _isInitializing = true;

        var cfg = SettingsService.Instance.Config;
        CorePathTextBox.Text = string.IsNullOrEmpty(cfg.CorePath)
            ? SingBoxService.Instance.FindCorePath()
            : cfg.CorePath;

        switch (cfg.ThemeMode.ToLowerInvariant())
        {
            case "light":
                ThemeComboBox.SelectedIndex = 1;
                break;
            case "dark":
                ThemeComboBox.SelectedIndex = 2;
                break;
            case "system":
            default:
                ThemeComboBox.SelectedIndex = 0;
                break;
        }

        RefreshOnStartupSwitch.IsOn = cfg.RefreshSubscriptionsOnStartup;
        AutoRefreshSwitch.IsOn = RefreshMinutes.IsEnabled = cfg.AutoRefreshSubscriptions;
        RefreshMinutes.Maximum = AppConfigModel.MaxRefreshMinutes;
        RefreshMinutes.Value = cfg.SubscriptionRefreshMinutes;
        AutoCheckGuiSwitch.IsOn = cfg.AutoCheckGuiUpdate;
        GuiPrereleaseSwitch.IsOn = cfg.CheckGuiPrerelease;
        KernelPrereleaseSwitch.IsOn = cfg.CheckKernelPrerelease;

        _isInitializing = false;

        _ = UpdateKernelVersionDisplay();
    }

    private async Task UpdateKernelVersionDisplay()
    {
        var ver = await SingBoxService.Instance.GetKernelVersionAsync();
        DispatcherQueue.TryEnqueue(() =>
        {
            var cleanVer = UpdateService.CleanVersionString(ver);
            bool isCompatible = cleanVer.StartsWith("1.14.") || ver.Contains("1.14.");
            if (ver.Contains("未知") || ver.Contains("未检测到") || string.IsNullOrEmpty(cleanVer))
            {
                KernelVersionStatusText.Text = $"当前内核版本: {ver} (建议安装 1.14.x)";
                KernelVersionStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE7, 0x4C, 0x3C));
            }
            else if (isCompatible)
            {
                KernelVersionStatusText.Text = $"当前内核版本: v{cleanVer} (已适配 1.14.x)";
                KernelVersionStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
            }
            else
            {
                KernelVersionStatusText.Text = $"当前内核版本: v{cleanVer} (未完全适配，当前推荐 1.14.x)";
                KernelVersionStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
            }
        });
    }

    private async void BtnBrowseCore_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance != null)
        {
            var path = await FileHelper.PickOpenFile(MainWindow.CurrentInstance, "可执行文件 (*.exe)", "*.exe");
            if (!string.IsNullOrEmpty(path))
            {
                CorePathTextBox.Text = path;
                SettingsService.Instance.UpdateCorePath(path);
                await UpdateKernelVersionDisplay();
            }
        }
    }

    private async void BtnAutoDetectCore_Click(object sender, RoutedEventArgs e)
    {
        var detected = SingBoxService.Instance.FindCorePath();
        CorePathTextBox.Text = detected;
        SettingsService.Instance.UpdateCorePath(detected);
        await UpdateKernelVersionDisplay();
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;

        string theme = ThemeComboBox.SelectedIndex switch
        {
            1 => "light",
            2 => "dark",
            _ => "system"
        };

        SettingsService.Instance.UpdateTheme(theme);
        MainWindow.CurrentInstance?.ApplyTheme(theme);
    }

    private void SubscriptionSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        RefreshMinutes.IsEnabled = AutoRefreshSwitch.IsOn;
        SaveSubscriptionSettings();
    }

    private void RefreshMinutes_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isInitializing) return;
        if (!double.IsFinite(args.NewValue) || args.NewValue != Math.Truncate(args.NewValue))
        {
            sender.Value = SettingsService.Instance.Config.SubscriptionRefreshMinutes;
            return;
        }
        SaveSubscriptionSettings();
    }

    private void SaveSubscriptionSettings() =>
        SettingsService.Instance.UpdateSubscriptionRefresh(RefreshOnStartupSwitch.IsOn,
            AutoRefreshSwitch.IsOn, (int)RefreshMinutes.Value);

    private void AutoCheckGuiSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SettingsService.Instance.UpdateAutoCheckGui(AutoCheckGuiSwitch.IsOn);
    }

    private void GuiPrereleaseSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SettingsService.Instance.UpdateGuiPrerelease(GuiPrereleaseSwitch.IsOn);
    }

    private void KernelPrereleaseSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SettingsService.Instance.UpdateKernelPrerelease(KernelPrereleaseSwitch.IsOn);
    }

    private async void BtnUpdateKernel_Click(object sender, RoutedEventArgs e)
    {
        if (!UpdateOperationGate.TryEnter())
        {
            BtnUpdateKernel.Content = "更新正在进行，请稍后重试";
            return;
        }
        BtnUpdateKernel.IsEnabled = false;
        BtnUpdateKernel.Content = "正在检查内核版本...";

        try
        {
            bool checkPre = SettingsService.Instance.Config.CheckKernelPrerelease;
            var result = await UpdateService.Instance.CheckKernelUpdateAsync(checkPre);
            var info = result switch
            {
                KernelRelease release => release,
                UpdateFailed error => throw new InvalidOperationException(error.Message)
            };

            var currentVer = await SingBoxService.Instance.GetKernelVersionAsync();
            bool hasLocalCore = !string.IsNullOrEmpty(currentVer) &&
                                !currentVer.Contains("未知") &&
                                !currentVer.Contains("未检测到") &&
                                !currentVer.Contains("检测失败");

            if (hasLocalCore && !UpdateService.IsNewerVersion(currentVer, info.Version))
            {
                var cleanCur = UpdateService.CleanVersionString(currentVer);
                await ShowDialogAsync("检查内核更新", $"当前内核已是适配的最新版本 (v{cleanCur})！");
                return;
            }

            string contentText = hasLocalCore
                ? $"当前内核版本: v{UpdateService.CleanVersionString(currentVer)}\n最新可用版本: v{info.Version}\n\n更新内容:\n{info.Changelog}\n\n是否立即下载并替换本地 sing-box.exe？"
                : $"未检测到本地内核文件，发现可用版本 v{info.Version}\n\n更新内容:\n{info.Changelog}\n\n是否立即下载并安装 sing-box.exe？";

            var dialog = new ContentDialog
            {
                Title = $"发现 sing-box 内核新版本 v{info.Version}",
                Content = contentText,
                PrimaryButtonText = "立即更新",
                CloseButtonText = "取消",
                XamlRoot = this.XamlRoot,
                RequestedTheme = this.ActualTheme
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
            {
                await DownloadAndApplyKernelAsync(info.DownloadUrl);
            }
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("更新异常", ex.Message);
        }
        finally
        {
            UpdateOperationGate.Exit();
            BtnUpdateKernel.IsEnabled = true;
            BtnUpdateKernel.Content = "检查并更新内核 (仅限 1.14.x)";
        }
    }

    private async Task DownloadAndApplyKernelAsync(string downloadUrl)
    {
        KernelDownloadProgress.Visibility = Visibility.Visible;
        KernelDownloadProgress.Value = 0;
        BtnUpdateKernel.Content = "下载中 (0%)...";

        var progress = new Progress<int>(percent =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (percent >= 0)
                {
                    KernelDownloadProgress.IsIndeterminate = false;
                    KernelDownloadProgress.Value = percent;
                    BtnUpdateKernel.Content = $"下载中 ({percent}%)...";
                }
                else
                {
                    KernelDownloadProgress.IsIndeterminate = true;
                }
            });
        });

        try
        {
            string installedPath = await KernelInstaller.DownloadAndInstallAsync(downloadUrl, progress);
            CorePathTextBox.Text = installedPath;
            await ShowDialogAsync("内核更新成功", $"已成功安装内核至:\n{installedPath}");
            await UpdateKernelVersionDisplay();
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("内核替换失败", ex.Message);
        }
        finally
        {
            KernelDownloadProgress.Visibility = Visibility.Collapsed;
        }
    }

    private async Task ShowDialogAsync(string title, string content)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            CloseButtonText = "确定",
            XamlRoot = this.XamlRoot,
            RequestedTheme = this.ActualTheme
        };
        await dialog.ShowAsync();
    }
}
