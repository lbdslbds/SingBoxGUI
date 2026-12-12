using System;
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

public sealed partial class ToolsPage : Page
{
    public ToolsPage()
    {
        this.InitializeComponent();
        this.Loaded += ToolsPage_Loaded;
    }

    private void ToolsPage_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateDbStatus();
    }

    private void UpdateDbStatus()
    {
        var workDir = FileHelper.GetWorkDir();
        var geoipPath = Path.Combine(workDir, "geoip.db");
        var geositePath = Path.Combine(workDir, "geosite.db");

        if (File.Exists(geoipPath))
        {
            var sizeMb = new FileInfo(geoipPath).Length / (1024.0 * 1024.0);
            GeoIpStatusText.Text = $"已检测到 ({sizeMb:F2} MB)";
            GeoIpStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
        }
        else
        {
            GeoIpStatusText.Text = "未检测到 (geoip.db 缺失)";
            GeoIpStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE7, 0x4C, 0x3C));
        }

        if (File.Exists(geositePath))
        {
            var sizeMb = new FileInfo(geositePath).Length / (1024.0 * 1024.0);
            GeositeStatusText.Text = $"已检测到 ({sizeMb:F2} MB)";
            GeositeStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
        }
        else
        {
            GeositeStatusText.Text = "未检测到 (geosite.db 缺失)";
            GeositeStatusText.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE7, 0x4C, 0x3C));
        }
    }

    private async void BtnDlGeoIp_Click(object sender, RoutedEventArgs e)
    {
        var workDir = FileHelper.GetWorkDir();
        var dest = Path.Combine(workDir, "geoip.db");

        BtnDlGeoIp.IsEnabled = false;
        BtnDlGeoIp.Content = "下载中 (0%)...";
        GeoIpProgress.Visibility = Visibility.Visible;
        GeoIpProgress.Value = 0;

        var progress = new Progress<int>(percent =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (percent >= 0)
                {
                    GeoIpProgress.IsIndeterminate = false;
                    GeoIpProgress.Value = percent;
                    BtnDlGeoIp.Content = $"下载中 ({percent}%)...";
                }
                else
                {
                    GeoIpProgress.IsIndeterminate = true;
                    BtnDlGeoIp.Content = "正在下载...";
                }
            });
        });

        try
        {
            await UpdateService.Instance.DownloadFileWithProgressAsync(UpdateService.GeoIpUrl, dest, progress);
            OutputTextBox.Text = $"[GeoIP] 成功下载最新数据库至: {dest}";
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"[GeoIP] 下载失败: {ex.Message}";
        }
        finally
        {
            BtnDlGeoIp.IsEnabled = true;
            BtnDlGeoIp.Content = "下载 / 更新";
            GeoIpProgress.Visibility = Visibility.Collapsed;
            UpdateDbStatus();
        }
    }

    private async void BtnDlGeosite_Click(object sender, RoutedEventArgs e)
    {
        var workDir = FileHelper.GetWorkDir();
        var dest = Path.Combine(workDir, "geosite.db");

        BtnDlGeosite.IsEnabled = false;
        BtnDlGeosite.Content = "下载中 (0%)...";
        GeositeProgress.Visibility = Visibility.Visible;
        GeositeProgress.Value = 0;

        var progress = new Progress<int>(percent =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (percent >= 0)
                {
                    GeositeProgress.IsIndeterminate = false;
                    GeositeProgress.Value = percent;
                    BtnDlGeosite.Content = $"下载中 ({percent}%)...";
                }
                else
                {
                    GeositeProgress.IsIndeterminate = true;
                    BtnDlGeosite.Content = "正在下载...";
                }
            });
        });

        try
        {
            await UpdateService.Instance.DownloadFileWithProgressAsync(UpdateService.GeositeUrl, dest, progress);
            OutputTextBox.Text = $"[Geosite] 成功下载最新数据库至: {dest}";
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"[Geosite] 下载失败: {ex.Message}";
        }
        finally
        {
            BtnDlGeosite.IsEnabled = true;
            BtnDlGeosite.Content = "下载 / 更新";
            GeositeProgress.Visibility = Visibility.Collapsed;
            UpdateDbStatus();
        }
    }

    private async void BtnGeoIpList_Click(object sender, RoutedEventArgs e)
    {
        OutputTextBox.Text = "正在执行 geoip list 查询...";
        try
        {
            var (code, output) = await ProcessHelper.RunGeoIpList(FileHelper.GetWorkDir());
            OutputTextBox.Text = string.IsNullOrWhiteSpace(output) ? $"[无输出，退出码: {code}]" : output;
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"查询异常: {ex.Message}";
        }
    }

    private async void BtnGeositeList_Click(object sender, RoutedEventArgs e)
    {
        OutputTextBox.Text = "正在执行 geosite list 查询...";
        try
        {
            var (code, output) = await ProcessHelper.RunGeositeList(FileHelper.GetWorkDir());
            OutputTextBox.Text = string.IsNullOrWhiteSpace(output) ? $"[无输出，退出码: {code}]" : output;
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"查询异常: {ex.Message}";
        }
    }

    private async void BtnCompletionPowershell_Click(object sender, RoutedEventArgs e)
    {
        OutputTextBox.Text = "正在生成 PowerShell 补全脚本...";
        try
        {
            var result = await ProcessHelper.RunCompletion("powershell", FileHelper.GetWorkDir());
            var (code, output) = result;
            if (code == 0) output = result.StandardOutput;
            OutputTextBox.Text = string.IsNullOrWhiteSpace(output) ? $"[无输出，退出码: {code}]" : output;
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"生成异常: {ex.Message}";
        }
    }

    private async void BtnCompletionBash_Click(object sender, RoutedEventArgs e)
    {
        OutputTextBox.Text = "正在生成 Bash 补全脚本...";
        try
        {
            var result = await ProcessHelper.RunCompletion("bash", FileHelper.GetWorkDir());
            var (code, output) = result;
            if (code == 0) output = result.StandardOutput;
            OutputTextBox.Text = string.IsNullOrWhiteSpace(output) ? $"[无输出，退出码: {code}]" : output;
        }
        catch (Exception ex)
        {
            OutputTextBox.Text = $"生成异常: {ex.Message}";
        }
    }

    private void BtnCopyOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(OutputTextBox.Text))
        {
            var pkg = new DataPackage();
            pkg.SetText(OutputTextBox.Text);
            Clipboard.SetContent(pkg);
        }
    }
}
