using System;
using System.Threading;
using System.Threading.Tasks;

namespace SingBoxConfigGUI.Services;

// One loop for the whole window lifetime, including when it is in the tray.
internal sealed class SubscriptionScheduler(Func<CancellationToken, Task> refresh)
{
    private readonly PeriodicTimer timer = new(Timeout.InfiniteTimeSpan);

    internal void SetInterval(TimeSpan period)
    {
        if (timer.Period != period) timer.Period = period;
    }

    internal async Task RunAsync(bool onStartup, CancellationToken ct)
    {
        using (timer)
        {
            try
            {
                while (onStartup || await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    onStartup = false;
                    ct.ThrowIfCancellationRequested();
                    try { await Task.Run(() => refresh(ct), ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        LogService.Instance.AddLog($"[Subscription] WARN 无法自动刷新订阅（{ex.GetType().Name}）。");
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
    }
}
