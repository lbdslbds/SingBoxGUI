using System.Net;
using System.Text.Json;
using SingBoxConfigGUI.Services;

internal static class SubscriptionTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    internal static async Task RunAsync(string root)
    {
        var context = AppConfigJsonContext.Default.AppConfigModel;
        var cfg = JsonSerializer.Deserialize("{}", context)!;
        Check(cfg.RefreshSubscriptionsOnStartup && cfg.AutoRefreshSubscriptions && cfg.SubscriptionRefreshMinutes == 30,
            "existing settings default to startup and 30-minute refresh");
        cfg.RefreshSubscriptionsOnStartup = cfg.AutoRefreshSubscriptions = false;
        cfg.SubscriptionRefreshMinutes = 73;
        var saved = JsonSerializer.Deserialize(JsonSerializer.Serialize(cfg, context), context)!;
        Check(!saved.RefreshSubscriptionsOnStartup && !saved.AutoRefreshSubscriptions && saved.SubscriptionRefreshMinutes == 73,
            "subscription settings roundtrip");
        cfg.SubscriptionRefreshMinutes = int.MaxValue;
        Check(cfg.SubscriptionRefreshMinutes == 30, "invalid interval fallback");

        static SubscriptionUsage? Parse(string value)
        {
            using var response = new HttpResponseMessage();
            response.Headers.Add("sUBSCRIPTION-userInfo", value);
            return SubscriptionUsage.Parse(response.Headers);
        }
        Check(Parse("Total = 250000000000;download=55000000000; UPLOAD=8500000000;expire=123;")?.Remaining == 186500000000,
            "case, optional spaces and unknown fields");
        Check(SubscriptionUsage.FormatBytes(250000000000) == "250 GB", "decimal billing units");
        Check(Parse($"upload={long.MaxValue}; download={long.MaxValue}; total=10") is { Remaining: 0, UsedPercent: 100 },
            "over quota clamps without overflow");
        foreach (string bad in new[] { "upload=0;total=20", "upload=-1;download=0;total=20",
            "upload=1;download=a;total=20", "upload=1;download=1;total=20;total=10",
            "upload=1;download=1;total=0", "upload=1;download=1;total=9223372036854775808" })
            Check(Parse(bad) == null, "malformed data must not claim a balance");
        Console.WriteLine("PASS subscription settings, traffic parsing, decimal units and over-quota counters");

        await TestScheduleAsync();
        await TestRefreshAsync(root);
    }

    private static async Task TestScheduleAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var scheduler = new SubscriptionScheduler(async ct =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                first.SetResult();
                await release.Task.WaitAsync(ct);
            }
            else second.TrySetResult();
        });
        var run = scheduler.RunAsync(true, stop.Token);
        await first.Task.WaitAsync(stop.Token);
        scheduler.SetInterval(TimeSpan.FromMilliseconds(20));
        await Task.Delay(100, stop.Token);
        Check(calls == 1, "timer must not overlap a slow startup refresh");
        release.SetResult();
        await second.Task.WaitAsync(stop.Token);
        stop.Cancel();
        await run;

        using var later = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disabled = new SubscriptionScheduler(_ => { tick.TrySetResult(); return Task.CompletedTask; });
        var waiting = disabled.RunAsync(false, later.Token);
        await Task.Delay(50, later.Token);
        Check(!tick.Task.IsCompleted, "startup and timer can be disabled");
        disabled.SetInterval(TimeSpan.FromMilliseconds(20));
        await tick.Task.WaitAsync(later.Token);
        later.Cancel();
        await waiting;
        Console.WriteLine("PASS startup, live interval changes, no overlapping refresh and shutdown");
    }

    private static async Task TestRefreshAsync(string root)
    {
        const string initial = """{"outbounds":[{"type":"direct","tag":"old"}]}""";
        const string updated = """{"outbounds":[{"type":"direct","tag":"new"}]}""";
        const string invalid = """{"outbounds":[{"type":"invalid-core"}]}""";
        string payload = initial;
        string? header = "upload=0;download=10;total=100";
        bool failSecond = false;
        int requests = 0;
        using var client = new HttpClient(new Handler(req =>
        {
            requests++;
            Check(req.Method == HttpMethod.Get && req.RequestUri!.Host == "profiles.invalid", "original subscription only");
            bool other = req.RequestUri!.AbsolutePath == "/second";
            if (other && failSecond) return new(HttpStatusCode.Forbidden);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(other ? initial : payload) };
            if (header != null) response.Headers.Add("Subscription-Userinfo", other ? "upload=1;download=2;total=10" : header);
            return response;
        }));
        var subs = new SubscriptionService(root, client);
        var live = await subs.ImportAsync("Live", "https://profiles.invalid/private-token", null);
        var other = await subs.ImportAsync("Other", "https://profiles.invalid/second", null);
        var local = Path.Combine(Path.GetDirectoryName(live)!, "local.json");
        File.WriteAllText(local, "local only");
        Check(subs.GetStatus(live).Status?.Usage?.Remaining == 90 &&
              subs.GetStatus(other).Status?.Usage?.Remaining == 7, "separate usage per link");
        payload = "invalid json";
        header = "upload=10;download=10;total=100";
        await subs.RefreshUsageAsync(live);
        Check(subs.GetStatus(live).Status?.Usage?.Remaining == 80 && File.ReadAllText(live) == initial,
            "usage-only refresh ignores body and never writes configuration");

        var service = SingBoxService.Instance;
        var mode = SettingsService.Instance.Config.ProxyMode;
        var oldCore = SettingsService.Instance.Config.CorePath;
        SettingsService.Instance.Config.CorePath = Environment.GetEnvironmentVariable("GUI_TEST_SING_BOX") ?? oldCore;
        Check(service.Start(live), "start isolated test core");
        try
        {
            for (int i = 0; i < 150 && service.State == ConnectionState.Connecting; i++) await Task.Delay(40);
            Check(service.State == ConnectionState.Connected, "test core is ready");
            int transitions = 0;
            void OnState(ConnectionState _) => Interlocked.Increment(ref transitions);
            service.StateChanged += OnState;
            try
            {
                requests = 0;
                failSecond = true;
                payload = updated;
                header = "upload=20;download=10;total=100";
                await subs.RefreshAllAsync(default);
                Check(requests == 2 && File.ReadAllText(local) == "local only", "only bound profiles refreshed");
                Check(File.ReadAllText(live) == updated && subs.GetStatus(live).Status?.Usage?.Remaining == 70,
                    "configuration and usage refreshed from one request");
                Check(subs.GetStatus(other).Status is { Failed: true, Usage.Remaining: 7 } &&
                    File.ReadAllText(other) == initial, "failure isolated and stale balance marked");
                subs.Forget(other);
                File.SetLastWriteTimeUtc(live, DateTime.UtcNow.AddMinutes(-5));
                var modified = File.GetLastWriteTimeUtc(live);
                header = "upload=21;download=11;total=100";
                await subs.RefreshAllAsync(default);
                Check(File.GetLastWriteTimeUtc(live) == modified && subs.GetStatus(live).Status?.Usage?.Remaining == 68,
                    "unchanged JSON not replaced when usage changes");
                payload = invalid;
                await subs.RefreshAllAsync(default);
                Check(File.ReadAllText(live) == updated && subs.GetStatus(live).Status?.Failed == true,
                    "core rejection preserves working file");
                payload = initial;
                header = null;
                await subs.RefreshAllAsync(default);
                Check(File.ReadAllText(live) == initial && subs.GetStatus(live).Status is { Failed: false, Usage: null },
                    "missing usage headers do not block refresh or leave a false balance");
                Check(transitions == 0 && service.State == ConnectionState.Connected && service.CurrentConfigPath == live &&
                    SettingsService.Instance.Config.ProxyMode == mode, "refresh cannot restart or switch the running proxy");
            }
            finally { service.StateChanged -= OnState; }
        }
        finally
        {
            service.TerminateOnExit();
            SettingsService.Instance.Config.CorePath = oldCore;
        }
        Console.WriteLine("PASS linked profiles, usage-only GET, failed refresh, validation and uninterrupted running core");

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        payload = updated;
        var pending = subs.RefreshAsync(live, (_, _) => { started.SetResult(); return finish.Task; });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(subs.GetStatus(live).Busy, "in-flight refresh visible");
        var count = requests;
        await subs.RefreshAllAsync(default);
        Check(requests == count, "no duplicate download during manual refresh");
        subs.Forget(live);
        finish.SetResult();
        await pending;
        Check(File.ReadAllText(live) == initial && !subs.IsSubscription(live) && subs.GetStatus(live) == (null, false),
            "unlink prevents late write and clears usage");
        Check(!Directory.EnumerateFiles(Path.GetDirectoryName(live)!, "*.tmp").Any() &&
            !LogService.Instance.GetPlainText().Contains("private-token"), "cleanup and no subscription URL in logs");
        Console.WriteLine("PASS unlink race, cleanup and subscription privacy");
    }
}
