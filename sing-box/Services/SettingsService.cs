using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SingBoxConfigGUI.Helpers;

namespace SingBoxConfigGUI.Services;

[JsonNamingPolicyAttribute(JsonKnownNamingPolicy.SnakeCaseLower)]
public class AppConfigModel
{
    public string ThemeMode { get; set; } = "system";

    public string CorePath { get; set; } = string.Empty;

    public string ProxyMode { get; set; } = string.Empty;

    public bool RefreshSubscriptionsOnStartup { get; set; } = true;
    public bool AutoRefreshSubscriptions { get; set; } = true;

    public const int MaxRefreshMinutes = (int)((uint.MaxValue - 1) / 60_000);
    public int SubscriptionRefreshMinutes
    {
        get;
        set => field = value is >= 1 and <= MaxRefreshMinutes ? value : 30;
    } = 30;

    public bool AutoCheckGuiUpdate { get; set; } = true;

    public bool CheckGuiPrerelease { get; set; } = false;

    public bool CheckKernelPrerelease { get; set; } = false;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppConfigModel))]
internal partial class AppConfigJsonContext : JsonSerializerContext
{
}

public class SettingsService
{
    private static readonly Lazy<SettingsService> _instance = new(() => new SettingsService());
    public static SettingsService Instance => _instance.Value;

    private readonly string _configFilePath;
    private AppConfigModel _config;

    public AppConfigModel Config => _config;

    public event Action<AppConfigModel>? SettingsChanged;

    private SettingsService()
    {
        _configFilePath = Path.Combine(FileHelper.GetWorkDir(), "gui_config.json");
        _config = Load();
    }

    private AppConfigModel Load()
    {
        if (File.Exists(_configFilePath))
        {
            try
            {
                var json = File.ReadAllText(_configFilePath);
                var loaded = JsonSerializer.Deserialize(json, AppConfigJsonContext.Default.AppConfigModel);
                if (loaded != null)
                {
                    return loaded;
                }
            }
            catch
            {
                // Fallback to default
            }
        }

        return new AppConfigModel();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_config, AppConfigJsonContext.Default.AppConfigModel);
            File.WriteAllText(_configFilePath, json);
            SettingsChanged?.Invoke(_config);
        }
        catch
        {
            // Ignored on write error
        }
    }

    public void UpdateTheme(string themeMode)
    {
        _config.ThemeMode = themeMode;
        Save();
    }

    public void UpdateCorePath(string corePath)
    {
        _config.CorePath = corePath;
        Save();
    }

    public void UpdateProxyMode(string proxyMode)
    {
        _config.ProxyMode = proxyMode;
        Save();
    }

    public void UpdateSubscriptionRefresh(bool onStartup, bool automatic, int minutes)
    {
        _config.RefreshSubscriptionsOnStartup = onStartup;
        _config.AutoRefreshSubscriptions = automatic;
        _config.SubscriptionRefreshMinutes = minutes;
        Save();
    }

    public void UpdateAutoCheckGui(bool autoCheck)
    {
        _config.AutoCheckGuiUpdate = autoCheck;
        Save();
    }

    public void UpdateGuiPrerelease(bool checkPrerelease)
    {
        _config.CheckGuiPrerelease = checkPrerelease;
        Save();
    }

    public void UpdateKernelPrerelease(bool checkPrerelease)
    {
        _config.CheckKernelPrerelease = checkPrerelease;
        Save();
    }
}
