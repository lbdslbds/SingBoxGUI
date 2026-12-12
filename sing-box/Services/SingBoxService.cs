using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SingBoxConfigGUI.Helpers;

namespace SingBoxConfigGUI.Services;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Disconnecting
}

public class SingBoxService
{
    private static readonly Lazy<SingBoxService> _instance = new(() => new SingBoxService());
    public static SingBoxService Instance => _instance.Value;

    private Process? _coreProcess;
    private readonly object _stateLock = new();
    private ConnectionState _state = ConnectionState.Disconnected;
    private Process? _stoppingProcess;
    private Task? _stopTask;
    private Task? _reader;

    public ConnectionState State
    {
        get => _state;
        private set
        {
            lock (_stateLock)
            {
                if (_state != value)
                {
                    _state = value;
                    StateChanged?.Invoke(_state);
                }
            }
        }
    }

    public string CurrentConfigPath { get; private set; } = string.Empty;
    public string ApiEndpoint { get; private set; } = "127.0.0.1:9090";
    public string DashboardUrl { get; private set; } = "http://127.0.0.1:9090/dashboard/";

    public event Action<ConnectionState>? StateChanged;

    private SingBoxService() { }

    public string FindCorePath()
    {
        var configured = SettingsService.Instance.Config.CorePath;
        var appDir = FileHelper.GetWorkDir();
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(appDir, "sing-box.exe")
            : Path.GetFullPath(configured, appDir);
    }

    public string FindSendCtrlCPath()
    {
        return Path.Combine(FileHelper.GetAppDir(), "send_ctrl_c.exe");
    }

    public string ResolveConfigFullPath(string relativeOrFullPath)
    {
        return Path.GetFullPath(relativeOrFullPath, FileHelper.GetWorkDir());
    }

    public string GetConfigDirectory(string configFullPath)
    {
        var dir = Path.GetDirectoryName(configFullPath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            return dir;
        }
        return FileHelper.GetWorkDir();
    }

    public async Task<string> GetKernelVersionAsync()
    {
        var core = FindCorePath();
        if (!File.Exists(core))
        {
            return "未知 / 未检测到内核";
        }

        try
        {
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await ProcessHelper.RunSingBoxAsync(["version"], ct: timeout.Token);
            if (result.ExitCode != 0) return $"检测失败 (退出码 {result.ExitCode})";
            var output = result.StandardOutput;
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 0)
            {
                return lines[0].Trim();
            }
        }
        catch (Exception ex)
        {
            return $"检测失败: {ex.Message}";
        }

