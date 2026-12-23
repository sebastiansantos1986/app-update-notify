using System.Windows;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

public partial class NoticeWindow : ScreenWindow
{
    private readonly JobSpec _job;

    public event Action? RestartNowClicked;

    public NoticeWindow(JobSpec job, string? fromVersion, string? firstName)
    {
        _job = job;
        InitializeComponent();
        TitleLogo.Source = Branding.Logo;
        HeaderLogo.Source = Branding.Logo;
        TitleText.Text = Branding.AppTitle;
        Heading.Text = ScreenText.NoticeTitle(job, firstName);
        Subheading.Text = ScreenText.NoticeSubtitle(job);
        FromName.Text = fromVersion is null ? job.AppName : $"{job.ShortName} {ShortVersion(fromVersion)}";
        FromDetail.Text = "Older version";
        ToName.Text = $"{job.ShortName} {ShortVersion(job.TargetVersion)}";
        WhyText.Text = $"{job.AppName} {job.TargetVersion} fixes security issues in the version you have. " +
                       "Updating it keeps you and the company protected. " + Branding.HelpText;
    }

    /// <summary>Updates the "restarts at ... (in N minutes)" line; called every few seconds while open.</summary>
    public void SetRestartTime(DateTimeOffset nowLocal, DateTimeOffset restartAtLocal) =>
        Warning.Text = ScreenText.NoticeWarning(_job, nowLocal, restartAtLocal);

    public void SetRestarting()
    {
        RestartButton.IsEnabled = false;
        RestartButton.Content = "Restarting…";
    }

    /// <summary>6.12.1.2012 → 6.12.1 (users don't need the build number).</summary>
    private static string ShortVersion(string v) =>
        Version.TryParse(v, out var ver) && ver.Revision >= 0 && ver.Build >= 0 ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : v;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnWhy(object sender, RoutedEventArgs e) =>
        WhyText.Visibility = WhyText.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void OnRestartNow(object sender, RoutedEventArgs e)
    {
        if (ClickTooSoon()) return;
        RestartNowClicked?.Invoke();
    }
}
