using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Windows.ApplicationModel.DataTransfer;

namespace SingBoxConfigGUI.Views;

public sealed partial class WebPanelPage : Page
{
    private string _currentUrl = "http://127.0.0.1:9090/dashboard/";
    private WebView2? _webView;

    public WebPanelPage()
    {
        this.InitializeComponent();
        this.Loaded += WebPanelPage_Loaded;
        this.Unloaded += WebPanelPage_Unloaded;
    }

    private void WebPanelPage_Loaded(object sender, RoutedEventArgs e)
    {
        SingBoxService.Instance.StateChanged += OnServiceStateChanged;
        UpdateView(SingBoxService.Instance.State);
    }

    private void WebPanelPage_Unloaded(object sender, RoutedEventArgs e)
    {
        SingBoxService.Instance.StateChanged -= OnServiceStateChanged;
        // 离开页面时销毁 WebView2 控件以完全释放 Chromium 占用的进程内存
        DestroyWebView();
    }

    private void OnServiceStateChanged(ConnectionState state)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded) UpdateView(SingBoxService.Instance.State);
        });
    }

    private void UpdateView(ConnectionState state)
    {
        _currentUrl = SingBoxService.Instance.DashboardUrl;
        UrlTextBlock.Text = _currentUrl;

        if (state == ConnectionState.Connected)
        {
            BtnStartProxy.Visibility = Visibility.Collapsed;
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            WebViewContainer.Visibility = Visibility.Visible;
            _ = LoadWebPanelAsync();
        }
        else
        {
            BtnStartProxy.Visibility = Visibility.Visible;
            PlaceholderPanel.Visibility = Visibility.Visible;
            WebViewContainer.Visibility = Visibility.Collapsed;
            DestroyWebView();
        }
    }

    private async Task LoadWebPanelAsync(bool reload = false)
    {
        if (!IsLoaded || SingBoxService.Instance.State != ConnectionState.Connected) return;

        WebView2? webView = _webView;
        try
        {
            if (webView == null)
            {
                webView = new WebView2
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
                _webView = webView;
                WebViewContainer.Children.Clear();
                WebViewContainer.Children.Add(webView);
            }

            await webView.EnsureCoreWebView2Async();
            // 页面离开或代理断开会关闭控件，旧的初始化任务不得再使用它。
            if (_webView != webView || !IsLoaded || SingBoxService.Instance.State != ConnectionState.Connected) return;

            var uri = new Uri(_currentUrl);
            if (webView.Source != uri)
                webView.Source = uri;
            else if (reload)
                webView.CoreWebView2.Reload();
        }
        catch (Exception ex)
        {
            if (_webView != webView || !IsLoaded || SingBoxService.Instance.State != ConnectionState.Connected) return;

            DestroyWebView();
            LogService.Instance.AddLog($"[WebPanel] 加载网络面板失败: {ex.Message}");
            WebViewContainer.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Error,
                Title = "网络面板加载失败",
                Message = $"{ex.Message}\n请点击刷新重试。",
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(16)
            });
        }
    }

    private void DestroyWebView()
    {
        var webView = _webView;
        _webView = null;
        WebViewContainer.Children.Clear();
        if (webView != null)
        {
            try
            {
                webView.Close();
            }
            catch (Exception ex)
            {
                LogService.Instance.AddLog($"[WebPanel] 释放网络面板失败: {ex.Message}");
            }
            MemoryHelper.ScheduleTrim(400);
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        await LoadWebPanelAsync(reload: true);
    }

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenUrlInBrowser(_currentUrl);
    }

    private void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        var pkg = new DataPackage();
        pkg.SetText(_currentUrl);
        Clipboard.SetContent(pkg);
    }

    private void StartProxy_Click(object sender, RoutedEventArgs e)
    {
        var selected = SettingsService.Instance.Config.ProxyMode;
        if (System.IO.File.Exists(SingBoxService.Instance.ResolveConfigFullPath(selected)))
            SingBoxService.Instance.Start(selected);
        else
            _ = JsonPreviewHelper.ShowError(XamlRoot, "尚未选择配置", "请先在配置文件页导入订阅，或在主页选择本地配置。");
    }
}
