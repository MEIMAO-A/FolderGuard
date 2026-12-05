using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace FolderGuard.Core;

/// <summary>
/// Win32 Shell_NotifyIcon 托盘图标（WinUI 3 没有内置托盘控件）。
/// 负责：托盘图标、右键菜单、气泡提示。
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const string WindowClassName = "FolderGuard.TrayWindow";
    private const int TrayIconId = 1;
    private const int TrayCallbackMessage = Native.WM_APP + 101;
    private const int MenuOpenSettings = 1;
    private const int MenuRelock = 2;
    private const int MenuExit = 3;

    private readonly DispatcherQueue _dispatcher;
    private readonly Action _openSettings;
    private readonly Action _relock;
    private readonly Action _exit;
    private readonly Native.WndProcDelegate _wndProc;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private bool _iconAdded;
    private bool _disposed;

    public TrayIcon(DispatcherQueue dispatcher, Action openSettings, Action relock, Action exit)
    {
        _dispatcher = dispatcher;
        _openSettings = openSettings;
        _relock = relock;
        _exit = exit;
        _wndProc = WndProc;
    }

    public bool IsAvailable => _hwnd != IntPtr.Zero;

    public void Initialize()
    {
        try
        {
            IntPtr hInstance = Native.GetModuleHandle(null);
            var wc = new Native.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEX>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = WindowClassName,
                lpszMenuName = null
            };

            ushort atom = Native.RegisterClassEx(ref wc);
            if (atom == 0)
            {
                int error = Marshal.GetLastWin32Error();
                if (error != 1410 /* ERROR_CLASS_ALREADY_EXISTS */)
                {
                    Log.Warn($"注册托盘窗口类失败：{error}");
                }
            }

            _hwnd = Native.CreateWindowEx(0, WindowClassName, "FolderGuard", 0,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                Log.Warn($"创建托盘隐藏窗口失败：{Marshal.GetLastWin32Error()}");
                return;
            }

            _icon = LoadAppIcon();
            AddIcon();
        }
        catch (Exception ex)
        {
            Log.Error("初始化托盘图标失败", ex);
        }
    }

    private static IntPtr LoadAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                Native.ExtractIconEx(exe, 0, out _, out IntPtr small, 1);
                if (small != IntPtr.Zero) return small;
            }
        }
        catch
        {
            // fall through
        }
        return Native.LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
    }

    private Native.NOTIFYICONDATA CreateData()
    {
        return new Native.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP,
            uCallbackMessage = TrayCallbackMessage,
            hIcon = _icon,
            szTip = "MEIMAO-A FolderGuard · 正在运行",
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            guidItem = Guid.Empty
        };
    }

    private void AddIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = CreateData();
        _iconAdded = Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
        if (!_iconAdded)
        {
            Log.Warn($"添加托盘图标失败：{Marshal.GetLastWin32Error()}");
        }
    }

    public void UpdateStatus(string tooltip)
    {
        if (!_iconAdded) return;
        try
        {
            var data = CreateData();
            data.szTip = Truncate(tooltip, 120);
            data.uFlags = Native.NIF_TIP;
            Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
        }
        catch
        {
            // ignore
        }
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        if (!_iconAdded) return;
        try
        {
            var data = CreateData();
            data.uFlags = Native.NIF_INFO | Native.NIF_ICON | Native.NIF_TIP;
            data.szInfoTitle = Truncate(title, 60);
            data.szInfo = Truncate(text, 250);
            data.dwInfoFlags = warning ? Native.NIIF_WARNING : Native.NIIF_INFO;
            data.uTimeoutOrVersion = 5000;
            Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
        }
        catch
        {
            // ignore
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == TrayCallbackMessage)
            {
                uint mouseMessage = (uint)(lParam.ToInt64() & 0xFFFF);
                switch (mouseMessage)
                {
                    case Native.WM_LBUTTONDBLCLK:
                        _dispatcher.TryEnqueue(() => _openSettings());
                        return IntPtr.Zero;
                    case Native.WM_RBUTTONUP:
                    case Native.WM_CONTEXTMENU:
                        ShowMenu();
                        return IntPtr.Zero;
                    case Native.WM_LBUTTONUP:
                        return IntPtr.Zero;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("托盘窗口消息处理失败", ex);
        }
        return Native.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        if (_hwnd == IntPtr.Zero) return;
        IntPtr menu = IntPtr.Zero;
        try
        {
            menu = Native.CreatePopupMenu();
            Native.AppendMenu(menu, Native.MF_STRING, new UIntPtr(MenuOpenSettings), "打开设置…");
            Native.AppendMenu(menu, Native.MF_STRING, new UIntPtr(MenuRelock), "立即重新锁定受保护文件夹");
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING, new UIntPtr(MenuExit), "退出 FolderGuard…");

            Native.SetForegroundWindow(_hwnd);
            Native.GetCursorPos(out Native.POINT pt);
            int command = Native.TrackPopupMenu(menu,
                Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_NONOTIFY,
                pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
            Native.PostMessage(_hwnd, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch (command)
            {
                case MenuOpenSettings:
                    _dispatcher.TryEnqueue(() => _openSettings());
                    break;
                case MenuRelock:
                    _dispatcher.TryEnqueue(() => _relock());
                    break;
                case MenuExit:
                    _dispatcher.TryEnqueue(() => _exit());
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("显示托盘菜单失败", ex);
        }
        finally
        {
            if (menu != IntPtr.Zero) Native.DestroyMenu(menu);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_iconAdded)
            {
                var data = CreateData();
                Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
                _iconAdded = false;
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            if (_icon != IntPtr.Zero)
            {
                Native.DestroyIcon(_icon);
                _icon = IntPtr.Zero;
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            if (_hwnd != IntPtr.Zero)
            {
                Native.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }
        catch
        {
            // ignore
        }
    }
}
