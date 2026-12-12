using System.Diagnostics;
namespace SingBoxConfigGUI.Services
{
    public static class ServiceTests
    {
        private const System.Reflection.BindingFlags Private =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }
        private static SingBoxService NewService() =>
            (SingBoxService)Activator.CreateInstance(typeof(SingBoxService), nonPublic: true)!;
        private static void Attach(SingBoxService service, Process process)
        {
            typeof(SingBoxService).GetField("_coreProcess", Private)!.SetValue(service, process);
            typeof(SingBoxService).GetField("_state", Private)!.SetValue(service, ConnectionState.Connected);
            // Use the production async log reader, including its exit and disposal path.
            var method = typeof(SingBoxService).GetMethod("ReadLogsAsync", Private)!;
            var reader = (Task)method.Invoke(service, new object[] { process })!;
            typeof(SingBoxService).GetField("_reader", Private)!.SetValue(service, reader);
        }
        private static Task? StopTask(SingBoxService service) =>
            (Task?)typeof(SingBoxService).GetField("_stopTask", Private)!.GetValue(service);
        private static Process Sleeper(string shell)
        {
            var start = new ProcessStartInfo(shell)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 30" })
                start.ArgumentList.Add(arg);
            return Process.Start(start)!;
        }
        // Only these test-owned child handles are ever terminated by the tests.
        private static void Cleanup(Process process)
        {
            try { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
            catch (InvalidOperationException) { }
            process.Dispose();
        }
        public static void Run(string root, string shell)
        {
            var app = Path.Combine(root, "app");
            var elsewhere = Path.Combine(root, "elsewhere");
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(elsewhere);
            Directory.CreateDirectory(Path.Combine(app, "sing-box"));
            Helpers.FileHelper.AppDirectory = app;
            var service = NewService();
            File.WriteAllText(Path.Combine(root, "sing-box.exe"), "parent");
            File.WriteAllText(Path.Combine(app, "sing-box", "sing-box.exe"), "nested");
            File.WriteAllText(Path.Combine(root, "send_ctrl_c.exe"), "parent");
            File.WriteAllText(Path.Combine(root, "config.json"), "{}");
            File.WriteAllText(Path.Combine(elsewhere, "config.json"), "{}");
            var originalDirectory = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = elsewhere;
                Check(service.FindCorePath() == Path.Combine(app, "sing-box.exe"), "No implicit core directory search");
                Check(service.FindSendCtrlCPath() == Path.Combine(app, "send_ctrl_c.exe"), "Helper must be in app root");
                Check(service.ResolveConfigFullPath("config.json") == Path.Combine(app, "config.json"), "Relative config must use app root");
                Check(service.ResolveConfigFullPath(Path.Combine(root, "config.json")) == Path.Combine(root, "config.json"), "Explicit external config must survive");
                SettingsService.Instance.Config.CorePath = Path.Combine("custom", "core.exe");
                Check(service.FindCorePath() == Path.Combine(app, "custom", "core.exe"), "Relative configured core must use app root even when absent");
                SettingsService.Instance.Config.CorePath = Path.Combine(root, "sing-box.exe");
                Check(service.FindCorePath() == Path.Combine(root, "sing-box.exe"), "Explicit external core must survive");
                SettingsService.Instance.Config.CorePath = "bad\0path";
                Check(!service.Start("config.json"), "Invalid configured path must return a logged failure");
            }
            finally
            {
                Environment.CurrentDirectory = originalDirectory;
                SettingsService.Instance.Config.CorePath = "";
            }

            var config = Path.Combine(app, "api.json");
            File.WriteAllText(config, "{\"services\":[{\"type\":\"api\",\"listen\":\"localhost\",\"listen_port\":9191}]}");
            service.ParseApiConfig(config);
            Check(service.ApiEndpoint == "localhost:9191" && service.DashboardUrl == "http://localhost:9191/dashboard/", "Current API config must work");
            File.WriteAllText(config, "{\"experimental\":{\"clash_api\":{\"external_controller\":\"localhost:9292\"}}}");
            service.ParseApiConfig(config);
            Check(service.ApiEndpoint == "127.0.0.1:9090" && !service.DashboardUrl.EndsWith("/ui/"), "Removed Clash API must not be read");

            var helperPath = Path.Combine(app, "send_ctrl_c.exe");
            foreach (bool brokenHelper in new[] { false, true })
            {
                if (brokenHelper) File.WriteAllText(helperPath, "not an executable");
                var child = Sleeper(shell);
                using var observer = Process.GetProcessById(child.Id);
                service = NewService();
                Attach(service, child);
                try
                {
                    service.TerminateOnExit();
                    Check(observer.WaitForExit(5000), "Missing or broken helper must still terminate the owned child");
                    Check(service.State == ConnectionState.Disconnected, "Termination must clear connection state");
                    service.TerminateOnExit();
                }
                finally { Cleanup(observer); child.Dispose(); }
            }

            File.Delete(helperPath);
            // A harmless helper starts successfully but cannot signal the sleeper.
            // This exercises the real 2.5-second watchdog without starting a proxy.
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "whoami.exe"), helperPath);
            var oldChild = Sleeper(shell);
            var newChild = Sleeper(shell);
            using var oldObserver = Process.GetProcessById(oldChild.Id);
            using var newObserver = Process.GetProcessById(newChild.Id);
            service = NewService();
            Attach(service, oldChild);
            try
            {
                var elapsed = Stopwatch.StartNew();
                service.Stop();
                var firstStop = StopTask(service)!;
                service.Stop();
                Check(ReferenceEquals(firstStop, StopTask(service)), "Concurrent stops must share the same task");
                Attach(service, newChild);
                Check(firstStop.Wait(10000), "Watchdog must finish");
                Check(elapsed.ElapsedMilliseconds >= 2000, "Started helper should get its grace period");
                Check(oldObserver.HasExited, "Watchdog must kill the captured old child");
                Check(!newObserver.HasExited && service.State == ConnectionState.Connected, "Old worker and exit callback must not clear or kill a replacement process");
                File.Delete(helperPath);
                service.TerminateOnExit();
                Check(newObserver.WaitForExit(5000), "Exit must wait for the current child to end");
                Check(service.State == ConnectionState.Disconnected, "Exit must clear current state");
            }
            finally
            {
                Cleanup(oldObserver); Cleanup(newObserver);
                oldChild.Dispose(); newChild.Dispose();
            }
        }
    }
}
