using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FolderGuard.Core;

/// <summary>
/// 开机自启：
/// 1) 写入 HKCU\...\Run（会显示在 Windows「设置 → 应用 → 启动」列表中，与普通应用一致）；
/// 2) 同时保留 ONLOGON 最高权限计划任务作为兜底（静默提权，避免 UAC 弹窗）。
/// 两者同时存在时由单实例机制去重。
/// </summary>
internal static class AutoStart
{
    private const string TaskName = "FolderGuard-AutoStart";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FolderGuard";
    private const string StartupApprovedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static bool IsEnabled()
    {
        return HasRunEntry() || TaskExists();
    }

    /// <summary>开启/关闭开机自启；失败返回 false，不抛异常。</summary>
    public static bool SetEnabled(bool enabled, string? configPath)
    {
        try
        {
            if (!enabled)
            {
                DeleteRunEntry();
                DeleteStartupApproved();
                DeleteTask();
                Log.Info("已关闭开机自启");
                return true;
            }

            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exe))
            {
                Log.Warn("无法获取程序路径，开机自启未设置");
                return false;
            }

            string arguments = "--autostart";
            if (!string.IsNullOrWhiteSpace(configPath) &&
                !string.Equals(Path.GetFullPath(configPath), AppPaths.DefaultConfigPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                arguments += $" --config \"{configPath}\"";
            }

            string command = $"\"{exe}\" {arguments}";
            bool runOk = WriteRunEntry(command);
            if (runOk)
            {
                // 清除“启动应用被禁用”的 StartupApproved 标记，确保设置里是开启状态。
                DeleteStartupApproved();

                // Run 项已足够启动；删除 ONLOGON 任务，避免登录时同时启动两份实例。
                DeleteTask();
            }

            // 只有 Run 项写入失败时才用计划任务兜底。
            bool taskOk = !runOk && CreateTask(command);

            if (!runOk && !taskOk)
            {
                Log.Warn("开机自启设置失败：Run 与计划任务均创建失败");
                return false;
            }

            Log.Info($"已开启开机自启（Run={runOk}, Task={taskOk}）：{command}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"设置开机自启失败：{ex.Message}");
            return false;
        }
    }

    private static bool HasRunEntry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    private static bool WriteRunEntry(string command)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            key.SetValue(ValueName, command, RegistryValueKind.String);
            using RegistryKey? check = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return check?.GetValue(ValueName) is string value && value == command;
        }
        catch (Exception ex)
        {
            Log.Warn($"写入开机自启 Run 项失败：{ex.Message}");
            return false;
        }
    }

    private static void DeleteRunEntry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Warn($"删除开机自启 Run 项失败：{ex.Message}");
        }
    }

    private static void DeleteStartupApproved()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // ignore
        }
    }

    private static bool TaskExists()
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

    private static bool CreateTask(string command)
    {
        try
        {
            string arguments =
                $"/Create /TN \"{TaskName}\" /TR \"{command}\" /SC ONLOGON /RL HIGHEST /F";
            if (RunSchTasks(arguments) != 0)
            {
                Log.Warn("创建开机自启计划任务失败（Run 项仍可用）");
                return false;
            }

            RunSchTasks($"/Change /TN \"{TaskName}\" /ENABLE");
            if (RunSchTasks($"/Query /TN \"{TaskName}\"") != 0)
            {
                Log.Warn("开机自启任务创建后查询失败");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"创建开机自启任务失败：{ex.Message}");
            return false;
        }
    }

    private static void DeleteTask()
    {
        try
        {
            RunSchTasks($"/Delete /TN \"{TaskName}\" /F");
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
