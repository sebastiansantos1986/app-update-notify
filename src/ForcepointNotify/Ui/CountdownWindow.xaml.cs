using System.Windows;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

public partial class CountdownWindow : ScreenWindow
{
    public event Action? RestartNowClicked;

    public CountdownWindow(JobSpec job)
    {
        InitializeComponent();
        UserCanClose = false;
        BrandLogo.Source = Branding.Logo;
        BrandText.Text = Branding.AppTitle;
        Heading.Text = ScreenText.CountdownTitle(job);
        Body.Text = ScreenText.CountdownText(job);
        Help.Text = Branding.HelpText;
    }

    public void SetTimeLeft(TimeSpan left) => Clock.Text = ScreenText.Countdown(left);

    public void SetRestarting()
    {
        RestartButton.IsEnabled = false;
        RestartButton.Content = "Restarting…";
    }

    private void OnRestartNow(object sender, RoutedEventArgs e)
    {
        if (ClickTooSoon()) return;
        RestartNowClicked?.Invoke();
    }
}
