using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using ForcepointNotify.Core.Health;

namespace ForcepointNotify.Ui.Health;

/// <summary>
/// Base for the compliance screens (from the approved mockup): users can drag them anywhere by any empty spot, and the
/// code can tell a close by the user (X, Alt+F4) from a close by the screens controller.
/// </summary>
public class HealthWindow : ScreenWindow
{
    public event Action? DismissedByUser;
    private bool _closingByCode;

    protected HealthWindow()
    {
        Closed += (_, _) => { if (!_closingByCode) DismissedByUser?.Invoke(); };
    }

    /// <summary>Closes without raising <see cref="DismissedByUser"/>.</summary>
    public void CloseByCode()
    {
        _closingByCode = true;
        ForceClose();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled || e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    protected static Brush B(string key) => (Brush)Application.Current.FindResource(key);
    protected static Style S(string key) => (Style)Application.Current.FindResource(key);

    protected static TextBlock Text(string text, string style = "Text.Body", double? size = null, Brush? color = null, bool bold = false)
    {
        var t = new TextBlock { Text = text, Style = S(style) };
        if (size is { } s) t.FontSize = s;
        if (color is not null) t.Foreground = color;
        if (bold) t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    protected static Button Primary(string text, Action click) => MakeButton(text, "Button.Primary", click);
    protected static Button Secondary(string text, Action click) => MakeButton(text, "Button.Secondary", click);

    private static Button MakeButton(string text, string style, Action click)
    {
        var b = new Button { Content = text, Style = S(style) };
        b.Click += (_, _) => click();
        return b;
    }

    protected Button CloseX(Action onClose)
    {
        var x = new Button { Style = S("Button.Chrome"), Content = "\uE8BB", ToolTip = "Close", Width = 36, Height = 30 };
        AutomationProperties.SetName(x, "Close");
        WindowChrome.SetIsHitTestVisibleInChrome(x, true);
        x.Click += (_, _) => onClose();
        return x;
    }

    /// <summary>Logo, "IT Device Health" and the close button, as in the mockup.</summary>
    protected FrameworkElement TitleBar(Action onClose)
    {
        var dp = new DockPanel { LastChildFill = false };
        var logo = new Image { Source = Branding.Logo, Width = 16, Height = 20, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(logo, Dock.Left);
        dp.Children.Add(logo);
        var title = new TextBlock { Text = Branding.AppTitle, Margin = new Thickness(10, 0, 0, 0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = B("Brush.Text") };
        DockPanel.SetDock(title, Dock.Left);
        dp.Children.Add(title);
        var x = CloseX(onClose);
        DockPanel.SetDock(x, Dock.Right);
        dp.Children.Add(x);
        return new Border { Height = 44, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("Brush.Divider"), Padding = new Thickness(18, 0, 8, 0), Child = dp };
    }

    /// <summary>The app's icon on a rounded tile, with a red X (needs action) or green check (OK) in the corner.</summary>
    public static FrameworkElement IconTile(ImageSource? icon, string name, bool ok, double size = 44)
    {
        var grid = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        var tile = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = B("Brush.CardBorder"),
            Background = B("Brush.Surface"),
            Child = icon is not null
                ? new Image { Source = icon, Width = size * 0.6, Height = size * 0.6, Stretch = Stretch.Uniform }
                : new TextBlock { Text = name.Length > 0 ? name[..1] : "?", FontSize = size * 0.42, FontWeight = FontWeights.SemiBold, Foreground = B("Brush.TextSecondary"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        grid.Children.Add(tile);

        var badge = new Grid { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -6, -6) };
        badge.Children.Add(new Ellipse { Fill = B(ok ? "Brush.SuccessIcon" : "Brush.ErrorIcon"), Stroke = B("Brush.Surface"), StrokeThickness = 2 });
        badge.Children.Add(new StrokeIcon
        {
            Width = 10,
            Height = 10,
            StrokeThickness = 3.4,
            Stroke = Brushes.White,
            Data = (Geometry)Application.Current.FindResource(ok ? "Icon.Check" : "Icon.Cross"),
        });
        AutomationProperties.SetName(badge, ok ? "Compliant" : "Needs action");
        grid.Children.Add(badge);
        return grid;
    }

    /// <summary>One row: icon tile, name, what happened, and a "Restart needed" chip.</summary>
    public static FrameworkElement ItemRow(HealthItem item, ImageSource? icon, DateTimeOffset nowLocal, bool compliantView)
    {
        var dp = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };
        var tile = IconTile(icon, item.Name, compliantView || !item.NeedsAction);
        DockPanel.SetDock(tile, Dock.Left);
        dp.Children.Add(tile);
        if (!compliantView && item.NeedsRestart)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = B("Brush.WarningBg"),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                Child = new TextBlock { Text = HealthText.RestartChip, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = B("Brush.WarningText") },
            };
            DockPanel.SetDock(chip, Dock.Right);
            dp.Children.Add(chip);
        }
        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Text(item.Name, size: 15, color: B("Brush.Text"), bold: true));
        var line = Text(compliantView ? HealthText.CompliantLine(item) : HealthText.ItemLine(item, nowLocal), size: 13);
        line.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(line);
        dp.Children.Add(text);
        return dp;
    }

    /// <summary>The rows in one bordered list with dividers.</summary>
    public static FrameworkElement ItemList(IEnumerable<HealthItem> items, Func<HealthItem, ImageSource?> icon, DateTimeOffset nowLocal, bool compliantView)
    {
        var stack = new StackPanel();
        bool first = true;
        foreach (var item in items)
        {
            if (!first) stack.Children.Add(new Border { Height = 1, Background = B("Brush.Divider"), Margin = new Thickness(16, 0, 16, 0) });
            first = false;
            stack.Children.Add(ItemRow(item, icon(item), nowLocal, compliantView));
        }
        return new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = B("Brush.CardBorder"), Child = stack };
    }

