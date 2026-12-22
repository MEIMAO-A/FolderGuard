using System;
using FolderGuard.Services;
using Microsoft.UI.Xaml;

namespace FolderGuard;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            LauncherLog.Error("UI 未处理异常", e.Exception);
            // 让异常可见于日志；入口进程可以安全退出，不能吞掉后留下错误状态。
            e.Handled = false;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new LauncherWindow();
        _window.Activate();
    }
}
