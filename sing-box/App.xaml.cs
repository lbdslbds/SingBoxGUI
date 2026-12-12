using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using SingBoxConfigGUI.Services;

namespace SingBoxConfigGUI;

public partial class App : Application
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBox(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    private Window? _window;

    public App()
    {
        this.InitializeComponent();

        AppDomain.CurrentDomain.ProcessExit += (s, e) =>
        {
            SingBoxService.Instance.TerminateOnExit();
        };

        this.UnhandledException += (sender, e) =>
        {
            SingBoxService.Instance.TerminateOnExit();
            string msg = $"[XAML UnhandledException]\n{e.Message}\n\nException: {e.Exception}";
            try { File.WriteAllText("crash_xaml.log", msg); } catch { }
            MessageBox(IntPtr.Zero, msg, "SingBoxConfigGUI XAML Error", 0x10);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception ex)
        {
            SingBoxService.Instance.TerminateOnExit();
            string msg = $"[OnLaunched Crash]\n{ex.Message}\n\nStack Trace:\n{ex.StackTrace}";
            try { File.WriteAllText("crash_launch.log", msg); } catch { }
            MessageBox(IntPtr.Zero, msg, "SingBoxConfigGUI Window Launch Error", 0x10);
        }
    }
}
