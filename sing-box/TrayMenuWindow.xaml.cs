using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace SingBoxConfigGUI;

/// <summary>A small, reusable WinUI command window anchored to the notification icon.</summary>
public sealed partial class TrayMenuWindow : Window
{
    private const double MenuDesignWidth = 360;
    private const double MenuScale = 0.5;

    private readonly MainWindow _owner;
    private readonly IntPtr _hwnd;
    private readonly OverlappedPresenter _presenter;
    private bool _updating;
    private bool _configFlyoutOpen;
    private bool _closed;
    private PointInt32 _anchor;
    private XamlRoot? _xamlRoot;
    private double _layoutScale;
    private bool _positioning;
    private bool _visible;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public TrayMenuWindow(MainWindow owner)
    {
        InitializeComponent();
        PanelContent.Width = MenuDesignWidth;
        _owner = owner;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        // Apply the context-menu presenter explicitly so its chrome is
        // configured consistently, independent of the default presenter.
        _presenter = OverlappedPresenter.CreateForContextMenu();
        _presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(_presenter);
        _presenter.SetBorderAndTitleBar(false, false);
        // Let DWM draw native rounded corners on Windows 11; Windows 10 ignores this.
        int roundCorners = 2;
        DwmSetWindowAttribute(_hwnd, 33, ref roundCorners, sizeof(int));
        Activated += OnActivated;
        Closed += OnClosed;
        PanelContent.Loaded += OnContentLoaded;
        SettingsService.Instance.SettingsChanged += OnSettingsChanged;
        SingBoxService.Instance.StateChanged += OnStateChanged;
    }

