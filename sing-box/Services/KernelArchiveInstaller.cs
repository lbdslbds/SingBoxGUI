using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace SingBoxConfigGUI.Services;

internal static class KernelArchiveInstaller
{
    public static void Install(string archivePath, string targetPath)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var executables = archive.Entries.Where(entry =>
            entry.Name.Equals("sing-box.exe", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (executables.Length != 1 || executables[0].Length == 0)
            throw new InvalidDataException("下载的压缩包必须包含一个有效的 sing-box.exe，现有内核未被修改。");

        targetPath = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        string stagedPath = targetPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            // Reading to EOF triggers .NET 11 CRC32 verification before replacement.
            using (var input = executables[0].Open())
            using (var output = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                if (output.Length != executables[0].Length)
                    throw new InvalidDataException("内核文件不完整，已保留现有内核。");
            }
            // Stage the complete file beside its destination before replacing the old core.
            File.Move(stagedPath, targetPath, overwrite: true);
        }
        finally
        {
            try { File.Delete(stagedPath); } catch { }
        }
    }
}
