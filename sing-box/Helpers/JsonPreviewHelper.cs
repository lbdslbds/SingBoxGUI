using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SingBoxConfigGUI.Helpers;

/// <summary>
/// JSON 预览 ContentDialog 工具
/// </summary>
public static class JsonPreviewHelper
{
    public static async Task ShowPreview(XamlRoot xamlRoot, string title, string jsonText)
    {
        var textBox = new TextBox
        {
            Text = jsonText,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Code, Consolas, monospace"),
            FontSize = 13,
            MaxHeight = 500,
            MinHeight = 300,
        };
        var scrollViewer = new ScrollViewer
        {
            Content = textBox,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 500,
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = scrollViewer,
            PrimaryButtonText = "复制到剪贴板",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
        };
        ApplyDialogTheme(dialog, xamlRoot);

        dialog.PrimaryButtonClick += (s, e) =>
        {
            var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(jsonText);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
        };

        await dialog.ShowAsync();
    }

    public static async Task ShowError(XamlRoot xamlRoot, string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "确定",
        };
        ApplyDialogTheme(dialog, xamlRoot);
        await dialog.ShowAsync();
    }

    public static async Task<bool> ShowConfirm(XamlRoot xamlRoot, string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = "确定",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        ApplyDialogTheme(dialog, xamlRoot);
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }

    public static void ApplyDialogTheme(ContentDialog dialog, XamlRoot xamlRoot)
    {
        dialog.XamlRoot = xamlRoot;
        if (xamlRoot?.Content is FrameworkElement root)
        {
            dialog.RequestedTheme = root.ActualTheme;
        }
        else
        {
            dialog.RequestedTheme = Application.Current?.RequestedTheme == ApplicationTheme.Dark
                ? ElementTheme.Dark
                : ElementTheme.Light;
        }
    }
}
