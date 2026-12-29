using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace SingBoxConfigGUI.Services;

// Only accept published assets from the configured repository. Never reuse subscription credentials.
internal sealed partial class GitHubReleaseSource(HttpClient client, string repository, bool prereleases,
    CancellationToken lifetime = default) : IUpdateSource
{
    internal const string PackageId = "SingBoxGUI";
    internal const string FrameworkPackageId = "SingBoxGUI.Fdd";
    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, string> PayloadHashes { get; } = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9._-]{0,99}\z")]
    private static partial Regex RepositoryPattern();

    [GeneratedRegex(@"\A(?<id>SingBoxGUI(?:\.Fdd)?)-(?<v>[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?)-(?<type>full|delta)\.(?<hash>[0-9a-fA-F]{64})(?:\.(?<payload>[0-9a-fA-F]{64}))?\.nupkg\.zip\z")]
    private static partial Regex PackagePattern();

    public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel,
        Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
    {
        if (!RepositoryPattern().IsMatch(repository))
            throw new InvalidDataException("更新仓库名称应为 owner/repo。");
        // Velopack supplies the installed package ID from sq.version. Never cross the two delta chains.
        appId ??= PackageId;
        files.Clear();
        PayloadHashes.Clear();
        using var response = await client.GetAsync($"https://api.github.com/repos/{repository}/releases?per_page=100",
            HttpCompletionOption.ResponseHeadersRead, lifetime);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("GitHub 暂时限制了请求，请稍后重试。");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new HttpRequestException("找不到公开的 GUI 更新仓库，请检查仓库地址。");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(lifetime);
        using var data = await JsonDocument.ParseAsync(stream, cancellationToken: lifetime);
        List<VelopackAsset> assets = [];
        foreach (var release in data.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() ||
                (!prereleases && release.GetProperty("prerelease").GetBoolean())) continue;
            var tag = release.GetProperty("tag_name").GetString();
            foreach (var file in release.GetProperty("assets").EnumerateArray())
            {
                if (file.GetProperty("state").GetString() != "uploaded") continue;
                var filename = file.GetProperty("name").GetString() ?? "";
                var match = PackagePattern().Match(filename);
                if (!match.Success || match.Groups["id"].Value != appId || tag != "v" + match.Groups["v"].Value ||
                    !SemanticVersion.TryParse(match.Groups["v"].Value, out var version) ||
                    version.Major < 4 || (!prereleases && version.IsPrerelease)) continue;

                var kind = match.Groups["type"].Value;
                if ((kind == "full") != match.Groups["payload"].Success) continue;
                var sha = match.Groups["hash"].Value;
                var size = file.GetProperty("size").GetInt64();
                if (size <= 0 || (file.TryGetProperty("digest", out var digest) && digest.GetString() is string value &&
                    !value.Equals("sha256:" + sha, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("GitHub 更新文件大小或摘要无效。");

                // Build the URL ourselves instead of following arbitrary URLs from the listing.
                var name = $"{appId}-{version}-{kind}.nupkg";
                var url = $"https://github.com/{repository}/releases/download/{tag}/{filename}";
                if (!files.TryAdd(name, url)) throw new InvalidDataException($"同一版本存在重复更新包：{name}");
                if (kind == "full") PayloadHashes[name] = match.Groups["payload"].Value;
                assets.Add(new VelopackAsset
                {
                    PackageId = appId, Version = version, FileName = name, Size = size,
                    Type = kind == "full" ? VelopackAssetType.Full : VelopackAssetType.Delta,
                    SHA256 = sha.ToUpperInvariant()
                });
            }
        }
        if (!assets.Exists(a => a.Type == VelopackAssetType.Full))
            assets.Clear();
        return new VelopackAssetFeed { Assets = assets.ToArray() };
    }

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset asset, string localFile,
        Action<int> progress, CancellationToken cancelToken)
    {
        if (!files.TryGetValue(asset.FileName, out var url)) throw new InvalidDataException("未找到更新文件。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, cancelToken);
        var ct = linked.Token;
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        try
        {
            await using var output = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, ct)) != 0)
            {
                total += count;
                if (total > asset.Size) throw new InvalidDataException("更新文件超出预期大小。");
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
                progress((int)(total * 100 / asset.Size));
            }
            if (total != asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.SHA256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新包长度或 SHA-256 校验失败。");
        }
        catch { File.Delete(localFile); throw; }
    }
}
