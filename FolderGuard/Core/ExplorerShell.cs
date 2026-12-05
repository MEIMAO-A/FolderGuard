using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace FolderGuard.Core;

internal sealed record ExplorerWindowInfo(IntPtr Hwnd, string Path);

/// <summary>
/// 通过 Shell.Application COM 枚举当前文件资源管理器窗口及其路径，
/// 并可让指定窗口导航到另一个路径（用于“返回上一级”）。
/// </summary>
internal sealed class ExplorerShell
{
    private dynamic? _shell;
    private bool _comFailedLogged;

    private dynamic? Shell
    {
        get
        {
            if (_shell is not null) return _shell;
            try
            {
                Type? type = Type.GetTypeFromProgID("Shell.Application");
                if (type is null) return null;
                _shell = Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                if (!_comFailedLogged)
                {
                    _comFailedLogged = true;
                    Log.Error("创建 Shell.Application COM 对象失败", ex);
                }
                return null;
            }
            return _shell;
        }
    }

    public List<ExplorerWindowInfo> Snapshot()
    {
        var result = new List<ExplorerWindowInfo>();
        dynamic? shell = Shell;
        if (shell is null) return result;

        dynamic? windows = null;
        try
        {
            windows = shell.Windows();
            int count = (int)windows.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic? w = null;
                try
                {
                    w = windows.Item(i);
                    long hwndValue = Convert.ToInt64(w.HWND);
                    if (hwndValue == 0) continue;

                    var hwnd = new IntPtr(hwndValue);
                    if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) continue;

                    string className = Native.GetWindowClassName(hwnd);
                    if (!className.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase) &&
                        !className.Equals("ExploreWClass", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? path = TryGetFilesystemPath(w);
                    if (path is null) continue;
                    result.Add(new ExplorerWindowInfo(hwnd, path));
                }
                catch
                {
                    // 窗口可能在枚举过程中被关闭。
                }
                finally
                {
                    ReleaseCom(w);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("枚举资源管理器窗口失败", ex);
        }
        finally
        {
            ReleaseCom(windows);
        }

        return result;
    }

    public string? FindPathByHwnd(IntPtr hwnd)
    {
        foreach (ExplorerWindowInfo info in Snapshot())
        {
            if (info.Hwnd == hwnd) return info.Path;
        }
        return null;
    }

    /// <summary>让指定资源管理器窗口导航到目标路径；目标也可以是 shell: 路径。</summary>
    public bool Navigate(IntPtr hwnd, string target)
    {
        dynamic? shell = Shell;
        if (shell is null) return false;

        dynamic? windows = null;
        try
        {
            windows = shell.Windows();
            int count = (int)windows.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic? w = null;
                try
                {
                    w = windows.Item(i);
                    if (Convert.ToInt64(w.HWND) != hwnd.ToInt64()) continue;

                    try
                    {
                        w.Navigate2(target);
                        Log.Info($"资源管理器 {hwnd} 导航到：{target}");
                        return true;
                    }
                    catch
                    {
                        w.Navigate2(target, 0);
                        Log.Info($"资源管理器 {hwnd} 导航到：{target}（带 flags）");
                        return true;
                    }
                }
                catch
                {
                    // ignore this window
                }
                finally
                {
                    ReleaseCom(w);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error($"导航资源管理器失败：{target}", ex);
        }
        finally
        {
            ReleaseCom(windows);
        }
        return false;
    }

    private static string? TryGetFilesystemPath(dynamic w)
    {
        try
        {
            string? url = w.LocationURL as string;
            if (!string.IsNullOrEmpty(url))
            {
                if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        string local = new Uri(url).LocalPath;
                        if (PathRules.TryNormalize(local, out string normalized)) return normalized;
                    }
                    catch
                    {
                        // fall through
                    }
                }
                return null;
            }
        }
        catch
        {
            // LocationURL 可能对部分窗口不可用。
        }

        try
        {
            dynamic? document = w.Document;
            if (document is not null)
            {
                string? path = document.Folder.Self.Path as string;
                if (!string.IsNullOrEmpty(path) && PathRules.TryNormalize(path, out string normalized))
                {
                    return normalized;
                }
            }
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private static void ReleaseCom(object? comObject)
    {
        if (comObject is null) return;
        try
        {
            if (Marshal.IsComObject(comObject)) Marshal.ReleaseComObject(comObject);
        }
        catch
        {
            // ignore
        }
    }
}
