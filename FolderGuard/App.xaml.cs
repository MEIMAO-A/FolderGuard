using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FolderGuard.Core;
using FolderGuard.Security;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FolderGuard;

public partial class App : Application
{
    private SingleInstance? _singleInstance;
    private ConfigStore? _store;
    private GuardEngine? _engine;
    private TrayIcon? _tray;
    private MainWindow? _mainWindow;
    private Window? _keepAliveWindow;
    private DispatcherQueue? _uiQueue;
    private EventWaitHandle? _mainEvent;
    private bool _exiting;
    private bool _settingsPromptOpen;
    private System.Threading.Timer? _updateTimer;
    private System.Threading.Timer? _guardTimer;
    private System.Threading.Timer? _recordingTimer;
    private RecordingNoticeWindow? _recordingNotice;
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private bool _recordingActive;
    private List<string> _recordingProcesses = new();

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        _uiQueue = DispatcherQueue.GetForCurrentThread();

        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("AppDomain 未处理异常", e.ExceptionObject as Exception ?? new Exception("unknown"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("未观察的任务异常", e.Exception);
            e.SetObserved();
        };

        var (configPath, setupPassword, protectFolders, autoStart) = ParseArguments(
            Environment.GetCommandLineArgs().Skip(1).ToArray());

        bool lowIntegrity = ProcessIntegrity.IsLowIntegrity;
        Log.Info($"进程完整性：{ProcessIntegrity.Describe()}");
        if (lowIntegrity)
        {
            // 计划任务/自动启动被低权限拉起时只记日志，避免定时弹窗；手动启动才提示。
            if (setupPassword is null && !autoStart)
            {
                ProcessIntegrity.ShowLowIntegrityWarning();
            }
            else
            {
                Log.Warn("低权限运行，已取消启动/配置（不弹窗）");
            }
            Environment.Exit(3);
            return;
        }

        // 供自动化 / 管理员使用的非交互式配置入口。
        if (setupPassword is not null)
        {
            RunSetupCli(configPath, setupPassword, protectFolders, autoStart);
            return;
        }

        // 退出标记只用于避免“退出后被后台反复拉起”。
        // 开机自启/手动启动都应正常启动，并清除旧标记，避免出现“已开启自启但登录不启动”的问题。
        if (autoStart && AppLifecycle.IsExited)
        {
            Log.Info("自动启动：发现旧的退出标记，已清除并继续启动");
        }
        AppLifecycle.ClearExited();

        _singleInstance = new SingleInstance();
        if (!_singleInstance.IsFirstInstance)
        {
            SingleInstance.SignalExistingInstance();
            _singleInstance.Dispose();
            _singleInstance = null;
            Environment.Exit(0);
            return;
        }
        _singleInstance.SecondInstanceActivated += () => _uiQueue.TryEnqueue(HandleSecondInstance);

        // 供三进程守卫判断主程序是否存活（进程退出后命名事件自动消失）。
        try
        {
            _mainEvent = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\FolderGuard.Main");
        }
        catch (Exception ex)
        {
            Log.Warn($"创建主程序存活事件失败：{ex.Message}");
        }

        // 与 ShutdownTimer 联动：互相进程守护。
        LinkedGuard.StartMain();

        _store = new ConfigStore(configPath);
        _store.Load();

        // 默认配置目录加 ACL：允许读写、拒绝普通用户删除/改权限。
        if (string.IsNullOrWhiteSpace(configPath))
        {
            ConfigProtector.ProtectDirectory(AppPaths.ConfigDir);
            ConfigProtector.ProtectFile(AppPaths.DefaultConfigPath);
            ConfigProtector.ProtectFile(AppPaths.DefaultBackupPath);
        }

        // 激活状态缓存兜底：配置副本可能因 ACL/升级/回写失败丢失 LicenseHash，
        // 此时从本地缓存恢复，避免每次启动都重新输入激活密钥。
        if (!LicenseManager.IsActivated(_store.Config.LicenseHash))
        {
            string? cached = LicenseState.Load();
            if (LicenseManager.IsActivated(cached))
            {
                _store.Config.LicenseHash = cached;
                Log.Info("从本地激活缓存恢复激活状态");
                try
                {
                    _store.Save();
                }
                catch (Exception ex)
                {
                    Log.Warn($"激活缓存回写配置失败：{ex.Message}");
                }
            }
        }
        else
        {
            LicenseState.Save(_store.Config.LicenseHash!);
        }

        // 激活校验：未激活时要求输入激活密钥（密钥只存哈希，不开源明文）。
        if (!LicenseManager.IsActivated(_store.Config.LicenseHash))
        {
            if (autoStart)
            {
                Log.Info("未激活，跳过自动启动");
                AppLifecycle.MarkExited();
                Environment.Exit(0);
                return;
            }

            var activation = new ActivationWindow(_store);
            bool activated = await activation.ShowAsync();
            if (!activated || !LicenseManager.IsActivated(_store.Config.LicenseHash))
            {
                Log.Info("用户取消激活，程序退出");
                Environment.Exit(0);
                return;
            }
            Log.Info("激活成功");
        }

        // 自愈：如果配置里开启了开机自启，启动时确保计划任务存在且指向当前程序。
        if (_store.Config.AutoStart)
        {
            try
            {
                if (!AutoStart.SetEnabled(true, configPath))
                {
                    Log.Warn("开机自启任务修复失败");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"修复开机自启任务失败：{ex.Message}");
            }
        }

        _tray = new TrayIcon(_uiQueue, OpenSettings, RelockNow, Quit);
        _tray.Initialize();

        // 增强保护（EFS + ACL）：启动时重新应用，确保新增文件也被加密并收紧权限。
        if (_store.Config.EnhancedFolders.Count > 0)
        {
            List<string> enhanced = _store.Config.EnhancedFolders.ToList();
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                foreach (string folder in enhanced)
                {
                    try
                    {
                        FolderProtectionEnhancer.Enable(folder, out string error);
                        if (!string.IsNullOrEmpty(error))
                        {
                            Log.Warn($"启动时增强保护失败（{folder}）：{error}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"启动时增强保护异常（{folder}）：{ex.Message}");
                    }
                }
            });
        }

        _engine = new GuardEngine(_store);
        _engine.Start();

        // 录屏软件检测：发现 OBS 等录制软件时扩大保护范围并显示顶部提示。
        _recordingTimer = new System.Threading.Timer(
            _ => CheckRecordingState(),
            null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        if (_store.IsConfigured)
        {
            ProtectionInstaller.EnsureWatchdog();
            GuardTrio.EnsureRunning();
        }
        _keepAliveWindow = CreateKeepAliveWindow();

        // 进程保护：主程序周期性确保三进程守卫存活（参考 ShutdownTimer 的 MainTick）。
        _guardTimer = new System.Threading.Timer(
            _ =>
            {
                try
                {
                    if (_store?.IsConfigured == true) GuardTrio.EnsureRunning();
                }
                catch
                {
                    // ignore
                }
            },
            null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

        // 自动更新：启动 5 秒后检查一次，之后每 6 小时检查。
        _updateTimer = new System.Threading.Timer(
            _ => { _ = AutoCheckAsync(); },
            null, TimeSpan.FromSeconds(5), TimeSpan.FromHours(6));

        UpdateTrayStatus();

        if (_store.IsConfigured)
        {
            Log.Info($"启动完成：{_store.FolderCount} 个受保护文件夹");

            // 启动后最小化（默认开启）：不弹出设置窗口；开机自启时无论如何都不弹窗。
            if (!_store.Config.StartMinimized && !autoStart)
            {
                ShowSettingsWindow(setupMode: false);
            }
        }
        else
        {
            ShowSettingsWindow(setupMode: true);
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Error("UI 线程未处理异常", e.Exception);
        e.Handled = true;
    }

    /// <summary>
    /// 创建一个隐藏的 XAML 窗口作为“保活窗口”。
    /// WinUI 3 在最后一个 XAML 窗口关闭后可能结束消息循环，托盘程序必须保留一个窗口。
    /// </summary>
    private static Window? CreateKeepAliveWindow()
    {
        try
        {
            var window = new Window { Title = "FolderGuard.Hidden" };
            window.Content = new Microsoft.UI.Xaml.Controls.Grid();

            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            Native.MakeToolWindow(hwnd);
            window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-32000, -32000, 1, 1));
            window.Activate();
            Native.ShowWindow(hwnd, Native.SW_HIDE);
            return window;
        }
        catch (Exception ex)
        {
            Log.Error("创建保活窗口失败", ex);
            return null;
        }
    }

    private void HandleSecondInstance()
    {
        // 开机时 Run 与旧版计划任务可能同时启动，第二实例不应弹出“打开设置”密码框。
        if (_store?.Config.StartMinimized == true &&
            (DateTime.UtcNow - _startedAt).TotalSeconds < 20)
        {
            _tray?.ShowBalloon("FolderGuard 已在运行", "保护正在系统托盘后台运行。");
            return;
        }
        OpenSettings();
    }

    private async void OpenSettings()
    {
        if (_settingsPromptOpen) return;

        if (_store?.IsConfigured == true)
        {
            _settingsPromptOpen = true;
            bool ok;
            try
            {
                var dialog = new PasswordDialog(
                    "打开设置",
                    "验证访问密码后打开设置。",
                    password => _store.VerifyPassword(password));
                ok = await dialog.ShowAsync();
            }
            finally
            {
                _settingsPromptOpen = false;
            }
            if (!ok) return;
        }

        ShowSettingsWindow(setupMode: !(_store?.IsConfigured == true));
    }

    private void ShowSettingsWindow(bool setupMode)
    {
        if (_store is null) return;
        try
        {
            if (_mainWindow is null)
            {
                _mainWindow = new MainWindow(_store);
                _mainWindow.Saved += OnSettingsSaved;
            }
            _mainWindow.ShowSettings(setupMode);
        }
        catch (Exception ex)
        {
            Log.Error("打开设置窗口失败", ex);
            _tray?.ShowBalloon("无法打开设置", "发生错误，请查看日志。", warning: true);
        }
    }

    private void OnSettingsSaved()
    {
        _engine?.Refresh();
        UpdateTrayStatus();
        if (_store?.IsConfigured == true)
        {
            ProtectionInstaller.EnsureWatchdog();
            GuardTrio.EnsureRunning();
        }
        _tray?.ShowBalloon("设置已保存", "保护已更新。");
    }

    private void RelockNow()
    {
        if (_store is null) return;
        if (!_store.IsConfigured)
        {
            ShowSettingsWindow(setupMode: true);
            return;
        }
        _engine?.ForceRelock();
        _tray?.ShowBalloon("已重新锁定", "再次打开受保护文件夹时需要重新输入密码。");
    }

    private async void Quit()
    {
        if (_store?.IsConfigured == true)
        {
            var dialog = new PasswordDialog(
                "退出 FolderGuard",
                "退出后保护将停止，请输入访问密码。",
                password => _store.VerifyPassword(password));
            bool ok = await dialog.ShowAsync();
            if (!ok) return;
        }
        ExitApp();
    }

    private void CheckRecordingState()
    {
        try
        {
            RecordingDetection detection = RecordingDetector.Detect();
            bool changed = detection.Active != _recordingActive ||
                           !detection.Processes.SequenceEqual(_recordingProcesses, StringComparer.OrdinalIgnoreCase);
            if (!changed) return;

            _recordingActive = detection.Active;
            _recordingProcesses = detection.Processes.ToList();
            _uiQueue?.TryEnqueue(() => ApplyRecordingState(detection));
        }
        catch (Exception ex)
        {
            Log.Warn($"录屏软件检测失败：{ex.Message}");
        }
    }

    private void ApplyRecordingState(RecordingDetection detection)
    {
        try
        {
            _engine?.SetRecordingActive(detection.Active);

            if (detection.Active)
            {
                _recordingNotice ??= new RecordingNoticeWindow();
                string names = string.Join("、", detection.Processes);
                _recordingNotice.ShowNotice(
                    $"录制进程：{names} · 保护已扩大到受保护文件夹的上级目录");
                _tray?.ShowBalloon("检测到录屏软件",
                    "保护已加强：受保护文件夹的上级目录也会被保护。");
            }
            else
            {
                _recordingNotice?.HideNotice();
            }
        }
        catch (Exception ex)
        {
            Log.Error("应用录屏状态失败", ex);
        }
    }

    /// <summary>供更新流程调用：正常退出，由独立的更新程序完成替换并重启。</summary>
    public void RequestExitForUpdate()
    {
        Log.Info("准备退出以自动更新");
        ExitApp();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;

        try { _engine?.Stop(); } catch (Exception ex) { Log.Error("停止保护引擎失败", ex); }
        try { _engine?.Dispose(); } catch { /* ignore */ }
        try { _recordingTimer?.Dispose(); } catch { /* ignore */ }
        try { _recordingNotice?.HideNotice(); _recordingNotice?.Close(); } catch { /* ignore */ }
        try { _tray?.Dispose(); } catch (Exception ex) { Log.Error("移除托盘图标失败", ex); }
        try { _mainWindow?.AllowClose(); _mainWindow?.Close(); } catch { /* ignore */ }
        try { _keepAliveWindow?.Close(); } catch { /* ignore */ }
        try { _singleInstance?.Dispose(); } catch { /* ignore */ }
        try { _updateTimer?.Dispose(); } catch { /* ignore */ }
        try { _guardTimer?.Dispose(); } catch { /* ignore */ }
        try { _mainEvent?.Dispose(); } catch { /* ignore */ }

        // 主动退出：先写退出标记，再停止三进程守护，避免守卫把主程序重新拉起。
        AppLifecycle.MarkExited();
        LinkedGuard.MarkExited();
        try { GuardTrio.StopAndRemove(); } catch { /* ignore */ }

        Log.Info("程序退出");
        Environment.Exit(0);
    }

    private void UpdateTrayStatus()
    {
        if (_tray is null || _store is null) return;
        _tray.UpdateStatus(_store.IsConfigured
            ? $"MEIMAO-A FolderGuard · 运行中（{_store.FolderCount} 个文件夹）"
            : "MEIMAO-A FolderGuard · 尚未配置");
    }

    private async Task AutoCheckAsync()
    {
        try
        {
            UpdateManifest? update = await UpdateManager.CheckAsync();
            if (update is null) return;

            _uiQueue?.TryEnqueue(() =>
                _tray?.ShowBalloon("发现新版本",
                    $"{update.Version} 已可下载。可在「关于 → 检查更新」中下载。"));
        }
        catch
        {
            // 自动检查失败不影响运行。
        }
    }

    private static void RunSetupCli(string? configPath, string password, List<string> folders, bool autoStart)
    {
        try
        {
            string? validation = PasswordHasher.Validate(password);
            if (validation is not null)
            {
                Log.Warn("命令行设置失败：" + validation);
                Environment.Exit(2);
            }

            var store = new ConfigStore(configPath);
            store.Load();
            store.Config.ProtectedFolders.Clear();
            store.SetPassword(password);
            store.Config.AutoStart = autoStart;

            foreach (string folder in folders)
            {
                if (PathRules.TryNormalize(folder, out string normalized))
                {
                    store.Config.ProtectedFolders.Add(normalized);
                }
            }

            if (store.Config.ProtectedFolders.Count == 0)
            {
                Log.Warn("命令行设置失败：没有有效的受保护文件夹");
                Environment.Exit(2);
            }

            store.Save();
            if (!AutoStart.SetEnabled(autoStart, store.FilePath) && autoStart)
            {
                Log.Warn("配置已保存，但开机自启设置失败");
            }
            Log.Info($"命令行设置完成：{store.Config.ProtectedFolders.Count} 个文件夹");
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            Log.Error("命令行设置失败", ex);
            Environment.Exit(2);
        }
    }

    private static (string? ConfigPath, string? SetupPassword, List<string> ProtectFolders, bool AutoStart)
        ParseArguments(string[] args)
    {
        string? configPath = null;
        string? setupPassword = null;
        var folders = new List<string>();
        bool autoStart = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--config":
                    if (i + 1 < args.Length) configPath = args[++i];
                    break;
                case "--setup":
                    if (i + 1 < args.Length) setupPassword = args[++i];
                    break;
                case "--protect":
                    if (i + 1 < args.Length) folders.Add(args[++i]);
                    break;
                case "--autostart":
                    autoStart = true;
                    break;
            }
        }

        return (configPath, setupPassword, folders, autoStart);
    }
}
