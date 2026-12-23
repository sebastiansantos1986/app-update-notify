using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ForcepointNotify.Core.Health;

namespace ForcepointNotify.Ui.Health;

/// <summary>Rows and chips shared by the "Checking your PC" and "All done" windows (mockup screens 5 and 5b).</summary>
internal static class ProgressUi
{
    private static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    public static FrameworkElement Chip(string text, string fg, string bg) => new Border
    {
        CornerRadius = new CornerRadius(10),
        Background = Hex(bg),
        Padding = new Thickness(10, 3, 10, 3),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(12, 0, 0, 0),
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Hex(fg) },
    };

    public static FrameworkElement ResultChip(HealthItem r)
    {
        string text = HealthText.ResultChip(r);
        return r.Status switch
        {
            ItemStatus.Ok => Chip(text, "#1D5E3A", "#DDF1E4"),
            ItemStatus.Fixed => Chip(text, "#1D4F8C", "#E3ECFA"),
            ItemStatus.FixedNeedsRestart or ItemStatus.NeedsRestart => Chip(text, "#6B4A07", "#FDF1D3"),
            ItemStatus.Waiting => Chip(text, "#4A505A", "#EEF0F3"),
            _ => Chip(text, "#8A1C12", "#FBE3E0"),
        };
    }

    /// <summary>A small spinning ring (static when animations are off).</summary>
    public static FrameworkElement Spinner()
    {
        var ring = new Ellipse
        {
            Width = 18,
            Height = 18,
            Stroke = Hex("#2F6FD6"),
            StrokeThickness = 2.5,
            StrokeDashArray = new DoubleCollection { 4, 2.2 },
            StrokeDashCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Margin = new Thickness(12, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(ring, "Working");
        var rotate = new RotateTransform();
        ring.RenderTransform = rotate;
        if (SystemParameters.ClientAreaAnimation)
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        return ring;
    }

    public static FrameworkElement Header(string bg, string stroke, string title, string text, out TextBlock titleBlock, out TextBlock textBlock)
    {
        var head = new DockPanel();
        var icon = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = Hex(bg), VerticalAlignment = VerticalAlignment.Top,
            Child = new StrokeIcon { Width = 28, Height = 28, Data = (Geometry)Application.Current.FindResource("Icon.Shield"), Stroke = Hex(stroke), StrokeThickness = 1.8 },
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var stack = new StackPanel { Margin = new Thickness(16, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titleBlock = new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.Title"), TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(titleBlock);
        textBlock = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("Text.Body"), Margin = new Thickness(0, 4, 0, 0) };
        stack.Children.Add(textBlock);
        head.Children.Add(stack);
        return head;
    }

    /// <summary>One row: icon (with a check when done and OK), name, line, and a chip or spinner.</summary>
    public static FrameworkElement Row(ProgressItem item, ImageSource? icon, DateTimeOffset nowLocal)
    {
        var dp = new DockPanel { Margin = new Thickness(16, 11, 16, 11) };
        bool done = item.Step == ProgressStep.Done && item.Result is not null;
        FrameworkElement tile = done
            ? HealthWindow.IconTile(icon, item.Name, item.Result!.Status is ItemStatus.Ok or ItemStatus.Fixed, 40)
            : PlainTile(icon, item.Name);
        DockPanel.SetDock(tile, Dock.Left);
        dp.Children.Add(tile);

        FrameworkElement right = item.Step switch
        {
            ProgressStep.Done when item.Result is { } r => ResultChip(r),
            ProgressStep.Checking or ProgressStep.Installing => Spinner(),
            _ => Chip("Next", "#4A505A", "#EEF0F3"),
        };
        DockPanel.SetDock(right, Dock.Right);
        dp.Children.Add(right);

        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)Application.Current.FindResource("Brush.Text") });
        string line = done ? HealthText.ResultLine(item.Result!, nowLocal) : item.Line ?? HealthText.LineWaiting;
        text.Children.Add(new TextBlock { Text = line, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("Brush.TextSecondary") });
        if (item.Step == ProgressStep.Installing)
            text.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 5, Margin = new Thickness(0, 7, 0, 0), Foreground = Hex("#2F6FD6"), Background = Hex("#E3EAF4"), BorderThickness = new Thickness(0) });
        dp.Children.Add(text);
        return dp;
    }

    private static FrameworkElement PlainTile(ImageSource? icon, string name) => new Border
    {
        Width = 40, Height = 40, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
        BorderBrush = (Brush)Application.Current.FindResource("Brush.CardBorder"), Background = (Brush)Application.Current.FindResource("Brush.Surface"),
        VerticalAlignment = VerticalAlignment.Top,
        Child = icon is not null
            ? new Image { Source = icon, Width = 26, Height = 26, Stretch = Stretch.Uniform }
            : new TextBlock { Text = name.Length > 0 ? name[..1] : "?", FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    public static Border List(IEnumerable<ProgressItem> items, Func<ProgressItem, ImageSource?> icon, DateTimeOffset nowLocal)
    {
        var stack = new StackPanel();
        bool first = true;
        foreach (var item in items)
        {
            if (!first) stack.Children.Add(new Border { Height = 1, Background = (Brush)Application.Current.FindResource("Brush.Divider") });
            first = false;
            stack.Children.Add(Row(item, icon(item), nowLocal));
        }
        return new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = (Brush)Application.Current.FindResource("Brush.CardBorder"), Child = stack };
    }
}

