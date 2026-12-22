using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FolderGuard.Services;

public enum ShutdownTimerVariant
{
    Official,
    Education,
    Custom
}

public sealed class ShutdownTimerInstall
{
    public required ShutdownTimerVariant Variant { get; init; }
    public required string ExePath { get; init; }
    public Version Version { get; init; } = new(0, 0, 0, 0);
    public string VersionText => Version.ToString();
    public bool IsRunning { get; set; }
    public string Source { get; init; } = string.Empty;
}

/// <summary>
/// 检测 MEIMAO-A 的 ShutdownTimer 正式版 / 教育版 / 定制版。
/// 任一版本已安装或正在运行都视为“已安装”。优先使用正在运行或已登记的安装。
/// </summary>
public static class ShutdownTimerLocator
{
    private static readonly Regex VersionRegex = new(@"(\d+(?:\.\d+){1,3})", RegexOptions.Compiled);

    public static string? TestRoot
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable("FOLDERGUARD_LAUNCHER_TEST_ROOT");
            return string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
        }
    }

    /// <summary>未安装时默认下载安装正式版的目录。</summary>
    public static string DefaultOfficialInstallDir
    {
        get
        {
            string? testRoot = TestRoot;
            if (testRoot is not null) return Path.Combine(testRoot, "Programs", "ShutdownTimer");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ShutdownTimer");
        }
    }

    public static string GetDisplayName(ShutdownTimerVariant variant) => variant switch
    {
        ShutdownTimerVariant.Education => "ShutdownTimer-Edu（教育版）",
        ShutdownTimerVariant.Custom => "ShutdownTimer-Custom（定制版）",
        _ => "ShutdownTimer（正式版）"
    };

    public static string GetRepoName(ShutdownTimerVariant variant) => variant switch
    {
        ShutdownTimerVariant.Education => "ShutdownTimer-Edu",
        ShutdownTimerVariant.Custom => "ShutdownTimer-Custom",
        _ => "ShutdownTimer"
    };

    public static Version GetIntegratedVersion(ShutdownTimerVariant variant) => variant == ShutdownTimerVariant.Official
        ? new Version(2, 3, 0, 0)
        : new Version(1, 3, 0, 0);

    public static bool HasIntegratedFolderGuard(ShutdownTimerInstall install)
        => install.Version >= GetIntegratedVersion(install.Variant);

    public static Version ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new Version(0, 0, 0, 0);
        Match m = VersionRegex.Match(text);
        if (!m.Success || !Version.TryParse(m.Groups[1].Value, out Version? v)) return new Version(0, 0, 0, 0);
        return new Version(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }

    private static Version ReadVersion(string exe)
    {
        try { return ParseVersion(FileVersionInfo.GetVersionInfo(exe).FileVersion); }
        catch { return new Version(0, 0, 0, 0); }
    }

    private static ShutdownTimerVariant ClassifyPath(string path, string? processName = null)
    {
        string p = (path + "|" + (processName ?? "")).ToLowerInvariant();
        if (p.Contains("shutdownTimer-edu".ToLowerInvariant())) return ShutdownTimerVariant.Education;
        if (p.Contains("shutdownTimer-custom".ToLowerInvariant())) return ShutdownTimerVariant.Custom;
        return ShutdownTimerVariant.Official;
    }

    public static List<ShutdownTimerInstall> Detect()
    {
        string? testRoot = TestRoot;
        if (testRoot is not null) return DetectInTestRoot(testRoot);

        var results = new List<ShutdownTimerInstall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? rawPath, string source, bool running = false, ShutdownTimerVariant? forcedVariant = null, string? processName = null)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(rawPath)) return;
                string path = Path.GetFullPath(rawPath.Trim().Trim('"'));
                if (!File.Exists(path) || !path.EndsWith("ShutdownTimer.exe", StringComparison.OrdinalIgnoreCase)) return;
                if (!seen.Add(path))
                {
                    ShutdownTimerInstall? existing = results.FirstOrDefault(x => string.Equals(x.ExePath, path, StringComparison.OrdinalIgnoreCase));
                    if (existing is not null && running) existing.IsRunning = true;
                    return;
                }
                results.Add(new ShutdownTimerInstall
                {
                    Variant = forcedVariant ?? ClassifyPath(path, processName),
                    ExePath = path,
                    Version = ReadVersion(path),
                    IsRunning = running,
                    Source = source
                });
            }
            catch (Exception ex)
            {
                LauncherLog.Warn($"忽略无效的 ShutdownTimer 候选路径：{ex.Message}");
            }
        }

        // 1) 正在运行的版本（包括 /silent 守护进程；只要进程路径有效就识别）。
        foreach ((string processName, ShutdownTimerVariant? variant) in GetProcessNames())
        {
            foreach (Process p in SafeGetProcesses(processName))
            {
                try { Add(p.MainModule?.FileName, "正在运行", running: true, variant, processName); }
                catch { /* 进程可能已退出或路径不可读 */ }
                finally { p.Dispose(); }
            }
        }

        // 2) 常见安装/解压目录（正式、Edu、Custom 任一均算已安装）。
        foreach ((string path, ShutdownTimerVariant variant) in GetKnownCandidates())
            Add(path, "安装目录", forcedVariant: variant);

        // 3) 卸载注册表中的安装位置。
        foreach ((string path, ShutdownTimerVariant? variant) in GetRegistryCandidates()) Add(path, "卸载注册表", forcedVariant: variant);

        // 4) 旧版联动共享目录记录的上次运行路径。
        foreach (string file in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MEIMAO-A", "ShutdownTimer.path"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MEIMAO-A", "ShutdownTimer.path")
                 })
        {
            try { if (File.Exists(file)) Add(File.ReadAllText(file), "上次运行记录"); }
            catch { }
        }

        // 5) 常见目录中名称以 ShutdownTimer 开头的文件夹（便携解压版）。
        foreach (string root in GetScanRoots())
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (string dir in Directory.EnumerateDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith("ShutdownTimer", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (string candidate in EnumerateExecutables(dir))
                    {
                        Add(candidate, "扫描发现", forcedVariant: ClassifyPath(candidate));
                    }
                }
            }
            catch { }
        }

        return results;
    }

    private static ShutdownTimerVariant ClassifyPathOnly(string path) => ClassifyPath(path);

    private static List<ShutdownTimerInstall> DetectInTestRoot(string root)
    {
        var results = new List<ShutdownTimerInstall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string path, ShutdownTimerVariant variant, string source, bool running)
        {
            try
            {
                if (!File.Exists(path)) return;
                string full = Path.GetFullPath(path);
                if (!seen.Add(full)) return;
                results.Add(new ShutdownTimerInstall { Variant = variant, ExePath = full, Version = ReadVersion(full), Source = source, IsRunning = running });
            }
            catch { }
        }

        foreach ((string processName, ShutdownTimerVariant? variant) in GetProcessNames())
        {
            foreach (Process p in SafeGetProcesses(processName))
            {
                try
                {
                    string? path = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) &&
                        Path.GetFullPath(path).StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        Add(path, variant ?? ClassifyPath(path, processName), "正在运行", true);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        foreach ((string path, ShutdownTimerVariant variant) in GetTestKnownCandidates(root)) Add(path, variant, "测试安装目录", false);

        ShutdownTimerInstall? runningOfficial = results.FirstOrDefault(x => x.IsRunning && x.Variant == ShutdownTimerVariant.Official);
        if (runningOfficial is not null)
        {
            results.Remove(runningOfficial);
            results.Insert(0, runningOfficial);
        }
        return results;
    }

    private static IEnumerable<(string path, ShutdownTimerVariant variant)> GetTestKnownCandidates(string root)
    {
        yield return (Path.Combine(root, "Programs", "ShutdownTimer", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(root, "Programs", "ShutdownTimer-Edu", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(root, "Programs", "ShutdownTimer-Custom", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        yield return (Path.Combine(root, "ShutdownTimer", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(root, "ShutdownTimer-Edu", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(root, "ShutdownTimer-Custom", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
    }

    private static IEnumerable<(string processName, ShutdownTimerVariant? variant)> GetProcessNames()
    {
        yield return ("ShutdownTimer", null);
        yield return ("ShutdownTimer-Edu", ShutdownTimerVariant.Education);
        yield return ("ShutdownTimer-Custom", ShutdownTimerVariant.Custom);
    }

    private static IEnumerable<Process> SafeGetProcesses(string name)
    {
        try { return Process.GetProcessesByName(name); }
        catch { return Array.Empty<Process>(); }
    }

    public static bool IsExecutableRunning(string exePath)
    {
        try
        {
            string full = Path.GetFullPath(exePath);
            foreach ((string processName, _) in GetProcessNames())
            {
                foreach (Process p in SafeGetProcesses(processName))
                {
                    try
                    {
                        string? path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && string.Equals(Path.GetFullPath(path), full, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
        }
        catch { }
        return false;
    }

    private static IEnumerable<(string path, ShutdownTimerVariant variant)> GetKnownCandidates()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programsX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        yield return (Path.Combine(local, "Programs", "ShutdownTimer", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(local, "Programs", "ShutdownTimer-Edu", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(local, "Programs", "ShutdownTimer-Custom", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        yield return (Path.Combine(local, "ShutdownTimer", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(local, "ShutdownTimer-Edu", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(local, "ShutdownTimer-Custom", "app", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        yield return (Path.Combine(local, "ShutdownTimer", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(local, "ShutdownTimer-Edu", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(local, "ShutdownTimer-Custom", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        yield return (Path.Combine(programs, "ShutdownTimer", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
        yield return (Path.Combine(programs, "ShutdownTimer-Edu", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
        yield return (Path.Combine(programs, "ShutdownTimer-Custom", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        if (!string.IsNullOrEmpty(programsX86))
        {
            yield return (Path.Combine(programsX86, "ShutdownTimer", "ShutdownTimer.exe"), ShutdownTimerVariant.Official);
            yield return (Path.Combine(programsX86, "ShutdownTimer-Edu", "ShutdownTimer.exe"), ShutdownTimerVariant.Education);
            yield return (Path.Combine(programsX86, "ShutdownTimer-Custom", "ShutdownTimer.exe"), ShutdownTimerVariant.Custom);
        }
    }

    private static IEnumerable<string> GetScanRoots()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(local, "Programs");
        yield return local;
        yield return Path.Combine(user, "Desktop");
        yield return Path.Combine(user, "Downloads");
        yield return Path.Combine(user, "Documents");
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    }

    private static List<string> EnumerateExecutables(string dir)
    {
        var results = new List<string>();
        string direct = Path.Combine(dir, "ShutdownTimer.exe");
        if (File.Exists(direct)) results.Add(direct);
        string app = Path.Combine(dir, "app", "ShutdownTimer.exe");
        if (File.Exists(app)) results.Add(app);
        // 兼容解压后多出一层版本目录的便携包。
        try
        {
            foreach (string child in Directory.EnumerateDirectories(dir))
            {
                string exe = Path.Combine(child, "ShutdownTimer.exe");
                if (File.Exists(exe)) results.Add(exe);
            }
        }
        catch { }
        return results;
    }

    private static List<(string path, ShutdownTimerVariant? variant)> GetRegistryCandidates()
    {
        var results = new List<(string path, ShutdownTimerVariant? variant)>();
        var roots = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32)
        };
        foreach ((RegistryHive hive, RegistryView view) in roots)
        {
            RegistryKey? baseKey = null;
            try
            {
                baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? uninstall = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (string name in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using RegistryKey? app = uninstall.OpenSubKey(name);
                        if (app is null) continue;
                        string display = app.GetValue("DisplayName") as string ?? string.Empty;
                        if (!display.Contains("ShutdownTimer", StringComparison.OrdinalIgnoreCase) &&
                            !display.Contains("时序", StringComparison.Ordinal)) continue;
                        string? publisher = app.GetValue("Publisher") as string;
                        var found = new List<string>();
                        foreach (string valueName in new[] { "InstallLocation", "DisplayIcon", "UninstallString" })
                        {
                            string value = app.GetValue(valueName) as string ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(value)) continue;
                            string candidate = value.Trim().Trim('"');
                            int comma = candidate.IndexOf(',');
                            if (valueName == "DisplayIcon" && comma > 0) candidate = candidate[..comma].Trim().Trim('"');
                            if (Directory.Exists(candidate)) found.Add(Path.Combine(candidate, "ShutdownTimer.exe"));
                            else if (File.Exists(candidate) && candidate.EndsWith("ShutdownTimer.exe", StringComparison.OrdinalIgnoreCase)) found.Add(candidate);
                        }
                        foreach (string exe in found.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            string context = display + " " + publisher;
                            ShutdownTimerVariant variant = context.Contains("Edu", StringComparison.OrdinalIgnoreCase) || context.Contains("教育") ? ShutdownTimerVariant.Education
                                : context.Contains("Custom", StringComparison.OrdinalIgnoreCase) || context.Contains("定制") ? ShutdownTimerVariant.Custom
                                : ClassifyPathOnly(exe);
                            results.Add((exe, variant));
                        }
                    }
                    catch { }
                }
            }
            finally
            {
                baseKey?.Dispose();
            }
        }
        return results;
    }
}
