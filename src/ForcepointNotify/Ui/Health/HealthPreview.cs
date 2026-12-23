using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ForcepointNotify.Core.Health;

namespace ForcepointNotify.Ui.Health;

/// <summary>
/// "ForcepointNotify.exe health-preview [health.yaml]": shows every compliance screen with sample results for the apps in
/// health.yaml and their icons. Nothing is installed and the PC is not restarted.
/// </summary>
public sealed class HealthPreview : ScreenWindow
{
    private readonly HealthSpec _spec;
    private readonly string _dir;
    private readonly List<HealthItem> _items;

    private HealthPreview(HealthSpec spec, string dir)
    {
        _spec = spec;
        _dir = dir;
        _items = SampleItems(spec);
        Title = "Health check preview";
        ShowActivated = true;

        var panel = new StackPanel { Margin = new Thickness(28, 22, 28, 26), Width = 400 };
        panel.Children.Add(new TextBlock { Text = "Preview: IT Device Health", Style = (Style)FindResource("Text.Title"), FontSize = 18 });
        panel.Children.Add(new TextBlock
        {
            Text = "Opens each screen with sample results for the apps in health.yaml. Nothing is installed and the PC is not restarted.",
            Style = (Style)FindResource("Text.Body"),
            Margin = new Thickness(0, 6, 0, 14),
        });
        Add(panel, "1. Restart needed (compliance window)", ShowMain);
        Add(panel, "2. Reminder (corner notice)", ShowToast);
        Add(panel, $"3. {HealthText.Duration(spec.FinalWarningMinutes)} warning", () => ShowFinal(TimeSpan.FromMinutes(spec.FinalWarningMinutes)));
        Add(panel, "4. Final notice (after closing the warning)", () => ShowFinalToast(TimeSpan.FromMinutes(spec.FinalWarningMinutes - 1)));
        Add(panel, "5. Compliant after the restart", () =>
            new CompliantWindow(_items.Select(i => i with { Status = ItemStatus.Ok }).ToList(), ItemIcon).ShowFocused());
        Add(panel, "6. Check my device: while it runs", () =>
        {
            var w = new ProgressWindow(i => Branding.LoadPng(_dir, i.Icon));
            w.Show(SampleProgress(finished: false));
            w.ShowFocused();
        });
        Add(panel, "7. Check my device: finished", () => new CheckDoneWindow(SampleProgress(finished: true), i => Branding.LoadPng(_dir, i.Icon)).ShowFocused());
        var close = new Button { Content = "Close preview", Style = (Style)FindResource("Button.Primary"), Margin = new Thickness(0, 14, 0, 0) };
        close.Click += (_, _) => Application.Current.Shutdown();
        panel.Children.Add(close);
        Content = panel;
        Closed += (_, _) => Application.Current.Shutdown();
    }

    private System.Windows.Media.ImageSource? ItemIcon(HealthItem item) => Branding.LoadPng(_dir, item.Icon);

    private static List<HealthItem> SampleItems(HealthSpec spec)
    {
        var now = DateTimeOffset.UtcNow.AddMinutes(-3);
        var items = new List<HealthItem>();
        for (int n = 0; n < spec.Apps.Count; n++)
        {
            var app = spec.Apps[n];
            var item = new HealthItem { Key = app.Key, Name = app.Name, Icon = app.Icon };
            items.Add(n switch
            {
                0 => item with { Status = ItemStatus.FixedNeedsRestart, Reason = FixReason.Missing, FixedAt = now },
                1 => item with { Status = ItemStatus.FixedNeedsRestart, Reason = FixReason.NotRunning, FixedAt = now },
                _ => item with { Status = ItemStatus.Ok },
            });
        }
        if (spec.WindowsUpdates is { } wu)
            items.Add(new HealthItem { Key = HealthText.WindowsUpdateKey, Name = wu.Name, Icon = wu.Icon, Status = ItemStatus.NeedsRestart });
        return items;
    }