/// <summary>Screen 5: "Checking your PC…" while a check started from Company Portal runs.</summary>
public sealed class ProgressWindow : HealthWindow
{
    private readonly Func<ProgressItem, ImageSource?> _icon;
    private readonly TextBlock _step;
    private readonly ProgressBar _bar;
    private readonly ContentControl _list = new();
    private readonly TextBlock _footer;

    public ProgressWindow(Func<ProgressItem, ImageSource?> icon)
    {
        _icon = icon;
        Width = 660;
        SizeToContent = SizeToContent.Height;

        var root = new DockPanel();
        var bar = TitleBar(Close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var footer = new DockPanel();
        var hide = Secondary("Hide", Close);
        DockPanel.SetDock(hide, Dock.Right);
        footer.Children.Add(hide);
        _footer = Text("", "Text.Small");
        _footer.VerticalAlignment = VerticalAlignment.Center;
        _footer.Margin = new Thickness(0, 0, 16, 0);
        _footer.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(_footer);
        var footerBorder = new Border { Background = B("Brush.Footer"), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("Brush.Divider"), Padding = new Thickness(32, 14, 32, 14), Child = footer };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var body = new StackPanel { Margin = new Thickness(32, 22, 32, 22) };
        body.Children.Add(ProgressUi.Header("#E3ECFA", "#2F6FD6", HealthText.ProgressTitle, HealthText.ProgressIntro, out _, out _));
        var stepRow = new DockPanel { Margin = new Thickness(0, 18, 0, 8) };
        _step = Text("", size: 14, color: B("Brush.Text"), bold: true);
        stepRow.Children.Add(_step);
        body.Children.Add(stepRow);
        _bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, Foreground = B("Brush.Text"), Background = (Brush)new BrushConverter().ConvertFromString("#E3EAF4")!, BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(_bar, "Overall progress");
        body.Children.Add(_bar);
        _list.Margin = new Thickness(0, 18, 0, 0);
        body.Children.Add(_list);
        root.Children.Add(body);
        Content = root;
    }

    public void Show(HealthProgress p)
    {
        var now = DateTimeOffset.Now;
        _step.Text = HealthText.ProgressStepText(p);
        _bar.Value = p.Fraction;
        _list.Content = ProgressUi.List(p.Items, _icon, now);
        _footer.Text = HealthText.ProgressFooter(p.StartedAt.ToLocalTime());
    }
}

/// <summary>Screen 5b: "All done. Your PC is compliant" (or "Check finished" when something couldn't be fixed).</summary>
public sealed class CheckDoneWindow : HealthWindow
{
    public CheckDoneWindow(HealthProgress p, Func<ProgressItem, ImageSource?> icon)
    {
        Width = 660;
        SizeToContent = SizeToContent.Height;
        bool problems = p.Items.Any(i => i.Result?.Status is ItemStatus.Failed or ItemStatus.Waiting);

        var root = new DockPanel();
        var bar = TitleBar(Close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var footer = new DockPanel();
        var close = Primary("Close", Close);
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var note = Text(HealthText.DoneFooter((p.FinishedAt ?? DateTimeOffset.UtcNow).ToLocalTime(), Branding.HelpText), "Text.Small");
        note.VerticalAlignment = VerticalAlignment.Center;
        note.Margin = new Thickness(0, 0, 16, 0);
        note.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(note);
        var footerBorder = new Border { Background = B("Brush.Footer"), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("Brush.Divider"), Padding = new Thickness(32, 14, 32, 14), Child = footer };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var body = new StackPanel { Margin = new Thickness(32, 22, 32, 22) };
        body.Children.Add(problems
            ? ProgressUi.Header("#FDF1D3", "#7A5A10", HealthText.DoneTitle(p), HealthText.DoneText(p), out _, out _)
            : ProgressUi.Header("#DDF1E4", "#1D8A4E", HealthText.DoneTitle(p), HealthText.DoneText(p), out _, out _));
        var list = ProgressUi.List(p.Items, icon, DateTimeOffset.Now);
        list.Margin = new Thickness(0, 18, 0, 0);
        body.Children.Add(list);
        root.Children.Add(body);
        Content = root;
    }
}
