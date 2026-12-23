using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace ForcepointNotify.Ui;

/// <summary>
/// Base for every screen (from PushWin's AppWindow): custom title bar, rounded corners on Windows 11,
/// no focus stealing when it pops up on its own, and clicks ignored for a moment after it appears so a
/// click meant for another app can't press "Restart now" by accident.
/// </summary>
public class ScreenWindow : Window
{
    private DateTime _shownAt = DateTime.MinValue;

    public ScreenWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        ShowActivated = false;
        ShowInTaskbar = true;
        Background = (System.Windows.Media.Brush)Application.Current.FindResource("Brush.Surface");
        BorderBrush = (System.Windows.Media.Brush)Application.Current.FindResource("Brush.WindowBorder");
        BorderThickness = new Thickness(1);
        FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("Font.Ui");
        FontSize = 14;
        Title = Branding.AppTitle;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 40,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
        });
    }

    /// <summary>False: the window can't be closed by the user (final countdown).</summary>
    public bool UserCanClose { get; set; } = true;

    private bool _forceClose;

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!UserCanClose && !_forceClose) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int pref = 2; // DWMWCP_ROUND
        if (DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref pref, sizeof(int)) == 0)
            BorderThickness = new Thickness(0); // Windows 11 draws its own border
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (!ShowActivated) _shownAt = DateTime.UtcNow;
        InvalidateMeasure();
    }

    /// <summary>True during the first second after the window popped up on its own.</summary>
    protected bool ClickTooSoon() => (DateTime.UtcNow - _shownAt).TotalMilliseconds < 1000;

    /// <summary>Shows on top without taking the keyboard (the user may be typing elsewhere).</summary>
    public void ShowQuietly(bool stayOnTop = false)
    {
        ShowActivated = false;
        Topmost = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!stayOnTop) Dispatcher.BeginInvoke(() => Topmost = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Shows and focuses (the user asked for it).</summary>
    public void ShowFocused()
    {
        ShowActivated = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>
    /// For a window the user asked for from another app (Company Portal): Windows won't let a background program take
    /// the focus, so Activate() alone leaves it flashing on the taskbar. Topmost puts it in front anyway; it then stays
    /// above other windows until it closes (it can still be moved or hidden).
    /// </summary>
    public void ShowOnTop()
    {
        ShowActivated = true;
        Topmost = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
