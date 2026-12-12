using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SingBoxConfigGUI.Services;

internal sealed class SubscriptionService(string workDir, HttpClient client)
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly string directory = Path.GetFullPath(Path.Combine(workDir, "custom_configs"));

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

    internal void Forget(string file) => File.Delete(SecretPath(file));

    internal async Task<string> ImportAsync(string name, string input, Func<string, CancellationToken, Task>? validate,
        CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new FormatException("请填写 1 到 80 个字符的有效订阅名称。");
        string file = Path.Combine(directory, "订阅-" + name + ".json");
        if (File.Exists(file) || IsSubscription(file)) throw new IOException("此名称已存在，请换名或刷新原订阅。");
        await FetchAsync(file, ParseAddress(input), true, validate, ct);
        return file;
    }

    internal Task RefreshAsync(string file, Func<string, CancellationToken, Task>? validate, CancellationToken ct = default)
    {
        string url = PrivateStorage.Read(SecretPath(file)) ?? throw new InvalidOperationException("当前配置没有绑定订阅。");
        return FetchAsync(file, ParseAddress(url), false, validate, ct);
    }

    private async Task FetchAsync(string file, Uri uri, bool create, Func<string, CancellationToken, Task>? validate,
        CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        ct = timeout.Token;
        try
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException($"订阅返回 HTTP {(int)response.StatusCode}。请检查链接、账户状态或使用最终 HTTPS 地址。");
            if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("订阅超过 16 MiB。");
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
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
            if (validate != null) await validate(temp, ct);
            ct.ThrowIfCancellationRequested();
            if (create) PrivateStorage.Save(SecretPath(file), uri.AbsoluteUri);
            try { File.Move(temp, file, overwrite: !create); }
            catch { if (create) Forget(file); throw; }
        }
        catch (JsonException) { throw new InvalidDataException("返回内容不是有效的 sing-box JSON 配置。"); }
        catch (HttpRequestException) { throw new InvalidDataException("无法安全连接到订阅服务器，请检查网络和链接。"); }
        finally { File.Delete(temp); }
    }
}
