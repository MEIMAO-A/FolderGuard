using System;
using System.Diagnostics;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 一键安装/卸载“极保护”：受保护配置目录 + 两个计划任务。
/// - FolderGuard-Watchdog（SYSTEM，开机启动后常驻）：删除配置时自动从备份/副本恢复。
/// - FolderGuard-KeepAlive（当前用户，每 5 分钟）：进程被结束时自动重启。
/// 需要以管理员运行才能注册 SYSTEM 任务；普通用户任务可在普通权限下注册。
/// </summary>
internal static class ProtectionInstaller
{
    private const string WatchdogTask = "FolderGuard-Watchdog";
    private const string KeepAliveTask = "FolderGuard-KeepAlive";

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

        int watchdogResult = RegisterWatchdog(exe);
        int keepAliveResult = RegisterKeepAlive(exe);
        if (watchdogResult == 0)
        {
            RunTask(WatchdogTask);
        }
        AppLifecycle.ClearExited();
        GuardTrio.EnsureRunning();

        Log.Info($"极保护安装完成：watchdog={watchdogResult}, keepAlive={keepAliveResult}");
        Console.WriteLine("FolderGuard 极保护已安装。");
        Console.WriteLine($"  看门狗任务：{WatchdogTask}（结果 {watchdogResult}）");
        Console.WriteLine($"  保活任务：{KeepAliveTask}（结果 {keepAliveResult}）");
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
        EndTask(KeepAliveTask);
        DeleteTask(WatchdogTask);
        DeleteTask(KeepAliveTask);
        GuardTrio.StopAndRemove();
        ConfigProtector.Unprotect(AppPaths.ConfigDir);
        AppLifecycle.ClearExited();
        Log.Info("极保护已卸载（受保护配置目录已解除删除限制）");
        Console.WriteLine("FolderGuard 极保护已卸载。");
        return 0;
    }

    /// <summary>进程保护：启动时确保“保活”任务存在；管理员权限下同时确保 SYSTEM 看门狗。</summary>
    public static void EnsureKeepAlive()
    {
        try
        {
            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exe)) return;

            RegisterKeepAlive(exe);
            string integrity = ProcessIntegrity.Describe();
            if (integrity is "High" or "System")
            {
                RegisterWatchdog(exe);
                RunTask(WatchdogTask);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"注册进程保护任务失败：{ex.Message}");
        }
    }

    private static int RegisterWatchdog(string exe)
    {
        // SYSTEM 看门狗：开机启动一次并常驻（程序自身死循环 + 单实例互斥），避免每 3 分钟重复启动。
        string arguments =
            $"/Create /TN \"{WatchdogTask}\" /TR \"\\\"{exe}\\\" --watchdog\" /SC ONSTART /RU SYSTEM /F";
        return RunSchTasks(arguments);
    }

    private static int RegisterKeepAlive(string exe)
    {
        string arguments =
            $"/Create /TN \"{KeepAliveTask}\" /TR \"\\\"{exe}\\\" --autostart\" /SC MINUTE /MO 5 /F";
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
