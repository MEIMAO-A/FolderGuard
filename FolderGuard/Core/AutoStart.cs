using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FolderGuard.Core;

/// <summary>
/// 开机自启：使用计划任务（ONLOGON + 最高权限）而不是 HKCU Run。
/// 原因：程序现在通过 UAC 以管理员运行，HKCU Run 会在登录时弹 UAC；
/// 计划任务以最高权限启动可以静默获得管理员权限，也不会出现低权限报错。
/// </summary>
internal static class AutoStart
{
    private const string TaskName = "FolderGuard-AutoStart";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FolderGuard";

    public static bool IsEnabled()
    {
        try
        {
            return RunSchTasks($"/Query /TN \"{TaskName}\"") == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>开启/关闭开机自启；失败返回 false，不抛异常。</summary>
    public static bool SetEnabled(bool enabled, string? configPath)
    {
        try
        {
            if (!enabled)
            {
                RunSchTasks($"/Delete /TN \"{TaskName}\" /F");
                CleanupLegacyRegistry();
                Log.Info("已关闭开机自启");
                return true;
            }

            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exe))
            {
                Log.Warn("无法获取程序路径，开机自启未设置");
                return false;
            }

            string run = $"\\\"{exe}\\\" --autostart";
            if (!string.IsNullOrWhiteSpace(configPath) &&
                !string.Equals(Path.GetFullPath(configPath), AppPaths.DefaultConfigPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                run += $" --config \\\"{configPath}\\\"";
            }

            string arguments =
                $"/Create /TN \"{TaskName}\" /TR \"{run}\" /SC ONLOGON /RL HIGHEST /F";
            int exit = RunSchTasks(arguments);
            if (exit == 0)
            {
                // 确保任务处于启用状态，并验证任务确实存在。
                RunSchTasks($"/Change /TN \"{TaskName}\" /ENABLE");
                if (RunSchTasks($"/Query /TN \"{TaskName}\"") != 0)
                {
                    Log.Warn("开机自启任务创建后查询失败");
                    return false;
                }

                CleanupLegacyRegistry();
                Log.Info($"已开启开机自启（计划任务/最高权限）：{run}");
                return true;
            }

            Log.Warn($"创建开机自启任务失败：schtasks 退出码 {exit}");
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"设置开机自启失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>删除旧版本写入的 HKCU Run 自启项（升级兼容）。</summary>
    public static void CleanupLegacyRegistry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // ignore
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
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Log.Warn($"执行 schtasks 失败：{ex.Message}");
            return -1;
        }
    }
}
