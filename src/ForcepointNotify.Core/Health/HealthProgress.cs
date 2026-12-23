using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForcepointNotify.Core.Health;

public enum ProgressStep { Pending, Checking, Installing, Done }

/// <summary>One row of the "Checking your PC" window.</summary>
public sealed class ProgressItem
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Icon { get; init; }
    public ProgressStep Step { get; set; }

    /// <summary>The line under the name while it runs ("Was missing. Installing version 25.8.840…").</summary>
    public string? Line { get; set; }

    /// <summary>Set when <see cref="Step"/> is Done.</summary>
    public HealthItem? Result { get; set; }
}

/// <summary>
/// Live progress of one check, written by the SYSTEM check as health-progress.json and shown by the screens when the
/// check was started from Company Portal ("Check my device").
/// </summary>
public sealed class HealthProgress
{
    public string RunId { get; init; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>True when someone asked for this check from Company Portal: only then do users see it.</summary>
    public bool ShowToUser { get; init; }

    public bool Finished { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The phase the check ended in (Compliant, Issues, RestartPending...).</summary>
    public HealthPhase? EndPhase { get; set; }

    public List<ProgressItem> Items { get; init; } = [];

    [JsonIgnore] public int Total => Items.Count;
    [JsonIgnore] public int StepNumber => Math.Min(Total, Items.Count(i => i.Step == ProgressStep.Done) + (Finished ? 0 : 1));
    [JsonIgnore] public int FixedCount => Items.Count(i => i.Result?.Status is ItemStatus.Fixed or ItemStatus.FixedNeedsRestart);

    /// <summary>0..1 for the overall bar: done items count 1, the running one counts half.</summary>
    [JsonIgnore]
    public double Fraction => Total == 0 ? 1 : Finished ? 1 :
        (Items.Count(i => i.Step == ProgressStep.Done) + (Items.Any(i => i.Step is ProgressStep.Checking or ProgressStep.Installing) ? 0.5 : 0)) / Total;

    /// <summary>A check started more than this long ago and not finished is treated as abandoned.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(90);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static HealthProgress? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<HealthProgress>(json, Options); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// What the "Checking your PC" window shows. A healthy PC is checked in a second or two, too fast to read, so the
/// window reveals finished rows one at a time (one per screen tick) instead of all at once.
/// </summary>
public static class ProgressPacer
{
    /// <summary>
    /// A copy of <paramref name="real"/> that shows only the first <paramref name="shownDone"/> finished rows as
    /// finished; the next finished row is shown as "Checking…" and the rest as "Waiting…". Rows still running in the
    /// real check are shown as they are. Finished only once every row is shown.
    /// </summary>
    public static HealthProgress View(HealthProgress real, int shownDone)
    {
        var copy = HealthProgress.FromJson(real.ToJson()) ?? real;
        int done = 0;
        bool nextShown = false;
        foreach (var item in copy.Items)
        {
            if (item.Step == ProgressStep.Done && done < shownDone) { done++; continue; }
            if (item.Step == ProgressStep.Pending) continue;
            // Not revealed yet, or still running in the real check: one spinner at a time, the rest "Waiting…".
            if (!nextShown)
            {
                if (item.Step == ProgressStep.Done) { item.Result = null; item.Step = ProgressStep.Checking; item.Line = HealthText.LineChecking; }
                nextShown = true;
            }
            else { item.Result = null; item.Step = ProgressStep.Pending; item.Line = null; }
        }
        copy.Finished = real.Finished && copy.Items.All(i => i.Step == ProgressStep.Done);
        return copy;
    }

    /// <summary>How many rows the real check has finished.</summary>
    public static int DoneCount(HealthProgress real) => real.Items.Count(i => i.Step == ProgressStep.Done);

    /// <summary>How long the finished list stays up (all rows ticked) before "All done" replaces it.</summary>
    public static readonly TimeSpan HoldWhenFinished = TimeSpan.FromSeconds(2);
}
