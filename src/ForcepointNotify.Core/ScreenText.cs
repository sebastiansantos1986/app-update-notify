using System.Globalization;

namespace ForcepointNotify.Core;

/// <summary>All words shown on the screens, built from job.yaml. Pure, so it is unit-tested.</summary>
public static class ScreenText
{
    public static string Fill(string template, JobSpec job, DateTimeOffset? restartAtLocal = null) =>
        template
            .Replace("{app}", job.AppName, StringComparison.Ordinal)
            .Replace("{short}", job.ShortName, StringComparison.Ordinal)
            .Replace("{version}", job.TargetVersion, StringComparison.Ordinal)
            .Replace("{time}", restartAtLocal is { } t ? Time(t) : "", StringComparison.Ordinal);

    public static string Time(DateTimeOffset local) => local.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-US"));

    public static string ToastTitle(JobSpec job) => $"Your {job.ShortName} needs a security update";

    public static string ToastBody(JobSpec job, DateTimeOffset restartAtLocal) =>
        $"Save your work. Your PC restarts automatically at {Time(restartAtLocal)}.";

    public static string NoticeTitle(JobSpec job, string? firstName)
    {
        if (job.Screens.NoticeTitle is { } custom) return Fill(custom, job);
        return string.IsNullOrWhiteSpace(firstName)
            ? $"Your {job.ShortName} needs an update"
            : $"Hi {firstName}, your {job.ShortName} needs an update";
    }

    public static string NoticeSubtitle(JobSpec job) =>
        $"{job.AppName} has an important security update that needs one restart.";

    public static string NoticeWarning(JobSpec job, DateTimeOffset nowLocal, DateTimeOffset restartAtLocal) =>
        job.Screens.NoticeText is { } custom
            ? Fill(custom, job, restartAtLocal)
            : $"Your PC restarts automatically at {Time(restartAtLocal)}{InHowLong(nowLocal, restartAtLocal)}. Please save your work. " +
              $"Your {job.ShortName} is off for a few minutes while the PC restarts. You can restart now if it suits you better.";

    /// <summary>" (in 1 hour)", " (in 25 minutes)", or "" when the time has come.</summary>
    public static string InHowLong(DateTimeOffset now, DateTimeOffset at)
    {
        var left = at - now;
        if (left <= TimeSpan.Zero) return "";
        int minutes = (int)Math.Ceiling(left.TotalMinutes);
        if (minutes < 60) return minutes == 1 ? " (in 1 minute)" : $" (in {minutes} minutes)";
        int hours = (int)Math.Round(left.TotalHours);
        return hours == 1 ? " (in 1 hour)" : $" (in {hours} hours)";
    }

    public static string CountdownTitle(JobSpec job) => $"Your PC will restart to finish the {job.ShortName} update";

    public static string CountdownText(JobSpec job) =>
        $"Please save your work. The {job.ShortName} disconnects during the restart and is back a few minutes after you sign in.";

    /// <summary>"14:32" for 14 minutes 32 seconds; never negative.</summary>
    public static string Countdown(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        int total = (int)Math.Ceiling(left.TotalSeconds);
        return $"{total / 60}:{total % 60:00}";
    }

    public static string PreparingTitle => "Getting ready to restart";

    public static string PreparingText(JobSpec job) =>
        $"Finishing the {job.ShortName} update. Your PC restarts by itself when this is done. Please don't turn it off.";

    /// <summary>Text under the timer: how long is left, or that it is nearly done.</summary>
    public static string PreparingTimerLabel(TimeSpan left) =>
        left > TimeSpan.Zero ? "until your PC restarts (about)" : "Almost ready. Restarting shortly...";

    public static string DoneTitle(JobSpec job) => $"Your {job.ShortName} is up to date";

    public static string DoneText(JobSpec job) =>
        job.Screens.DoneText is { } custom
            ? Fill(custom, job)
            : $"{job.AppName} {job.TargetVersion} is installed. You can use it as usual. Thanks for restarting!";

    public static string FailedTitle(JobSpec job) => $"The {job.ShortName} update didn't finish";

    public static string FailedText(JobSpec job) =>
        job.Screens.FailedText is { } custom
            ? Fill(custom, job)
            : $"Something went wrong while installing {job.AppName} {job.TargetVersion}. IT has the details and will follow up. " +
              "If you can't work, contact the IT Service Desk.";
}
