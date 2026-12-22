using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FolderGuard.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace FolderGuard;

public sealed partial class LauncherWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly ReleaseInstaller _installer = new();
    private List<ShutdownTimerInstall> _installs = new();
    private ShutdownTimerInstall? _target;
    private bool _started;
    private bool _busy;
    private bool _retryDetection;
    private CancellationTokenSource? _runCts;

    public LauncherWindow()
    {
        InitializeComponent();
        Title = "MEIMAO-A FolderGuard · ShutdownTimer 入口";
        ConfigureWindow();
        RootGrid.Loaded += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            await InitializeAsync();
        };
        Closed += (_, _) => { try { _runCts?.Cancel(); } catch { } };
    }

    private void ConfigureWindow()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            double scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
            AppWindow.Resize(new SizeInt32((int)(760 * scale), (int)(620 * scale)));
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindowTitleBar bar = AppWindow.TitleBar;
                bar.BackgroundColor = Color.FromArgb(255, 13, 17, 26);
                bar.ForegroundColor = Color.FromArgb(255, 244, 246, 251);
                bar.InactiveBackgroundColor = Color.FromArgb(255, 13, 17, 26);
                bar.InactiveForegroundColor = Color.FromArgb(255, 140, 152, 174);
                bar.ButtonBackgroundColor = Color.FromArgb(255, 13, 17, 26);
                bar.ButtonForegroundColor = Color.FromArgb(255, 244, 246, 251);
                bar.ButtonHoverBackgroundColor = Color.FromArgb(255, 31, 41, 62);
                bar.ButtonHoverForegroundColor = Color.FromArgb(255, 255, 255, 255);
                bar.ButtonPressedBackgroundColor = Color.FromArgb(255, 45, 57, 83);
                bar.ButtonPressedForegroundColor = Color.FromArgb(255, 255, 255, 255);
                bar.ButtonInactiveBackgroundColor = Color.FromArgb(255, 13, 17, 26);
                bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 140, 152, 174);
            }
            DisplayArea? area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            if (area is not null)
            {
                RectInt32 work = area.WorkArea;
                SizeInt32 size = AppWindow.Size;
                AppWindow.Move(new PointInt32(
                    work.X + Math.Max(0, (work.Width - size.Width) / 2),
                    work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
            }
            string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "FolderGuard.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
        }
        catch (Exception ex)
        {
            LauncherLog.Warn("设置入口窗口尺寸失败：" + ex.Message);
        }
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private void SetHint(string text, string brushKey)
    {
        HintText.Text = text;
        HintText.Foreground = Brush(brushKey);
        HintText.Visibility = Visibility.Visible;
    }

    private void SetBusyVisual(string title, string detail, bool indeterminate)
    {
        BusyRing.Visibility = Visibility.Visible;
        BusyRing.IsActive = true;
        ProgressBar.Visibility = Visibility.Visible;
        ProgressBar.IsIndeterminate = indeterminate;
        if (!indeterminate) ProgressBar.Value = 0;
        StatusTitle.Text = title;
        StatusTitle.Foreground = Brush("PageTextPrimaryBrush");
        StatusDetail.Text = detail;
        HintText.Visibility = Visibility.Collapsed;
        PrimaryButton.IsEnabled = false;
        SecondaryButton.Visibility = Visibility.Collapsed;
        ReleasesButton.Visibility = Visibility.Collapsed;
        PathText.Visibility = Visibility.Collapsed;
    }

    private async Task InitializeAsync()
    {
        if (_busy) return;
        _busy = true;
        _retryDetection = false;
        _target = null;
        SetBusyVisual("正在检测 ShutdownTimer…", "查找已安装或正在运行的正式版、教育版与定制版。", indeterminate: true);
        try
        {
            Task<bool> cleanup = LegacyCleanup.RunAsync();
            _installs = await Task.Run(ShutdownTimerLocator.Detect);
            bool cleanupOk = true;
            try { cleanupOk = await cleanup; } catch (Exception ex) { LauncherLog.Warn("旧组件清理失败：" + ex.Message); }
            _busy = false;

            if (_installs.Count > 0)
            {
                _target = _installs[0];
                ShowInstalled(_target);
            }

            if (!cleanupOk && ShutdownTimerLocator.TestRoot is null)
                await OfferElevatedCleanupAsync();

            if (_installs.Count == 0)
            {
                LauncherLog.Info("未检测到已安装的 ShutdownTimer，将自动下载并安装正式版");
                await RunInstallAsync(ShutdownTimerVariant.Official, null);
                return;
            }

            // 已安装旧版：检测结果卡片会用醒目提示要求先更新，再点击「更新并打开」。
        }
        catch (Exception ex)
        {
            _busy = false;
            LauncherLog.Error("检测 ShutdownTimer 失败", ex);
            ShowFailure("检测 ShutdownTimer 失败", ex.Message);
            _retryDetection = true;
            PrimaryButton.Content = "重试检测";
        }
    }

    private async Task OfferElevatedCleanupAsync()
    {
        if (RootGrid.XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "旧版 FolderGuard 的高权限守护仍在运行",
            Content = "旧版曾启用高权限计划任务或看门狗，普通权限无法关闭它们。为了让 FolderGuard 真正停止独立维护，建议由管理员清理这些旧守护。\n\n" +
                      "清理不会删除 FolderGuard 的访问密码、受保护文件夹、单独密码、EFS 加密或任何个人文件；它只移除旧版计划任务与守护进程。\n\n" +
                      "点击「以管理员权限清理」后 Windows 会显示 UAC 确认。",
            PrimaryButtonText = "以管理员权限清理",
            CloseButtonText = "暂不处理",
            DefaultButton = ContentDialogButton.Close
        };
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch (Exception ex) { LauncherLog.Warn("显示旧组件清理提示失败：" + ex.Message); return; }
        if (result != ContentDialogResult.Primary) return;
        bool ok = await Task.Run(() =>
        {
            bool success = LegacyCleanup.TryRunElevated(out string error);
            if (!success) LauncherLog.Warn("管理员清理未完成：" + error);
            return success;
        });
        if (!ok && RootGrid.XamlRoot is not null)
        {
            var notice = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = "未完成管理员清理",
                Content = "没有获得管理员权限，或旧守护未能完全移除。跳转 ShutdownTimer 不受影响；你可以稍后重新启动本入口再清理。",
                CloseButtonText = "继续",
                DefaultButton = ContentDialogButton.Close
            };
            try { await notice.ShowAsync(); } catch { }
        }
    }

    private void ShowInstalled(ShutdownTimerInstall install)
    {
        BusyRing.IsActive = false;
        BusyRing.Visibility = Visibility.Collapsed;
        ProgressBar.Visibility = Visibility.Collapsed;
        StatusTitle.Text = "已安装 " + ShutdownTimerLocator.GetDisplayName(install.Variant);
        StatusTitle.Foreground = Brush("PageTextPrimaryBrush");
        string running = install.IsRunning ? " · 正在运行" : string.Empty;
        string more = _installs.Count > 1 ? $" · 共检测到 {_installs.Count} 个版本" : string.Empty;
        StatusDetail.Text = $"版本 v{install.VersionText}{running}{more}";
        PathText.Text = install.ExePath;
        PathText.Visibility = Visibility.Visible;
        ReleasesButton.Visibility = Visibility.Visible;

        bool integrated = ShutdownTimerLocator.HasIntegratedFolderGuard(install);
        if (integrated)
        {
            SetHint("此版本已包含内置 FolderGuard 文件夹保护。点击「打开 ShutdownTimer」即可；后续可通过程序内置更新保持最新。", "PageSuccessBrush");
            PrimaryButton.Content = "打开 ShutdownTimer";
            PrimaryButton.IsEnabled = true;
            SecondaryButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            string action = install.IsRunning ? "请先退出正在运行的 ShutdownTimer，再更新并打开。" : "请先更新到内置 FolderGuard 的新版本，然后打开。";
            SetHint($"{action} 点击「更新并打开」将下载并安装 {ShutdownTimerLocator.GetRepoName(install.Variant)} 的最新版本；也可以选择「直接打开」现有版本。", "PageWarningBrush");
            PrimaryButton.Content = "更新并打开";
            PrimaryButton.IsEnabled = true;
            SecondaryButton.Content = "直接打开";
            SecondaryButton.Visibility = Visibility.Visible;
        }
    }

    private void ShowFailure(string title, string message)
    {
        _busy = false;
        BusyRing.IsActive = false;
        BusyRing.Visibility = Visibility.Collapsed;
        ProgressBar.IsIndeterminate = false;
        ProgressBar.Visibility = Visibility.Collapsed;
        StatusTitle.Text = title;
        StatusTitle.Foreground = Brush("PageDangerBrush");
        StatusDetail.Text = message;
        PathText.Visibility = Visibility.Collapsed;
        SetHint("请检查网络后重试；也可以打开发布页手动下载 ZIP，解压后运行 ShutdownTimer.exe。", "PageTextSecondaryBrush");
        PrimaryButton.Content = _target is null ? "重试下载并打开" : "重试更新并打开";
        PrimaryButton.IsEnabled = true;
        SecondaryButton.Visibility = _target is null ? Visibility.Collapsed : Visibility.Visible;
        ReleasesButton.Visibility = Visibility.Visible;
    }

    private async Task ShowUpdatePromptAsync(ShutdownTimerInstall install)
    {
        if (RootGrid.XamlRoot is null) return;
        bool running = install.IsRunning || ShutdownTimerLocator.IsExecutableRunning(install.ExePath);
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "请先更新 ShutdownTimer",
            Content = running
                ? $"检测到 {ShutdownTimerLocator.GetDisplayName(install.Variant)} v{install.VersionText} 正在运行。\n\n" +
                  "FolderGuard 已停止独立维护，所有文件夹保护功能已整合进 ShutdownTimer。当前运行的版本尚未内置 FolderGuard，但运行中的程序文件无法被直接替换。\n\n" +
                  "请先从托盘正常退出 ShutdownTimer，再点击「更新并打开」或「重新检测」；也可以先打开当前已运行的版本。"
                : $"检测到 {ShutdownTimerLocator.GetDisplayName(install.Variant)} v{install.VersionText}。\n\n" +
                  "FolderGuard 已停止独立维护，所有文件夹保护功能已整合进 ShutdownTimer。当前安装的版本尚未内置 FolderGuard，建议更新到最新版本后再使用。\n\n" +
                  $"点击「更新并打开」将从 MEIMAO-A/{ShutdownTimerLocator.GetRepoName(install.Variant)} 下载最新版，校验并安装后立即打开。",
            PrimaryButtonText = running ? "打开当前版本" : "更新并打开",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch (Exception ex) { LauncherLog.Warn("显示更新提示失败：" + ex.Message); return; }
        if (result != ContentDialogResult.Primary) return;
        if (running)
        {
            await LaunchAndCloseAsync(install.ExePath);
            return;
        }
        await RunInstallAsync(install.Variant, install);
    }

    private async Task RunInstallAsync(ShutdownTimerVariant variant, ShutdownTimerInstall? existing)
    {
        if (_busy) return;
        _busy = true;
        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();
        string display = ShutdownTimerLocator.GetDisplayName(variant);
        SetBusyVisual(existing is null ? "未检测到 ShutdownTimer" : "正在更新 " + display,
            existing is null ? "默认下载并安装正式版，完成后自动打开。" : "正在获取并准备最新版本…", indeterminate: true);

        var progress = new Progress<InstallerProgress>(OnInstallerProgress);
        try
        {
            string exe = await _installer.InstallOrUpdateAsync(variant, existing, progress, _runCts.Token);
            _busy = false;
            BusyRing.IsActive = false;
            BusyRing.Visibility = Visibility.Collapsed;
            ProgressBar.Visibility = Visibility.Collapsed;
            StatusTitle.Text = existing is null ? "ShutdownTimer 正式版已安装" : "ShutdownTimer 已更新";
            StatusTitle.Foreground = Brush("PageSuccessBrush");
            StatusDetail.Text = "正在打开 ShutdownTimer…";
            PathText.Text = exe;
            PathText.Visibility = Visibility.Visible;
            SetHint("FolderGuard 的文件夹保护功能已内置到 ShutdownTimer；打开后请在左侧进入「文件夹保护」设置访问密码与受保护文件夹。", "PageTextSecondaryBrush");
            PrimaryButton.IsEnabled = false;
            ReleasesButton.Visibility = Visibility.Collapsed;
            await Task.Delay(650);
            await LaunchAndCloseAsync(exe);
        }
        catch (OperationCanceledException)
        {
            ShowFailure("操作已取消", "已取消下载或安装。");
        }
        catch (ShutdownTimerRunningException ex)
        {
            _busy = false;
            LauncherLog.Warn("更新被运行中的实例阻止：" + ex.Message);
            ShowInstalled(existing ?? _target ?? new ShutdownTimerInstall { Variant = variant, ExePath = existing?.ExePath ?? string.Empty, Version = existing?.Version ?? new Version(0, 0, 0, 0) });
            if (existing is not null && File.Exists(existing.ExePath))
            {
                SetHint("ShutdownTimer 正在运行，无法替换程序文件。请先从托盘正常退出 ShutdownTimer，然后点击「更新并打开」重试；也可以直接打开现有版本。", "PageWarningBrush");
            }
            if (RootGrid.XamlRoot is not null)
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    Title = "ShutdownTimer 正在运行",
                    Content = ex.Message,
                    PrimaryButtonText = "知道了",
                    DefaultButton = ContentDialogButton.Primary
                };
                try { await dialog.ShowAsync(); } catch { }
            }
        }
        catch (Exception ex)
        {
            LauncherLog.Error("下载或安装 ShutdownTimer 失败", ex);
            ShowFailure(existing is null ? "下载 ShutdownTimer 失败" : "更新 ShutdownTimer 失败", ex.Message);
        }
    }

    private void OnInstallerProgress(InstallerProgress p)
    {
        BusyRing.Visibility = Visibility.Visible;
        BusyRing.IsActive = true;
        ProgressBar.Visibility = Visibility.Visible;
        switch (p.Stage)
        {
            case InstallerStage.Checking:
                ProgressBar.IsIndeterminate = true;
                StatusTitle.Text = "正在检查最新版本…";
                StatusDetail.Text = p.Message;
                break;
            case InstallerStage.Downloading:
                ProgressBar.IsIndeterminate = false;
                ProgressBar.Value = p.Percent;
                StatusTitle.Text = _target is null ? "正在下载 ShutdownTimer 正式版…" : "正在更新 ShutdownTimer…";
                StatusDetail.Text = p.Message;
                break;
            case InstallerStage.Verifying:
                ProgressBar.IsIndeterminate = true;
                StatusTitle.Text = "正在校验安装包…";
                StatusDetail.Text = p.Message;
                break;
            case InstallerStage.Extracting:
                ProgressBar.IsIndeterminate = true;
                StatusTitle.Text = "正在安装 ShutdownTimer…";
                StatusDetail.Text = p.Message;
                break;
            case InstallerStage.Completed:
                ProgressBar.IsIndeterminate = false;
                ProgressBar.Value = 100;
                StatusDetail.Text = p.Message;
                break;
        }
    }

    private async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_retryDetection)
        {
            await InitializeAsync();
            return;
        }

        ShutdownTimerInstall? install = _target;
        if (install is null)
        {
            await RunInstallAsync(ShutdownTimerVariant.Official, null);
            return;
        }

        if (ShutdownTimerLocator.HasIntegratedFolderGuard(install))
        {
            if (ShutdownTimerLocator.IsExecutableRunning(install.ExePath) && !install.IsRunning)
            {
                // 双重确认状态没有变化；直接启动已安装的可执行文件即可。
            }
            await LaunchAndCloseAsync(install.ExePath);
            return;
        }
        if (install.IsRunning || ShutdownTimerLocator.IsExecutableRunning(install.ExePath))
        {
            // 运行中的程序文件无法被替换，先解释并允许打开当前版本。
            await ShowUpdatePromptAsync(install);
            return;
        }
        // 检测页已经提示需要更新；点击「更新并打开」后直接下载最新版、校验、替换安装并打开。
        await RunInstallAsync(install.Variant, install);
    }

    private async void Secondary_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_target is null) return;
        await LaunchAndCloseAsync(_target.ExePath);
    }

    private void Releases_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string repo = _target is null ? "ShutdownTimer" : ShutdownTimerLocator.GetRepoName(_target.Variant);
            Process.Start(new ProcessStartInfo($"https://github.com/MEIMAO-A/{repo}/releases") { UseShellExecute = true });
        }
        catch (Exception ex) { LauncherLog.Warn("打开发布页失败：" + ex.Message); }
    }

    private async Task LaunchAndCloseAsync(string exePath)
    {
        try
        {
            LauncherLog.Info($"打开 ShutdownTimer：{exePath}");
            ReleaseInstaller.Launch(exePath);
            await Task.Delay(750);
            Close();
        }
        catch (Exception ex)
        {
            LauncherLog.Error("启动 ShutdownTimer 失败", ex);
            ShowFailure("无法启动 ShutdownTimer", ex.Message);
            _target = null;
            _retryDetection = true;
            PrimaryButton.Content = "重新检测";
        }
    }
}
