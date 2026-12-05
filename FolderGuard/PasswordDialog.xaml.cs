using System;
using System.Threading.Tasks;
using FolderGuard.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace FolderGuard;

/// <summary>用于“打开设置 / 退出程序”前的密码验证小窗口。</summary>
public sealed partial class PasswordDialog : Window
{
    private readonly Func<string, bool> _verify;
    private readonly TaskCompletionSource<bool> _completion = new();
    private bool _allowClose;
    private bool _verifying;

    public PasswordDialog(string title, string prompt, Func<string, bool> verify)
    {
        _verify = verify;
        InitializeComponent();
        Title = title;
        DialogTitleText.Text = title;
        PromptText.Text = prompt;

        ConfigureChrome();

        AppWindow.Closing += OnClosing;
        Closed += (_, _) => _completion.TrySetResult(false);
    }

    private void ConfigureChrome()
    {
        try
        {
            // 亚克力背景 + 无边框小窗口。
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
            AppWindow.Resize(new SizeInt32((int)(460 * scale), (int)(330 * scale)));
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
            Log.Error("设置验证窗口样式失败", ex);
        }
    }

    public Task<bool> ShowAsync()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            Activate();
            Native.ForceForeground(hwnd);
            PasswordInput.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            Log.Error("显示验证窗口失败", ex);
        }
        return _completion.Task;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Verify();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Complete(false);

    private void Verify()
    {
        if (_verifying) return;

        string password = PasswordInput.Password;
        if (string.IsNullOrEmpty(password))
        {
            ErrorText.Text = "请输入密码。";
            PasswordInput.Focus(FocusState.Programmatic);
            return;
        }

        _verifying = true;
        bool ok = false;
        try
        {
            ok = _verify(password);
        }
        catch (Exception ex)
        {
            Log.Error("验证密码时出错", ex);
        }

        if (ok)
        {
            Complete(true);
            return;
        }

        _verifying = false;
        ErrorText.Text = "密码错误，请重试。";
        PasswordInput.Password = string.Empty;
        PasswordInput.Focus(FocusState.Programmatic);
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

    private void PasswordInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Verify();
        }
    }
}