        return "未知";
    }

    public void ParseApiConfig(string configFullPath)
    {
        ApiEndpoint = "127.0.0.1:9090";
        DashboardUrl = "http://127.0.0.1:9090/dashboard/";

        if (!File.Exists(configFullPath)) return;

        try
        {
            var json = File.ReadAllText(configFullPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("services", out var services) && services.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in services.EnumerateArray())
                {
                    if (s.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "api")
                    {
                        var listen = s.TryGetProperty("listen", out var l) ? l.GetString() : "127.0.0.1";
                        var port = s.TryGetProperty("listen_port", out var p) ? p.GetInt32() : 9090;
                        ApiEndpoint = $"{listen}:{port}";
                        DashboardUrl = $"http://{listen}:{port}/dashboard/";
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[App] 解析配置文件 API 设置异常: {ex.Message}");
        }
    }

    public bool Start(string configRelativeOrFullPath)
    {
        Process? process = null;
        try
        {
            lock (_stateLock)
            {
                if (State != ConnectionState.Disconnected || _coreProcess != null)
                    return false;

                var corePath = FindCorePath();
                if (!File.Exists(corePath))
                {
                    LogService.Instance.AddLog($"[App] 找不到 sing-box.exe 内核文件 (尝试路径: {corePath})，请在设置中指定！");
                    return false;
                }

                var fullConfigPath = ResolveConfigFullPath(configRelativeOrFullPath);
                if (!File.Exists(fullConfigPath))
                {
                    LogService.Instance.AddLog($"[App] 配置文件不存在: {fullConfigPath}");
                    return false;
                }

                CurrentConfigPath = fullConfigPath;
                var workDir = GetConfigDirectory(fullConfigPath);
                ParseApiConfig(fullConfigPath);
                LogService.Instance.AddLog($"[App] 正在启动内核: {corePath}");
                LogService.Instance.AddLog($"[App] 配置文件: {fullConfigPath}");
                LogService.Instance.AddLog($"[App] 工作目录: {workDir}");

                var psi = new ProcessStartInfo
                {
                    FileName = corePath,
                    Arguments = $"run -c \"{fullConfigPath}\" -D \"{workDir}\"",
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    KillOnParentExit = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                process = new Process { StartInfo = psi };
                _coreProcess = process;
                State = ConnectionState.Connecting;

                if (!process.Start())
                    throw new InvalidOperationException("启动 sing-box 进程失败！");

                _reader = Task.Run(() => ReadLogsAsync(process));
            }
            return true;
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[App] 启动 sing-box 异常: {ex.Message}");
            if (process != null)
                StopProcess(process, requestGracefulStop: false);
            else
                State = ConnectionState.Disconnected;
            return false;
        }
    }

    private async Task ReadLogsAsync(Process process)
    {
        try
        {
            await foreach (var line in process.ReadAllLinesAsync().ConfigureAwait(false))
            {
                var text = line.Content;
                if (string.IsNullOrEmpty(text)) continue;
                LogService.Instance.AddLog(text);
                if (!text.Contains("listening", StringComparison.OrdinalIgnoreCase) &&
                    !text.Contains("started", StringComparison.OrdinalIgnoreCase)) continue;
                lock (_stateLock)
                {
                    if (ReferenceEquals(process, _coreProcess) && State == ConnectionState.Connecting)
                    {
                        State = ConnectionState.Connected;
                        LogService.Instance.AddLog("[App] sing-box 内核已就绪，代理连接成功！");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[App] 日志读取中断: {ex.Message}");
            lock (_stateLock)
                if (ReferenceEquals(process, _coreProcess)) Stop();
        }
        await process.WaitForExitAsync().ConfigureAwait(false);
        OnProcessExited(process, EventArgs.Empty);
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (sender is not Process process) return;
        int exitCode = -1;
        try { exitCode = process.ExitCode; } catch (InvalidOperationException) { }
        LogService.Instance.AddLog($"[App] sing-box 进程已退出 (退出码: {exitCode})");
        lock (_stateLock)
        {
            // A previous process may exit after another instance has already started.
            if (ReferenceEquals(_coreProcess, process) && !ReferenceEquals(_stoppingProcess, process))
            {
                _coreProcess = null;
                State = ConnectionState.Disconnected;
            }
            // The stopping worker owns disposal while it is waiting on this process.
            if (!ReferenceEquals(_stoppingProcess, process))
                process.Dispose();
        }
    }

    public void Stop() => _ = GetOrStartStopTask();

    public void TerminateOnExit() => GetOrStartStopTask().GetAwaiter().GetResult();

    private Task GetOrStartStopTask()
    {
        lock (_stateLock)
        {
            var process = _coreProcess;
            if (process == null)
            {
                return _stopTask ?? Task.CompletedTask;
            }
            if (ReferenceEquals(_stoppingProcess, process) && _stopTask is { IsCompleted: false })
                return _stopTask;

            State = ConnectionState.Disconnecting;
            _stoppingProcess = process;
            var reader = _reader;
            _stopTask = Task.Run(() => StopProcess(process, requestGracefulStop: true, reader));
            return _stopTask;
        }
    }

    private bool TrySendCtrlC(Process process)
    {
        try
        {
            var helperPath = FindSendCtrlCPath();
            if (!File.Exists(helperPath)) return false;
            LogService.Instance.AddLog($"[App] 调用 send_ctrl_c.exe (PID: {process.Id}) 发送中断信号...");
            Process.StartAndForget(new ProcessStartInfo
            {
                FileName = helperPath,
                Arguments = process.Id.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[App] 执行 send_ctrl_c.exe 异常: {ex.Message}");
            return false;
        }
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private void StopProcess(Process process, bool requestGracefulStop, Task? reader = null)
    {
        try
        {
            if (!HasExited(process))
            {
                var grace = requestGracefulStop && TrySendCtrlC(process)
                    ? TimeSpan.FromMilliseconds(2500) : TimeSpan.Zero;
                process.SafeHandle.WaitForExitOrKillOnTimeout(grace);
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.AddLog($"[App] 等待内核退出异常: {ex.Message}");
            try { if (!HasExited(process)) { process.Kill(); process.WaitForExit(2500); } }
            catch (Exception error) { LogService.Instance.AddLog($"[App] 强制终止失败: {error.Message}"); }
        }
        finally
        {
            // Never hold the state lock while draining the last redirected lines.
            if (HasExited(process) && reader != null)
            {
                try { reader.Wait(2500); } catch (AggregateException) { }
            }
            lock (_stateLock)
            {
                if (ReferenceEquals(_stoppingProcess, process)) _stoppingProcess = null;
                if (HasExited(process))
                {
                    if (ReferenceEquals(_coreProcess, process))
                    {
                        _coreProcess = null;
                        State = ConnectionState.Disconnected;
                    }
                    if (reader == null || reader.IsCompleted) process.Dispose();
                }
            }
        }
    }
}
