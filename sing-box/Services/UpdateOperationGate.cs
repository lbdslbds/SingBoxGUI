using System.Threading;

namespace SingBoxConfigGUI.Services;

// GUI and kernel updates share the same destination and must not run concurrently.
internal static class UpdateOperationGate
{
    private static int _busy;

    public static bool TryEnter() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    public static void Exit() => Interlocked.Exchange(ref _busy, 0);
}
