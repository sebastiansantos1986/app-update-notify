using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForcepointNotify.Core.Health;

public enum HealthPhase
{
    /// <summary>Everything is installed and no restart is waiting.</summary>
    Compliant,

    /// <summary>Something could not be fixed yet (it's retried at the next check). No restart is waiting, so users see nothing.</summary>
    Issues,

    /// <summary>A restart is needed; users get the compliance window and reminders until <see cref="HealthState.Deadline"/>.</summary>
    RestartPending,

    /// <summary>The last part before the deadline: the warning that can't be postponed.</summary>
    FinalWarning,

    /// <summary>The PC is restarting now.</summary>
    Restarting,
}

public enum ItemStatus
{
    /// <summary>Installed and running; nothing was done.</summary>
    Ok,

    /// <summary>Installed or repaired during this check; nothing else needed.</summary>
    Fixed,

    /// <summary>Installed or repaired, and it finishes after a restart (the installer said so).</summary>
    FixedNeedsRestart,

    /// <summary>Nothing to install here, but a restart is waiting (Windows updates).</summary>
    NeedsRestart,

    /// <summary>Another installation is running; tried again at the next check.</summary>
    Waiting,

    /// <summary>Could not be installed; tried again at the next check.</summary>
    Failed,
}

/// <summary>Why an item was fixed.</summary>
public enum FixReason { None, Missing, Outdated, NotRunning, ServiceStarted }

public sealed record HealthItem
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Icon { get; init; }
    public ItemStatus Status { get; init; }
    public FixReason Reason { get; init; }
    public string? FromVersion { get; init; }
    public string? ToVersion { get; init; }

    /// <summary>When it was fixed (UTC), for "Installed today at 10:42 AM".</summary>
    public DateTimeOffset? FixedAt { get; init; }

    /// <summary>Short technical reason for the log and for IT (not shown to users).</summary>
    public string? Detail { get; init; }

    /// <summary>The red X on the icon: the item is (or was, until the restart) not compliant.</summary>
    [JsonIgnore]
    public bool NeedsAction => Status is not ItemStatus.Ok and not ItemStatus.Fixed;

    [JsonIgnore]
    public bool NeedsRestart => Status is ItemStatus.FixedNeedsRestart or ItemStatus.NeedsRestart;
}

/// <summary>Saved by the SYSTEM check as health-state.json in the job folder; read by the screens.</summary>
public sealed record HealthState
{
    public HealthPhase Phase { get; init; }
    public IReadOnlyList<HealthItem> Items { get; init; } = [];

    /// <summary>When this restart cycle began (UTC): the first check that found a restart was needed.</summary>
    public DateTimeOffset? RestartNeededSince { get; init; }

    /// <summary>When the PC restarts on its own (UTC).</summary>
    public DateTimeOffset? Deadline { get; init; }

    /// <summary>Set when a restart cycle ends with everything compliant; the screens show "You're all set" once per id.</summary>
    public string? CompliantNoticeId { get; init; }

    public DateTimeOffset LastCheckAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static HealthState? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<HealthState>(json, Options); }
        catch (JsonException) { return null; }
    }
}
