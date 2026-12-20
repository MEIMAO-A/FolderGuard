using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FolderGuard.Core;
using FolderGuard.Security;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace FolderGuard;

/// <summary>设置窗口：首次设置密码 / 管理受保护文件夹、修改密码、开机自启。</summary>
public sealed partial class MainWindow : Window
{
    private readonly ConfigStore _store;
    private readonly ObservableCollection<string> _folders = new();
    private bool _setupMode;
    private bool _allowClose;
    private bool _saving;
    private bool _pickerBusy;
    private bool _hidePending;
    private bool _updateBusy;
    private bool _syncingEnhanced;
    private bool _syncingFolderPassword;

    public event Action? Saved;

    public MainWindow(ConfigStore store)
    {
        _store = store;
        InitializeComponent();
        _folders.CollectionChanged += (_, _) =>
        {
            RebuildFolderTree();
            UpdateFolderUi();
        };

        Title = "MEIMAO-A FolderGuard 文件夹访问保护";
        if (AppMode.IsLite)
        {
            // Lite 版不提供子文件夹分级保护与单独密码。
            FolderPasswordSwitch.Visibility = Visibility.Collapsed;
            FolderPasswordPanel.Visibility = Visibility.Collapsed;
        }
        ConfigureChrome();
        AppWindow.Closing += OnClosing;
    }

    private void ConfigureChrome()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            // 亚克力背景：让整个窗口（含标题栏）呈现磨砂玻璃质感。
            SystemBackdrop = new DesktopAcrylicBackdrop();

