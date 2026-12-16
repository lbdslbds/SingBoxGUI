using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Services;
using static SingBoxConfigGUI.Services.SubscriptionUsage;

namespace SingBoxConfigGUI.Controls;

public sealed partial class SubscriptionTraffic : UserControl
{
    private readonly SubscriptionService subscriptions = SubscriptionService.Instance;
    private string? profile;

    public SubscriptionTraffic()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            subscriptions.Changed += OnChanged;
            Render();
        };
        Unloaded += (_, _) => subscriptions.Changed -= OnChanged;
    }

    internal void ShowProfile(string? path)
    {
        profile = path;
        Render();
    }

    private void OnChanged(string file) => DispatcherQueue.TryEnqueue(() =>
    {
        if (IsLoaded && string.Equals(profile, file, StringComparison.OrdinalIgnoreCase)) Render();
    });

    private void Render()
    {
        if (profile == null || !subscriptions.IsSubscription(profile))
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        Visibility = Visibility.Visible;
        var (status, busy) = subscriptions.GetStatus(profile);
        Refresh.IsEnabled = !busy;
        Refresh.Content = busy ? "刷新中…" : "刷新流量";
        var usage = status?.Usage;
        Used.Visibility = usage == null ? Visibility.Collapsed : Visibility.Visible;
        string detail = "";
        if (usage != null)
        {
            Balance.Text = $"账户剩余流量  {FormatBytes(usage.Remaining)}";
            Used.Value = usage.UsedPercent;
            detail = $"已用 {FormatBytes(usage.Used)} / 共 {FormatBytes(usage.Total)}  ·  ";
        }
        else
        {
            Balance.Text = status?.UpdatedAt != null ? "此订阅未提供有效的流量信息" : "账户剩余流量  —";
        }
        if (status?.UpdatedAt is { } time) detail += $"{time:MM-dd HH:mm} 更新";
        if (status?.Failed == true) detail = "刷新失败  " + detail;
        Detail.Text = detail.Length > 0 ? detail : busy ? "正在查询订阅…" : "点击「刷新流量」查询账户用量";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (profile == null) return;
        try { await subscriptions.RefreshUsageAsync(profile); }
        catch (Exception) { Render(); } // The service retains the last result and flags the failure.
    }
}
