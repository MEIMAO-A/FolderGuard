using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace FolderGuard.Services;

/// <summary>
/// 停止旧 FolderGuard 的独立常驻机制：移除它留下的开机启动、静默提权、看门狗任务和互相守护进程。
/// 不删除用户受保护配置、不解除 EFS，也不删除受保护文件夹。
/// </summary>
internal static class LegacyCleanup
{
    private static readonly string[] LegacyTasks =
    {
        "FolderGuard-Watchdog", "FolderGuard-KeepAlive", "FolderGuard-AutoStart", "FolderGuard-Launch"
    };

    private static readonly string[] LegacyProcesses =
    {
        "FolderGuard.G1", "FolderGuard.G2", "FolderGuard.G3", "FolderGuard.Guard", "FolderGuard.Updater", "FolderGuard"
    };

    /// <summary>普通权限清理。返回 false 表示仍有高权限守护进程/计划任务残留。</summary>
    public static async Task<bool> RunAsync()
    {
        if (Environment.GetEnvironmentVariable("FOLDERGUARD_LAUNCHER_SKIP_CLEANUP") == "1") return true;
        return await Task.Run(Cleanup).ConfigureAwait(false);
    }

    /// <summary>由 --cleanup-legacy 管理员子进程调用（同步执行后直接退出）。</summary>
    public static bool RunElevated()
    {
        return Cleanup();
    }

    /// <summary>通过 UAC 启动同一入口程序的管理员清理模式。用户取消 UAC 返回 false。</summary>
    public static bool TryRunElevated(out string error)
    {
        error = string.Empty;
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) { error = "无法确定入口程序路径。"; return false; }
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--cleanup-legacy",
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using Process? process = Process.Start(psi);
            if (process is null) { error = "未能启动管理员清理进程。"; return false; }
            if (!process.WaitForExit(60000))
            {
                error = "等待管理员清理超时，请稍后重试。";
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员权限确认。";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LauncherLog.Warn("启动管理员清理失败：" + ex.Message);
            return false;
        }
    }

    private static bool Cleanup()
    {
        LauncherLog.Info("开始清理旧 FolderGuard 常驻组件（保留用户保护配置）");
        WriteExitFlags();
        bool allClean = true;
        foreach (string task in LegacyTasks)
        {
            if (!RemoveTask(task)) allClean = false;
        }
        DeleteRunValue();
        KillLegacyProcesses();

        var remaining = GetLegacyProcesses().ToList();
        foreach (Process process in remaining) process.Dispose();
        if (remaining.Count > 0) allClean = false;
        LauncherLog.Info(allClean ? "旧 FolderGuard 常驻组件清理完成" : "旧 FolderGuard 仍有高权限守护组件残留，需要管理员权限清理");
        return allClean;
    }

    private static void WriteExitFlags()
    {
        try
        {
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string fg = Path.Combine(common, "FolderGuard");
            string shared = Path.Combine(common, "MEIMAO-A");
            try { if (Directory.Exists(fg)) File.WriteAllText(Path.Combine(fg, "exiting.flag"), "1"); } catch { }
            try { Directory.CreateDirectory(shared); File.WriteAllText(Path.Combine(shared, "FolderGuard.exited"), "1"); } catch { }
        }
        catch { }
    }

    private static bool RemoveTask(string name)
    {
        var query = RunSchTasks($"/Query /TN \"{name}\"");
        if (query.code != 0 && !IsAccessDenied(query.output)) return true; // 任务不存在
        RunSchTasks($"/End /TN \"{name}\"");
        var delete = RunSchTasks($"/Delete /TN \"{name}\" /F");
        if (delete.code == 0) return true;
        var after = RunSchTasks($"/Query /TN \"{name}\"");
        if (after.code != 0 && !IsAccessDenied(after.output)) return true;
        LauncherLog.Warn($"旧计划任务 {name} 需要管理员权限移除：{delete.output}");
        return false;
    }

    private static bool IsAccessDenied(string text)
    {
        return text.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("ACCESS DENIED", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase);
    }

    private static (int code, string output) RunSchTasks(string arguments)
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
            if (process is null) return (-1, string.Empty);
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(8000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (-1, "schtasks timeout");
            }
            string output = (stderrTask.GetAwaiter().GetResult() + " " + stdoutTask.GetAwaiter().GetResult()).Trim();
            if (output.Length > 500) output = output[..500];
            return (process.ExitCode, output.Replace('\r', ' ').Replace('\n', ' '));
        }
        catch (Exception ex)
        {
            LauncherLog.Warn($"执行 schtasks 失败：{ex.Message}");
            return (-1, ex.Message);
        }
    }

    private static void DeleteRunValue()
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            run?.DeleteValue("FolderGuard", throwOnMissingValue: false);
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", writable: true);
            approved?.DeleteValue("FolderGuard", throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            LauncherLog.Warn($"移除旧 FolderGuard 开机启动项失败：{ex.Message}");
        }
    }

    private static System.Collections.Generic.IEnumerable<Process> GetLegacyProcesses()
    {
        foreach (string name in LegacyProcesses)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (Process process in processes)
            {
                if (process.Id == Environment.ProcessId) { process.Dispose(); continue; }
                yield return process;
            }
        }
    }

    private static void KillLegacyProcesses()
    {
        // Materialize first because GetLegacyProcesses yields process objects.
        foreach (Process process in GetLegacyProcesses().ToList())
        {
            string name = "FolderGuard";
            try
            {
                name = process.ProcessName;
                process.Kill(entireProcessTree: true);
                process.WaitForExit(1800);
                LauncherLog.Info($"已结束旧进程：{name}（PID {process.Id}）");
            }
            catch (Exception ex)
            {
                LauncherLog.Warn($"无法结束旧进程 {name}（PID {process.Id}）：{ex.Message}");
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
