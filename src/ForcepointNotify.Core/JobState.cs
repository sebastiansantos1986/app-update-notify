using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForcepointNotify.Core;

/// <summary>Where a job is on a PC. Saved as state.json in the job's folder (C:\ProgramData\ForcepointNotify\&lt;id&gt;).</summary>
public enum JobPhase
{
    /// <summary>The user was told; the PC restarts at <see cref="JobState.RestartAt"/> (or sooner if the user chooses).
    /// Used both when the install failed (restart, then install) and when it worked but needs a restart to finish.</summary>
    WaitingForRestart,

    /// <summary>The restart was asked for (or its time came); the before-restart step is running. The screens show
    /// "Getting ready to restart" with a timer. Next: <see cref="InstallAfterRestart"/>.</summary>
    PreparingRestart,

    /// <summary>The before-restart step ran and the restart was requested; the install runs at the next startup.</summary>
    InstallAfterRestart,

    /// <summary>Installed and verified. The user sees the "done" screen once.</summary>
    Done,

    /// <summary>The install after the restart failed. The user sees the "something went wrong" screen once.</summary>
    Failed,
}

public sealed record JobState
{
    public required string JobId { get; init; }
    public required JobPhase Phase { get; init; }

    /// <summary>When the user was first told (UTC).</summary>
    public DateTimeOffset NoticeAt { get; init; }

    /// <summary>When the PC restarts on its own (UTC).</summary>
    public DateTimeOffset RestartAt { get; init; }

    /// <summary>Version found before the update, for the screens ("You have 6.11"). Null if none was found.</summary>
    public string? FromVersion { get; init; }

    /// <summary>How many times the restart-and-retry path has run on this PC (stops after <see cref="MaxAttempts"/>).</summary>
    public int Attempts { get; init; }

    public const int MaxAttempts = 2;

    /// <summary>
    /// True when the install already worked but the installer asked for a restart (exit 3010/1641): the user is
    /// prompted and the PC restarts, but nothing is cleaned up or installed again. A restart the user does
    /// themselves also counts.
    /// </summary>
    public bool RestartOnly { get; init; }

    /// <summary>When the before-restart step started (UTC), for the "Getting ready to restart" timer.</summary>
    public DateTimeOffset? PrepareStartedAt { get; init; }

    public string? Detail { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Null when the text is not a valid state (a damaged file is treated as no state).</summary>
    public static JobState? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<JobState>(json, Options); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Files the (unelevated) screens create to ask the SYSTEM agent for something. Only these names are read.</summary>
public static class Requests
{
    /// <summary>The user clicked "Restart now".</summary>
    public const string RestartNow = "restart-now";

    /// <summary>The user closed the "done" or "failed" screen; the agent can clean up.</summary>
    public const string Acknowledged = "acknowledged";

    /// <summary>Health check: "Check my device" was clicked in Company Portal; run a check now and show its progress.</summary>
    public const string CheckNow = "check-now";
}
