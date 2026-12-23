using ForcepointNotify.Core;

namespace ForcepointNotify.Engine;

/// <summary>
/// "ForcepointNotify.exe agent --id &lt;id&gt;": the SYSTEM scheduled task. One instance at a time.
/// <list type="bullet">
/// <item>WaitingForRestart: restarts when the user clicks "Restart now", when the restart time comes, or when nobody
///   has been signed in for 5 minutes. Runs if_install_fails.before_restart first.</item>
/// <item>InstallAfterRestart (at startup): installs, verifies, runs after_install. Done or Failed.</item>
/// <item>Done / Failed: waits until the user has seen the result (or 7 days), then removes the tasks and the package copy.</item>
/// </list>
/// </summary>
public static class AgentCommand
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NobodySignedInGrace = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ResultShownFor = TimeSpan.FromDays(7);

    public static int Run(string id)
    {
        var paths = new JobPaths(id);
        if (!Directory.Exists(paths.JobDir)) return 0;
        Log.To(paths.LogFile);

        using var single = new Mutex(true, $@"Global\ForcepointNotify-agent-{id}", out bool first);
        if (!first) return 0;

        var load = JobLoader.LoadFile(Path.Combine(paths.PackageDir, JobLoader.FileName));
        if (!load.Ok)
        {
            Log.Error($"agent: the staged job.yaml can't be read ({string.Join(" | ", load.Errors)}); removing the tasks.");
            Tasks.Remove(paths);
            return 1;
        }
        var job = load.Job!;
        Log.Info($"agent started ({job.AppName} {job.TargetVersion})");

        while (true)
        {
            var state = Machine.ReadState(paths);
            if (state is null)
            {
                Log.Warn("agent: no state.json; nothing to do. Removing the tasks.");
                Tasks.Remove(paths);
                return 0;
            }
            switch (state.Phase)
            {
                case JobPhase.PreparingRestart:
                    // The PC restarted in the middle of the before-restart step: wait and restart again (the step is rerun).
                    Machine.WriteState(paths, state with { Phase = JobPhase.WaitingForRestart, PrepareStartedAt = null });
                    continue;
                case JobPhase.WaitingForRestart:
                    WaitThenRestart(job, paths, state);
                    continue; // only returns if the state changed without a restart
                case JobPhase.InstallAfterRestart:
                    InstallNow(job, paths, state);
                    continue;
                default:
                    WaitUntilSeenThenCleanUp(paths, state);
                    return 0;
            }
        }
    }

    private static void WaitThenRestart(JobSpec job, JobPaths paths, JobState state)
    {
        DateTimeOffset? nobodySince = null;
        DateTimeOffset lastLoop = DateTimeOffset.MinValue;
        while (true)
        {
            if (state.RestartOnly && Machine.BootTime() > state.NoticeAt)
            {
                // The user restarted the PC themselves after the notice: that finished the install.
                Machine.WriteState(paths, state with { Phase = JobPhase.Done, Detail = "the PC was restarted after the install" });
                Tasks.Start(paths.NotifyTaskName);
                return;
            }
            if (!state.RestartOnly && Detector.IsUpToDate(job.Detect, out string detail))
            {
                Machine.WriteState(paths, state with { Phase = JobPhase.Done, Detail = $"up to date without the restart: {detail}" });
                Tasks.Start(paths.NotifyTaskName);
                return;
            }
            var now = DateTimeOffset.UtcNow;
            bool someone = Machine.SomeoneSignedIn();
            if (someone) nobodySince = null;
            else nobodySince ??= now;

            // The restart time passed while this agent wasn't running (PC off or asleep). Someone is there now and
            // hasn't seen the countdown: give them the full countdown instead of restarting under their hands.
            bool justStartedOrWoke = now - lastLoop > TimeSpan.FromMinutes(1);
            lastLoop = now;
            if (now >= state.RestartAt && someone && justStartedOrWoke)
            {
                state = state with { RestartAt = now.AddMinutes(job.IfInstallFails.CountdownMinutes).AddSeconds(30) };
                Machine.WriteState(paths, state with { Detail = "restart time had passed while the PC was off or asleep: countdown restarted" });
                Tasks.Start(paths.NotifyTaskName);
            }

            string? reason = null;
            if (Machine.TakeRequest(paths, Requests.RestartNow)) reason = "the user clicked Restart now";
            else if (now >= state.RestartAt) reason = "the restart time came";
            else if (nobodySince is { } since && now - since >= NobodySignedInGrace) reason = "nobody is signed in";

            if (reason is not null)
            {
                RestartForInstall(job, paths, state, reason);
                return;
            }
            Thread.Sleep(Poll);
        }
    }

    private static void RestartForInstall(JobSpec job, JobPaths paths, JobState state, string reason)
    {
        Log.Info($"Getting ready to restart: {reason}");
        state = state with { Phase = JobPhase.PreparingRestart, PrepareStartedAt = DateTimeOffset.UtcNow, Detail = reason };
        Machine.WriteState(paths, state); // the screens switch to "Getting ready to restart" with a timer
        if (!state.RestartOnly && job.IfInstallFails.BeforeRestart is { } script)
        {
            int code = Runner.RunScript(paths, paths.PackageDir, script, "before restart");
            if (code != 0) Log.Warn($"before_restart returned {code}; restarting anyway and trying the install after the restart.");
        }
        Machine.WriteState(paths, state with { Phase = JobPhase.InstallAfterRestart, Detail = reason });
        Machine.Restart($"{job.AppName} update: finishing after the restart");

        // Windows is shutting down; this process ends with it. If it doesn't, try once more.
        Thread.Sleep(TimeSpan.FromMinutes(2));
        Log.Warn("The PC did not restart within 2 minutes; asking again.");
        Machine.Restart($"{job.AppName} update: finishing after the restart");
        Thread.Sleep(Timeout.Infinite);
    }

    private static void InstallNow(JobSpec job, JobPaths paths, JobState state)
    {
        if (state.RestartOnly)
        {
            // The install already worked before the restart; the restart finished it.
            bool done = Detector.IsUpToDate(job.Detect, out string check);
            Machine.WriteState(paths, state with { Phase = done ? JobPhase.Done : JobPhase.Failed, Detail = $"after the restart: {check}" });
            if (done) Log.Info($"Done after the restart: {check}");
            else Log.Error($"After the restart the check says: {check}");
            Tasks.Start(paths.NotifyTaskName);
            return;
        }

        Log.Info("After the restart: waiting a minute for Windows to settle, then installing.");
        Thread.Sleep(TimeSpan.FromSeconds(60));

        bool ok;
        string detail;
        if (Detector.IsUpToDate(job.Detect, out detail))
        {
            ok = true;
        }
        else
        {
            var r = Runner.RunInstaller(job, paths, paths.PackageDir, "after restart");
            Log.Info($"Install after the restart: {r.Summary}");
            ok = !r.Blocked && !r.TimedOut && job.Install.SuccessCodes.Contains(r.ExitCode) && Detector.IsUpToDate(job.Detect, out detail);
            if (!ok) detail = $"{r.Summary}; {detail}";
        }

        if (ok && job.IfInstallFails.AfterInstall is { } script)
        {
            int code = Runner.RunScript(paths, paths.PackageDir, script, "after install");
            if (code != 0) Log.Warn($"after_install returned {code}");
        }
        Machine.WriteState(paths, state with { Phase = ok ? JobPhase.Done : JobPhase.Failed, Detail = detail });
        if (ok) Log.Info($"Done: {detail}");
        else Log.Error($"The install after the restart failed: {detail}");
        Tasks.Start(paths.NotifyTaskName); // shows the result if someone is already signed in
    }

    private static void WaitUntilSeenThenCleanUp(JobPaths paths, JobState state)
    {
        var until = state.UpdatedAt + ResultShownFor;
        while (DateTimeOffset.UtcNow < until && !Machine.TakeRequest(paths, Requests.Acknowledged))
            Thread.Sleep(TimeSpan.FromSeconds(10));
        Log.Info("The result was shown (or 7 days passed); cleaning up.");
        Tasks.Remove(paths);
        CleanUpPackage(paths);
    }

    /// <summary>Removes the package copy (installer etc.). This exe runs from it, so the folder goes a few seconds after this process ends.</summary>
    private static void CleanUpPackage(JobPaths paths)
    {
        foreach (var file in Directory.GetFiles(paths.PackageDir))
            if (!file.Equals(paths.StagedExe, StringComparison.OrdinalIgnoreCase)) Runner.TryDelete(file);
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/c ping -n 6 127.0.0.1 >nul & rd /s /q \"{paths.PackageDir}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        System.Diagnostics.Process.Start(psi)?.Dispose();
        Log.Info($"Removed the package copy in {paths.PackageDir} (logs and state.json are kept)");
    }
}
