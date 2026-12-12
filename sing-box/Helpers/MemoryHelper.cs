using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SingBoxConfigGUI.Helpers;

/// <summary>
/// 内存优化与工作集修剪辅助类
/// </summary>
public static class MemoryHelper
{
    [DllImport("psapi.dll")]
    private static extern int EmptyWorkingSet(IntPtr hwProc);

    /// <summary>
    /// 触发垃圾回收并释放进程未使用的物理内存工作集
    /// </summary>
    public static void TrimMemory()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            EmptyWorkingSet(Process.GetCurrentProcess().Handle);
        }
        catch { }
    }

    /// <summary>
    /// 延时异步修剪内存，避免在 UI 交互高频时触发 GC
    /// </summary>
    public static void ScheduleTrim(int delayMs = 1200)
    {
        _ = Task.Delay(delayMs).ContinueWith(_ => TrimMemory());
    }
}
