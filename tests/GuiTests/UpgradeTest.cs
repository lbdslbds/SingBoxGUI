using System.Net;
using System.Text.Json;
using SingBoxConfigGUI.Services;
using Velopack;

// Exercise real Velopack planning, reconstruction and Update.exe against an isolated portable install.
// Only the GitHub HTTP transport is simulated. No live account or web server is required.
internal static class UpgradeTest
{
    public static async Task Run(string releaseDir, string expected)
    {
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var files = Directory.GetFiles(releaseDir, "*.nupkg.zip").Select(file => new
        {
            name = Path.GetFileName(file), size = new FileInfo(file).Length, state = "uploaded"
        }).ToArray();
        var full = files.Single(f => f.name.Contains("-full.")).name;
        var id = Velopack.Locators.VelopackLocator.Current.AppId ?? throw new Exception("Missing package ID");
        if (!full.StartsWith(id + "-", StringComparison.Ordinal)) throw new Exception("Wrong update package");
        var tag = "v" + full[(id.Length + 1)..full.IndexOf("-full.", StringComparison.Ordinal)];
        var repo = UpdateService.GuiRepository;
        List<string> requests = [];
        using var client = new HttpClient(new Handler(request =>
        {
            if (request.Headers.Authorization != null) throw new Exception("unexpected credentials");
            if (request.RequestUri!.Host == "api.github.com" && request.RequestUri.AbsolutePath == $"/repos/{repo}/releases")
            {
                var releases = new[] { new { tag_name = tag, draft = false, prerelease = false, assets = files } };
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(releases)) };
            }
            var name = files.Single(f => request.RequestUri.AbsoluteUri ==
                $"https://github.com/{repo}/releases/download/{tag}/{f.name}").name;
            requests.Add(name);
            return new(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(Path.Combine(releaseDir, name))) };
        }));
        var source = new GitHubReleaseSource(client, repo, false);
        var manager = new UpdateManager(source);
        var plan = await manager.CheckForUpdatesAsync() ?? throw new Exception("No upgrade");
        var asset = await UpdateService.DownloadGuiAsync(new UpdateAvailable(manager, plan, source.PayloadHashes[plan.TargetFullRelease.FileName]), new Progress<int>());
        if (requests.Count != 1 || !requests.Single().Contains("-" + expected + "."))
            throw new Exception("Unexpected download: " + string.Join(", ", requests));
        Console.WriteLine("Verified GitHub Releases transport and Velopack " + expected + " download for " + asset.Asset.Version);
        await UpdateService.ApplyAndRestartAsync(asset);
    }
}