    public void ShowAt(int screenX, int screenY)
    {
        _visible = true;
        _anchor = new PointInt32(screenX, screenY);
        ErrorText.Visibility = Visibility.Collapsed;
        ApplyTheme(SettingsService.Instance.Config.ThemeMode);
        RefreshState();
        // Move onto the destination monitor before reading its per-monitor DPI.
        var area = DisplayArea.GetFromPoint(_anchor, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Move(new PointInt32(Math.Clamp(screenX, area.X, area.X + area.Width - 1),
            Math.Clamp(screenY, area.Y, area.Y + area.Height - 1)));
        PositionWindow();
        AppWindow.Show();
        SetForegroundWindow(_hwnd);
        Activate();
        // WinUI's first activation completes the native window setup. Reapply
        // the menu chrome and size the actual client area after that setup.
        _presenter.SetBorderAndTitleBar(false, false);
        PositionWindow();
        ConnectionToggle.Focus(FocusState.Programmatic);
    }

    public void Dismiss()
    {
        if (_closed) return;
        _visible = false;
        ConfigFlyout.Hide();
        AppWindow.Hide();
    }

    public void ApplyTheme(string theme)
    {
        PanelContent.RequestedTheme = theme.ToLowerInvariant() switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }

    private void PositionWindow()
    {
        if (_closed || !_visible || _positioning) return;
        _positioning = true;
        try
        {
            double scale = PanelContent.XamlRoot?.RasterizationScale ?? Math.Max(96, GetDpiForWindow(_hwnd)) / 96.0;
            _layoutScale = scale;
            var area = DisplayArea.GetFromPoint(_anchor, DisplayAreaFallback.Nearest).WorkArea;
            // Preserve the original layout, then let Viewbox scale the complete
            // panel (including native control templates and hit targets) to 50%.
            PanelContent.Measure(new Size(MenuDesignWidth, double.PositiveInfinity));
            int width = Math.Min(area.Width, (int)Math.Ceiling(MenuDesignWidth * scale * MenuScale));
            int height = Math.Min(area.Height, (int)Math.Ceiling(PanelContent.DesiredSize.Height * scale * MenuScale));
            // XAML measures client content; MoveAndResize/Resize size the entire
            // native window and can leave the last row hidden behind its frame.
            AppWindow.ResizeClient(new SizeInt32(width, height));
            var outerSize = AppWindow.Size;
            int gap = (int)Math.Ceiling(8 * scale * MenuScale);
            int x = Math.Clamp(_anchor.X - outerSize.Width, area.X, Math.Max(area.X, area.X + area.Width - outerSize.Width));
            int y = Math.Clamp(_anchor.Y - outerSize.Height - gap, area.Y, Math.Max(area.Y, area.Y + area.Height - outerSize.Height));
            AppWindow.Move(new PointInt32(x, y));
        }
        finally { _positioning = false; }
    }

    private void OnContentLoaded(object sender, RoutedEventArgs e)
    {
        if (_xamlRoot != null) _xamlRoot.Changed -= OnXamlRootChanged;
        _xamlRoot = PanelContent.XamlRoot;
        if (_xamlRoot != null) _xamlRoot.Changed += OnXamlRootChanged;
        PositionWindow();
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        // A resize also raises Changed; only a scale change needs another pass.
        if (Math.Abs(sender.RasterizationScale - _layoutScale) > 0.001)
            DispatcherQueue.TryEnqueue(PositionWindow);
    }

    private string SelectedPath => SingBoxService.Instance.State == ConnectionState.Disconnected
        ? SettingsService.Instance.Config.ProxyMode : SingBoxService.Instance.CurrentConfigPath;

    private void RefreshState()
    {
        var state = SingBoxService.Instance.State;
        _updating = true;
        ConnectionToggle.IsOn = state is ConnectionState.Connected or ConnectionState.Connecting;
        ConnectionToggle.IsEnabled = state != ConnectionState.Disconnecting && (state != ConnectionState.Disconnected || File.Exists(SingBoxService.Instance.ResolveConfigFullPath(SelectedPath)));
        _updating = false;
        ConfigButton.IsEnabled = state == ConnectionState.Disconnected;
        ConfigName.Text = string.IsNullOrEmpty(SelectedPath) ? "请先导入订阅" : Path.GetFileName(SelectedPath);
        ToolTipService.SetToolTip(ConfigButton, state == ConnectionState.Disconnected
            ? SelectedPath : $"正在使用 {SelectedPath}，停止后可切换配置");
        ToolTipService.SetToolTip(ConnectionToggle, state switch
        {
            ConnectionState.Connected => "正在运行，点击停止",
            ConnectionState.Connecting => "正在启动，点击停止",
            ConnectionState.Disconnecting => "正在停止…",
            _ => "点击启动 sing-box"
        });
        if (state != ConnectionState.Disconnected) ConfigFlyout.Hide();
    }

    private void ConnectionToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_updating || _closed) return;
        ErrorText.Visibility = Visibility.Collapsed;
        var service = SingBoxService.Instance;
        if (ConnectionToggle.IsOn && service.State == ConnectionState.Disconnected)
        {
            if (!service.Start(SettingsService.Instance.Config.ProxyMode))
            {
                ErrorText.Text = "启动失败，请打开主窗口检查内核路径、配置文件或运行日志。";
                ErrorText.Visibility = Visibility.Visible;
            }
        }
        else if (!ConnectionToggle.IsOn && service.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            service.Stop();
        }
        RefreshState();
        PositionWindow();
    }

    private void ConfigFlyout_Opening(object sender, object e)
    {
        _configFlyoutOpen = true;
        ConfigFlyout.Items.Clear();
        try
        {
            var files = FileHelper.ScanConfigFiles();
            var selected = SingBoxService.Instance.ResolveConfigFullPath(SelectedPath);
            // Retain an explicitly selected external file in the menu as well.
            if (File.Exists(selected) && !files.Any(file => string.Equals(file.FullPath, selected, StringComparison.OrdinalIgnoreCase)))
                files.Add(new ConfigFileItem { FullPath = selected, RelativePath = SelectedPath });
            foreach (var file in files)
            {
                var item = new ToggleMenuFlyoutItem
                {
                    Text = file.IsBuiltIn ? Path.GetFileName(file.FullPath) : file.RelativePath,
                    IsChecked = string.Equals(file.FullPath, selected, StringComparison.OrdinalIgnoreCase),
                    IsEnabled = File.Exists(file.FullPath) && SingBoxService.Instance.State == ConnectionState.Disconnected
                };
                ToolTipService.SetToolTip(item, file.FullPath);
                item.Click += (_, _) =>
                {
                    if (SingBoxService.Instance.State != ConnectionState.Disconnected) return;
                    SettingsService.Instance.UpdateProxyMode(file.RelativePath);
                    ErrorText.Visibility = Visibility.Collapsed;
                    RefreshState();
                    PositionWindow();
                };
                ConfigFlyout.Items.Add(item);
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Tray] 读取配置列表失败: {ex.Message}");
            ConfigFlyout.Items.Add(new MenuFlyoutItem { Text = "无法读取配置文件", IsEnabled = false });
        }
    }

    private void ConfigFlyout_Closed(object sender, object e)
    {
        _configFlyoutOpen = false;
        DismissIfInactive();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) DismissIfInactive();
    }

    private void DismissIfInactive() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_closed && !_configFlyoutOpen && GetForegroundWindow() != _hwnd) Dismiss();
    });

    private void PanelContent_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !_configFlyoutOpen)
        {
            Dismiss();
            e.Handled = true;
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        _owner.ShowFromTray();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => _owner.ExitFromTray();

    private void OnSettingsChanged(AppConfigModel config) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_closed) return;
        ApplyTheme(config.ThemeMode);
        RefreshState();
    });

    private void OnStateChanged(ConnectionState state) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_closed) RefreshState();
    });

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        _visible = false;
        PanelContent.Loaded -= OnContentLoaded;
        if (_xamlRoot != null) _xamlRoot.Changed -= OnXamlRootChanged;
        SettingsService.Instance.SettingsChanged -= OnSettingsChanged;
        SingBoxService.Instance.StateChanged -= OnStateChanged;
    }
}
