using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;

namespace SingBoxConfigGUI.Views;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        this.InitializeComponent();
        VersionText.Text = $"GUI 版本: v{UpdateService.CurrentGuiVersion} (WinUI 3 / Windows App SDK)";
        RepositoryLink.Content = $"GitHub 仓库（{UpdateService.GuiRepository}）";
    }

    private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (!UpdateOperationGate.TryEnter()) return;
        BtnCheckUpdate.IsEnabled = false;
        try
        {
            var result = await UpdateService.Instance.CheckGuiUpdateAsync(SettingsService.Instance.Config.CheckGuiPrerelease);
            switch (result)
            {
                case UpdateFailed failure:
                    await ShowDialogAsync("检查更新失败", failure.Message);
                    break;
                case UpToDate:
                    await ShowDialogAsync("检查更新", $"当前已是最新版本 v{UpdateService.CurrentGuiVersion}。");
                    break;
                case UpdateAvailable update:
                    if (!await JsonPreviewHelper.ShowConfirm(XamlRoot, $"发现新版本 v{update.Version}", "从 GitHub Releases 下载更新？配置和内核将保留。")) return;
                    DownloadProgress.Visibility = Visibility.Visible;
                    var progress = new Progress<int>(p => DownloadProgress.Value = Math.Clamp(p, 0, 100));
                    var asset = await UpdateService.DownloadGuiAsync(update, progress);
                    if (await JsonPreviewHelper.ShowConfirm(XamlRoot, "更新已就绪", "立即停止内核并重启应用？选择稍后可再次检查并安装。"))
                        await UpdateService.ApplyAndRestartAsync(asset);
                    break;
            }
        }
        catch (Exception ex) { await ShowDialogAsync("GUI 更新失败", ex.Message); }
        finally
        {
            DownloadProgress.Visibility = Visibility.Collapsed;
            BtnCheckUpdate.IsEnabled = true;
            UpdateOperationGate.Exit();
        }
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenUrlInBrowser($"https://github.com/{UpdateService.GuiRepository}");
    }

    private void OpenSingBoxDocs_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenUrlInBrowser("https://sing-box.sagernet.org/");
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
