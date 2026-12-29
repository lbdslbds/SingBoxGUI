using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SingBoxConfigGUI.Helpers;
using Velopack;
using Velopack.Locators;

namespace SingBoxConfigGUI.Services;

internal sealed record StagedUpdate(VelopackAsset Asset, string PayloadHash);
internal sealed record UpdateAvailable(UpdateManager Manager, UpdateInfo Plan, string PayloadHash)
{
    public string Version => Plan.TargetFullRelease.Version.ToString();
}
internal sealed record UpToDate;
internal sealed record UpdateFailed(string Message);
internal union GuiUpdateResult(UpdateAvailable, UpToDate, UpdateFailed);

internal sealed record KernelRelease(string Version, string Changelog, string DownloadUrl);
internal union KernelUpdateResult(KernelRelease, UpdateFailed);

public sealed class UpdateService
{
    public static UpdateService Instance { get; } = new();
    public static string CurrentGuiVersion => VelopackLocator.Current.CurrentlyInstalledVersion?.ToString()
        ?? typeof(UpdateService).Assembly.GetName().Version!.ToString(3);
    private const string KernelRepo = "SagerNet/sing-box";
    public const string GeoIpUrl = "https://github.com/SagerNet/sing-geoip/releases/latest/download/geoip.db";
    public const string GeositeUrl = "https://github.com/SagerNet/sing-geosite/releases/latest/download/geosite.db";

    public static string GuiRepository { get; } = typeof(UpdateService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GuiRepository")?.Value
        ?? "lbdslbds/SingBoxGUI";

    private readonly HttpClient _httpClient = new(new HttpClientHandler { UseCookies = false });

    private UpdateService()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SingBoxGUI", CurrentGuiVersion));
    }

    internal async Task<GuiUpdateResult> CheckGuiUpdateAsync(bool prereleases, CancellationToken ct = default)
    {
        try
        {
            var source = new GitHubReleaseSource(_httpClient, GuiRepository, prereleases, ct);
            var manager = new UpdateManager(source);
            if (!manager.IsInstalled)
                return new UpdateFailed("请使用 v4 便携版或安装版，以便使用 Velopack 更新。");
            var plan = await manager.CheckForUpdatesAsync();
            ct.ThrowIfCancellationRequested();
            if (plan == null) return new UpToDate();
            return new UpdateAvailable(manager, plan, source.PayloadHashes[plan.TargetFullRelease.FileName]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new UpdateFailed(ex.Message); }
    }

    internal static async Task<StagedUpdate> DownloadGuiAsync(UpdateAvailable update, IProgress<int> progress,
        CancellationToken ct = default)
    {
        await update.Manager.DownloadUpdatesAsync(update.Plan, progress.Report, ct);
        ct.ThrowIfCancellationRequested();
        return new StagedUpdate(update.Plan.TargetFullRelease, update.PayloadHash);
    }

    // A delta reconstruction may change ZIP timestamps and compression. Verify every
    // uncompressed entry against the full release digest from the release asset.
    internal static async Task VerifyPayloadAsync(string package, string expected)
    {
        using var zip = ZipFile.OpenRead(package);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in zip.Entries.Where(e => e.Name.Length != 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            digest.AppendData(Encoding.UTF8.GetBytes(entry.FullName + "\0"));
            await using var input = entry.Open();
            digest.AppendData(await SHA256.HashDataAsync(input).ConfigureAwait(false));
        }
        if (!Convert.ToHexString(digest.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新内容与发布清单不符，请重新下载。");
    }

    internal static async Task ApplyAndRestartAsync(StagedUpdate update)
    {
        var locator = VelopackLocator.Current;
        var package = Path.Combine(locator.PackagesDir!, update.Asset.FileName);
        await Task.Run(() => VerifyPayloadAsync(package, update.PayloadHash));
        // Velopack 1.2.161 waits for this PID before replacing current/. Keep the updater independent.
        var psi = new ProcessStartInfo(locator.UpdateExePath!)
        {
            WorkingDirectory = locator.RootAppDir!, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in new[] { "apply", "--waitPid", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), "--package", package })
            psi.ArgumentList.Add(arg);
        Process.StartAndForget(psi);
        MainWindow.CurrentInstance!.Close();
    }

    internal async Task<KernelUpdateResult> CheckKernelUpdateAsync(bool checkPrerelease, CancellationToken ct = default)
    {
        try
        {
            string url = $"https://api.github.com/repos/{KernelRepo}/releases?per_page=50";
            using var response = await _httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateFailed($"HTTP 请求失败: {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return new UpdateFailed("解析内核 Releases 列表失败");
            }

            JsonElement? matchedRelease = null;
            string bestVersion = "";
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
                var tag = release.GetProperty("tag_name").GetString()?.TrimStart('v') ?? "";
                if (tag.StartsWith("1.14.", StringComparison.OrdinalIgnoreCase))
                {
                    _ = ParseVersion(tag);
                    bool isPrerelease = release.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();
                    if (!isPrerelease && (tag.Contains("alpha") || tag.Contains("beta") || tag.Contains("rc")))
                    {
                        isPrerelease = true;
                    }

                    if (checkPrerelease || !isPrerelease)
                    {
                        if (matchedRelease == null || IsNewerVersion(bestVersion, tag))
                        {
                            matchedRelease = release;
                            bestVersion = tag;
                        }
                    }
                }
            }

            if (matchedRelease == null)
            {
                return new UpdateFailed("在 SagerNet/sing-box 中未找到适配的 1.14.x 版本");
            }

            var rel = matchedRelease.Value;
            var version = rel.GetProperty("tag_name").GetString()?.TrimStart('v') ?? "";
            var changelog = rel.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

            if (rel.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    if (name.Contains("windows-amd64", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("legacy", StringComparison.OrdinalIgnoreCase))
                    {
                        var download = a.GetProperty("browser_download_url").GetString();
                        if (!string.IsNullOrWhiteSpace(download)) return new KernelRelease(version, changelog, download);
                    }
                }
            }

            return new UpdateFailed($"内核 v{version} 尚未提供 windows-amd64.zip 下载文件。");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new UpdateFailed(ex.Message); }
    }

    public async Task DownloadFileWithProgressAsync(string url, string destPath, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        var tempPath = destPath + $".{Guid.NewGuid():N}.tmp";

        try
        {
            using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
            using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                    totalRead += bytesRead;

                    if (totalBytes > 0)
                    {
                        int percent = (int)(totalRead * 100 / totalBytes);
                        progress?.Report(percent);
                    }
                    else
                    {
                        progress?.Report(-1);
                    }
                }
            }

            File.Move(tempPath, destPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    public static string CleanVersionString(string verText)
    {
        if (string.IsNullOrWhiteSpace(verText)) return string.Empty;
        var m = System.Text.RegularExpressions.Regex.Match(verText, @"(?:\bversion\s+|\bv)?(\d+(?:\.\d+)+(?:-[0-9A-Za-z.-]+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            return m.Groups[1].Value.Trim();
        }
        return verText.Trim().TrimStart('v', 'V');
    }

    public static bool IsNewerVersion(string currentVer, string latestVer)
    {
        try
        {
            var (current, currentPre) = ParseVersion(currentVer);
            var (latest, latestPre) = ParseVersion(latestVer);
            int comparison = latest.CompareTo(current);
            if (comparison != 0) return comparison > 0;

            // 同一主版本下，正式版高于预发布版。
            if (currentPre == null) return false;
            if (latestPre == null) return true;
            return ComparePrerelease(latestPre, currentPre) > 0;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new FormatException($"无法比较版本“{currentVer}”和“{latestVer}”：{ex.Message}，已停止更新检查。", ex);
        }
    }

    private static (Version Main, string? Prerelease) ParseVersion(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text?.Trim() ?? "",
            @"^(?:(?:sing-box\s+)?version\s+|v)?(?<main>\d+\.\d+(?:\.\d+){0,2})(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!match.Success || !Version.TryParse(match.Groups["main"].Value, out var version))
            throw new FormatException($"版本号“{text}”格式无效");

        // 两段、三段和四段版本统一补齐，避免 1.14 与 1.14.0 被误判为升级。
        return (new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision)),
            match.Groups["pre"].Success ? match.Groups["pre"].Value : null);
    }

