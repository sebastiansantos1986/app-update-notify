using System.Windows;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

public partial class ToastWindow : ScreenWindow
{
    public event Action? RestartNowClicked;
    public event Action? DetailsClicked;

    public ToastWindow(JobSpec job, DateTimeOffset restartAtLocal)
    {
        InitializeComponent();
        WindowStartupLocation = WindowStartupLocation.Manual;
        BrandLogo.Source = Branding.Logo;
        BrandText.Text = Branding.AppTitle;
        Heading.Text = ScreenText.ToastTitle(job);
        Body.Text = ScreenText.ToastBody(job, restartAtLocal);
        Loaded += (_, _) => PlaceBottomRight();
        SizeChanged += (_, _) => PlaceBottomRight();
    }

    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnRestartNow(object sender, RoutedEventArgs e)
    {
        if (ClickTooSoon()) return;
        RestartNowClicked?.Invoke();
        RestartButton.IsEnabled = false;
    }

    private void OnDetails(object sender, RoutedEventArgs e)
    {
        if (ClickTooSoon()) return;
        DetailsClicked?.Invoke();
        Close();
    }
}
