using System;
using System.Threading.Tasks;
using FolderGuard.Core;
using FolderGuard.Security;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace FolderGuard;

/// <summary>首次使用 / 升级后要求输入激活密钥。密钥只以哈希形式校验与保存。</summary>
public sealed partial class ActivationWindow : Window
{
    private readonly ConfigStore _store;
    private readonly TaskCompletionSource<bool> _completion = new();
    private bool _allowClose;
    private bool _busy;

    public ActivationWindow(ConfigStore store)
    {
        _store = store;
        InitializeComponent();
        Title = "激活 MEIMAO-A FolderGuard";

        ConfigureChrome();
        AppWindow.Closing += OnClosing;
        Closed += (_, _) => _completion.TrySetResult(false);
    }

    private void ConfigureChrome()
    {
        try
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();

            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.SetBorderAndTitleBar(false, false);
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
            }

            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            double scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
            AppWindow.Resize(new SizeInt32((int)(520 * scale), (int)(380 * scale)));
            DisplayArea? area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            if (area is not null)
            {
                RectInt32 work = area.WorkArea;
                SizeInt32 size = AppWindow.Size;
                AppWindow.Move(new PointInt32(
                    work.X + Math.Max(0, (work.Width - size.Width) / 2),
                    work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
            }
        }
        catch (Exception ex)
        {
            Log.Error("激活窗口样式失败", ex);
        }
    }

    public Task<bool> ShowAsync()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            Activate();
            Native.ForceForeground(hwnd);
            KeyInput.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            Log.Error("显示激活窗口失败", ex);
        }
        return _completion.Task;
    }

    private void Activate_Click(object sender, RoutedEventArgs e) => ActivateKey();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Complete(false);

    private void ActivateKey()
    {
        if (_busy) return;

        string key = KeyInput.Text;
        if (string.IsNullOrWhiteSpace(key))
        {
            ErrorText.Text = "请输入激活密钥。";
            KeyInput.Focus(FocusState.Programmatic);
            return;
        }

        string? hash = LicenseManager.TryActivate(key);
        if (hash is null)
        {
            ErrorText.Text = "激活密钥无效，请检查后重试。";
            KeyInput.Focus(FocusState.Programmatic);
            return;
        }

        _busy = true;
        try
        {
            _store.Config.LicenseHash = hash;
            _store.Save();
            LicenseState.Save(hash);
            Complete(true);
        }
        catch (Exception ex)
        {
            _busy = false;
            Log.Error("保存激活信息失败", ex);
            ErrorText.Text = "保存激活信息失败：" + ex.Message;
        }
    }

    private void Complete(bool result)
    {
        _allowClose = true;
        _completion.TrySetResult(result);
        try { Close(); } catch { /* ignore */ }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose) return;
        _allowClose = true;
        _completion.TrySetResult(false);
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Complete(false);
        }
    }

    private void KeyInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ActivateKey();
        }
    }
}