    protected static void PlaceBottomRight(Window w)
    {
        var area = SystemParameters.WorkArea;
        w.Left = area.Right - w.ActualWidth - 16;
        w.Top = area.Bottom - w.ActualHeight - 16;
    }
}

/// <summary>"Hi Alex, your PC needs a restart to be compliant": the list, the deadline, Remind me / Restart now.</summary>
public sealed class ComplianceWindow : HealthWindow
{
    public event Action? RestartNowClicked;
    public event Action? RemindClicked;

    private readonly TextBlock _deadlineTitle;
    private readonly Button _restart;
    private readonly Button _remind;
    private readonly DateTimeOffset _deadline;

    public ComplianceWindow(HealthSpec spec, IReadOnlyList<HealthItem> items, Func<HealthItem, ImageSource?> icon, DateTimeOffset deadline, string? firstName)
    {
        _deadline = deadline;
        Width = 720;
        SizeToContent = SizeToContent.Height;
        var now = DateTimeOffset.Now;

        var root = new DockPanel();
        var bar = TitleBar(Close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        // Footer: Why is this needed? | Remind me in 4 hours | Restart now
        var why = new TextBlock { Text = HealthText.WhyText, Style = S("Text.Body"), Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
        var footer = new DockPanel { LastChildFill = false };
        var whyLink = new Button { Content = HealthText.WhyTitle, Style = S("Button.Link"), VerticalAlignment = VerticalAlignment.Center };
        whyLink.Click += (_, _) => why.Visibility = why.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(whyLink, Dock.Left);
        footer.Children.Add(whyLink);
        _restart = Primary("Restart now", () => { if (!ClickTooSoon()) RestartNowClicked?.Invoke(); });
        DockPanel.SetDock(_restart, Dock.Right);
        footer.Children.Add(_restart);
        _remind = Secondary(HealthText.RemindLabel(spec.RemindEveryHours), () => { if (!ClickTooSoon()) RemindClicked?.Invoke(); });
        _remind.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(_remind, Dock.Right);
        footer.Children.Add(_remind);
        var footerBorder = new Border { Background = B("Brush.Footer"), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("Brush.Divider"), Padding = new Thickness(32, 16, 32, 16), Child = footer };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var body = new StackPanel { Margin = new Thickness(32, 24, 32, 22) };
        body.Children.Add(Text(HealthText.MainTitle(firstName), "Text.Title"));
        var intro = Text(HealthText.MainIntro(items), size: 15);
        intro.Margin = new Thickness(0, 6, 0, 18);
        body.Children.Add(intro);
        body.Children.Add(ItemList(items, icon, now, compliantView: false));

        _deadlineTitle = Text("", color: B("Brush.WarningText"), bold: true);
        var bannerText = new StackPanel();
        bannerText.Children.Add(_deadlineTitle);
        var sub = Text(HealthText.DeadlineText(spec.FinalWarningMinutes), size: 13, color: B("Brush.WarningText"));
        sub.Margin = new Thickness(0, 3, 0, 0);
        bannerText.Children.Add(sub);
        var bannerDock = new DockPanel();
        var clock = new StrokeIcon { Width = 20, Height = 20, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top, Data = (Geometry)FindResource("Icon.Clock"), Stroke = B("Brush.WarningText") };
        DockPanel.SetDock(clock, Dock.Left);
        bannerDock.Children.Add(clock);
        bannerDock.Children.Add(bannerText);
        body.Children.Add(new Border { Margin = new Thickness(0, 18, 0, 0), CornerRadius = new CornerRadius(8), Background = B("Brush.WarningBg"), Padding = new Thickness(18, 14, 18, 14), Child = bannerDock });
        body.Children.Add(why);
        root.Children.Add(body);

        Content = root;
        SetTime(now);
    }

    public void SetTime(DateTimeOffset nowLocal) => _deadlineTitle.Text = HealthText.DeadlineTitle(_deadline.ToLocalTime(), nowLocal);

    public void SetRestarting()
    {
        _restart.IsEnabled = false;
        _remind.IsEnabled = false;
        _restart.Content = "Restarting…";
    }
}

/// <summary>Corner reminder: "Your PC is not compliant yet".</summary>
public sealed class ReminderToast : HealthWindow
{
    public event Action? RestartNowClicked;
    public event Action? DetailsClicked;

    private readonly TextBlock _body;
    private readonly IReadOnlyList<HealthItem> _items;
    private readonly DateTimeOffset _deadline;
    private readonly Button _restart;

    public ReminderToast(IReadOnlyList<HealthItem> items, DateTimeOffset deadline)
    {
        _items = items;
        _deadline = deadline;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var panel = new StackPanel { Margin = new Thickness(16, 10, 10, 16) };
        var top = new DockPanel { LastChildFill = false };
        var logo = new Image { Source = Branding.Logo, Width = 14, Height = 18, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(logo, Dock.Left);
        top.Children.Add(logo);
        var brand = Text(Branding.AppTitle, "Text.Small");
        brand.Margin = new Thickness(8, 0, 0, 0);
        brand.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(brand, Dock.Left);
        top.Children.Add(brand);
        var x = CloseX(Close);
        DockPanel.SetDock(x, Dock.Right);
        top.Children.Add(x);
        panel.Children.Add(top);

        var heading = Text(HealthText.ToastTitle, size: 15, color: B("Brush.Text"), bold: true);
        heading.Margin = new Thickness(0, 6, 6, 0);
        panel.Children.Add(heading);
        _body = Text("", size: 13);
        _body.Margin = new Thickness(0, 6, 6, 0);
        panel.Children.Add(_body);

        var buttons = new Grid { Margin = new Thickness(0, 12, 6, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        _restart = Primary("Restart now", () => { if (!ClickTooSoon()) RestartNowClicked?.Invoke(); });
        _restart.MinHeight = 36;
        _restart.Padding = new Thickness(8, 0, 8, 0);
        var details = Secondary("Details", () => { if (!ClickTooSoon()) DetailsClicked?.Invoke(); });
        details.MinHeight = 36;
        details.Padding = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(details, 2);
        buttons.Children.Add(_restart);
        buttons.Children.Add(details);
        panel.Children.Add(buttons);
        Content = panel;

        SetTime(DateTimeOffset.Now);
        Loaded += (_, _) => PlaceBottomRight(this);
    }

    public void SetTime(DateTimeOffset nowLocal) => _body.Text = HealthText.ToastBody(_items, _deadline.ToLocalTime(), nowLocal);

    public void SetRestarting()
    {
        _restart.IsEnabled = false;
        _restart.Content = "Restarting…";
    }
}

/// <summary>The 1-hour warning: stays on top, can be dragged aside or closed, can't postpone.</summary>
public sealed class FinalWarningWindow : HealthWindow
{
    public event Action? RestartNowClicked;

    private readonly TextBlock _title;
    private readonly TextBlock _timer;
    private readonly Button _restart;

    public FinalWarningWindow(HealthSpec spec)
    {
        Width = 620;
        SizeToContent = SizeToContent.Height;

        var root = new DockPanel();
        var bar = TitleBar(Close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var hint = Text($"{HealthText.FinalDragHint} {Branding.HelpText}", "Text.Small");
        hint.Margin = new Thickness(0, 0, 18, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        var footer = new DockPanel();
        _restart = Primary("Restart now", () => { if (!ClickTooSoon()) RestartNowClicked?.Invoke(); });
        DockPanel.SetDock(_restart, Dock.Right);
        footer.Children.Add(_restart);
        footer.Children.Add(hint);
        var footerBorder = new Border { Background = B("Brush.Footer"), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("Brush.Divider"), Padding = new Thickness(32, 16, 32, 16), Child = footer };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var body = new StackPanel { Margin = new Thickness(32, 24, 32, 24) };
        var head = new DockPanel();
        var icon = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = B("Brush.ErrorBg"), VerticalAlignment = VerticalAlignment.Top,
            Child = new StrokeIcon { Width = 26, Height = 26, Data = (Geometry)FindResource("Icon.Restart"), Stroke = B("Brush.ErrorIcon") },
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var headText = new StackPanel { Margin = new Thickness(18, 2, 0, 0) };
        _title = Text("", "Text.Title");
        headText.Children.Add(_title);
        var text = Text(HealthText.FinalText(spec.GraceDays));
        text.Margin = new Thickness(0, 6, 0, 0);
        headText.Children.Add(text);
        head.Children.Add(headText);
        body.Children.Add(head);

        var timerBox = new StackPanel { Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        _timer = new TextBlock { FontSize = 48, FontWeight = FontWeights.Bold, Foreground = B("Brush.Text"), HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
        timerBox.Children.Add(_timer);
        var label = Text(HealthText.FinalTimerLabel, "Text.Small");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        timerBox.Children.Add(label);
        body.Children.Add(timerBox);
        root.Children.Add(body);
        Content = root;
    }

    public void SetTimeLeft(TimeSpan left)
    {
        _title.Text = HealthText.FinalTitle(left);
        _timer.Text = HealthText.Clock(left);
        AutomationProperties.SetName(_timer, $"{HealthText.Left(left)} until restart");
    }

    public void SetRestarting()
    {
        _restart.IsEnabled = false;
        _restart.Content = "Restarting…";
    }
}

/// <summary>After the 1-hour warning is closed: a corner notice with the same timer. Closing it restarts the PC (if set).</summary>
public sealed class FinalToast : HealthWindow
{
    public event Action? RestartNowClicked;
    public event Action? DetailsClicked;

    private readonly TextBlock _timer;
    private readonly Button _restart;

    public FinalToast(bool closeRestarts)
    {
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var panel = new StackPanel { Margin = new Thickness(16, 10, 10, 16) };
        var top = new DockPanel { LastChildFill = false };
        var logo = new Image { Source = Branding.Logo, Width = 14, Height = 18, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(logo, Dock.Left);
        top.Children.Add(logo);
        var brand = Text(Branding.AppTitle, "Text.Small");
        brand.Margin = new Thickness(8, 0, 0, 0);
        brand.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(brand, Dock.Left);
        top.Children.Add(brand);
        var x = CloseX(Close);
        x.ToolTip = closeRestarts ? "Close and restart now" : "Close";
        DockPanel.SetDock(x, Dock.Right);
        top.Children.Add(x);
        panel.Children.Add(top);

        var row = new DockPanel { Margin = new Thickness(0, 6, 6, 0) };
        _timer = new TextBlock { FontSize = 34, FontWeight = FontWeights.Bold, Foreground = B("Brush.Text"), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_timer, Dock.Right);
        row.Children.Add(_timer);
        row.Children.Add(new TextBlock { Text = HealthText.FinalToastTitle, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = B("Brush.Text"), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(row);

        var warn = Text(closeRestarts ? HealthText.FinalToastWarning : HealthText.FinalToastWarningNoRestart, size: 13,
            color: B(closeRestarts ? "Brush.ErrorIcon" : "Brush.TextSecondary"), bold: closeRestarts);
        warn.Margin = new Thickness(0, 6, 6, 0);
        panel.Children.Add(warn);
        var save = Text(HealthText.FinalToastSave, size: 13);
        save.Margin = new Thickness(0, 2, 6, 0);
        panel.Children.Add(save);

        var buttons = new Grid { Margin = new Thickness(0, 12, 6, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        _restart = Primary("Restart now", () => { if (!ClickTooSoon()) RestartNowClicked?.Invoke(); });
        _restart.MinHeight = 36;
        _restart.Padding = new Thickness(8, 0, 8, 0);
        var details = Secondary("Show details", () => { if (!ClickTooSoon()) DetailsClicked?.Invoke(); });
        details.MinHeight = 36;
        details.Padding = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(details, 2);
        buttons.Children.Add(_restart);
        buttons.Children.Add(details);
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => PlaceBottomRight(this);
    }

    public void SetTimeLeft(TimeSpan left)
    {
        _timer.Text = HealthText.Clock(left);
        AutomationProperties.SetName(_timer, $"{HealthText.Left(left)} until restart");
    }

    public void SetRestarting()
    {
        _restart.IsEnabled = false;
        _restart.Content = "Restarting…";
    }
}

/// <summary>"Your PC is compliant": shown once after the restart that finished the job.</summary>
public sealed class CompliantWindow : HealthWindow
{
    public CompliantWindow(IReadOnlyList<HealthItem> items, Func<HealthItem, ImageSource?> icon)
    {
        Width = 640;
        SizeToContent = SizeToContent.Height;

        var root = new DockPanel();
        var bar = TitleBar(Close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var footer = new DockPanel { LastChildFill = false };
        var close = Primary("Close", Close);
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var footerBorder = new Border { Background = B("Brush.Footer"), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("Brush.Divider"), Padding = new Thickness(32, 16, 32, 16), Child = footer };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var body = new StackPanel { Margin = new Thickness(32, 24, 32, 24) };
        var head = new DockPanel();
        var icon0 = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = B("Brush.SuccessBg"), VerticalAlignment = VerticalAlignment.Top,
            Child = new StrokeIcon { Width = 26, Height = 26, Data = (Geometry)FindResource("Icon.Check"), Stroke = B("Brush.SuccessIcon"), StrokeThickness = 2.5 },
        };
        DockPanel.SetDock(icon0, Dock.Left);
        head.Children.Add(icon0);
        var headText = new StackPanel { Margin = new Thickness(18, 4, 0, 0) };
        headText.Children.Add(Text(HealthText.CompliantTitle, "Text.Title"));
        var t = Text(HealthText.CompliantText);
        t.Margin = new Thickness(0, 6, 0, 0);
        headText.Children.Add(t);
        head.Children.Add(headText);
        body.Children.Add(head);
        var list = ItemList(items, icon, DateTimeOffset.Now, compliantView: true);
        ((FrameworkElement)list).Margin = new Thickness(0, 20, 0, 0);
        body.Children.Add(list);
        root.Children.Add(body);
        Content = root;
    }
}