            var titleBar = AppWindow.TitleBar;
            titleBar.BackgroundColor = Colors.Transparent;
            titleBar.ForegroundColor = Color.FromArgb(255, 242, 244, 248);
            titleBar.InactiveBackgroundColor = Colors.Transparent;
            titleBar.InactiveForegroundColor = Color.FromArgb(255, 156, 162, 174);
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 242, 244, 248);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(28, 255, 255, 255);
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 255, 255, 255);
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 156, 162, 174);
        }
        catch (Exception ex)
        {
            Log.Error("配置窗口标题栏失败", ex);
        }

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FolderGuard.ico");
            if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        }
        catch
        {
            // 图标缺失不影响功能。
        }

        ResizeAndCenter(1080, 760);
    }

    private void ResizeAndCenter(int dipWidth, int dipHeight)
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            double scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
            AppWindow.Resize(new SizeInt32((int)(dipWidth * scale), (int)(dipHeight * scale)));

            DisplayArea? area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            if (area is not null)
            {
                RectInt32 work = area.WorkArea;
                SizeInt32 size = AppWindow.Size;
                int x = work.X + Math.Max(0, (work.Width - size.Width) / 2);
                int y = work.Y + Math.Max(0, (work.Height - size.Height) / 2);
                AppWindow.Move(new PointInt32(x, y));
            }
        }
        catch (Exception ex)
        {
            Log.Error("设置设置窗口大小失败", ex);
        }
    }

    public void ShowSettings(bool setupMode)
    {
        _setupMode = setupMode;
        _hidePending = false;

        SetupBanner.IsOpen = setupMode;
        SetupPasswordPanel.Visibility = setupMode ? Visibility.Visible : Visibility.Collapsed;
        ChangePasswordPanel.Visibility = setupMode ? Visibility.Collapsed : Visibility.Visible;
        SaveButton.Content = setupMode ? "保存并启动保护" : "保存设置";
        CancelButton.Content = setupMode ? "稍后设置" : "取消";
        PasswordCaption.Text = setupMode
            ? "至少 4 个字符；密码仅以加盐哈希保存在本机。"
            : "留空表示不修改密码。";

        LoadSettings();

        // 首次设置先进入“设置”，已配置则默认显示“访问保护”。
        NavigationViewItem target = setupMode ? SettingsNavItem : ProtectionNavItem;
        if (!ReferenceEquals(NavView.SelectedItem, target))
        {
            NavView.SelectedItem = target;
        }
        ShowPage(setupMode ? "settings" : "protection");

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        Native.ShowWindow(hwnd, Native.SW_SHOW);
        Activate();
        Native.ForceForeground(hwnd);
        if (setupMode)
        {
            NewPasswordBox.Focus(FocusState.Programmatic);
        }
        ClearFooter();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            ShowPage(tag);
        }
    }

    private void ShowPage(string tag)
    {
        ProtectionPage.Visibility = tag == "protection" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = tag == "about" ? Visibility.Visible : Visibility.Collapsed;
        NewsPage.Visibility = tag == "news" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "news" && NewsList.ItemsSource is null)
        {
            _ = LoadNewsAsync();
        }
    }

    private async void NewsRefresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadNewsAsync();
    }

    private async Task LoadNewsAsync()
    {
        NewsStatusText.Text = "正在加载…";
        try
        {
            var list = await NewsService.GetFolderGuardNewsAsync();
            NewsList.ItemsSource = list;
            NewsStatusText.Text = list.Count == 0
                ? "暂无资讯（请检查网络后刷新）"
                : $"共 {list.Count} 条 · 仅显示 MEIMAO-A FolderGuard";
        }
        catch (Exception ex)
        {
            Log.Error("加载 FolderGuard 资讯失败", ex);
            NewsStatusText.Text = "加载失败，请点击刷新重试。";
        }
    }

    private void NewsItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement fe && fe.Tag is FolderGuardNewsItem item &&
                !string.IsNullOrWhiteSpace(item.HtmlUrl))
            {
                Process.Start(new ProcessStartInfo(item.HtmlUrl) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Log.Error("打开资讯链接失败", ex);
        }
    }

    public void HideWindow()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            Native.ShowWindow(hwnd, Native.SW_HIDE);
        }
        catch (Exception ex)
        {
            Log.Error("隐藏设置窗口失败", ex);
        }
    }

    public void AllowClose()
    {
        _allowClose = true;
    }

    private void LoadSettings()
    {
        _folders.Clear();
        foreach (string folder in _store.Config.ProtectedFolders)
        {
            _folders.Add(folder);
        }

        try
        {
            AutoStartSwitch.IsOn = AutoStart.IsEnabled();
        }
        catch
        {
            AutoStartSwitch.IsOn = false;
        }

        StartMinimizedSwitch.IsOn = _store.Config.StartMinimized;

        ClearPasswordFields();
        RebuildFolderTree();
        UpdateFolderUi();
        UpdateFolderPasswordUi();
    }

    private void ClearPasswordFields()
    {
        NewPasswordBox.Password = string.Empty;
        ConfirmPasswordBox.Password = string.Empty;
        ChangePasswordBox.Password = string.Empty;
        ConfirmChangePasswordBox.Password = string.Empty;
    }

    private void UpdateFolderUi()
    {
        bool hasFolders = _folders.Count > 0;
        EmptyFolderHint.Visibility = hasFolders ? Visibility.Collapsed : Visibility.Visible;
        RemoveFolderButton.IsEnabled = GetSelectedFolderPath() is not null;
        UpdateEnhancedToggle();
    }

    private string? GetSelectedFolderPath() =>
        FolderTree.SelectedNode?.Content as string;

    private void RebuildFolderTree()
    {
        string? previous = GetSelectedFolderPath();
        FolderTree.RootNodes.Clear();

        if (AppMode.IsLite)
        {
            // Lite 版：扁平列表，不展示子文件夹层级。
            foreach (string path in _folders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var node = new TreeViewNode { Content = path };
                FolderTree.RootNodes.Add(node);
                if (string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
                {
                    FolderTree.SelectedNode = node;
                }
            }
            return;
        }

        var nodes = new Dictionary<string, TreeViewNode>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in _folders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var node = new TreeViewNode { Content = path, IsExpanded = true };
            nodes[path] = node;

            // 找到最近的已保护父目录，作为其子节点（可展开的子文件夹保护）。
            string? parent = null;
            foreach (string candidate in _folders)
            {
                if (string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase)) continue;
                if (!PathRules.IsUnder(path, candidate)) continue;
                if (parent is null || candidate.Length > parent.Length) parent = candidate;
            }

            if (parent is not null && nodes.TryGetValue(parent, out TreeViewNode? parentNode))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                FolderTree.RootNodes.Add(node);
            }
        }

        if (previous is not null && nodes.TryGetValue(previous, out TreeViewNode? previousNode))
        {
            FolderTree.SelectedNode = previousNode;
        }
        else
        {
            FolderTree.SelectedNode = null;
        }
    }

    private void FolderTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        RemoveFolderButton.IsEnabled = GetSelectedFolderPath() is not null;
        UpdateEnhancedToggle();
        UpdateFolderPasswordUi();
    }

    private void UpdateEnhancedToggle()
    {
        _syncingEnhanced = true;
        try
        {
            if (GetSelectedFolderPath() is string path)
            {
                bool enhanced = _store.IsEnhanced(path);
                EnhancedToggle.IsEnabled = true;
                EnhancedToggle.IsOn = enhanced;
                EnhancedHint.Text = enhanced
                    ? "已启用：文件内容由 EFS 加密，ACL 仅允许当前用户、SYSTEM 与管理员；其他用户与 PE 无法读取。原密码遮罩仍然保留。"
                    : "未启用：启用后使用 Windows EFS 加密文件内容并收紧 ACL（仅 NTFS），其他用户与 PE 无法读取。";
            }
            else
            {
                EnhancedToggle.IsEnabled = false;
                EnhancedToggle.IsOn = false;
                EnhancedHint.Text = "选中一个受保护文件夹后，可启用 EFS + ACL 增强保护。";
            }
        }
        finally
        {
            _syncingEnhanced = false;
        }
    }

    private void UpdateFolderPasswordUi()
    {
        if (AppMode.IsLite)
        {
            FolderPasswordSwitch.Visibility = Visibility.Collapsed;
            FolderPasswordPanel.Visibility = Visibility.Collapsed;
            return;
        }

        _syncingFolderPassword = true;
        try
        {
            if (GetSelectedFolderPath() is string path)
            {
                bool hasPassword = _store.HasFolderPassword(path);
                FolderPasswordSwitch.IsEnabled = true;
                FolderPasswordSwitch.IsOn = hasPassword;
                FolderPasswordPanel.Visibility = hasPassword ? Visibility.Visible : Visibility.Collapsed;
                FolderPasswordBox.Password = string.Empty;
                FolderPasswordConfirmBox.Password = string.Empty;
            }
            else
            {
                FolderPasswordSwitch.IsEnabled = false;
                FolderPasswordSwitch.IsOn = false;
                FolderPasswordPanel.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _syncingFolderPassword = false;
        }
    }

    private void FolderPasswordSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingFolderPassword) return;
        FolderPasswordPanel.Visibility = FolderPasswordSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
        if (!FolderPasswordSwitch.IsOn)
        {
            FolderPasswordBox.Password = string.Empty;
            FolderPasswordConfirmBox.Password = string.Empty;
        }
    }

    private async void EnhancedToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingEnhanced) return;
        if (GetSelectedFolderPath() is not string path) return;

        bool target = EnhancedToggle.IsOn;
        if (target == _store.IsEnhanced(path))
        {
            UpdateEnhancedToggle();
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = target ? "启用增强保护？" : "解除增强保护？",
            Content = target
                ? $"将对以下文件夹启用 EFS 加密并收紧 ACL：\n\n{path}\n\n" +
                  "• 其他 Windows 用户与 PE 无法读取文件内容；\n" +
                  "• 当前用户仍可在资源管理器访问（需要 FolderGuard 密码）；\n" +
                  "• 请确保当前账户的 EFS 证书/密钥可用，丢失将无法恢复文件。\n\n继续？"
                : $"将解密该文件夹并恢复默认 ACL：\n\n{path}\n\n继续？",
            PrimaryButtonText = target ? "启用" : "解除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            UpdateEnhancedToggle();
            return;
        }

        EnhancedToggle.IsEnabled = false;
        SetFooter(target ? "正在启用增强保护（EFS 加密 + ACL）…" : "正在解除增强保护…", isError: false);

        bool ok;
        string error = string.Empty;
        try
        {
            ok = await Task.Run(() => target
                ? FolderProtectionEnhancer.Enable(path, out error)
                : FolderProtectionEnhancer.Disable(path, out error));
        }
        catch (Exception ex)
        {
            ok = false;
            error = ex.Message;
            Log.Error("切换增强保护失败", ex);
        }

        if (ok)
        {
            _store.SetEnhanced(path, target);
            _store.Save();
            SetFooter(target ? "已启用增强保护（EFS + ACL）。" : "已解除增强保护。", isError: false);
        }
        else
        {
            SetFooter("增强保护操作失败：" + error, isError: true);
            await ShowMessageAsync("操作失败", error);
        }

        UpdateEnhancedToggle();
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = title,
                Content = message,
                CloseButtonText = "关闭"
            };
            await dialog.ShowAsync();
        }
        catch
        {
            // ignore
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_pickerBusy) return;
        _pickerBusy = true;
        AddFolderButton.IsEnabled = false;
        try
        {
            // 使用原生 IFileOpenDialog，管理员权限下同样可用。
            string? selectedPath = FolderPickerDialog.PickFolder(WindowNative.GetWindowHandle(this));
            if (string.IsNullOrEmpty(selectedPath)) return;

            if (!PathRules.TryNormalize(selectedPath, out string normalized))
            {
                SetFooter("无法识别所选文件夹路径。", isError: true);
                return;
            }

            if (PathRules.IsDriveRoot(normalized))
            {
                SetFooter("不能保护整个磁盘，请选择具体文件夹。", isError: true);
                return;
            }

            if (_folders.Any(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                SetFooter("该文件夹已经在保护列表中。", isError: true);
                return;
            }

            if (AppMode.IsLite && _folders.Any(x => PathRules.IsUnder(normalized, x)))
            {
                SetFooter("Lite 版不支持子文件夹分级保护，请选择不在已保护文件夹内的目录。", isError: true);
                return;
            }

            // 允许添加已保护文件夹的子文件夹，用于“打开子目录时再次输入密码”。
            _folders.Add(normalized);
            SetFooter("已添加：" + normalized, isError: false);
        }
        catch (Exception ex)
        {
            Log.Error("选择文件夹失败", ex);
            string detail = string.IsNullOrWhiteSpace(ex.Message)
                ? $"0x{ex.HResult:X8}"
                : ex.Message;
            SetFooter("选择文件夹失败：" + detail, isError: true);
        }
        finally
        {
            _pickerBusy = false;
            AddFolderButton.IsEnabled = true;
        }
    }

    private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (GetSelectedFolderPath() is not string selected) return;

        if (_store.IsEnhanced(selected))
        {
            SetFooter("正在解除增强保护并移除…", isError: false);
            bool ok = await Task.Run(() => FolderProtectionEnhancer.Disable(selected, out _));
            if (!ok)
            {
                SetFooter("解除增强保护失败，已取消移除。", isError: true);
                return;
            }
            _store.SetEnhanced(selected, false);
        }

        _store.ClearFolderPassword(selected);
        _folders.Remove(selected);
        FolderTree.SelectedNode = null;
        UpdateFolderUi();
        SetFooter("已移除：" + selected, isError: false);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = "正在检查更新…";
        try
        {
            UpdateManifest? update = await UpdateManager.CheckAsync();
            if (update is null)
            {
                UpdateStatusText.Text = "当前已是最新版本。";
                return;
            }

            UpdateStatusText.Text = $"发现新版本 {update.Version}，正在下载…";
            UpdateProgressBar.Value = 0;
            UpdateProgressBar.IsIndeterminate = true;
            UpdateProgressBar.Visibility = Visibility.Visible;

            var progress = new Progress<DownloadProgress>(p =>
            {
                if (p.Total > 0)
                {
                    UpdateProgressBar.IsIndeterminate = false;
                    UpdateProgressBar.Value = p.Percent;
                    UpdateStatusText.Text =
                        $"正在下载 {p.Percent}% · {FormatSpeed(p.BytesPerSecond)} · " +
                        $"{FormatBytes(p.Downloaded)} / {FormatBytes(p.Total)}";
                }
                else
                {
                    UpdateProgressBar.IsIndeterminate = true;
                    UpdateStatusText.Text =
                        $"正在下载 {FormatBytes(p.Downloaded)} · {FormatSpeed(p.BytesPerSecond)}";
                }
            });

            string? path = await UpdateManager.DownloadAsync(update, progress);
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            if (path is null)
            {
                UpdateStatusText.Text = "下载更新失败，请稍后重试。";
                return;
            }

            // 启动独立更新程序：它会等待本程序退出、覆盖安装目录并自动重启。
            if (UpdateManager.LaunchUpdater(path))
            {
                UpdateStatusText.Text =
                    $"新版本 {update.Version} 已下载，程序即将退出并自动更新，完成后会自动重新启动…";
                CheckUpdateButton.Content = "正在更新";
                await Task.Delay(1200);
                if (Application.Current is App app)
                {
                    app.RequestExitForUpdate();
                }
                return;
            }

            UpdateStatusText.Text =
                $"已下载新版本 {update.Version}。未找到独立更新程序，请运行「更新 FolderGuard.cmd」完成安装。";
            CheckUpdateButton.Content = "已下载";
        }
        catch (Exception ex)
        {
            Log.Error("检查更新失败", ex);
            UpdateStatusText.Text = "检查更新失败，请检查网络。";
        }
        finally
        {
            _updateBusy = false;
            CheckUpdateButton.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateProgressBar.IsIndeterminate = false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1073741824.0:F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1048576.0:F1} MB";
        return $"{bytes / 1024.0:F0} KB";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond >= 1024 * 1024) return $"{bytesPerSecond / 1048576.0:F1} MB/s";
        if (bytesPerSecond >= 1024) return $"{bytesPerSecond / 1024.0:F0} KB/s";
        return $"{bytesPerSecond:F0} B/s";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving) return;

        string? error = null;
        string? newPassword = null;

        bool passwordChangeRequested = _setupMode ||
            !string.IsNullOrEmpty(ChangePasswordBox.Password) ||
            !string.IsNullOrEmpty(ConfirmChangePasswordBox.Password);

        if (passwordChangeRequested)
        {
            string password = _setupMode ? NewPasswordBox.Password : ChangePasswordBox.Password;
            string confirm = _setupMode ? ConfirmPasswordBox.Password : ConfirmChangePasswordBox.Password;

            error = PasswordHasher.Validate(password);
            if (error is null && !string.Equals(password, confirm, StringComparison.Ordinal))
            {
                error = "两次输入的密码不一致。";
            }
            if (error is null) newPassword = password;
        }

        // 当前选中文件夹的单独密码（可选；Lite 版不支持）。
        string? selectedFolder = GetSelectedFolderPath();
        string? folderPassword = null;
        bool clearFolderPassword = false;
        if (error is null && !AppMode.IsLite && selectedFolder is not null)
        {
            if (FolderPasswordSwitch.IsOn)
            {
                string fp = FolderPasswordBox.Password;
                string fc = FolderPasswordConfirmBox.Password;
                if (!string.IsNullOrEmpty(fp) || !string.IsNullOrEmpty(fc))
                {
                    error = PasswordHasher.Validate(fp, "单独密码");
                    if (error is null && !string.Equals(fp, fc, StringComparison.Ordinal))
                    {
                        error = "两次输入的单独密码不一致。";
                    }
                    if (error is null) folderPassword = fp;
                }
                else if (!_store.HasFolderPassword(selectedFolder))
                {
                    error = "已开启单独密码，请输入密码。";
                }
            }
            else if (_store.HasFolderPassword(selectedFolder))
            {
                clearFolderPassword = true;
            }
        }

        if (error is null && _folders.Count == 0)
        {
            error = "请至少添加一个受保护的文件夹。";
        }

        if (error is not null)
        {
            SetFooter(error, isError: true);
            return;
        }

        _saving = true;
        try
        {
            var config = _store.Config;
            config.ProtectedFolders = _folders.ToList();
            if (newPassword is not null) _store.SetPassword(newPassword);

            if (selectedFolder is not null && !AppMode.IsLite)
            {
                if (clearFolderPassword) _store.ClearFolderPassword(selectedFolder);
                else if (folderPassword is not null) _store.SetFolderPassword(selectedFolder, folderPassword);
            }

            config.AutoStart = AutoStartSwitch.IsOn;
            config.StartMinimized = StartMinimizedSwitch.IsOn;

            _store.Save();
            bool autoStartOk = AppMode.IsUwpHelper || AutoStart.SetEnabled(AutoStartSwitch.IsOn, _store.FilePath);

            ClearPasswordFields();
            if (!autoStartOk && AutoStartSwitch.IsOn)
            {
                SetFooter("设置已保存，但开机自启写入失败（可能被系统策略限制），其余设置已生效。", isError: true);
                return;
            }

            SetFooter("设置已保存，保护已生效。", isError: false);
            Saved?.Invoke();

            await Task.Delay(650);
            if (!_hidePending) HideWindow();
        }
        catch (ConfigSaveException ex)
        {
            Log.Error("保存设置失败", ex);
            SetFooter("无法写入配置文件。请通过已安装程序或快捷方式启动 FolderGuard。", isError: true);
        }
        catch (Exception ex)
        {
            Log.Error("保存设置失败", ex);
            SetFooter("保存失败，请查看日志文件。", isError: true);
        }
        finally
        {
            _saving = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _hidePending = true;
        HideWindow();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose) return;
        args.Cancel = true;
        HideWindow();
    }

    private void SetFooter(string message, bool isError)
    {
        FooterStatus.Text = message;
        FooterStatus.Foreground = new SolidColorBrush(isError
            ? Color.FromArgb(255, 255, 107, 112)
            : Color.FromArgb(255, 166, 172, 185));
    }

    private void ClearFooter()
    {
        FooterStatus.Text = _setupMode
            ? "保存前保护不会生效。"
            : "保存后立即生效。";
        FooterStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 166, 172, 185));
    }
}
