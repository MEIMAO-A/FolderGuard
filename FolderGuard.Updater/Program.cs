using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace FolderGuard.Updater;

/// <summary>
/// 独立的 FolderGuard 更新程序：
/// 等待 FolderGuard 退出 → 解压新版本 → 覆盖安装目录 → 重新启动 FolderGuard。
/// 由 FolderGuard 在下载完成后启动，也可手动命令行运行。
/// </summary>
internal static class Program
{
    private const string LogDirName = "FolderGuard";
    private static readonly string[] TargetProcesses =
    {
        "FolderGuard", "FolderGuard.G1", "FolderGuard.G2", "FolderGuard.G3", "FolderGuard.Guard"
    };

    [STAThread]
    private static int Main(string[] args)
    {
        string? zip = null;
        string? target = null;
        bool restart = true;
        bool skipWait = false;
        int waitSeconds = 90;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--zip" when i + 1 < args.Length:
                    zip = Path.GetFullPath(args[++i]);
                    break;
                case "--target" when i + 1 < args.Length:
                    target = Path.GetFullPath(args[++i]);
                    break;
                case "--restart":
                    restart = true;
                    break;
                case "--no-restart":
                    restart = false;
                    break;
                case "--no-wait":
                case "--skip-wait":
                    skipWait = true;
                    break;
                case "--wait" when i + 1 < args.Length && int.TryParse(args[i + 1], out int seconds):
                    waitSeconds = seconds;
                    i++;
                    break;
            }
        }

        try
        {
            if (string.IsNullOrWhiteSpace(zip) || !File.Exists(zip))
            {
                return Fail("未找到更新包。\r\n用法：FolderGuard.Updater.exe --zip <zip> --target <installDir> [--restart|--no-restart]");
            }
            if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
            {
                return Fail("未找到 FolderGuard 安装目录。");
            }

            Log($"开始更新：zip={zip} target={target} restart={restart}");

            if (!skipWait && !WaitForProcessesExit(TimeSpan.FromSeconds(waitSeconds)))
            {
                return Fail("FolderGuard 仍在运行，更新已取消。请退出程序后重试。");
            }

            string tempRoot = Path.Combine(Path.GetTempPath(), "FolderGuard-update-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(tempRoot);
                ZipFile.ExtractToDirectory(zip, tempRoot, overwriteFiles: true);

                string? sourceDir = FindSourceDirectory(tempRoot);
                if (sourceDir is null)
                {
                    return Fail("更新包中未找到 FolderGuard.exe。");
                }

                CopyDirectory(sourceDir, target);
                Log("更新文件已复制完成");

                if (restart)
                {
                    string exe = Path.Combine(target, "FolderGuard.exe");
                    if (File.Exists(exe))
                    {
                        Process.Start(new ProcessStartInfo(exe)
                        {
                            UseShellExecute = true,
                            WorkingDirectory = target
                        });
                        Log("已重新启动 FolderGuard");
                    }
                }

                return 0;
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
            }
        }
        catch (Exception ex)
        {
            Log("更新失败：" + ex);
            return Fail("更新失败：\r\n" + ex.Message);
        }
    }

    private static bool WaitForProcessesExit(TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            bool any = false;
            foreach (string name in TargetProcesses)
            {
                try
                {
                    if (Process.GetProcessesByName(name).Length > 0)
                    {
                        any = true;
                        break;
                    }
                }
                catch
                {
                    // ignore
                }
            }

            if (!any) return true;
            Thread.Sleep(500);
        }
        return false;
    }

    private static string? FindSourceDirectory(string root)
    {
        // 优先找包含 FolderGuard.exe 的目录（更新包顶层通常是 FolderGuard\）
        foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Prepend(root))
        {
            if (File.Exists(Path.Combine(dir, "FolderGuard.exe"))) return dir;
        }
        return null;
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);

        // 清理旧版运行时生成的守卫副本，避免继续使用旧版本。
        foreach (string name in new[] { "FolderGuard.G1.exe", "FolderGuard.G2.exe", "FolderGuard.G3.exe" })
        {
            string stale = Path.Combine(targetDir, name);
            try { if (File.Exists(stale)) File.Delete(stale); } catch { /* ignore */ }
        }

        foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(sourceDir, file);
            string destination = Path.Combine(targetDir, relative);
            string? dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            CopyWithRetry(file, destination);
        }
    }

    private static void CopyWithRetry(string source, string destination)
    {
        const int attempts = 30;
        for (int i = 1; i <= attempts; i++)
        {
            try
            {
                File.Copy(source, destination, overwrite: true);
                return;
            }
            catch (IOException) when (i < attempts)
            {
                Thread.Sleep(300);
            }
            catch (UnauthorizedAccessException) when (i < attempts)
            {
                Thread.Sleep(300);
            }
        }
    }

    private static string LogPath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                LogDirName, "logs");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "updater.log");
        }
    }

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}\r\n");
        }
        catch
        {
            // ignore
        }
    }

    private static int Fail(string message)
    {
        Log(message);
        try
        {
            MessageBoxW(IntPtr.Zero, message, "MEIMAO-A FolderGuard 更新程序", 0x10 | 0x40000);
        }
        catch
        {
            // ignore
        }
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
