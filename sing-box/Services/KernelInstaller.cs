using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SingBoxConfigGUI.Services;

internal static class KernelInstaller
{
    public static async Task<string> DownloadAndInstallAsync(string downloadUrl, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string archivePath = Path.Combine(Path.GetTempPath(), $"sing-box-update-{Guid.NewGuid():N}.zip");
        try
        {
            await UpdateService.Instance.DownloadFileWithProgressAsync(downloadUrl, archivePath, progress, cancellationToken);

            var service = SingBoxService.Instance;
            if (service.State != ConnectionState.Disconnected)
            {
                service.Stop();
                for (int attempt = 0; attempt < 50 && service.State != ConnectionState.Disconnected; attempt++)
                    await Task.Delay(100, cancellationToken);

                if (service.State != ConnectionState.Disconnected)
                    throw new IOException("内核仍在运行，请断开代理后重试。");
            }

            string targetPath = service.FindCorePath();

            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() => KernelArchiveInstaller.Install(archivePath, targetPath), cancellationToken);
            SettingsService.Instance.UpdateCorePath(targetPath);
            return targetPath;
        }
        finally
        {
            try { File.Delete(archivePath); } catch { }
        }
    }
}
