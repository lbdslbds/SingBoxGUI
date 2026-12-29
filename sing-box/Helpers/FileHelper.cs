using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SingBoxConfigGUI.Services;
using Windows.Storage.Pickers;

namespace SingBoxConfigGUI.Helpers;

/// <summary>
/// 文件、目录及系统进程交互封装
/// </summary>
public static class FileHelper
{
    /// <summary>
    /// 获取应用程序所在目录
    /// </summary>
    public static string GetAppDir()
    {
        return AppDomain.CurrentDomain.BaseDirectory;
    }

    // Velopack replaces current/ on update. User data and optional kernel live beside it.
    public static string GetWorkDir()
    {
        var locator = Velopack.Locators.VelopackLocator.Current;
        // Keep installed user data outside the installation tree, even across reinstalls.
        if (!locator.IsPortable && locator.AppId == GitHubReleaseSource.FrameworkPackageId)
            return Directory.CreateDirectory(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SingBoxGUI", "Data")).FullName;
        return locator.IsPortable && !string.IsNullOrEmpty(locator.RootAppDir) ? locator.RootAppDir : GetAppDir();
    }

    /// <summary>
    /// 获取本地配置目录
    /// </summary>
    public static string GetProfilesDir()
    {
        var dir = Path.Combine(GetWorkDir(), "custom_configs");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// 获取规则集目录
    /// </summary>
    public static string GetRuleSetDir()
    {
        var dir = Path.Combine(GetProfilesDir(), "rule_sets");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// 扫描可用的配置文件列表 (包含已有的 config.json, config_mixed.json 以及 custom_configs/*.json)
    /// </summary>
    public static List<ConfigFileItem> ScanConfigFiles()
    {
        var list = new List<ConfigFileItem>();
        var workDir = GetWorkDir();

        foreach (var (name, label) in new[] { ("config.json", "TUN"), ("config_mixed.json", "Mixed-In") })
        {
            var path = Path.Combine(workDir, name);
            if (File.Exists(path))
                list.Add(new ConfigFileItem { DisplayName = $"{label} ({name})", RelativePath = name, FullPath = path, IsBuiltIn = true });
        }

        var customDir = GetProfilesDir();
        if (Directory.Exists(customDir))
        {
            foreach (var file in Directory.GetFiles(customDir, "*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var rel = Path.Combine("custom_configs", Path.GetFileName(file));
                var kind = SubscriptionService.Instance.IsSubscription(file) ? "远程订阅" : "本地配置";
                list.Add(new ConfigFileItem
                {
                    DisplayName = $"⚙ {name} ({kind})",
                    RelativePath = rel,
                    FullPath = file,
                    IsBuiltIn = false
                });
            }
        }

        return list;
    }

    /// <summary>
    /// 在资源管理器中打开目录或定位文件
    /// </summary>
    public static void OpenDirectory(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true,
                });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                });
            }
        }
        catch { }
    }

    /// <summary>
    /// 使用系统默认文本编辑器打开文件
    /// </summary>
    public static void OpenInTextEditor(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true,
                });
            }
        }
        catch { }
    }

    /// <summary>
    /// 在默认浏览器中打开指定链接
    /// </summary>
    public static void OpenUrlInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch { }
    }

    /// <summary>
    /// 使用 Win32 文件打开对话框选择文件
    /// </summary>
    public static async Task<string?> PickOpenFile(Window window, string filterName, string filterPattern, string? initialDir = null)
    {
        var picker = new FileOpenPicker();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        picker.ViewMode = PickerViewMode.List;
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        foreach (var ext in filterPattern.Split(';'))
        {
            var trimmed = ext.Trim().TrimStart('*');
            if (!string.IsNullOrEmpty(trimmed))
                picker.FileTypeFilter.Add(trimmed);
        }
        if (picker.FileTypeFilter.Count == 0)
            picker.FileTypeFilter.Add("*");

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    /// <summary>
    /// 使用 Win32 文件保存对话框
    /// </summary>
    public static async Task<string?> PickSaveFile(Window window, string filterName, string filterPattern, string? suggestedFileName = null)
    {
        var picker = new FileSavePicker();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

        var extensions = new List<string>();
        foreach (var ext in filterPattern.Split(';'))
        {
            var trimmed = ext.Trim().TrimStart('*');
            if (!string.IsNullOrEmpty(trimmed))
                extensions.Add(trimmed);
        }
        if (extensions.Count == 0) extensions.Add(".*");
        picker.FileTypeChoices.Add(filterName, extensions);

        if (!string.IsNullOrEmpty(suggestedFileName))
            picker.SuggestedFileName = suggestedFileName;

        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}

public class ConfigFileItem
{
    public string DisplayName { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }

    public override string ToString() => DisplayName;
}
