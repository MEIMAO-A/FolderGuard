using System;
using System.Linq;
using System.Threading;
using FolderGuard.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FolderGuard;

/// <summary>
/// 自定义入口点（禁用 XAML 自动生成的 Main）。
/// 与 Windows App SDK 模板保持一致：初始化 COM 包装器、安装 DispatcherQueue 同步上下文后启动 XAML。
/// </summary>
public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 无界面动作：看门狗 / 极保护安装与卸载，不需要初始化 WinUI。
        if (args.Any(a => a == "--watchdog"))
        {
            return Watchdog.Run(args);
        }
        if (args.Any(a => a == "--install-protection"))
        {
            return ProtectionInstaller.Install();
        }
        if (args.Any(a => a == "--uninstall-protection"))
        {
            return ProtectionInstaller.Uninstall();
        }

        // 普通权限启动（双击/开机 Run 项）：通过“最高权限计划任务”静默提权，不弹 UAC。
        if (!ProcessIntegrity.IsElevated &&
            (args.Length == 0 || args.Any(a => a == "--autostart")))
        {
            if (!AppMode.IsUwpHelper && ElevationLauncher.TryStartElevatedTask())
            {
                return 0;
            }
            if (ElevationLauncher.TryRelaunchElevated())
            {
                return 0;
            }
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(
                DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });

        return 0;
    }
}
