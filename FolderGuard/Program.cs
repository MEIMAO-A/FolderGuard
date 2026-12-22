using System;
using System.Linq;
using System.Threading;
using FolderGuard.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FolderGuard;

/// <summary>自定义入口点（禁用 XAML 自动生成的 Main）。</summary>
public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 旧版高权限看门狗/计划任务只能由管理员移除：由主入口通过 runas 启动这个纯后台清理模式。
        if (args.Any(a => string.Equals(a, "--cleanup-legacy", StringComparison.OrdinalIgnoreCase)))
        {
            return LegacyCleanup.RunElevated() ? 0 : 1;
        }

        using var mutex = new Mutex(true, "MEIMAO-A.FolderGuardLauncher", out bool firstInstance);
        if (!firstInstance)
        {
            // 跳转入口不需要常驻；再次启动时让已经打开的入口继续工作。
            return 0;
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
