using System;
using System.Diagnostics;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 一键安装/卸载“极保护”：受保护配置目录 + SYSTEM 看门狗计划任务。
/// - FolderGuard-Watchdog（SYSTEM，开机启动后常驻）：删除配置时自动从备份/副本恢复。
/// 进程守护由三进程守卫（GuardTrio）负责；不再使用“每 5 分钟启动一次”的保活任务，
/// 避免程序退出后仍被定时拉起、以及低权限启动导致弹窗。
/// </summary>
internal static class ProtectionInstaller
{
    private const string WatchdogTask = "FolderGuard-Watchdog";
    private const string LegacyKeepAliveTask = "FolderGuard-KeepAlive";
    private const string AutoStartTask = "FolderGuard-AutoStart";

    public static int Install()
    {
        Log.Info("开始安装极保护");

        try
        {
            Directory.CreateDirectory(AppPaths.ConfigDir);
            ConfigProtector.ProtectDirectory(AppPaths.ConfigDir);

            // 迁移/写入配置与备份（含 ACL 加固）。
            var store = new ConfigStore();
            store.Load();
            store.Save();
        }
        catch (Exception ex)
        {
            Log.Error("初始化受保护配置失败", ex);
            return 2;
        }

        string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        if (string.IsNullOrEmpty(exe))
        {
            Log.Error("无法确定程序路径", new InvalidOperationException("ProcessPath is empty"));
            return 2;
        }

        // 删除旧版的“每 5 分钟保活”任务（会导致退出后被定时拉起/低权限弹窗）。
        DeleteTask(LegacyKeepAliveTask);

        int watchdogResult = RegisterWatchdog(exe);
        if (watchdogResult == 0)
        {
            RunTask(WatchdogTask);
        }

        // 无 UAC 以管理员运行：注册最高权限、无触发器的启动任务。
        bool launchTask = ElevationLauncher.RegisterLaunchTask(exe);

        AppLifecycle.ClearExited();
        GuardTrio.StopAndRemove();
        GuardTrio.EnsureRunning();

        Log.Info($"极保护安装完成：watchdog={watchdogResult}, launchTask={launchTask}");
        Console.WriteLine("FolderGuard 极保护已安装。");
        Console.WriteLine($"  看门狗任务：{WatchdogTask}（结果 {watchdogResult}）");
        Console.WriteLine($"  静默提权任务：{ElevationLauncher.LaunchTask}（结果 {(launchTask ? 0 : 1)}）");
        Console.WriteLine("  三进程互相守护已启动。");
        if (watchdogResult != 0)
        {
            Console.WriteLine("  提示：SYSTEM 看门狗需要以管理员身份运行本安装程序。");
        }
        return 0;
    }

    public static int Uninstall()
    {
        Log.Info("开始卸载极保护");
        EndTask(WatchdogTask);
        DeleteTask(WatchdogTask);
        DeleteTask(LegacyKeepAliveTask);
        DeleteTask(AutoStartTask);
        ElevationLauncher.DeleteLaunchTask();
        GuardTrio.StopAndRemove();
        ConfigProtector.Unprotect(AppPaths.ConfigDir);
        AppLifecycle.ClearExited();
        Log.Info("极保护已卸载（受保护配置目录已解除删除限制）");
        Console.WriteLine("FolderGuard 极保护已卸载。");
        return 0;
    }

    /// <summary>启动时（已提权）确保 SYSTEM 看门狗存在并运行，同时清理旧版保活任务。</summary>
    public static void EnsureWatchdog()
    {
        try
        {
            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exe)) return;

            DeleteTask(LegacyKeepAliveTask);

            if (ProcessIntegrity.Describe() is "High" or "System")
            {
                RegisterWatchdog(exe);
                RunTask(WatchdogTask);
                ElevationLauncher.RegisterLaunchTask(exe);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"确保看门狗任务失败：{ex.Message}");
        }
    }

    private static int RegisterWatchdog(string exe)
    {
        // SYSTEM 看门狗：开机启动一次并常驻（程序自身死循环 + 单实例互斥），不会定时重复启动。
        string arguments =
            $"/Create /TN \"{WatchdogTask}\" /TR \"\\\"{exe}\\\" --watchdog\" /SC ONSTART /RU SYSTEM /F";
        return RunSchTasks(arguments);
    }

    private static void DeleteTask(string name)
    {
        try
        {
            RunSchTasks($"/Delete /TN \"{name}\" /F");
        }
        catch (Exception ex)
        {
            Log.Error($"删除计划任务失败：{name}", ex);
        }
    }

    private static void RunTask(string name)
    {
        try
        {
            RunSchTasks($"/Run /TN \"{name}\"");
        }
        catch (Exception ex)
        {
            Log.Error($"启动计划任务失败：{name}", ex);
        }
    }

    private static void EndTask(string name)
    {
        try
        {
            RunSchTasks($"/End /TN \"{name}\"");
        }
        catch (Exception ex)
        {
            Log.Error($"结束计划任务失败：{name}", ex);
        }
    }

    private static int RunSchTasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using Process? process = Process.Start(psi);
            if (process is null) return -1;
            process.WaitForExit(20000);
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            if (process.ExitCode != 0)
            {
                Log.Warn($"schtasks 退出码 {process.ExitCode}：{arguments}\n{stdout}\n{stderr}");
            }
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Log.Error("执行 schtasks 失败", ex);
            return -1;
        }
    }
}
