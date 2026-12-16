using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using SingBoxConfigGUI.Services;

namespace SingBoxConfigGUI;

public static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBox(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
        {
            string msg = $"[AppDomain Crash]\n{e.ExceptionObject}";
            try { File.WriteAllText("crash_appdomain.log", msg); } catch { }
            MessageBox(IntPtr.Zero, msg, "SingBoxConfigGUI Startup Error", 0x10);
        };

        try
        {
            Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
            using var instance = SingleInstance.TryEnter();
            if (instance == null) return;

            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start((p) =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
        }
        catch (Exception ex)
        {
            string msg = $"[Application.Start Crash]\n{ex.Message}\n\nStack Trace:\n{ex.StackTrace}";
            try { File.WriteAllText("crash_startup.log", msg); } catch { }
            MessageBox(IntPtr.Zero, msg, "SingBoxConfigGUI Initialization Error", 0x10);
        }
    }
}
