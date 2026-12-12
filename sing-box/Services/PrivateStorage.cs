using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SingBoxConfigGUI.Services;

// Secrets stay bound to the current Windows user, separately from portable settings.
internal static class PrivateStorage
{
    internal static string? Read(string path) => !File.Exists(path) ? null :
        Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));

    internal static void Save(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
