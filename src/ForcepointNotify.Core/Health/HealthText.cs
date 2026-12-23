using System.Globalization;

namespace ForcepointNotify.Core.Health;

/// <summary>Words on the compliance screens (from the approved mockup). Times are local.</summary>
public static class HealthText
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public const string DefaultAppTitle = "IT Device Health";

    public static string MainTitle(string? firstName) =>
        firstName is { Length: > 0 } ? $"Hi {firstName}, your PC needs a restart to be compliant" : "Your PC needs a restart to be compliant";

    public static string MainIntro(IReadOnlyList<HealthItem> items)
    {
        bool apps = items.Any(i => i.Status is ItemStatus.Fixed or ItemStatus.FixedNeedsRestart);
        bool updates = items.Any(i => i.Status == ItemStatus.NeedsRestart);
        string what = (apps, updates) switch
        {
            (true, true) => "We fixed some security software and installed Windows updates.",
            (true, false) => "We fixed some security software.",
            (false, true) => "Windows updates were installed.",
            _ => "Some changes were made to your PC.",
        };
        return $"{what} A restart finishes the job.";
    }

    public static string DeadlineTitle(DateTimeOffset deadlineLocal, DateTimeOffset nowLocal) =>
        $"Restart by {When(deadlineLocal, nowLocal)} ({Left(deadlineLocal - nowLocal)} left)";

    public static string DeadlineText(int finalWarningMinutes) =>
        $"Pick a time that suits you. If you haven't restarted by then, your PC restarts automatically after a {Duration(finalWarningMinutes)} warning so you can save your work.";

    public const string RestartChip = "Restart needed";

    public const string WhyTitle = "Why is this needed?";
    public const string WhyText =
        "Every company PC must run the security software and updates that protect you and our data. Some of it only starts working after a restart.";

    public static string RemindLabel(int hours) => $"Remind me in {hours} hour{(hours == 1 ? "" : "s")}";

    public const string ToastTitle = "Your PC is not compliant yet";

    public static string ToastBody(IReadOnlyList<HealthItem> items, DateTimeOffset deadlineLocal, DateTimeOffset nowLocal)
    {
        var names = items.Where(i => i.NeedsRestart).Select(i => i.Name).ToList();
        string what = names.Count switch
        {
            0 => "We made changes",
            1 => $"We installed {names[0]}",
            _ => $"We installed {string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
        };
        return $"{what}. Restart within {Left(deadlineLocal - nowLocal)} to finish.";
    }

    public static string FinalTitle(TimeSpan left) =>
        left > TimeSpan.FromMinutes(59) ? "Your PC restarts in 1 hour" : $"Your PC restarts in {Left(left)}";

    public static string FinalText(int graceDays) =>
        $"The {(graceDays > 0 ? $"{graceDays}-day " : "")}grace period for the security updates has ended. Please save your work and close your files now. Your PC restarts automatically when the timer runs out.";

    public const string FinalTimerLabel = "minutes until restart";
    public const string FinalDragHint = "You can drag this window aside or close it, but the restart can't be postponed.";

    public const string FinalToastTitle = "Your PC restarts in";
    public const string FinalToastWarning = "If you close this notice, your PC restarts right away.";
    public const string FinalToastWarningNoRestart = "The restart can't be postponed.";
    public const string FinalToastSave = "Save your work first.";

    public const string CompliantTitle = "Your PC is compliant";
    public const string CompliantText = "Thanks for restarting. Everything is installed and up to date.";

    public static string CompliantLine(HealthItem item) => item.Key == WindowsUpdateKey ? "Up to date" : "Running";

    public const string WindowsUpdateKey = "windows-updates";

    /// <summary>The line under an item's name.</summary>
    public static string ItemLine(HealthItem item, DateTimeOffset nowLocal)
    {
        string at = item.FixedAt is { } t ? DayTime(t.ToLocalTime(), nowLocal) : "";
        string done = item.Reason switch
        {
            FixReason.Missing => $"Was missing. Installed {at}.",
            FixReason.Outdated when item.FromVersion is { } f && item.ToVersion is { } to => $"Was out of date ({f}). Updated to {to} {at}.",
            FixReason.Outdated => $"Was out of date. Updated {at}.",
            FixReason.NotRunning => $"Service wasn't running. Reinstalled {at}.",
            FixReason.ServiceStarted => $"Service wasn't running. Started it {at}.",
            _ => $"Installed {at}.",
        };
        return item.Status switch
        {
            ItemStatus.Ok => item.Key == WindowsUpdateKey ? "Up to date." : "Installed and reporting.",
            ItemStatus.Fixed or ItemStatus.FixedNeedsRestart => done,
            ItemStatus.NeedsRestart => "Security updates installed.",
            ItemStatus.Waiting => "Waiting for another installation to finish. We'll try again shortly.",
            ItemStatus.Failed => "Couldn't be installed yet. We'll try again in a few hours.",
            _ => "",
        };
    }

    // ---- "Check my device" progress (screens 5 and 5b)

    public const string ProgressTitle = "Checking your PC…";
    public const string ProgressIntro =
        "We are making sure your security software and updates are in place, and fixing anything that is missing. You can keep working.";

    public static string ProgressStepText(HealthProgress p) => $"Step {Math.Max(1, p.StepNumber)} of {p.Total}";

    public static string ProgressFooter(DateTimeOffset startedLocal) =>
        $"Started from Company Portal at {startedLocal.ToString("h:mm tt", En)}. You can hide this window; the check keeps running.";

    public const string LineChecking = "Checking…";
    public const string LineWaiting = "Waiting…";

    public static string LineInstalling(FixReason reason, string? version) => reason switch
    {
        FixReason.Outdated => $"Out of date. Updating{(version is null ? "" : $" to {version}")}…",
        FixReason.NotRunning => "Wasn't working. Reinstalling…",
        FixReason.ServiceStarted => "Service wasn't running. Starting it…",
        _ => $"Was missing. Installing{(version is null ? "" : $" version {version}")}…",
    };

    public static string DoneTitle(HealthProgress p) =>
        p.Items.Any(i => i.Result?.Status is ItemStatus.Failed or ItemStatus.Waiting) ? "Check finished" : "All done. Your PC is compliant";

    public static string DoneText(HealthProgress p)
    {
        if (p.Items.Any(i => i.Result?.Status is ItemStatus.Failed or ItemStatus.Waiting))
            return "Some items couldn't be fixed yet. We'll try again in a few hours, and IT can see the details.";
        int n = p.FixedCount;
        return n == 0 ? "Everything was already in place. No restart is needed."
                      : $"We checked everything and fixed {n} item{(n == 1 ? "" : "s")}. No restart is needed.";
    }

    public static string DoneFooter(DateTimeOffset finishedLocal, string help) => $"Checked at {finishedLocal.ToString("h:mm tt", En)}. {help}";

    /// <summary>The chip at the end of a finished row.</summary>
    public static string ResultChip(HealthItem r) => r.Status switch
    {
        ItemStatus.Ok => "OK",
        ItemStatus.Fixed => "Fixed",
        ItemStatus.FixedNeedsRestart or ItemStatus.NeedsRestart => RestartChip,
        ItemStatus.Waiting => "Waiting",
        _ => "Couldn't fix",
    };

    /// <summary>The line under a finished row.</summary>
    public static string ResultLine(HealthItem r, DateTimeOffset nowLocal) => r.Status switch
    {
        ItemStatus.Fixed or ItemStatus.FixedNeedsRestart => r.Reason switch
        {
            FixReason.Missing => "Was missing. Installed just now.",
            FixReason.Outdated when r.ToVersion is { } v => $"Updated to {v} just now.",
            FixReason.ServiceStarted => "Service wasn't running. Started it.",
            _ => "Repaired just now.",
        },
        _ => ItemLine(r, nowLocal),
    };

    /// <summary>"1-hour", "30-minute".</summary>
    public static string Duration(int minutes) =>
        minutes % 60 == 0 ? $"{minutes / 60}-hour" : $"{minutes}-minute";

    /// <summary>"Thursday, Dec 24 at 10:45 AM", or "today at 10:45 AM" / "tomorrow at ...".</summary>
    public static string When(DateTimeOffset local, DateTimeOffset nowLocal)
    {
        string time = local.ToString("h:mm tt", En);
        int days = (local.Date - nowLocal.Date).Days;
        return days switch
        {
            0 => $"today at {time}",
            1 => $"tomorrow at {time}",
            _ => $"{local.ToString("dddd, MMM d", En)} at {time}",
        };
    }

    /// <summary>"today at 10:42 AM", "yesterday at ...", "on Dec 20 at ...".</summary>
    public static string DayTime(DateTimeOffset local, DateTimeOffset nowLocal)
    {
        string time = local.ToString("h:mm tt", En);
        int days = (nowLocal.Date - local.Date).Days;
        return days switch
        {
            0 => $"today at {time}",
            1 => $"yesterday at {time}",
            _ => $"on {local.ToString("MMM d", En)} at {time}",
        };
    }

    /// <summary>"1 day 23 hours", "3 hours 5 minutes", "12 minutes", "less than a minute".</summary>
    public static string Left(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return "less than a minute";
        int totalMinutes = (int)Math.Ceiling(span.TotalMinutes);
        int d = totalMinutes / (24 * 60), h = totalMinutes / 60 % 24, m = totalMinutes % 60;
        static string P(int n, string w) => $"{n} {w}{(n == 1 ? "" : "s")}";
        if (d > 0) return h > 0 ? $"{P(d, "day")} {P(h, "hour")}" : P(d, "day");
        if (h > 0) return m > 0 ? $"{P(h, "hour")} {P(m, "minute")}" : P(h, "hour");
        return P(m, "minute");
    }

    /// <summary>"59:12" (minutes:seconds), or "1:00:00" when an hour or more.</summary>
    public static string Clock(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        int total = (int)Math.Ceiling(left.TotalSeconds);
        int h = total / 3600, m = total / 60 % 60, s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }
}
