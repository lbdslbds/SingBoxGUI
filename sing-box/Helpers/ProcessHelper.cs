using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SingBoxConfigGUI.Services;

namespace SingBoxConfigGUI.Helpers;

public sealed record CommandOutput(int ExitCode, string StandardOutput, string StandardError)
{
    public void Deconstruct(out int code, out string output)
    {
        code = ExitCode;
        output = string.IsNullOrWhiteSpace(StandardError) ? StandardOutput :
            string.IsNullOrWhiteSpace(StandardOutput) ? StandardError :
            StandardOutput.TrimEnd() + Environment.NewLine + StandardError;
    }
}

public static class ProcessHelper
{
    /// <summary>
    /// 获取当前可用的 sing-box.exe 路径
    /// </summary>
    public static string CorePath => SingBoxService.Instance.FindCorePath();

    public static async Task<CommandOutput> RunSingBoxAsync(string[] arguments, string? workingDirectory = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(CorePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? FileHelper.GetWorkDir()
        };
        foreach (var arg in arguments) psi.ArgumentList.Add(arg);
        var result = await Process.RunAndCaptureTextAsync(psi, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new(result.ExitStatus.ExitCode, result.StandardOutput, result.StandardError);
    }

    /// <summary>
    /// 校验配置文件有效性
    /// </summary>
    public static Task<CommandOutput> CheckConfig(string configPath, string? workDir = null)
        => RunSingBoxAsync(["check", "-c", configPath, "-D", workDir ?? FileHelper.GetWorkDir()], workDir);

    /// <summary>
    /// 格式化配置文件并重写
    /// </summary>
    public static Task<CommandOutput> FormatConfig(string configPath, string? workDir = null)
        => RunSingBoxAsync(["format", "-c", configPath, "-w", "-D", workDir ?? FileHelper.GetWorkDir()], workDir);

    /// <summary>
    /// 合并配置文件
    /// </summary>
    public static Task<CommandOutput> MergeConfig(string configPath, string? workDir = null)
        => RunSingBoxAsync(["merge", configPath, "-D", workDir ?? FileHelper.GetWorkDir()], workDir);

    /// <summary>
    /// 编译 JSON 规则集为 SRS
    /// </summary>
    public static Task<CommandOutput> CompileRuleSet(string jsonPath, string srsPath, string? workDir = null)
        => RunSingBoxAsync(["rule-set", "compile", jsonPath, "-o", srsPath], workDir);

    /// <summary>
    /// 反编译 SRS 为 JSON
    /// </summary>
    public static Task<CommandOutput> DecompileRuleSet(string srsPath, string jsonPath, string? workDir = null)
        => RunSingBoxAsync(["rule-set", "decompile", srsPath, "-o", jsonPath], workDir);

    /// <summary>
    /// 格式化 JSON 规则集
    /// </summary>
    public static Task<CommandOutput> FormatRuleSet(string jsonPath, string? workDir = null)
        => RunSingBoxAsync(["rule-set", "format", jsonPath, "-w"], workDir);

    /// <summary>
    /// 列出 GeoIP 数据库国家代码
    /// </summary>
    public static Task<CommandOutput> RunGeoIpList(string? workDir = null)
        => RunSingBoxAsync(["geoip", "list", "-D", workDir ?? FileHelper.GetWorkDir()], workDir);

    /// <summary>
    /// 列出 Geosite 数据库分类
    /// </summary>
    public static Task<CommandOutput> RunGeositeList(string? workDir = null)
        => RunSingBoxAsync(["geosite", "list", "-D", workDir ?? FileHelper.GetWorkDir()], workDir);

    /// <summary>
    /// 生成终端自动补全脚本
    /// </summary>
    public static Task<CommandOutput> RunCompletion(string shell = "powershell", string? workDir = null)
        => RunSingBoxAsync(["completion", shell, "-D", workDir ?? FileHelper.GetWorkDir()], workDir);
}
