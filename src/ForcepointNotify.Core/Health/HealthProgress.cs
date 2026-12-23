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
