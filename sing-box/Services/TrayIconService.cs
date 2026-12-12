using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SingBoxConfigGUI.Services;

/// <summary>Owns a notification-area icon for the lifetime of the main window.</summary>
public sealed unsafe class TrayIconService : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 42; // WM_APP
    private const uint IconId = 1;
    private const uint SubclassId = 102;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const uint NifMessage = 1;
    private const uint NifIcon = 2;
    private const uint NifTip = 4;
    private const uint NifShowTip = 0x80;
    private const uint WmNcDestroy = 0x0082;
    private const uint WmContextMenu = 0x007B;
    private const uint WmLeftButtonUp = 0x0202;
    private const uint WmRightButtonUp = 0x0205;
    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;

    private readonly MainWindow _owner;
    private readonly IntPtr _windowHandle;
    private readonly uint _taskbarCreatedMessage;
    private GCHandle _instanceHandle;
    private IntPtr _iconHandle;
    private bool _ownsIcon;
    private bool _subclassInstalled;
    private bool _usesVersion4;
    private bool _disposed;
    private string _toolTip = "sing-box";

    public bool IsRegistered { get; private set; }
    public event Action<int, int>? ContextMenuRequested;
    public event Action? OpenRequested;

    public TrayIconService(MainWindow owner)
    {
        _owner = owner;
        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(owner);
        if (_windowHandle == IntPtr.Zero)
            throw new InvalidOperationException("主窗口尚未创建，无法注册托盘图标。");

        fixed (char* messageName = "TaskbarCreated")
            _taskbarCreatedMessage = RegisterWindowMessageW(messageName);
        if (_taskbarCreatedMessage == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法注册任务栏重建消息。");

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
            uint dpi = GetDpiForWindow(_windowHandle);
            int width = GetSystemMetricsForDpi(49, dpi == 0 ? 96 : dpi); // SM_CXSMICON
            int height = GetSystemMetricsForDpi(50, dpi == 0 ? 96 : dpi); // SM_CYSMICON
            fixed (char* path = iconPath)
                _iconHandle = LoadImageW(IntPtr.Zero, path, 1, width, height, 0x0010); // IMAGE_ICON, LR_LOADFROMFILE
            _ownsIcon = _iconHandle != IntPtr.Zero;
            if (_iconHandle == IntPtr.Zero)
                _iconHandle = LoadIconW(IntPtr.Zero, (IntPtr)32512); // Shared IDI_APPLICATION
            if (_iconHandle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法加载托盘图标。");

            _instanceHandle = GCHandle.Alloc(this);
            if (SetWindowSubclass(_windowHandle, CallbackPointer, (UIntPtr)SubclassId,
                    GCHandle.ToIntPtr(_instanceHandle)) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法注册托盘消息处理程序。");
            _subclassInstalled = true;

            // Explorer runs at normal integrity even when the controller is elevated.
            ChangeWindowMessageFilterEx(_windowHandle, _taskbarCreatedMessage, 1, IntPtr.Zero);
            ChangeWindowMessageFilterEx(_windowHandle, CallbackMessage, 1, IntPtr.Zero);
            RegisterIcon();
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void UpdateToolTip(string text)
    {
        if (_disposed) return;
        _toolTip = string.IsNullOrWhiteSpace(text) ? "sing-box" : text;
        if (!IsRegistered)
        {
            RegisterIcon();
            return;
        }

        var data = CreateIconData();
        data.Flags = NifTip | NifShowTip;
        if (Shell_NotifyIconW(NimModify, &data) == 0)
        {
            IsRegistered = false;
            RegisterIcon();
        }
    }

    private NotifyIconData CreateIconData()
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData),
            Window = _windowHandle,
            Id = IconId,
            Flags = NifMessage | NifIcon | NifTip | NifShowTip,
            CallbackMessage = CallbackMessage,
            Icon = _iconHandle,
            Version = 4
        };
        int length = Math.Min(_toolTip.Length, 127);
        // Avoid cutting a UTF-16 surrogate pair at the native buffer boundary.
        if (length > 0 && char.IsHighSurrogate(_toolTip[length - 1])) length--;
        for (int i = 0; i < length; i++) data.Tip[i] = _toolTip[i];
        data.Tip[length] = '\0';
        return data;
    }

    private void RegisterIcon()
    {
        if (_disposed || IsRegistered) return;
        var data = CreateIconData();
        IsRegistered = Shell_NotifyIconW(NimAdd, &data) != 0;
        if (IsRegistered)
            _usesVersion4 = Shell_NotifyIconW(NimSetVersion, &data) != 0;
        else
            LogFailure("托盘图标注册失败，关闭主窗口时将正常退出。");
    }

    private void HandleMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (_disposed) return;
        if (message == _taskbarCreatedMessage)
        {
            IsRegistered = false;
            QueueAction(RegisterIcon);
            return;
        }
        if (message != CallbackMessage) return;

        uint notification = _usesVersion4 ? (uint)((long)lParam & 0xffff) : (uint)(long)lParam;
        uint id = _usesVersion4 ? (uint)(((long)lParam >> 16) & 0xffff) : (uint)(long)wParam;
        if (id != IconId) return;

        if (notification == WmContextMenu || (!_usesVersion4 && notification == WmRightButtonUp))
        {
            var point = GetMenuAnchor(wParam);
            QueueAction(() => ContextMenuRequested?.Invoke(point.X, point.Y));
        }
        else if (notification == NinSelect || notification == NinKeySelect ||
                 (!_usesVersion4 && notification == WmLeftButtonUp))
        {
            QueueAction(() => OpenRequested?.Invoke());
        }
    }

    private Point GetMenuAnchor(IntPtr wParam)
    {
        // Signed 16-bit coordinates preserve monitors to the left/above the primary display.
        int x = unchecked((short)((long)wParam & 0xffff));
        int y = unchecked((short)(((long)wParam >> 16) & 0xffff));
        if (_usesVersion4 && !((x == -1 && y == -1) || (x == 0 && y == 0)))
            return new Point { X = x, Y = y };

        var identifier = new NotifyIconIdentifier
        {
            Size = (uint)sizeof(NotifyIconIdentifier),
            Window = _windowHandle,
            Id = IconId
        };
        Rect rect;
        if (Shell_NotifyIconGetRect(&identifier, &rect) == 0)
            return new Point { X = rect.Left + (rect.Right - rect.Left) / 2, Y = rect.Top };
        Point cursor = default;
        GetCursorPos(&cursor);
        return cursor;
    }

    private void QueueAction(Action action)
    {
        _owner.DispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed) return;
            try { action(); }
            catch (Exception ex) { LogFailure(ex.Message); }
        });
    }

    private static void LogFailure(string message)
    {
        // No managed exception may escape a native window callback.
        try { LogService.Instance.AddLog($"[Tray] {message}"); } catch { }
    }

    private static IntPtr CallbackPointer =>
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, UIntPtr, IntPtr, IntPtr>)&SubclassCallback;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr SubclassCallback(IntPtr window, uint message, IntPtr wParam,
        IntPtr lParam, UIntPtr subclassId, IntPtr referenceData)
    {
        try
        {
            if (referenceData != IntPtr.Zero && GCHandle.FromIntPtr(referenceData).Target is TrayIconService service)
            {
                if (message == WmNcDestroy)
                    service.Dispose();
                else
                    service.HandleMessage(message, wParam, lParam);
            }
        }
        catch (Exception ex) { LogFailure(ex.Message); }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void DeleteIcon()
    {
        if (!IsRegistered) return;
        var data = CreateIconData();
        Shell_NotifyIconW(NimDelete, &data);
        IsRegistered = false;
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        // Environment.Exit (used by GUI updates) does not close the WinUI window first.
        // Only the Shell call is made here; subclass teardown stays on the window thread.
        try { DeleteIcon(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        DeleteIcon();
        if (_subclassInstalled)
        {
            RemoveWindowSubclass(_windowHandle, CallbackPointer, (UIntPtr)SubclassId);
            _subclassInstalled = false;
        }
        if (_instanceHandle.IsAllocated) _instanceHandle.Free();
        if (_ownsIcon && _iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
        _iconHandle = IntPtr.Zero;
        ContextMenuRequested = null;
        OpenRequested = null;
    }

    // Fixed UTF-16 buffers and unmanaged pointers keep this interop compatible with Native AOT.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        public fixed char Tip[128];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public Guid Guid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left; public int Top; public int Right; public int Bottom; }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int Shell_NotifyIconW(uint message, NotifyIconData* data);
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int Shell_NotifyIconGetRect(NotifyIconIdentifier* identifier, Rect* rect);
    [DllImport("comctl32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int SetWindowSubclass(IntPtr window, IntPtr callback, UIntPtr id, IntPtr referenceData);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int RemoveWindowSubclass(IntPtr window, IntPtr callback, UIntPtr id);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(char* message);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr changeFilter);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr instance, char* name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr name);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetCursorPos(Point* point);
}
