namespace ForcepointNotify.Engine;

/// <summary>
/// Where a job keeps its files on a PC:
/// <code>
/// C:\ProgramData\ForcepointNotify\&lt;id&gt;\
///     package\    copy of the Intune package (ForcepointNotify.exe, job.yaml, installer, scripts) for the after-restart install
///     logs\       updatenotify.log, installer logs, script output
///     requests\   the only folder users can write to: "restart-now", "acknowledged"
///     state.json  where the job is (read by the screens)
/// </code>
/// </summary>
public sealed class JobPaths(string jobId)
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ForcepointNotify");

    public string JobId { get; } = jobId;
    public string JobDir => Path.Combine(Root, JobId);
    public string PackageDir => Path.Combine(JobDir, "package");
    public string LogsDir => Path.Combine(JobDir, "logs");
    public string RequestsDir => Path.Combine(JobDir, "requests");
    public string StateFile => Path.Combine(JobDir, "state.json");
    public string LogFile => Path.Combine(LogsDir, "updatenotify.log");
    public string StagedExe => Path.Combine(PackageDir, "ForcepointNotify.exe");

    public string Request(string name) => Path.Combine(RequestsDir, name);

    /// <summary>Health check: its state, its log, and two folders only SYSTEM and Administrators can read.</summary>
    public string HealthStateFile => Path.Combine(JobDir, "health-state.json");
    public string HealthProgressFile => Path.Combine(JobDir, "health-progress.json");
    public string HealthLogFile => Path.Combine(LogsDir, "health.log");
    public string SecretsDir => Path.Combine(JobDir, "secrets");
    public string DownloadsDir => Path.Combine(JobDir, "downloads");

    /// <summary>Scheduled task names (shown in Task Scheduler under \ForcepointNotify\).</summary>
    public string AgentTaskName => $@"\ForcepointNotify\{JobId} agent";
    public string NotifyTaskName => $@"\ForcepointNotify\{JobId} screens";
    public string OpenAppTaskName => $@"\ForcepointNotify\{JobId} open app";

    /// <summary>Replaces {logs}, {package} and {id} in a job.yaml value.</summary>
    public string Expand(string value) =>
        value.Replace("{logs}", LogsDir, StringComparison.OrdinalIgnoreCase)
             .Replace("{package}", PackageDir, StringComparison.OrdinalIgnoreCase)
             .Replace("{id}", JobId, StringComparison.OrdinalIgnoreCase);
}
