using System;
using System.Diagnostics;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 三进程互相守护：把单文件守卫程序 FolderGuard.Guard.exe 复制为
/// FolderGuard.G1.exe / G2.exe / G3.exe 并启动，三者互相监视、自动拉起被关闭的同伴。
/// </summary>
internal static class GuardTrio
{
    private static readonly string[] Slots = { "FolderGuard.G1", "FolderGuard.G2", "FolderGuard.G3" };

    public static void EnsureRunning()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Environment.ProcessPath);
            if (string.IsNullOrEmpty(dir)) return;

            string source = Path.Combine(dir, "FolderGuard.Guard.exe");
            if (!File.Exists(source)) return;

            foreach (string slot in Slots)
            {
                string exe = Path.Combine(dir, slot + ".exe");
                // 未运行时用最新模板覆盖，确保升级后不再使用旧的（控制台窗口）版本。
                if (Process.GetProcessesByName(slot).Length == 0)
                {
                    try { File.Copy(source, exe, overwrite: true); } catch { /* ignore */ }
                }
            }

            foreach (string slot in Slots)
            {
                try
                {
                    string exe = Path.Combine(dir, slot + ".exe");
                    if (!File.Exists(exe)) continue;
                    if (Process.GetProcessesByName(slot).Length != 0) continue;

                    Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = dir
                    });
                }
                catch (Exception ex)
                {
                    Log.Warn($"启动三进程守护 {slot} 失败：{ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"启动三进程守护失败：{ex.Message}");
        }
    }

    public static void StopAndRemove()
    {
        try
        {
            foreach (string slot in Slots)
            {
                foreach (Process p in Process.GetProcessesByName(slot))
                {
                    try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
                }
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            string? dir = Path.GetDirectoryName(Environment.ProcessPath);
            if (string.IsNullOrEmpty(dir)) return;
            foreach (string slot in Slots)
            {
                string exe = Path.Combine(dir, slot + ".exe");
                try { if (File.Exists(exe)) File.Delete(exe); } catch { /* ignore */ }
            }
        }
        catch
        {
            // ignore
        }
    }
}
