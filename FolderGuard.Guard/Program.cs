using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace FolderGuard.Guard;

/// <summary>
/// 进程守护（参考 ShutdownTimer 的 ProcessGuard 思路）：
/// 1) 三进程互相守护：FolderGuard.G1/G2/G3.exe 同时运行，任一被结束由其余两个重启；
/// 2) 同时守护主程序 FolderGuard.exe：主程序用命名事件标记存活，事件消失即重新拉起；
/// 3) 主程序“正常退出”会写 exiting.flag，守卫看到标记后一起停止，不再拉起主程序。
/// </summary>
internal static class Program
{
    private static readonly string[] Slots = { "FolderGuard.G1", "FolderGuard.G2", "FolderGuard.G3" };
    private const string MainEventName = @"Local\FolderGuard.Main";
    private const string MainExeName = "FolderGuard.exe";

    private static DateTime _lastMainStartUtc = DateTime.MinValue;

    [STAThread]
    private static int Main(string[] args)
    {
        string? selfPath = Environment.ProcessPath;
        string? dir = Path.GetDirectoryName(selfPath);
        if (string.IsNullOrEmpty(selfPath) || string.IsNullOrEmpty(dir)) return 1;

        string selfName = Path.GetFileNameWithoutExtension(selfPath);
        if (Array.IndexOf(Slots, selfName) < 0) selfName = Slots[0];

        using var mutex = new Mutex(false, @"Local\FolderGuard.Guard." + selfName);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) return 0;

        Log($"started, exitFlag={IsExitFlagSet()}, flagPath={ExitFlagPath()}");

        // 主程序已主动退出：直接结束，绝不能在退出状态下互相拉起。
        if (IsExitFlagSet())
        {
            Log("exit flag present at startup, stopping");
            return 0;
        }

        EnsurePeers(dir, selfName);

        while (true)
        {
            // 主程序主动退出：守卫一起退出，不再拉起。
            if (IsExitFlagSet())
            {
                Log("detected exit flag, stopping");
                return 0;
            }

            EnsurePeers(dir, selfName);
            EnsureMain(dir);

            Thread.Sleep(1000);
        }
    }

    private static void Log(string message)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "fg_guard.log");
            File.AppendAllText(path,
                $"{DateTime.Now:HH:mm:ss.fff} [{Path.GetFileNameWithoutExtension(Environment.ProcessPath)}] {message}\r\n");
        }
        catch
        {
            // ignore
        }
    }

    private static void EnsurePeers(string dir, string selfName)
    {
        if (IsExitFlagSet()) return;

        foreach (string slot in Slots)
        {
            if (string.Equals(slot, selfName, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (Process.GetProcessesByName(slot).Length != 0) continue;

                string exe = Path.Combine(dir, slot + ".exe");
                if (!File.Exists(exe)) continue;

                Process.Start(new ProcessStartInfo(exe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = dir
                });
            }
            catch
            {
                // 启动失败下轮重试。
            }
        }
    }

    private static void EnsureMain(string dir)
    {
        try
        {
            if (IsMainAlive()) return;

            // 避免在主程序启动过程中重复拉起。
            if ((DateTime.UtcNow - _lastMainStartUtc).TotalSeconds < 10) return;

            string exe = Path.Combine(dir, MainExeName);
            if (!File.Exists(exe)) return;

            _lastMainStartUtc = DateTime.UtcNow;
            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = dir
            });
        }
        catch
        {
            // 主程序可能需要 UAC；若守卫未提权则启动失败，下轮重试。
        }
    }

    private static bool IsMainAlive()
    {
        try
        {
            using EventWaitHandle? handle = EventWaitHandle.OpenExisting(MainEventName);
            return handle is not null;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsExitFlagSet()
    {
        try
        {
            string path = ExitFlagPath();
            // 标记文件内容为 "1" 表示用户主动退出；"0" 表示运行中。
            return File.Exists(path) &&
                   string.Equals(File.ReadAllText(path).Trim(), "1", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static string ExitFlagPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FolderGuard", "exiting.flag");
}
