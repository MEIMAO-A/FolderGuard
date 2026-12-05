using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FolderGuard.Core;

/// <summary>当前用户开机自启（HKCU Run），无需管理员权限。</summary>
internal static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FolderGuard";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>尝试写入/删除自启项；失败（如被组策略限制）返回 false，不抛异常。</summary>
    public static bool SetEnabled(bool enabled, string? configPath)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Info("已关闭开机自启");
                return true;
            }

            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exe))
            {
                Log.Warn("无法获取程序路径，开机自启未设置");
                return false;
            }

            string command = $"\"{exe}\" --autostart";
            if (!string.IsNullOrWhiteSpace(configPath) &&
                !string.Equals(Path.GetFullPath(configPath), AppPaths.DefaultConfigPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                command += $" --config \"{configPath}\"";
            }

            key.SetValue(ValueName, command, RegistryValueKind.String);
            Log.Info($"已开启开机自启：{command}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"设置开机自启失败（可能被系统策略限制）：{ex.Message}");
            return false;
        }
    }
}
