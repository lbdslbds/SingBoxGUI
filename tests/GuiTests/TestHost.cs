namespace SingBoxConfigGUI.Helpers
{
    public static class FileHelper
    {
        public static string AppDirectory { get; set; } = "";
        public static string GetAppDir() => AppDirectory;
        public static string GetWorkDir() => AppDirectory;
    }
}
namespace SingBoxConfigGUI
{
    public sealed class MainWindow
    {
        public static MainWindow CurrentInstance { get; } = new();
        public void Close() => Environment.Exit(0);
    }
}
