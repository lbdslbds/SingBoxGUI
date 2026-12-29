using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Services;
using Velopack;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static async Task Reject<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}

if (args.FirstOrDefault() == "--upgrade")
{
    await UpgradeTest.Run(args[1], args[2]);
    return;
}

if (args.FirstOrDefault() == "version")
{
    Console.WriteLine("sing-box version 1.14.0");
    Console.Error.WriteLine("diagnostic");
    return;
}
if (args.FirstOrDefault() == "run")
{
    Console.WriteLine("started");
    if (args.Contains("-c") && Path.GetFileName(args[Array.IndexOf(args, "-c") + 1]) == "订阅-Live.json")
        await Task.Delay(TimeSpan.FromSeconds(30));
    Console.Error.WriteLine("final diagnostic");
    return;
}
if (args.FirstOrDefault() == "check")
{
    Environment.ExitCode = File.ReadAllText(args[Array.IndexOf(args, "-c") + 1]).Contains("invalid-core") ? 1 : 0;
    return;
}

var root = Directory.CreateTempSubdirectory("singbox-v4-tests-").FullName;
try
{
    LogTests.Run(root);
    ServiceTests.Run(root, args[0]);
    Console.WriteLine("PASS process shutdown, helper failure and replacement races");
    SettingsService.Instance.Config.CorePath = Environment.ProcessPath!;
    var cmd = await ProcessHelper.RunSingBoxAsync(["version"]);
    Check(cmd.ExitCode == 0 && cmd.StandardError.Trim() == "diagnostic" &&
        cmd.StandardOutput.Trim() == "sing-box version 1.14.0", "streams must remain separate");
    var service = SingBoxService.Instance;
    Check(await service.GetKernelVersionAsync() == "sing-box version 1.14.0", "version");
    Check(service.Start(Path.Combine(root, "config.json")), "start test process");
    for (int i = 0; i < 150 && service.State != ConnectionState.Disconnected; i++) await Task.Delay(40);
    Check(service.State == ConnectionState.Disconnected && LogService.Instance.GetPlainText().Contains("final diagnostic"), "drain logs");
    Console.WriteLine("PASS version, separate output and final log delivery");

    var settings = JsonSerializer.Deserialize("""{"theme_mode":"dark","core_path":"custom","proxy_mode":"test","auto_check_gui_update":false,"check_gui_prerelease":true,"check_kernel_prerelease":true}""",
        AppConfigJsonContext.Default.AppConfigModel)!;
    Check(settings.ThemeMode == "dark" && settings.CorePath == "custom" && settings.ProxyMode == "test" &&
        !settings.AutoCheckGuiUpdate && settings.CheckGuiPrerelease && settings.CheckKernelPrerelease, "settings field names");
    Parallel.For(0, 1000, i =>
    {
        var node = new JsonObject { ["i"] = JsonFormatHelper.IntNode(i) };
        Check(JsonNode.DeepEquals(node, node.AotDeepClone()) && node.ToPrettyString().Contains('\n'), "writer isolation");
    });
    Check(UpdateService.IsNewerVersion("sing-box version 1.14.0-rc.5", "v1.14.0"), "stable version");
    Check(!UpdateService.IsNewerVersion("1.14", "1.14.0.0"), "version padding");
    Check(UpdateService.IsNewerVersion("1.14.0-rc.5", "1.14.0-rc.10"), "numeric prerelease");
    Check(UpdateService.IsNewerVersion("1.14.0-rc1", "1.14.0-rc999999999999"), "large prerelease");
    Check(!UpdateService.IsNewerVersion("1.14.0+build.1", "1.14.0+build.2"), "metadata");
    foreach (var bad in new[] { "", "unknown", "1.x.0", "1.14.0oops", "1.14.0-", "1.14.0-rc..1", "1.14.999999999999" })
    {
        try { UpdateService.IsNewerVersion(bad, "1.14.1"); throw new Exception("accepted invalid version"); }
        catch (Exception ex) when (ex.Message.Contains("无法比较版本")) { }
    }
    Console.WriteLine("PASS settings, JSON writer reuse and version comparisons");

    string archive = Path.Combine(root, "kernel.zip"), target = Path.Combine(root, "installed.exe");
    File.WriteAllText(target, "original");
    using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
    using (var file = zip.CreateEntry("folder/sing-box.exe", CompressionLevel.NoCompression).Open())
        file.Write("test-kernel-content"u8);
    await Reject<InvalidDataException>(() => UpdateService.VerifyPayloadAsync(archive, new string('0', 64)));
    var bytes = File.ReadAllBytes(archive);
    bytes[bytes.AsSpan().IndexOf("test-kernel-content"u8)] ^= 1;
    File.WriteAllBytes(archive, bytes);
    await Reject<InvalidDataException>(() => Task.Run(() => KernelArchiveInstaller.Install(archive, target)));
    Check(File.ReadAllText(target) == "original" && !Directory.EnumerateFiles(root, "*.tmp").Any(), "CRC rollback");
    Console.WriteLine("PASS corrupt archive rejected before replacement");

    const string url = "https://profiles.invalid/p/private-token?x=a%2Bb";
    const string profile = """{"outbounds":[{"type":"direct"}]}""";
    string payload = profile;
    using var subscriptions = new HttpClient(new Handler(request =>
    {
        Check(request.RequestUri!.AbsoluteUri == url && request.Headers.Authorization == null, "subscription isolation");
        return new(HttpStatusCode.OK) { Content = new StringContent(payload) };
    }));
    var subs = new SubscriptionService(root, subscriptions);
    Check(SubscriptionService.ParseAddress(url).AbsoluteUri == url, "direct URL");
    foreach (var bad in new[] { "file:///a", "http://example.org", "https://name:pw@example.org", "sing-box://import-remote-profile?url=x&url=y" })
        await Reject<FormatException>(() => subs.ImportAsync("bad", bad, null));
    var path = await subs.ImportAsync("测试", "sing-box://import-remote-profile?url=" + Uri.EscapeDataString(url) + "#name", null);
    Check(subs.IsSubscription(path) && File.ReadAllText(path) == profile, "import");
    Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(Path.Combine(root, ".subscriptions")).Single())).Contains("private-token"), "protected URL");
    await Reject<IOException>(() => subs.ImportAsync("测试", url, null));
    foreach (var invalid in new[] { "<html>login</html>", "{}", """{"outbounds":[]}""" })
    {
        payload = invalid;
        await Reject<InvalidDataException>(() => subs.RefreshAsync(path, null));
        Check(File.ReadAllText(path) == profile, "bad refresh must preserve old profile");
    }
    payload = profile + "\n";
    await Reject<InvalidDataException>(() => subs.RefreshAsync(path, (_, _) => throw new InvalidDataException()));
    Check(File.ReadAllText(path) == profile, "core rejected profile");
    await subs.RefreshAsync(path, null);
    subs.Forget(path);
    Check(!subs.IsSubscription(path) && File.ReadAllText(path) == payload, "forget keeps offline copy");
    Console.WriteLine("PASS subscription import, refresh, validation, protected URL and unlink");
    await SubscriptionTests.RunAsync(root);

    byte[] data = "mock package"u8.ToArray();
    var hash = Convert.ToHexString(SHA256.HashData(data));
    const string repo = "test-owner/desktop";
    object FileInfoFor(string version, string kind, string state = "uploaded", string id = "SingBoxGUI") => new
    {
        name = $"{id}-{version}-{kind}.{hash}" + (kind == "full" ? "." + hash : "") + ".nupkg.zip",
        size = data.Length, state, digest = "sha256:" + hash.ToLowerInvariant()
    };
    object Release(string version, object[] assets, bool draft = false, bool prerelease = false) =>
        new { tag_name = "v" + version, draft, prerelease, assets };
    object[] listing = [
        Release("4.1.0", [FileInfoFor("4.1.0", "full"), FileInfoFor("4.1.0", "delta"),
            FileInfoFor("4.1.0", "full", id: "SingBoxGUI.Fdd"), FileInfoFor("4.1.0", "delta", id: "SingBoxGUI.Fdd")]),
        Release("4.2.0-beta.1", [FileInfoFor("4.2.0-beta.1", "full")], prerelease: true),
        Release("4.3.0", [FileInfoFor("4.3.0", "full")], draft: true),
        Release("4.4.0", [FileInfoFor("4.4.1", "full"), FileInfoFor("4.4.0", "full", "starter")]),
        Release("4.5.0", [FileInfoFor("4.5.0", "full")], prerelease: true),
        Release("3.1.1", [FileInfoFor("3.1.1", "full")])
    ];
    using var github = new HttpClient(new Handler(request =>
    {
        Check(request.Headers.Authorization == null && request.Method == HttpMethod.Get, "anonymous GitHub reads");
        if (request.RequestUri!.AbsoluteUri == $"https://api.github.com/repos/{repo}/releases?per_page=100")
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(listing)) };
        Check(request.RequestUri.AbsoluteUri ==
            $"https://github.com/{repo}/releases/download/v4.1.0/SingBoxGUI-4.1.0-full.{hash}.{hash}.nupkg.zip", "release URL");
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    }));
    var source = new GitHubReleaseSource(github, repo, false);
    var installed = await source.GetReleaseFeed(null!, "SingBoxGUI.Fdd", "win");
    Check(installed.Assets.Length == 2 && installed.Assets.All(a => a.PackageId == "SingBoxGUI.Fdd" &&
        a.FileName.StartsWith("SingBoxGUI.Fdd-4.1.0-")), "framework-dependent updates only");
    Check((await source.GetReleaseFeed(null!, "other", "win")).Assets.Length == 0, "unknown app ID");
    var feed = await source.GetReleaseFeed(null!, null, "win");
    Check(feed.Assets.Length == 2 && feed.Assets.All(a => a.PackageId == "SingBoxGUI") &&
        feed.Assets[1].Type == VelopackAssetType.Delta, "stable AOT channel");
    Check((await new GitHubReleaseSource(github, repo, true).GetReleaseFeed(null!, null, "win")).Assets.Length == 4, "preview channel");
    var download = Path.Combine(root, "test.nupkg");
    await source.DownloadReleaseEntry(null!, feed.Assets[0], download, _ => { }, default);
    Check(File.ReadAllBytes(download).SequenceEqual(data), "downloaded bytes");
    data[0] ^= 1;
    await Reject<InvalidDataException>(() => source.DownloadReleaseEntry(null!, feed.Assets[0], download, _ => { }, default));
    Check(!File.Exists(download), "corrupt package removed");
    await Reject<InvalidDataException>(() => new GitHubReleaseSource(github, "owner/repo?next=bad", false)
        .GetReleaseFeed(null!, null, "win"));
    listing = [listing[0], listing[0]];
    await Reject<InvalidDataException>(() => source.GetReleaseFeed(null!, null, "win"));
    listing = [Release("4.1.0", [new { name = $"SingBoxGUI-4.1.0-full.{hash}.{hash}.nupkg.zip",
        size = 1, state = "uploaded", digest = "sha256:" + new string('0', 64) }])];
    await Reject<InvalidDataException>(() => source.GetReleaseFeed(null!, null, "win"));
    listing = [];
    Check((await source.GetReleaseFeed(null!, null, "win")).Assets.Length == 0, "new repo with no releases");
    Console.WriteLine("PASS anonymous GitHub Releases, tags, channels, empty feeds, duplicate and hash rejection");
}
finally { Directory.Delete(root, true); }

sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => Task.FromResult(handler(request));
}
