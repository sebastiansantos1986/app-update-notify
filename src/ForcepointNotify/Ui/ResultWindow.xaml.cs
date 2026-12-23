using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

public partial class ResultWindow : ScreenWindow
{
    private readonly string? _openApp;

    public ResultWindow(JobSpec job, bool success)
    {
        InitializeComponent();
        BrandLogo.Source = Branding.Logo;
        BrandText.Text = Branding.AppTitle;
        Help.Text = success ? "Something not working? Contact the IT Service Desk." : Branding.HelpText;
        if (success)
        {
            IconCircle.Background = (Brush)FindResource("Brush.SuccessBg");
            StatusIcon.Data = (Geometry)FindResource("Icon.Check");
            StatusIcon.Stroke = (Brush)FindResource("Brush.SuccessIcon");
            Heading.Text = ScreenText.DoneTitle(job);
            Body.Text = ScreenText.DoneText(job);
            _openApp = job.Screens.OpenApp is { } app && File.Exists(app) ? app : null;
        }
        else
        {
            IconCircle.Background = (Brush)FindResource("Brush.ErrorBg");
            StatusIcon.Data = (Geometry)FindResource("Icon.Alert");
            StatusIcon.Stroke = (Brush)FindResource("Brush.ErrorIcon");
            Heading.Text = ScreenText.FailedTitle(job);
            Body.Text = ScreenText.FailedText(job);
        }
        if (_openApp is null)
        {
            OpenButton.Visibility = Visibility.Collapsed;
            CloseButton.Style = (Style)FindResource("Button.Primary");
        }
        else OpenButton.Content = $"Open {job.ShortName}";
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (_openApp is not null)
        {
            try { Process.Start(new ProcessStartInfo(_openApp) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Close();
    }
}
