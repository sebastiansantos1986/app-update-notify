using System.Diagnostics;
using ForcepointNotify.Core;

namespace ForcepointNotify.Engine;

/// <summary>Small Windows helpers: who is signed in, restarting, the job's state file.</summary>
public static class Machine
{
    /// <summary>True if someone is signed in to the PC (an Explorer shell runs in a user session).</summary>
    public static bool SomeoneSignedIn()
    {
        var shells = Process.GetProcessesByName("explorer");
        try { return shells.Any(p => p.SessionId > 0); }
        finally { foreach (var p in shells) p.Dispose(); }
    }

    /// <summary>When Windows last started (UTC), from the uptime counter.</summary>
    public static DateTimeOffset BootTime() => DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>
    /// Restarts now (planned, for an application update). The user already had the notice and countdown.
    /// <paramref name="force"/> false: apps may still ask to save (used when the user clicked Restart themselves).
    /// </summary>
    public static void Restart(string reason, bool force = true)
    {
        Log.Info($"Restarting the PC: {reason}");
        string message = reason.Length > 120 ? reason[..120] : reason;
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
            $"/r {(force ? "/f " : "")}/t 0 /d p:4:2 /c \"{message.Replace("\"", "'", StringComparison.Ordinal)}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi);
        p?.WaitForExit(30_000);
        if (p is { HasExited: true, ExitCode: not 0 }) Log.Error($"shutdown.exe returned {p.ExitCode}");
    }

    public static JobState? ReadState(JobPaths paths)
    {
        try { return File.Exists(paths.StateFile) ? JobState.FromJson(File.ReadAllText(paths.StateFile)) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes state.json atomically (write a temp file, then replace), so the screens never read half a file.</summary>
    public static void WriteState(JobPaths paths, JobState state)
    {
        state = state with { UpdatedAt = DateTimeOffset.UtcNow };
        string tmp = paths.StateFile + ".tmp";
        File.WriteAllText(tmp, state.ToJson());
        File.Move(tmp, paths.StateFile, overwrite: true);
        Log.Info($"State: {state.Phase}{(state.Detail is { } d ? $" ({d})" : "")}");
    }

    /// <summary>True (and the request is removed) if a user asked for <paramref name="name"/>.</summary>
    public static bool TakeRequest(JobPaths paths, string name)
    {
        string file = paths.Request(name);
        if (!File.Exists(file) && !Directory.Exists(file)) return false;
        try
        {
            if (Directory.Exists(file)) Directory.Delete(file); // a link or folder planted under that name: remove the entry itself
            else File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return true;
    }

    public static void ClearRequests(JobPaths paths)
    {
        foreach (var name in new[] { Requests.RestartNow, Requests.Acknowledged, Requests.CheckNow }) TakeRequest(paths, name);
    }
}
