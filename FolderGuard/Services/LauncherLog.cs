using System;
using System.IO;
using System.Text;

namespace FolderGuard.Services;

internal static class LauncherLog
{
    private static readonly object Gate = new();

    public static string FilePath
    {
        get
        {
            string? testRoot = Environment.GetEnvironmentVariable("FOLDERGUARD_LAUNCHER_TEST_ROOT");
            string dir = !string.IsNullOrWhiteSpace(testRoot)
                ? Path.Combine(testRoot, "logs")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderGuard", "logs");
            return Path.Combine(dir, "launcher.log");
        }
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string context, Exception ex) => Write("ERROR", context + "：" + ex.Message + Environment.NewLine + ex, null);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level).Append("] ").Append(message);
                if (ex is not null) sb.AppendLine().Append(ex);
                sb.AppendLine();
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不影响入口跳转。
        }
    }
}
