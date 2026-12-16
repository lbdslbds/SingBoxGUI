using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.Graphics;

namespace SingBoxConfigGUI;

public sealed partial class MainWindow : Window
{
    public static MainWindow? CurrentInstance { get; private set; }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, IntPtr pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint WM_GETMINMAXINFO = 0x0024;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static unsafe IntPtr SubclassCallback(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_GETMINMAXINFO)
        {
            var pMmi = (MINMAXINFO*)lParam;
            uint dpi = GetDpiForWindow(hWnd);
            float scale = dpi > 0 ? (float)dpi / 96f : 1.0f;
            // 设定窗口最小安全尺寸（920 x 640 DIPs），避免控件挤压截断
            pMmi->ptMinTrackSize.x = (int)(920 * scale);
            pMmi->ptMinTrackSize.y = (int)(640 * scale);
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private bool _isSized = false;
    private bool _startupChecksStarted;
    private readonly CancellationTokenSource _windowLifetime = new();
    private readonly SubscriptionScheduler _subscriptions = new(SubscriptionService.Instance.RefreshAllAsync);
    private StagedUpdate? _downloadedGuiUpdate;
    private int _statusGeneration;
    private bool _isMissingKernelNotice;
    private TrayIconService? _trayIcon;
    private TrayMenuWindow? _trayMenu;
    private bool _exitRequested;

    public MainWindow()
    {
        this.InitializeComponent();
        CurrentInstance = this;
        this.Title = SingleInstance.WindowTitle;

        TryInitWindowGeometry();
        TrySetWindowIcon();
        TryInitTrayIcon();

        this.Activated += (s, e) =>
        {
            if (!_isSized)
            {
                _isSized = true;
                SetWindowSizeAndCenter(1180, 780);
            }
        };

        this.Closed += MainWindow_Closed;
        SettingsService.Instance.SettingsChanged += OnSettingsChanged;

        var savedTheme = SettingsService.Instance.Config.ThemeMode;
        ApplyTheme(savedTheme);
    }

    private void TryInitWindowGeometry()
    {
        try
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd != IntPtr.Zero)
            {
                unsafe
                {
                    var fnPtr = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, UIntPtr, IntPtr, IntPtr>)&SubclassCallback;
                    SetWindowSubclass(hWnd, fnPtr, (UIntPtr)101, IntPtr.Zero);
                }
            }
            SetWindowSizeAndCenter(1180, 780);
        }
        catch { }
    }

    private void SetWindowSizeAndCenter(int widthDip, int heightDip)
    {
        try
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd == IntPtr.Zero) return;

            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            if (appWindow == null) return;

            uint dpi = GetDpiForWindow(hWnd);
            float scale = dpi > 0 ? (float)dpi / 96f : 1.0f;

            int widthPx = (int)(widthDip * scale);
            int heightPx = (int)(heightDip * scale);

            var displayArea = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(windowId, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            if (displayArea == null)
            {
                appWindow.Resize(new SizeInt32(widthPx, heightPx));
                return;
            }

            var workArea = displayArea.WorkArea;
            // 确保窗口尺寸不超过屏幕可用工作区的 92%
            widthPx = Math.Min(widthPx, (int)(workArea.Width * 0.92f));
            heightPx = Math.Min(heightPx, (int)(workArea.Height * 0.92f));

            int x = workArea.X + (workArea.Width - widthPx) / 2;
            int y = workArea.Y + (workArea.Height - heightPx) / 2;
            appWindow.MoveAndResize(new RectInt32(x, y, widthPx, heightPx));
        }
        catch { }
    }

    private void TrySetWindowIcon()
    {
        try
        {
            this.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Window] 加载窗口图标失败: {ex.Message}");
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _exitRequested = true;
        SingBoxService.Instance.StateChanged -= OnTrayStateChanged;
        _trayIcon?.Dispose();
        _trayMenu?.Close();
        _trayMenu = null;
        CurrentInstance = null;
        SettingsService.Instance.SettingsChanged -= OnSettingsChanged;
        _windowLifetime.Cancel();
        // 应用程序退出时，确保杀死后台代理进程，避免残留
        SingBoxService.Instance.TerminateOnExit();
    }

    private void TryInitTrayIcon()
    {
        try
        {
            _trayIcon = new TrayIconService(this);
            _trayIcon.ContextMenuRequested += (x, y) =>
            {
                if (_exitRequested) return;
                if (_trayMenu == null)
                {
                    _trayMenu = new TrayMenuWindow(this);
                    _trayMenu.Closed += (_, _) => _trayMenu = null;
                }
                _trayMenu.ShowAt(x, y);
            };
            _trayIcon.OpenRequested += ShowFromTray;
            SingBoxService.Instance.StateChanged += OnTrayStateChanged;
            UpdateTrayToolTip();
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Tray] 初始化托盘失败: {ex.Message}");
            _trayIcon?.Dispose();
            _trayIcon = null;
        }
    }

    public void ShowFromTray()
    {
        if (_exitRequested) return;
        _trayMenu?.Dismiss();
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
            presenter.Restore();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        Activate();
    }

    public void ExitFromTray()
    {
        if (_exitRequested) return;
        _exitRequested = true;
        Close();
    }

    private void OnTrayStateChanged(ConnectionState state) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_exitRequested) UpdateTrayToolTip();
    });

    private void UpdateTrayToolTip()
    {
        var service = SingBoxService.Instance;
        string status = service.State switch
        {
            ConnectionState.Connected => "正在运行",
            ConnectionState.Connecting => "正在启动",
            ConnectionState.Disconnecting => "正在停止",
            _ => "未运行"
        };
        var config = service.State == ConnectionState.Disconnected
            ? SettingsService.Instance.Config.ProxyMode : service.CurrentConfigPath;
        _trayIcon?.UpdateToolTip($"sing-box · {status}\n{Path.GetFileName(config)}");
    }

    private void OnSettingsChanged(AppConfigModel config)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_windowLifetime.IsCancellationRequested) return;
            ConfigureSubscriptionTimer(config);
            UpdateTrayToolTip();
            // Recheck the notice on the UI thread: a GUI update may have replaced it meanwhile.
            if (_windowLifetime.IsCancellationRequested || !_isMissingKernelNotice ||
                !File.Exists(SingBoxService.Instance.FindCorePath())) return;

            _isMissingKernelNotice = false;
            _statusGeneration++;
            StartupStatus.IsOpen = false;
            StartupAction.Visibility = Visibility.Collapsed;
        });
    }

    public void ApplyTheme(string theme)
    {
        var elementTheme = theme.ToLowerInvariant() switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        RootGrid.RequestedTheme = elementTheme;
        ContentFrame.RequestedTheme = elementTheme;
        _trayMenu?.ApplyTheme(theme);

        bool isDark = elementTheme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark
        };

        try
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd != IntPtr.Zero)
            {
                int darkMode = isDark ? 1 : 0;
                DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                int attr19 = darkMode;
                DwmSetWindowAttribute(hWnd, 19, ref attr19, sizeof(int));
            }
        }
        catch { }

        try
        {
            this.AppWindow?.TitleBar?.ResetToDefault();
        }
        catch { }

        try
        {
            this.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        }
        catch { }
    }

    public void NavigateToProfiles()
    {
        foreach (var item in NavView.MenuItems)
            if (item is NavigationViewItem nav && nav.Tag?.ToString() == "Profiles")
            {
                NavView.SelectedItem = nav;
                return;
            }
    }

    public void NavigateToWebPanel()
    {
        foreach (var item in NavView.MenuItems)
        {
            if (item is NavigationViewItem navItem && navItem.Tag?.ToString() == "WebPanel")
            {
                NavView.SelectedItem = navItem;
                ContentFrame.Navigate(typeof(Views.WebPanelPage));
                return;
            }
        }
    }

    private void ConfigureSubscriptionTimer(AppConfigModel config) =>
        _subscriptions.SetInterval(config.AutoRefreshSubscriptions
            ? TimeSpan.FromMinutes(config.SubscriptionRefreshMinutes) : Timeout.InfiniteTimeSpan);

    private async void NavView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_startupChecksStarted) return;
        _startupChecksStarted = true;
        // 默认选中主页
        if (NavView.MenuItems.Count > 0)
        {
            NavView.SelectedItem = NavView.MenuItems[0];
            ContentFrame.Navigate(typeof(Views.HomePage));
        }
        MemoryHelper.ScheduleTrim(1500);
        var config = SettingsService.Instance.Config;
        ConfigureSubscriptionTimer(config);
        _ = _subscriptions.RunAsync(config.RefreshSubscriptionsOnStartup, _windowLifetime.Token);
        await RunStartupChecksAsync();
    }

    private async Task RunStartupChecksAsync()
    {
        if (!UpdateOperationGate.TryEnter()) return;
        try
        {
            if (!File.Exists(SingBoxService.Instance.FindCorePath()))
                await GuideMissingKernelAsync();

            if (_windowLifetime.IsCancellationRequested || !SettingsService.Instance.Config.AutoCheckGuiUpdate) return;

            var result = await UpdateService.Instance.CheckGuiUpdateAsync(
                SettingsService.Instance.Config.CheckGuiPrerelease, _windowLifetime.Token);
            if (result is UpdateFailed error)
            {
                LogService.Instance.AddLog($"[Update] {error.Message}");
                if (!_isMissingKernelNotice) ShowStartupStatus(InfoBarSeverity.Warning, "未能检查 GUI 更新", error.Message);
                return;
            }
            if (result is not UpdateAvailable info) return;
            ShowStartupStatus(InfoBarSeverity.Informational, $"正在下载 GUI v{info.Version}", "正在从 GitHub Releases 获取更新，现有内核将保持不变。");
            int generation = _statusGeneration;
            var progress = new Progress<int>(percent =>
            {
                if (!_windowLifetime.IsCancellationRequested && generation == _statusGeneration)
                    StartupStatus.Message = percent < 0 ? "正在准备更新…" : $"已下载 {percent}%，现有内核将保持不变。";
            });
            _downloadedGuiUpdate = await UpdateService.DownloadGuiAsync(info, progress, _windowLifetime.Token);
            ShowStartupStatus(InfoBarSeverity.Success, $"GUI v{info.Version} 已下载", "可以继续使用应用，准备好后点击重启更新。", "重启更新");
        }
        catch (OperationCanceledException) when (_windowLifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Update] 启动更新失败: {ex.Message}");
            if (!_windowLifetime.IsCancellationRequested)
                ShowStartupStatus(InfoBarSeverity.Warning, "自动更新未完成", "可在「关于」页面重新检查 GUI 更新。详情见运行日志。");
        }
        finally
        {
            UpdateOperationGate.Exit();
        }
    }

    private async Task GuideMissingKernelAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "未检测到 sing-box 内核",
            Content = "标准版安装包不包含 sing-box.exe。下载内核后即可使用代理和内核工具；也可以在系统设置中选择已有内核。",
            PrimaryButtonText = "下载内核",
            SecondaryButtonText = "选择已有内核",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme
        };
        var result = await dialog.ShowAsync();
        _windowLifetime.Token.ThrowIfCancellationRequested();
        if (result != ContentDialogResult.Primary)
        {
            ShowStartupStatus(InfoBarSeverity.Warning, "尚未安装内核", "可在系统设置中下载或选择 sing-box.exe。", "打开设置", missingKernelNotice: true);
            if (result == ContentDialogResult.Secondary) NavigateToSettings();
            return;
        }

        try
        {
            ShowStartupStatus(InfoBarSeverity.Informational, "正在查找内核", "正在检查适配的 sing-box 1.14.x 版本…");
            var kernelResult = await UpdateService.Instance.CheckKernelUpdateAsync(
                SettingsService.Instance.Config.CheckKernelPrerelease, _windowLifetime.Token);
            var info = kernelResult switch
            {
                KernelRelease release => release,
                UpdateFailed error => throw new InvalidOperationException(error.Message)
            };

            int generation = _statusGeneration;
            var progress = new Progress<int>(percent =>
            {
                if (!_windowLifetime.IsCancellationRequested && generation == _statusGeneration)
                    StartupStatus.Message = percent < 0 ? "正在下载内核…" : $"内核下载进度：{percent}%";
            });
            StartupStatus.Title = $"正在下载内核 v{info.Version}";
            string installedPath = await KernelInstaller.DownloadAndInstallAsync(info.DownloadUrl, progress, _windowLifetime.Token);
            ShowStartupStatus(InfoBarSeverity.Success, "内核安装完成", $"已安装至 {installedPath}");
            if (ContentFrame.Content is Views.HomePage homePage) await homePage.RefreshKernelVersionAsync();
        }
        catch (OperationCanceledException) when (_windowLifetime.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Update] 下载内核失败: {ex.Message}");
            ShowStartupStatus(InfoBarSeverity.Warning, "内核下载未完成", $"{ex.Message} 可在设置中重试、启用内核预发布版本或选择已有内核。", "打开设置", missingKernelNotice: true);
        }
    }

    private void ShowStartupStatus(InfoBarSeverity severity, string title, string message, string? action = null, bool missingKernelNotice = false)
    {
        _statusGeneration++;
        _isMissingKernelNotice = missingKernelNotice;
        StartupStatus.Severity = severity;
        StartupStatus.Title = title;
        StartupStatus.Message = message;
        StartupStatus.IsOpen = true;
        StartupAction.Content = action ?? string.Empty;
        StartupAction.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void StartupAction_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadedGuiUpdate == null)
        {
            NavigateToSettings();
            return;
        }
        if (!UpdateOperationGate.TryEnter()) return;
        try
        {
            await UpdateService.ApplyAndRestartAsync(_downloadedGuiUpdate);
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[Update] 应用 GUI 更新失败: {ex.Message}");
            ShowStartupStatus(InfoBarSeverity.Error, "无法应用更新", ex.Message, "重试更新");
        }
        finally
        {
            UpdateOperationGate.Exit();
        }
    }

    private void NavigateToSettings()
    {
        foreach (var item in NavView.FooterMenuItems)
        {
            if (item is NavigationViewItem navigationItem && navigationItem.Tag?.ToString() == "Settings")
            {
                NavView.SelectedItem = navigationItem;
                break;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item)
        {
            var tag = item.Tag?.ToString();
            Type? pageType = tag switch
            {
                "Home" => typeof(Views.HomePage),
                "WebPanel" => typeof(Views.WebPanelPage),
                "Profiles" => typeof(Views.ProfilesPage),
                "RuleSet" => typeof(Views.RuleSetPage),
                "Logs" => typeof(Views.LogsPage),
                "Tools" => typeof(Views.ToolsPage),
                "Settings" => typeof(Views.SettingsPage),
                "About" => typeof(Views.AboutPage),
                _ => null
            };

            if (pageType != null && ContentFrame.CurrentSourcePageType != pageType)
            {
                ContentFrame.Navigate(pageType);
                MemoryHelper.ScheduleTrim(600);
            }
        }
    }
}
