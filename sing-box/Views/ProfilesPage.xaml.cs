using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using SingBoxConfigGUI.Services;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;

namespace SingBoxConfigGUI.Views;

public sealed partial class ProfilesPage : Page
{
    private List<ConfigFileItem> _configFiles = new();

    public ProfilesPage()
    {
        this.InitializeComponent();
        this.Loaded += ProfilesPage_Loaded;
    }

    private void ProfilesPage_Loaded(object sender, RoutedEventArgs e)
    {
        LoadConfigs();
    }

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private readonly SubscriptionService subscriptions = new(FileHelper.GetWorkDir(), Client);

    private void LoadConfigs(string? selected = null)
    {
        selected ??= (ConfigSelector.SelectedItem as ConfigFileItem)?.FullPath ??
            SingBoxService.Instance.ResolveConfigFullPath(SettingsService.Instance.Config.ProxyMode);
        _configFiles = FileHelper.ScanConfigFiles();
        ConfigSelector.ItemsSource = _configFiles;
        ConfigListView.ItemsSource = _configFiles;
        ConfigSelector.SelectedItem = _configFiles.Find(f => f.FullPath.Equals(selected, StringComparison.OrdinalIgnoreCase))
            ?? (_configFiles.Count > 0 ? _configFiles[0] : null);
        UpdateButtons();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        if (BtnMerge == null) return;
        var selected = ConfigSelector.SelectedItem as ConfigFileItem;
        BtnCheck.IsEnabled = BtnFormat.IsEnabled = BtnMerge.IsEnabled = selected != null;
        RefreshSubscription.IsEnabled = ForgetSubscription.IsEnabled =
            selected != null && subscriptions.IsSubscription(selected.FullPath);
    }

    private string GetSelectedConfigPath() => ((ConfigFileItem)ConfigSelector.SelectedItem).FullPath;

    private static async Task ValidateAsync(string file, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file)!;
        var check = await ProcessHelper.RunSingBoxAsync(["check", "-c", file, "-D", dir], dir, ct);
        if (check.ExitCode != 0) throw new InvalidDataException("内核校验未通过，原配置未更改。请检查订阅内容和内核版本。");
    }

    private async void Import_Click(object sender, RoutedEventArgs e) => await FetchAsync(true);
    private async void RefreshSubscription_Click(object sender, RoutedEventArgs e) => await FetchAsync(false);

    private async Task FetchAsync(bool create)
    {
        IsEnabled = false;
        SubscriptionStatus.IsOpen = true;
        SubscriptionStatus.Severity = InfoBarSeverity.Informational;
        SubscriptionStatus.Message = "正在下载并检查订阅…";
        try
        {
            bool hasCore = File.Exists(ProcessHelper.CorePath);
            Func<string, CancellationToken, Task>? validate = hasCore ? ValidateAsync : null;
            string file;
            if (create)
            {
                file = await subscriptions.ImportAsync(SubscriptionName.Text, SubscriptionAddress.Password, validate);
                SubscriptionAddress.Password = SubscriptionName.Text = "";
                if (SingBoxService.Instance.State == ConnectionState.Disconnected)
                    SettingsService.Instance.UpdateProxyMode(Path.GetRelativePath(FileHelper.GetWorkDir(), file));
            }
            else
            {
                file = GetSelectedConfigPath();
                if (!await JsonPreviewHelper.ShowConfirm(XamlRoot, "刷新订阅", "将覆盖此配置的本地编辑。正在运行的配置会在下次连接时更新。"))
                {
                    SubscriptionStatus.IsOpen = false;
                    return;
                }
                await subscriptions.RefreshAsync(file, validate);
            }
            LoadConfigs(file);
            SubscriptionStatus.Severity = hasCore ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
            SubscriptionStatus.Message = hasCore ? "配置已保存并通过内核校验，下次连接时可使用。" :
                "已保存配置。当前仅检查了 JSON 结构，安装内核后请校验。";
        }
        catch (Exception ex)
        {
            SubscriptionStatus.Severity = InfoBarSeverity.Error;
            SubscriptionStatus.Message = ex is OperationCanceledException ? "订阅请求已超时。" : ex.Message;
        }
        finally { IsEnabled = true; UpdateButtons(); }
    }

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            subscriptions.Forget(GetSelectedConfigPath());
            UpdateButtons();
            SubscriptionStatus.Severity = InfoBarSeverity.Success;
            SubscriptionStatus.Message = "订阅链接已移除，本地配置已保留。";
        }
        catch (Exception ex)
        {
            SubscriptionStatus.Severity = InfoBarSeverity.Error;
            SubscriptionStatus.Message = ex.Message;
        }
        SubscriptionStatus.IsOpen = true;
    }

    private async void BtnCheck_Click(object sender, RoutedEventArgs e)
    {
        var path = GetSelectedConfigPath();
        if (!File.Exists(path))
        {
            await ShowDialogAsync("文件不存在", $"未能找到配置文件: {path}");
            return;
        }

        BtnCheck.IsEnabled = false;
        try
        {
            var (code, output) = await ProcessHelper.CheckConfig(path);
            if (code == 0)
            {
                await ShowDialogAsync("配置校验成功", $"配置文件 [{Path.GetFileName(path)}] 校验通过，未检测到任何语法或逻辑错误！");
            }
            else
            {
                await ShowDialogAsync("配置校验失败", $"配置文件 [{Path.GetFileName(path)}] 校验未通过！\n\n退出码: {code}\n\n输出详情:\n{output}");
            }
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("校验异常", ex.Message);
        }
        finally
        {
            BtnCheck.IsEnabled = true;
        }
    }

    private async void BtnFormat_Click(object sender, RoutedEventArgs e)
    {
        var path = GetSelectedConfigPath();
        if (!File.Exists(path))
        {
            await ShowDialogAsync("文件不存在", $"未能找到配置文件: {path}");
            return;
        }

        BtnFormat.IsEnabled = false;
        try
        {
            var (code, output) = await ProcessHelper.FormatConfig(path);
            if (code == 0)
            {
                await ShowDialogAsync("格式化成功", $"配置文件 [{Path.GetFileName(path)}] 已完成标准化格式重写！");
            }
            else
            {
                await ShowDialogAsync("格式化失败", $"格式化退出码: {code}\n\n输出详情:\n{output}");
            }
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("格式化异常", ex.Message);
        }
        finally
        {
            BtnFormat.IsEnabled = true;
        }
    }

    private async void BtnMerge_Click(object sender, RoutedEventArgs e)
    {
        var path = GetSelectedConfigPath();
        if (!File.Exists(path))
        {
            await ShowDialogAsync("文件不存在", $"未能找到配置文件: {path}");
            return;
        }

        BtnMerge.IsEnabled = false;
        try
        {
            var (code, output) = await ProcessHelper.MergeConfig(path);
            if (code == 0)
            {
                await ShowDialogAsync("合并完成", $"合并指令执行完毕。\n\n输出详情:\n{output}");
            }
            else
            {
                await ShowDialogAsync("合并异常", $"退出码: {code}\n\n输出详情:\n{output}");
            }
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("合并异常", ex.Message);
        }
        finally
        {
            BtnMerge.IsEnabled = true;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenDirectory(FileHelper.GetProfilesDir());
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        LoadConfigs();
    }

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            FileHelper.OpenInTextEditor(path);
        }
    }

    private void LocateItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            FileHelper.OpenDirectory(path);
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