    private static int ComparePrerelease(string pre1, string pre2)
    {
        var parts1 = pre1.Split('.');
        var parts2 = pre2.Split('.');
        int max = Math.Max(parts1.Length, parts2.Length);

        for (int i = 0; i < max; i++)
        {
            if (i >= parts1.Length) return -1;
            if (i >= parts2.Length) return 1;

            var p1 = parts1[i];
            var p2 = parts2[i];

            bool isNum1 = System.Numerics.BigInteger.TryParse(p1,
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n1);
            bool isNum2 = System.Numerics.BigInteger.TryParse(p2,
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n2);

            if (isNum1 && isNum2)
            {
                if (n1 != n2) return n1.CompareTo(n2);
            }
            else if (isNum1 && !isNum2)
            {
                return -1;
            }
            else if (!isNum1 && isNum2)
            {
                return 1;
            }
            else
            {
                var match1 = System.Text.RegularExpressions.Regex.Match(p1, @"^([a-zA-Z]+)(\d+)?$");
                var match2 = System.Text.RegularExpressions.Regex.Match(p2, @"^([a-zA-Z]+)(\d+)?$");
                if (match1.Success && match2.Success)
                {
                    string alpha1 = match1.Groups[1].Value.ToLowerInvariant();
                    string alpha2 = match2.Groups[1].Value.ToLowerInvariant();
                    var num1 = match1.Groups[2].Success ? System.Numerics.BigInteger.Parse(match1.Groups[2].Value) : 0;
                    var num2 = match2.Groups[2].Success ? System.Numerics.BigInteger.Parse(match2.Groups[2].Value) : 0;

                    int alphaCmp = string.Compare(alpha1, alpha2, StringComparison.OrdinalIgnoreCase);
                    if (alphaCmp != 0) return alphaCmp;
                    if (num1 != num2) return num1.CompareTo(num2);
                }
                else
                {
                    int cmp = string.Compare(p1, p2, StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;
                }
            }
        }
        return 0;
    }

}
