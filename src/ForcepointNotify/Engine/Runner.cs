using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ForcepointNotify.Core;

namespace ForcepointNotify.Engine;

/// <summary>Result of running the installer: its exit code, and whether it was stopped because it was stuck.</summary>
public readonly record struct InstallResult(int ExitCode, bool Blocked, bool TimedOut, string Summary);

/// <summary>Runs the installer and the job's PowerShell scripts (as SYSTEM, hidden, with a time limit).</summary>
public static class Runner
{
    public static string Sha256Of(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>
    /// Runs the installer from <paramref name="packageDir"/>. Refuses a file whose SHA-256 is not the one in
    /// job.yaml. If install.blocked_when is set, watches the log and stops the installer as soon as the
    /// "stuck" text appears, instead of waiting for the time limit.
    /// </summary>
    public static InstallResult RunInstaller(JobSpec job, JobPaths paths, string packageDir, string logTag)
    {
        var spec = job.Install;
        string installer = Path.Combine(packageDir, spec.File);
        if (!File.Exists(installer)) return new InstallResult(-1, false, false, $"{spec.File} is not in the package");
        string hash = Sha256Of(installer);
        if (!hash.Equals(spec.Sha256, StringComparison.OrdinalIgnoreCase))
            return new InstallResult(-1, false, false, $"{spec.File} has SHA-256 {hash}, but job.yaml expects {spec.Sha256}: not run");

        // Old logs from an earlier attempt would trip the "blocked" check at once.
        if (spec.BlockedWhen is { } bw) foreach (var f in MatchingFiles(paths.Expand(bw.LogFiles))) TryDelete(f);

        string args = paths.Expand(spec.Args);
        var psi = installer.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
            ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/i \"{installer}\" {args}")
            : new ProcessStartInfo(installer, args);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = packageDir;
        Log.Info($"[{logTag}] Running {spec.File} {args}");

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {spec.File}");
        var deadline = DateTime.UtcNow.AddMinutes(spec.TimeoutMinutes);
        bool blocked = false;
        while (!p.WaitForExit(5000))
        {
            if (spec.BlockedWhen is { } b && LogContains(paths.Expand(b.LogFiles), b.LogText))
            {
                blocked = true;
                Log.Warn($"[{logTag}] The installer log says \"{b.LogText}\": the installer is stuck. Stopping it.");
                break;
            }
            if (DateTime.UtcNow > deadline)
            {
                Log.Warn($"[{logTag}] The installer did not finish within {spec.TimeoutMinutes} minutes. Stopping it.");
                break;
            }
        }
        if (!p.HasExited)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            foreach (var name in spec.BlockedWhen?.StopProcesses ?? [])
                StopProcesses(name, logTag);
            Thread.Sleep(10_000);
            return new InstallResult(-1, blocked, !blocked, blocked ? "stopped: the installer was stuck" : "stopped: took too long");
        }
        int code = p.ExitCode;
        bool ok = spec.SuccessCodes.Contains(code);
        return new InstallResult(code, false, false, $"exit code {code}{(ok ? " (success)" : "")}");
    }

    /// <summary>Runs a job script with Windows PowerShell 5.1 (64-bit). Returns its exit code (-1 if it could not run or took over 30 minutes).</summary>
    public static int RunScript(JobPaths paths, string packageDir, string script, string step)
    {
        string file = Path.Combine(packageDir, script);
        if (!File.Exists(file)) { Log.Error($"[{step}] {script} is not in the package"); return -1; }
        string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var psi = new ProcessStartInfo(ps, $"-ExecutionPolicy Bypass -NoProfile -NonInteractive -File \"{file}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = packageDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["FORCEPOINTNOTIFY_JOB_ID"] = paths.JobId;
        psi.Environment["FORCEPOINTNOTIFY_JOB_DIR"] = paths.JobDir;
        psi.Environment["FORCEPOINTNOTIFY_LOGS"] = paths.LogsDir;
        psi.Environment["FORCEPOINTNOTIFY_PACKAGE"] = packageDir;
        Log.Info($"[{step}] Running {script}");
        using var p = Process.Start(psi);
        if (p is null) { Log.Error($"[{step}] could not start PowerShell"); return -1; }
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } d) Log.Info($"[{step}]   {d}"); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } d) Log.Warn($"[{step}]   {d}"); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(TimeSpan.FromMinutes(30)))
        {
            Log.Error($"[{step}] {script} did not finish within 30 minutes; stopping it");
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            return -1;
        }
        p.WaitForExit();
        Log.Info($"[{step}] {script} finished with exit code {p.ExitCode}");
        return p.ExitCode;
    }

    private static void StopProcesses(string exeName, string logTag)
    {
        foreach (var proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)))
        {
            try { proc.Kill(entireProcessTree: true); Log.Info($"[{logTag}] Stopped {exeName} (PID {proc.Id})"); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally { proc.Dispose(); }
        }
    }

    /// <summary>Files matching a pattern with wildcards in the file name only, e.g. C:\x\install_*.log.</summary>
    public static IEnumerable<string> MatchingFiles(string pattern)
    {
        string? dir = Path.GetDirectoryName(pattern);
        string name = Path.GetFileName(pattern);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || name.Length == 0) return [];
        try { return Directory.GetFiles(dir, name); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool LogContains(string pattern, string text)
    {
        foreach (var file in MatchingFiles(pattern))
        {
            if (file.Contains("rollback", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // MSI logs are UTF-16 with a BOM; Burn logs are UTF-8. The reader picks from the BOM.
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                if (reader.ReadToEnd().Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return false;
    }

    public static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