    private HealthProgress SampleProgress(bool finished)
    {
        var p = new HealthProgress { ShowToUser = true, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        for (int n = 0; n < _items.Count; n++)
        {
            var it = _items[n];
            var row = new ProgressItem { Key = it.Key, Name = it.Name, Icon = it.Icon };
            if (finished || n < 2)
            {
                row.Step = ProgressStep.Done;
                row.Result = it with { Status = n == 2 ? ItemStatus.Fixed : ItemStatus.Ok, Reason = n == 2 ? FixReason.Missing : FixReason.None };
            }
            else if (n == 2) { row.Step = ProgressStep.Installing; row.Line = HealthText.LineInstalling(FixReason.Missing, "25.8.840"); }
            else row.Line = HealthText.LineWaiting;
            p.Items.Add(row);
        }
        if (finished) { p.Finished = true; p.FinishedAt = DateTimeOffset.UtcNow; p.EndPhase = HealthPhase.Compliant; }
        return p;
    }

    private DateTimeOffset SampleDeadline => DateTimeOffset.Now + HealthPolicy.Grace(_spec) - TimeSpan.FromMinutes(77);

    private void Add(Panel panel, string label, Action open)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("Button.Secondary"), Margin = new Thickness(0, 0, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => open();
        panel.Children.Add(b);
    }

    private void ShowMain()
    {
        var w = new ComplianceWindow(_spec, _items, ItemIcon, SampleDeadline, UiHost.FirstName());
        w.RestartNowClicked += () => { Pretend(); w.SetRestarting(); };
        w.RemindClicked += w.CloseByCode;
        w.ShowFocused();
    }

    private void ShowToast()
    {
        var t = new ReminderToast(_items, SampleDeadline);
        t.RestartNowClicked += Pretend;
        t.DetailsClicked += () => { t.CloseByCode(); ShowMain(); };
        t.ShowFocused();
    }

    private void ShowFinal(TimeSpan length)
    {
        var end = DateTimeOffset.Now + length;
        var w = new FinalWarningWindow(_spec);
        var timer = Tick(() => w.SetTimeLeft(end - DateTimeOffset.Now));
        w.RestartNowClicked += Pretend;
        w.DismissedByUser += () => ShowFinalToast(end - DateTimeOffset.Now);
        w.Closed += (_, _) => timer.Stop();
        w.ShowFocused();
    }

    private void ShowFinalToast(TimeSpan left)
    {
        var end = DateTimeOffset.Now + left;
        var t = new FinalToast(_spec.CloseFinalToastRestarts);
        var timer = Tick(() => t.SetTimeLeft(end - DateTimeOffset.Now));
        t.RestartNowClicked += Pretend;
        t.DetailsClicked += () => { t.CloseByCode(); ShowFinal(end - DateTimeOffset.Now); };
        t.DismissedByUser += () =>
        {
            if (_spec.CloseFinalToastRestarts)
                MessageBox.Show("Preview: closing this notice restarts the PC right away in a real run.", "Health check preview", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        t.Closed += (_, _) => timer.Stop();
        t.ShowFocused();
    }

    private static DispatcherTimer Tick(Action action)
    {
        action();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => action();
        timer.Start();
        return timer;
    }

    private static void Pretend() =>
        MessageBox.Show("Preview: in a real run, the PC restarts now.", "Health check preview", MessageBoxButton.OK, MessageBoxImage.Information);

    public static int Run(string file)
    {
        var load = HealthLoader.LoadFile(file);
        if (!load.Ok)
        {
            MessageBox.Show(string.Join(Environment.NewLine, load.Errors), "health.yaml has errors", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(file))!;
        return UiHost.Run(_ =>
        {
            Branding.Apply(load.Spec!.Screens, dir);
            new HealthPreview(load.Spec!, dir).ShowFocused();
        });
    }
}
