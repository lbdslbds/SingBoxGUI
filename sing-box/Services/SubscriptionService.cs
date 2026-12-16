using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SingBoxConfigGUI.Helpers;

namespace SingBoxConfigGUI.Services;

internal sealed class SubscriptionService(string workDir, HttpClient client)
{
    private static readonly Lazy<SubscriptionService> Shared = new(() => new(FileHelper.GetWorkDir(),
        new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })));
    internal static SubscriptionService Instance => Shared.Value;

    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly string directory = Path.GetFullPath(Path.Combine(workDir, "custom_configs"));
    private readonly Lock sync = new();
    private readonly HashSet<string> busy = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SubscriptionStatus> statuses = new(StringComparer.OrdinalIgnoreCase);
    internal event Action<string>? Changed;

    internal (SubscriptionStatus? Status, bool Busy) GetStatus(string file)
    {
        lock (sync) return (statuses.GetValueOrDefault(file), busy.Contains(file));
    }

    internal static Uri ParseAddress(string input)
    {
        const string prefix = "sing-box://import-remote-profile?";
        string text = input.Trim();
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var query = text[prefix.Length..].Split('#', 2)[0];
            string? address = null;
            foreach (var item in query.Split('&'))
            {
                if (!item.StartsWith("url=", StringComparison.OrdinalIgnoreCase)) continue;
                if (address != null) throw new FormatException("订阅包含多个地址。");
                address = Uri.UnescapeDataString(item[4..].Replace('+', ' '));
            }
            text = address ?? "";
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new FormatException("请输入 HTTPS 配置地址或 sing-box://import-remote-profile 导入链接。");
        return uri;
    }

    private string SecretPath(string file)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), directory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择订阅目录中的配置。");
        return Path.Combine(workDir, ".subscriptions", Path.GetFileName(file) + ".dat");
    }

    internal bool IsSubscription(string file) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), directory, StringComparison.OrdinalIgnoreCase)
        && File.Exists(SecretPath(file));

    internal void Forget(string file)
    {
        lock (sync)
        {
            File.Delete(SecretPath(file));
            statuses.Remove(file);
        }
        Changed?.Invoke(file);
    }

    internal static Func<string, CancellationToken, Task>? GetValidator() =>
        File.Exists(ProcessHelper.CorePath) ? ValidateAsync : null;

    private static async Task ValidateAsync(string file, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file)!;
        var check = await ProcessHelper.RunSingBoxAsync(["check", "-c", file, "-D", dir], dir, ct);
        if (check.ExitCode != 0) throw new InvalidDataException("内核校验未通过，原配置未更改。请检查订阅内容和内核版本。");
    }

    internal async Task RefreshAllAsync(CancellationToken ct)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.GetFiles(directory, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            if (!IsSubscription(file)) continue;
            try
            {
                await FetchAsync(file, null, FetchMode.Automatic, GetValidator(), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Never log a remote address, the response body or kernel output.
                LogService.Instance.AddLog($"[Subscription] WARN {Path.GetFileName(file)} 自动刷新失败，已保留原配置（{ex.GetType().Name}）。");
            }
        }
    }

    private enum FetchMode { Import, Manual, Automatic, UsageOnly }

    internal async Task<string> ImportAsync(string name, string input, Func<string, CancellationToken, Task>? validate,
        CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new FormatException("请填写 1 到 80 个字符的有效订阅名称。");
        string file = Path.Combine(directory, "订阅-" + name + ".json");
        if (File.Exists(file) || IsSubscription(file)) throw new IOException("此名称已存在，请换名或刷新原订阅。");
        await FetchAsync(file, ParseAddress(input), FetchMode.Import, validate, ct);
        return file;
    }

    internal Task RefreshAsync(string file, Func<string, CancellationToken, Task>? validate, CancellationToken ct = default) =>
        FetchAsync(file, null, FetchMode.Manual, validate, ct);

    internal Task RefreshUsageAsync(string file, CancellationToken ct = default) =>
        FetchAsync(file, null, FetchMode.UsageOnly, null, ct);

    private async Task FetchAsync(string file, Uri? address, FetchMode mode, Func<string, CancellationToken, Task>? validate,
        CancellationToken ct)
    {
        file = Path.GetFullPath(file);
        bool create = mode == FetchMode.Import;
        lock (sync)
        {
            if (!busy.Add(file))
            {
                if (mode == FetchMode.Automatic) return;
                throw new InvalidOperationException("正在刷新此订阅，请稍后重试。");
            }
        }
        string? temp = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            Changed?.Invoke(file);
            var uri = address ?? ParseAddress(PrivateStorage.Read(SecretPath(file))
                ?? throw new InvalidOperationException("当前配置没有绑定订阅。"));
            var original = File.GetLastWriteTimeUtc(file);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException($"订阅返回 HTTP {(int)response.StatusCode}。请检查链接、账户状态或使用最终 HTTPS 地址。");
            var usage = SubscriptionUsage.Parse(response.Headers);
            if (mode != FetchMode.UsageOnly)
            {
                Directory.CreateDirectory(directory);
                temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
                await DownloadAsync(response.Content, temp, timeout.Token);
                if (mode == FetchMode.Automatic && await SameContentAsync(file, temp, timeout.Token))
                {
                    // Usage can change even when the profile hasn't changed.
                    File.Delete(temp);
                    temp = null;
                }
                else if (validate != null) await validate(temp, timeout.Token);
            }
            lock (sync)
            {
                timeout.Token.ThrowIfCancellationRequested();
                // Unlinking during a download must prevent a late write.
                if (!create && !IsSubscription(file)) return;
                if (temp != null)
                {
                    if (!create && (!File.Exists(file) || File.GetLastWriteTimeUtc(file) != original))
                        throw new IOException("下载期间本地配置已更改，请重新刷新。");
                    if (create) PrivateStorage.Save(SecretPath(file), uri.AbsoluteUri);
                    try { File.Move(temp, file, overwrite: !create); }
                    catch { if (create) File.Delete(SecretPath(file)); throw; }
                    temp = null;
                }
                statuses[file] = new(usage, DateTimeOffset.Now, false);
            }
        }
        catch (Exception ex)
        {
            if (!create && !ct.IsCancellationRequested)
            {
                lock (sync)
                {
                    if (IsSubscription(file))
                    {
                        var previous = statuses.GetValueOrDefault(file);
                        statuses[file] = new(previous?.Usage, previous?.UpdatedAt, true);
                    }
                }
            }
            if (ex is JsonException) throw new InvalidDataException("返回内容不是有效的 sing-box JSON 配置。");
            if (ex is HttpRequestException) throw new InvalidDataException("无法安全连接到订阅服务器，请检查网络和链接。");
            throw;
        }
        finally
        {
            lock (sync) busy.Remove(file);
            Changed?.Invoke(file);
            if (temp != null) File.Delete(temp);
        }
    }

    private static async Task<bool> SameContentAsync(string file, string temp, CancellationToken ct)
    {
        if (new FileInfo(file).Length != new FileInfo(temp).Length) return false;
        await using var current = File.OpenRead(file);
        await using var next = File.OpenRead(temp);
        var original = await SHA256.HashDataAsync(current, ct);
        var downloaded = await SHA256.HashDataAsync(next, ct);
        return original.AsSpan().SequenceEqual(downloaded);
    }

    private static async Task DownloadAsync(HttpContent content, string temp, CancellationToken ct)
    {
        if (content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("订阅超过 16 MiB。");
        await using (var input = await content.ReadAsStreamAsync(ct))
        await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            byte[] buffer = new byte[81920];
            int count;
            while ((count = await input.ReadAsync(buffer, ct)) > 0)
            {
                if (output.Length + count > MaxBytes) throw new InvalidDataException("订阅超过 16 MiB。");
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
            }
        }
        await using (var input = File.OpenRead(temp))
        using (var doc = await JsonDocument.ParseAsync(input, cancellationToken: ct))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("outbounds", out var nodes) ||
                nodes.ValueKind != JsonValueKind.Array || nodes.GetArrayLength() == 0)
                throw new InvalidDataException("需要包含 outbounds 的完整 sing-box JSON 配置。");
        }
    }
}
