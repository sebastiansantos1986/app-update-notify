using System.Windows;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

/// <summary>"Getting ready to restart": replaces the other screens once the restart is under way, so the user knows the
/// click worked and roughly how long is left. Can't be closed; it goes away when the PC restarts.</summary>
public partial class PreparingWindow : ScreenWindow
{
    private readonly DateTimeOffset _restartBy;

    public PreparingWindow(JobSpec job, DateTimeOffset startedAt)
    {
        InitializeComponent();
        UserCanClose = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        BrandLogo.Source = Branding.Logo;
        BrandText.Text = Branding.AppTitle;
        Heading.Text = ScreenText.PreparingTitle;
        Body.Text = ScreenText.PreparingText(job);
        _restartBy = startedAt.AddMinutes(job.Screens.PrepareMinutes);
        Tick();
        Loaded += (_, _) => PlaceBottomRight();
        SizeChanged += (_, _) => PlaceBottomRight();
    }

    /// <summary>Updates the timer; called every second.</summary>
    public void Tick()
    {
        var left = _restartBy - DateTimeOffset.Now;
        Clock.Text = left > TimeSpan.Zero ? ScreenText.Countdown(left) : "...";
        ClockLabel.Text = ScreenText.PreparingTimerLabel(left);
    }

    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }
}
