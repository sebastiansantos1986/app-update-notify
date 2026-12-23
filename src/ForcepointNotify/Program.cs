using System.Text.RegularExpressions;
using ForcepointNotify.Core;
using ForcepointNotify.Core.Health;
using ForcepointNotify.Engine;
using ForcepointNotify.Health;
using ForcepointNotify.Ui;
using ForcepointNotify.Ui.Health;

namespace ForcepointNotify;

/// <summary>
/// One exe for everything. Admin commands (run in PowerShell with "| Out-Host" so it waits for the output):
/// <code>
///   ForcepointNotify.exe validate [job.yaml]        check job.yaml and say what the job will do
///   ForcepointNotify.exe preview [job.yaml]         show every screen (nothing is installed or restarted)
///   ForcepointNotify.exe detect-script [job.yaml]   write the Intune detection script next to job.yaml
///   ForcepointNotify.exe hash &lt;file&gt;                 SHA-256 of a file, for install.sha256
///   ForcepointNotify.exe status [--id &lt;id&gt;]         where each job is on this PC
///   ForcepointNotify.exe reset --id &lt;id&gt;            forget a job on this PC (tasks, state, package copy)
/// </code>
/// Used by Intune and the scheduled tasks: install, agent --id, notify --id.
/// </summary>
public static partial class Program
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex IdPattern();

    [STAThread]
    public static int Main(string[] args)
    {
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
        if (command is not ("notify" or "preview" or "health-screens" or "health-preview")) Cli.Enable();
        try
        {
            return command switch
            {
                "install" => InstallCommand.Run(JobFile(args)),
                "agent" => AgentCommand.Run(Id(args)),
                "notify" => ScreensController.Run(Id(args)),
                "preview" => PreviewWindow.Run(JobFile(args)),
                "validate" => Validate(JobFile(args)),
                "detect-script" => WriteDetectScript(JobFile(args)),
                "hash" => Hash(args),
                "status" => Status(Option(args, "--id")),
                "reset" => Reset(Id(args)),
                "health-install" => HealthCommands.Install(),
                "health-agent" => HealthAgent.Run(Id(args)),
                "health-screens" => HealthScreens.Run(Id(args)),
                "health-preview" => HealthPreview.Run(HealthFile(args)),
                "health-validate" => HealthCommands.Validate(HealthFile(args)),
                "health-detect-script" => HealthCommands.DetectScript(HealthFile(args)),
                "health-status" => HealthCommands.Status(Option(args, "--id") ?? "health"),
                "version" or "--version" => Print($"ForcepointNotify {typeof(Program).Assembly.GetName().Version}"),
                _ => Help(),
            };
        }
        catch (UsageException e)
        {
            Cli.Line(e.Message);
            return 2;
        }
        catch (Exception e)
        {
            Log.Error($"{command} failed: {e}");
            return command == "install" ? InstallCommand.ExitFailed : 1;
        }
    }

    private sealed class UsageException(string message) : Exception(message);

    private static string? Option(string[] args, string name)
    {
        int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Id(string[] args)
    {
        string id = Option(args, "--id") ?? throw new UsageException("Missing --id <job id>.");
        if (!IdPattern().IsMatch(id)) throw new UsageException($"'{id}' is not a valid job id.");
        return id;
    }

    /// <summary>job.yaml: "--job &lt;path&gt;", a path as the 2nd argument, or job.yaml next to the exe (how Intune runs it).</summary>
    private static string JobFile(string[] args)
    {
        string? path = Option(args, "--job");
        if (path is null && args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)) path = args[1];
        if (path is null)
        {
            string here = Path.Combine(AppContext.BaseDirectory, JobLoader.FileName);
            string cwd = Path.Combine(Environment.CurrentDirectory, JobLoader.FileName);
            path = File.Exists(here) ? here : cwd;
        }
        if (Directory.Exists(path)) path = Path.Combine(path, JobLoader.FileName);
        return Path.GetFullPath(path);
    }

    /// <summary>health.yaml: a path as the 2nd argument, or health.yaml next to the exe or in the current folder.</summary>
    private static string HealthFile(string[] args)
    {
        string? path = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : null;
        if (path is null)
        {
            string here = Path.Combine(AppContext.BaseDirectory, HealthLoader.FileName);
            path = File.Exists(here) ? here : Path.Combine(Environment.CurrentDirectory, HealthLoader.FileName);
        }
        if (Directory.Exists(path)) path = Path.Combine(path, HealthLoader.FileName);
        return Path.GetFullPath(path);
    }

    private static int Print(string text)
    {
        Cli.Line(text);
        return 0;
    }

    private static int Validate(string jobFile)
    {
        var r = JobLoader.LoadFile(jobFile);
        Cli.Line($"Checking {jobFile}");
        foreach (var e in r.Errors) Cli.Line($"  ERROR    {e}");
        foreach (var w in r.Warnings) Cli.Line($"  WARNING  {w}");
        if (!r.Ok)
        {
            Cli.Line($"{r.Errors.Count} error(s). Fix them and run validate again.");
            return 1;
        }
        var job = r.Job!;
        string dir = Path.GetDirectoryName(jobFile)!;
        int problems = 0;

        string installer = Path.Combine(dir, job.Install.File);
        if (!File.Exists(installer)) { Cli.Line($"  ERROR    {job.Install.File} is not next to job.yaml"); problems++; }
        else
        {
            string hash = Runner.Sha256Of(installer);
            if (!hash.Equals(job.Install.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Cli.Line($"  ERROR    {job.Install.File} has SHA-256 {hash}; job.yaml says {job.Install.Sha256}");
                problems++;
            }
        }
        foreach (var script in new[] { job.IfInstallFails.BeforeRestart, job.IfInstallFails.AfterInstall })
            if (script is not null && !File.Exists(Path.Combine(dir, script))) { Cli.Line($"  ERROR    {script} is not next to job.yaml"); problems++; }
        if (job.Screens.Logo is { } logo && !File.Exists(Path.Combine(dir, logo))) { Cli.Line($"  ERROR    {logo} is not next to job.yaml"); problems++; }
        if (problems > 0) return 1;

        var f = job.IfInstallFails;
        Cli.Line("");
        Cli.Line($"OK. Job '{job.Id}': {job.AppName} {job.TargetVersion}");
        Cli.Line($"  Up to date when: {DescribeDetect(job.Detect)}");
        Cli.Line(job.Install.TryFirst
            ? $"  1. Installs {job.Install.File} silently (limit {job.Install.TimeoutMinutes} min). If that works, users see nothing."
            : "  1. Skips the normal install.");
        if (f.Action == FallbackAction.RestartAndRetry)
        {
            Cli.Line($"  2. Otherwise: tells the user, restarts the PC {f.RestartInMinutes} min later (or when they click Restart now),");
            Cli.Line($"     with a {f.CountdownMinutes}-min countdown first{(f.RemindEveryMinutes > 0 ? $" and reminders every {f.RemindEveryMinutes} min" : "")}.");
            if (f.BeforeRestart is not null) Cli.Line($"     Just before the restart it runs {f.BeforeRestart}.");
            Cli.Line($"  3. After the restart it installs again{(f.AfterInstall is not null ? $", then runs {f.AfterInstall}" : "")}, and shows 'done' (or 'didn't finish').");
        }
        else Cli.Line("  2. Otherwise: reports the failure to Intune (no restart, no screens).");
        Cli.Line("");
        Cli.Line("Next: ForcepointNotify.exe preview (check the screens), then ForcepointNotify.exe detect-script.");
        return 0;
    }

    private static string DescribeDetect(DetectSpec d)
    {
        var parts = new List<string>();
        if (d.File is not null) parts.Add($"{d.File} is version {d.MinVersion} or newer");
        if (d.MsiProductCode is not null) parts.Add($"MSI {d.MsiProductCode} is installed");
        return string.Join(" and ", parts);
    }

    private static int WriteDetectScript(string jobFile)
    {
        var r = JobLoader.LoadFile(jobFile);
        if (!r.Ok) return Validate(jobFile);
        string outFile = Path.Combine(Path.GetDirectoryName(jobFile)!, $"Detect-{r.Job!.Id}.ps1");
        File.WriteAllText(outFile, DetectScript.Build(r.Job!));
        Cli.Line($"Wrote {outFile}");
        Cli.Line("Upload it in Intune: Detection rules > Use a custom detection script. Keep it OUT of the package folder.");
        return 0;
    }

    private static int Hash(string[] args)
    {
        if (args.Length < 2 || !File.Exists(args[1])) throw new UsageException("Usage: ForcepointNotify.exe hash <file>");
        Cli.Line(Runner.Sha256Of(args[1]));
        return 0;
    }

    private static int Status(string? id)
    {
        if (!Directory.Exists(JobPaths.Root)) return Print("No ForcepointNotify jobs on this PC.");
        string[] ids = id is not null
            ? [id]
            : Directory.GetDirectories(JobPaths.Root).Select(d => Path.GetFileName(d)).Where(n => IdPattern().IsMatch(n)).ToArray();
        foreach (var jobId in ids)
        {
            var paths = new JobPaths(jobId);
            var s = Machine.ReadState(paths);
            if (s is null) { Cli.Line($"{jobId}: no state"); continue; }
            Cli.Line($"{jobId}: {s.Phase}  (restart at {s.RestartAt.ToLocalTime():yyyy-MM-dd HH:mm}, attempt {s.Attempts}, updated {s.UpdatedAt.ToLocalTime():yyyy-MM-dd HH:mm})");
            if (s.Detail is not null) Cli.Line($"    {s.Detail}");
            Cli.Line($"    log: {paths.LogFile}");
        }
        return 0;
    }

    private static int Reset(string id)
    {
        var paths = new JobPaths(id);
        Log.To(Directory.Exists(paths.LogsDir) ? paths.LogFile : null);
        Log.Info($"reset: forgetting job '{id}' on this PC");
        Tasks.Remove(paths);
        Runner.TryDelete(paths.StateFile);
        Runner.TryDelete(paths.HealthStateFile);
        Runner.TryDelete(paths.HealthProgressFile);
        Machine.ClearRequests(paths);
        foreach (var dir in new[] { paths.SecretsDir, paths.DownloadsDir })
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (IOException e) { Log.Warn($"Could not remove {dir}: {e.Message}"); }
        }
        if (Directory.Exists(paths.PackageDir))
        {
            try { Directory.Delete(paths.PackageDir, recursive: true); }
            catch (IOException e) { Log.Warn($"Could not remove {paths.PackageDir}: {e.Message}"); }
        }
        Cli.Line($"Job '{id}' was reset. Logs are kept in {paths.LogsDir}.");
        return 0;
    }

    private static int Help()
    {
        Cli.Line("""
            ForcepointNotify: install an app update through Intune, and if it needs a restart, tell the user and finish after the restart.

            Admin commands (in PowerShell add "| Out-Host"):
              ForcepointNotify.exe validate [job.yaml]        check job.yaml and explain what the job will do
              ForcepointNotify.exe preview [job.yaml]         show every screen; nothing is installed or restarted
              ForcepointNotify.exe detect-script [job.yaml]   write the Intune detection script for this job
              ForcepointNotify.exe hash <file>                SHA-256 of a file (for install.sha256)
              ForcepointNotify.exe status [--id <id>]         where each job is on this PC
              ForcepointNotify.exe reset --id <id>            forget a job on this PC (as administrator)

            Health check (health.yaml):
              ForcepointNotify.exe health-validate [health.yaml]       check it; with secrets.yaml next to it, also what each app installs
              ForcepointNotify.exe health-preview [health.yaml]        show the compliance screens; nothing is installed or restarted
              ForcepointNotify.exe health-detect-script [health.yaml]  write the Intune detection script
              ForcepointNotify.exe health-status                       what the last check found on this PC
              Intune: install "ForcepointNotify.exe health-install", uninstall "ForcepointNotify.exe reset --id health"

            Intune install command:   ForcepointNotify.exe install
            Docs: README.md and docs\JOB-YAML.md
            """);
        return 0;
    }
}
