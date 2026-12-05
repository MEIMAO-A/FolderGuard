using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace FolderGuard.Core;

/// <summary>
/// 与 ShutdownTimer 联动：互相进程守护。
/// - 通过共享目录 %ProgramData%\MEIMAO-A 交换“程序路径 / 正常退出标记”；
/// - 对方不在运行且不是正常退出时，自动拉起对方；
/// - 任一方正常退出会写退出标记，避免被对方误拉起。
/// </summary>
internal static class LinkedGuard
{
    private const string SharedDirName = "MEIMAO-A";
    private const string PeerProcess = "ShutdownTimer";
    private const string PeerExe = "ShutdownTimer.exe";
    private const string SelfFlagName = "FolderGuard.exited";
    private const string PeerFlagName = "ShutdownTimer.exited";
    private const string PeerPathName = "ShutdownTimer.path";
    private const string SelfPathName = "FolderGuard.path";

    private static Timer? _timer;

    public static void StartMain()
    {
        try
        {
            string? self = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(self)) WriteText(SelfPathName, self);
            WriteText(SelfFlagName, "0");
        }
        catch (Exception ex)
        {
            Log.Warn($"联动初始化失败：{ex.Message}");
        }

        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public static void MarkExited()
    {
        try { WriteText(SelfFlagName, "1"); } catch { /* ignore */ }
        try { _timer?.Dispose(); } catch { /* ignore */ }
        _timer = null;
    }

    private static void Tick()
    {
        try
        {
            // 自己已正常退出：不再维护联动。
            if (IsFlagSet(SelfFlagName) || AppLifecycle.IsExited) return;

            string? peer = FindPeer();
            if (peer is null) return;
            if (IsFlagSet(PeerFlagName)) return;
            if (Process.GetProcessesByName(PeerProcess).Length > 0) return;

            Process.Start(new ProcessStartInfo(peer)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(peer)
            });
            Log.Info($"联动：已重新启动 {Path.GetFileName(peer)}");
        }
        catch (Exception ex)
        {
            Log.Warn($"联动检查 ShutdownTimer 失败：{ex.Message}");
        }
    }

    private static string? FindPeer()
    {
        try
        {
            string recorded = ReadText(PeerPathName);
            if (!string.IsNullOrWhiteSpace(recorded) && File.Exists(recorded)) return recorded;

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            {
                Path.Combine(local, "Programs", "ShutdownTimer", PeerExe),
                Path.Combine(local, "Programs", "ShutdownTimer-Edu", PeerExe),
                Path.Combine(local, "Programs", "ShutdownTimer-Custom", PeerExe),
                Path.Combine(AppContext.BaseDirectory, PeerExe),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ShutdownTimer", PeerExe)
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path)) return path;
            }

            // 在 %LOCALAPPDATA%\Programs 下按目录浅层搜索 ShutdownTimer*.exe
            string programs = Path.Combine(local, "Programs");
            if (Directory.Exists(programs))
            {
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(programs))
                    {
                        string found = Directory.EnumerateFiles(dir, "ShutdownTimer*.exe",
                            SearchOption.TopDirectoryOnly).FirstOrDefault() ?? string.Empty;
                        if (found.Length > 0) return found;
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private static bool IsFlagSet(string name)
    {
        try
        {
            string value = ReadText(name);
            return string.Equals(value.Trim(), "1", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static string SharedDir
    {
        get
        {
            string common = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), SharedDirName);
            try
            {
                Directory.CreateDirectory(common);
                return common;
            }
            catch
            {
                string local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), SharedDirName);
                Directory.CreateDirectory(local);
                return local;
            }
        }
    }

    private static void WriteText(string name, string value)
    {
        try
        {
            Directory.CreateDirectory(SharedDir);
            File.WriteAllText(Path.Combine(SharedDir, name), value);
        }
        catch (Exception ex)
        {
            Log.Warn($"联动写入失败：{name}，{ex.Message}");
        }
    }

    private static string ReadText(string name)
    {
        try
        {
            string path = Path.Combine(SharedDir, name);
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
