using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SingBoxConfigGUI.Services;

internal static class SingleInstance
{
    internal const string WindowTitle = "sing-box Fluent Controller";
    // Stable across versions and portable directories in this Windows session.
    private const string Name = @"Local\SingBoxGUI.8A1A0772-B3CD-4880-A987-07331C4835C7";

    internal static Mutex? TryEnter()
    {
        // Older builds do not own the mutex. Reuse their window if already open.
        if (TryRestoreWindow()) return null;

        // Creation is atomic, even if neither process has made a window yet.
        // Only the handle's lifetime matters. No thread owns or waits on the mutex.
        var lifetime = new Mutex(false, Name, out bool first);
        if (first) return lifetime;
        lifetime.Dispose();
        TryRestoreWindow();
        return null;
    }

    private static bool TryRestoreWindow()
    {
        var hwnd = FindWindowW(IntPtr.Zero, WindowTitle);
        if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out uint pid) == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (!string.Equals(process.ProcessName, "main", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch (ArgumentException) { return false; } // Window owner just exited.
        catch (InvalidOperationException) { return false; }

        const int SW_RESTORE = 9, SW_SHOW = 5;
        ShowWindowAsync(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
        SetForegroundWindow(hwnd);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindowW(IntPtr className, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
