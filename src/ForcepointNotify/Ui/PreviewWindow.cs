using System.Windows;
using System.Windows.Controls;
using ForcepointNotify.Core;

namespace ForcepointNotify.Ui;

/// <summary>
/// "ForcepointNotify.exe preview job.yaml": shows every screen with this job's words and branding, on the admin's own
/// PC, without installing or restarting anything. Use it to check the text before uploading the package.
/// </summary>
public sealed class PreviewWindow : ScreenWindow
{
    private readonly JobSpec _job;

    public PreviewWindow(JobSpec job)
    {
        _job = job;
        Title = "ForcepointNotify preview";
        ShowActivated = true;

        var panel = new StackPanel { Margin = new Thickness(28, 22, 28, 26), Width = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Preview: {job.AppName} {job.TargetVersion}",
            Style = (Style)FindResource("Text.Title"),
            FontSize = 18,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Opens each screen with this job's text and branding. Nothing is installed and the PC is not restarted.",
            Style = (Style)FindResource("Text.Body"),
            Margin = new Thickness(0, 6, 0, 14),
        });
        Add(panel, "1. First notice (toast)", ShowToast);
        Add(panel, "2. Update needed", ShowNotice);
        Add(panel, "3. Restart countdown", ShowCountdown);
        Add(panel, "4. Getting ready to restart (after Restart now)", () =>
        {
            var w = new PreparingWindow(_job, DateTimeOffset.Now) { UserCanClose = true };
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => w.Tick();
            timer.Start();
            w.Closed += (_, _) => timer.Stop();
            w.MouseDoubleClick += (_, _) => w.Close(); // the real one can't be closed; double-click closes the preview
            w.ShowFocused();
        });
        Add(panel, "5. Done", () => new ResultWindow(_job, success: true).ShowFocused());
        Add(panel, "6. Didn't finish", () => new ResultWindow(_job, success: false).ShowFocused());
        var close = new Button { Content = "Close preview", Style = (Style)FindResource("Button.Primary"), Margin = new Thickness(0, 14, 0, 0) };
        close.Click += (_, _) => Application.Current.Shutdown();
        panel.Children.Add(close);
        Content = panel;
        Closed += (_, _) => Application.Current.Shutdown();
    }

    private void Add(Panel panel, string label, Action open)
    {
        var b = new Button
        {
            Content = label,
            Style = (Style)FindResource("Button.Secondary"),
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        b.Click += (_, _) => open();
        panel.Children.Add(b);
    }

    private static DateTimeOffset SampleRestart => DateTimeOffset.Now.AddMinutes(60);

    private void ShowToast()
    {
        var t = new ToastWindow(_job, SampleRestart);
        t.RestartNowClicked += Pretend;
        t.DetailsClicked += ShowNotice;
        t.ShowFocused();
    }

    private void ShowNotice()
    {
        var n = new NoticeWindow(_job, "6.11.0.1234", UiHost.FirstName());
        n.SetRestartTime(DateTimeOffset.Now, SampleRestart);
        n.RestartNowClicked += Pretend;
        n.ShowFocused();
    }

    private void ShowCountdown()
    {
        var c = new CountdownWindow(_job) { UserCanClose = true };
        var end = DateTimeOffset.Now.AddMinutes(_job.IfInstallFails.CountdownMinutes);
        c.SetTimeLeft(end - DateTimeOffset.Now);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => c.SetTimeLeft(end - DateTimeOffset.Now);
        timer.Start();
        c.Closed += (_, _) => timer.Stop();
        c.RestartNowClicked += () => { Pretend(); c.Close(); }; // the real countdown can't be closed
        c.ShowFocused();
    }

    private static void Pretend() =>
        MessageBox.Show("Preview: in a real run, the PC restarts now and the update installs after the restart.",
            "ForcepointNotify preview", MessageBoxButton.OK, MessageBoxImage.Information);

    /// <summary>Entry point for "preview".</summary>
    public static int Run(string jobFile)
    {
        var load = JobLoader.LoadFile(jobFile);
        if (!load.Ok)
        {
            MessageBox.Show(string.Join(Environment.NewLine, load.Errors), "job.yaml has errors", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(jobFile))!;
        return UiHost.Run(_ =>
        {
            Branding.Apply(load.Job!, dir);
            new PreviewWindow(load.Job!).ShowFocused();
        });
    }
}
