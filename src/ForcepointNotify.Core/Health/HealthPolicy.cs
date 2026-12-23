namespace ForcepointNotify.Core.Health;

/// <summary>Decides the phase and the restart deadline after each check. No Windows APIs, so it is unit-tested.</summary>
public static class HealthPolicy
{
    /// <param name="prev">The state saved by the previous check (null on the first run).</param>
    /// <param name="items">What this check found and did.</param>
    /// <param name="bootTime">When Windows last started (UTC). A restart since the cycle began ends that cycle.</param>
    public static HealthState Next(HealthState? prev, IReadOnlyList<HealthItem> items, DateTimeOffset now, DateTimeOffset bootTime, HealthSpec spec)
    {
        // Same restart cycle: nobody has restarted since it began.
        bool sameCycle = prev?.RestartNeededSince is { } since && since >= bootTime && prev.Deadline is not null;

        // An agent installed earlier in this cycle still needs the restart, even though it now looks installed.
        if (sameCycle)
        {
            items = items.Select(item =>
            {
                var before = prev!.Items.FirstOrDefault(p => p.Key == item.Key);
                return before is { NeedsRestart: true } && item.Status is ItemStatus.Ok or ItemStatus.Fixed ? before! : item;
            }).ToList();
        }

        bool restartNeeded = items.Any(i => i.NeedsRestart);
        if (restartNeeded)
        {
            DateTimeOffset start = sameCycle ? prev!.RestartNeededSince!.Value : now;
            DateTimeOffset deadline = sameCycle ? prev!.Deadline!.Value : now + Grace(spec);
            return new HealthState
            {
                Phase = InFinalWarning(deadline, now, spec) ? HealthPhase.FinalWarning : HealthPhase.RestartPending,
                Items = items,
                RestartNeededSince = start,
                Deadline = deadline,
                CompliantNoticeId = prev?.CompliantNoticeId,
                LastCheckAt = now,
            };
        }

        // A restart cycle just ended with nothing left to do: tell the user once.
        string? notice = prev?.Deadline is not null && items.All(i => i.Status is ItemStatus.Ok or ItemStatus.Fixed)
            ? now.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : prev?.CompliantNoticeId;
        return new HealthState
        {
            Phase = items.Any(i => i.Status is ItemStatus.Failed or ItemStatus.Waiting) ? HealthPhase.Issues : HealthPhase.Compliant,
            Items = items,
            CompliantNoticeId = notice,
            LastCheckAt = now,
        };
    }

    /// <summary>
    /// Items installed earlier in this restart cycle that still wait for the restart. The check leaves them alone until
    /// then: their service often can't run before the restart, and installing again would not help.
    /// </summary>
    public static IReadOnlyDictionary<string, HealthItem> WaitingForRestart(HealthState? prev, DateTimeOffset bootTime)
    {
        if (prev?.RestartNeededSince is not { } since || since < bootTime || prev.Deadline is null) return new Dictionary<string, HealthItem>();
        return prev.Items.Where(i => i.Status == ItemStatus.FixedNeedsRestart).ToDictionary(i => i.Key);
    }

    /// <summary>The grace period, never shorter than the final warning (so there is always a warning before a restart).</summary>
    public static TimeSpan Grace(HealthSpec spec)
    {
        var grace = TimeSpan.FromDays(spec.GraceDays);
        var final = TimeSpan.FromMinutes(spec.FinalWarningMinutes);
        return grace > final ? grace : final;
    }

    public static bool InFinalWarning(DateTimeOffset deadline, DateTimeOffset now, HealthSpec spec) =>
        now >= deadline - TimeSpan.FromMinutes(spec.FinalWarningMinutes);

    /// <summary>The phase right now, between checks: the agent moves to the final warning and the restart on time.</summary>
    public static HealthPhase PhaseAt(HealthState state, DateTimeOffset now, HealthSpec spec)
    {
        if (state.Phase is not (HealthPhase.RestartPending or HealthPhase.FinalWarning) || state.Deadline is not { } d) return state.Phase;
        if (now >= d) return HealthPhase.Restarting;
        return InFinalWarning(d, now, spec) ? HealthPhase.FinalWarning : HealthPhase.RestartPending;
    }
}
