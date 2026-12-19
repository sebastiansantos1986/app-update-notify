using UpdateNotify.Core;

namespace UpdateNotify.Engine;

/// <summary>
/// "UpdateNotify.exe install": the Intune install command, run as SYSTEM from the package folder.
/// <list type="number">
/// <item>Already up to date: exit 0.</item>
/// <item>Try the normal silent install (install.try_first). Worked: exit 0. Users see nothing.</item>
/// <item>Didn't work and if_install_fails.action is restart_and_retry: copy the package to
///   C:\ProgramData\UpdateNotify\&lt;id&gt;\package, tell the user (screens task), let the agent task restart
///   the PC at the set time and install after the restart. Exit 3010 ("restart pending").</item>
/// <item>Otherwise: exit 1603 (failed).</item>
/// </list>
/// </summary>
public static class InstallCommand
{
    public const int ExitSuccess = 0;
    public const int ExitRestartPending = 3010;
    public const int ExitFailed = 1603;

    public static int Run(string jobFile)
    {
        var load = JobLoader.LoadFile(jobFile);
        if (!load.Ok)
        {
            foreach (var e in load.Errors) Cli.Line($"job.yaml: {e}");
            WriteBootstrapLog($"job.yaml at {jobFile} has errors: {string.Join(" | ", load.Errors)}");
            return ExitFailed;
        }
        var job = load.Job!;
        var paths = new JobPaths(job.Id);
        try { SecureFolders.Prepare(paths); }
        catch (UnauthorizedAccessException)
        {
            Cli.Line("The install command must run as SYSTEM or as an administrator (Intune runs it as SYSTEM).");
            return ExitFailed;
        }
        Log.To(paths.LogFile);
        string packageSrc = Path.GetDirectoryName(Path.GetFullPath(jobFile))!;
        Log.Info($"==== install: {job.AppName} {job.TargetVersion} (job '{job.Id}') from {packageSrc} on {Environment.MachineName} ====");
        foreach (var w in load.Warnings) Log.Warn($"job.yaml: {w}");

        var state = Machine.ReadState(paths);

        if (Detector.IsUpToDate(job.Detect, out string detail))
        {
            Log.Info($"Already up to date: {detail}");
            if (state is { Phase: JobPhase.WaitingForRestart or JobPhase.InstallAfterRestart })
            {
                Machine.WriteState(paths, state with { Phase = JobPhase.Done, Detail = "already up to date" });
            }
            return ExitSuccess;
        }
        Log.Info($"Not up to date: {detail}");

        if (state is { Phase: JobPhase.WaitingForRestart or JobPhase.InstallAfterRestart })
        {
            Log.Info($"This job is already waiting ({state.Phase}); making sure its tasks are running.");
            if (!Tasks.Exists(paths.AgentTaskName) || !File.Exists(paths.StagedExe))
            {
                Stage(packageSrc, paths, job);
                Tasks.Register(paths);
            }
            Tasks.Start(paths.AgentTaskName);
            if (state.Phase == JobPhase.WaitingForRestart) Tasks.Start(paths.NotifyTaskName);
            return ExitRestartPending;
        }

        int attempts = state?.Attempts ?? 0;
        if (state is { Phase: JobPhase.Failed } && attempts >= JobState.MaxAttempts)
        {
            Log.Error($"The restart-and-retry path already failed {attempts} times on this PC; not trying again. " +
                      $"Check {paths.LogsDir}, then run: UpdateNotify.exe reset --id {job.Id}");
            return ExitFailed;
        }

        string? fromVersion = Detector.CurrentVersion(job.Detect);
        int lastCode = ExitFailed;

        if (job.Install.TryFirst)
        {
            var r = Runner.RunInstaller(job, paths, packageSrc, "install");
            Log.Info($"Normal install: {r.Summary}");
            bool success = !r.Blocked && !r.TimedOut && job.Install.SuccessCodes.Contains(r.ExitCode);
            if (success && Detector.IsUpToDate(job.Detect, out detail))
            {
                Log.Info($"Installed and verified: {detail}");
                return r.ExitCode is 3010 or 1641 ? ExitRestartPending : ExitSuccess;
            }
            if (r.ExitCode == -1 && !r.Blocked && !r.TimedOut) return ExitFailed; // missing installer or wrong hash: a package problem, not a PC problem
            if (success) Log.Warn($"The installer reported success, but the check says: {detail}");
            if (r.ExitCode > 0) lastCode = r.ExitCode;
        }

        if (job.IfInstallFails.Action != FallbackAction.RestartAndRetry)
        {
            Log.Error("The install did not work and if_install_fails.action is 'fail'.");
            return lastCode;
        }

        Log.Info("Using the restart-and-retry path: telling the user, restarting at the set time, installing after the restart.");
        Stage(packageSrc, paths, job);
        Machine.ClearRequests(paths);
        var now = DateTimeOffset.UtcNow;
        Machine.WriteState(paths, new JobState
        {
            JobId = job.Id,
            Phase = JobPhase.WaitingForRestart,
            NoticeAt = now,
            RestartAt = now.AddMinutes(job.IfInstallFails.RestartInMinutes),
            FromVersion = fromVersion,
            Attempts = attempts + 1,
            Detail = $"restart at {now.AddMinutes(job.IfInstallFails.RestartInMinutes).ToLocalTime():HH:mm}",
        });
        Tasks.Register(paths);
        Tasks.Start(paths.AgentTaskName);
        Tasks.Start(paths.NotifyTaskName);
        return ExitRestartPending;
    }

    /// <summary>Copies the package (this exe, job.yaml, installer, scripts, logo) to the job's package folder for after the restart.</summary>
    private static void Stage(string packageSrc, JobPaths paths, JobSpec job)
    {
        string src = Path.GetFullPath(packageSrc).TrimEnd('\\');
        string dst = Path.GetFullPath(paths.PackageDir).TrimEnd('\\');
        if (!src.Equals(dst, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var file in Directory.GetFiles(src))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("UpdateNotify.exe", StringComparison.OrdinalIgnoreCase)) continue; // copied below from the running exe
                File.Copy(file, Path.Combine(dst, name), overwrite: true);
            }
            File.Copy(Environment.ProcessPath!, paths.StagedExe, overwrite: true);
        }
        string staged = Path.Combine(dst, job.Install.File);
        string hash = Runner.Sha256Of(staged);
        if (!hash.Equals(job.Install.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The staged {job.Install.File} has SHA-256 {hash}, expected {job.Install.Sha256}");
        Log.Info($"Copied the package to {dst}");
    }

    /// <summary>For errors before the job's own log exists (as SYSTEM: C:\Windows\Temp\UpdateNotify-errors.log).</summary>
    private static void WriteBootstrapLog(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "UpdateNotify-errors.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
