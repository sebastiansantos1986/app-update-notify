using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ForcepointNotify.Core;
using ForcepointNotify.Core.Health;
using ForcepointNotify.Engine;

namespace ForcepointNotify.Health;

/// <summary>
/// "ForcepointNotify.exe health-agent --id health": runs as SYSTEM at startup and every few hours. Checks each agent,
/// installs what is missing or out of date from blob storage, and decides whether a restart is needed. While a
/// restart is pending it keeps running: it moves to the final warning on time, restarts the PC at the deadline (or when
/// the user asks), and checks again every few hours. Uploads its log after each check.
/// </summary>
public sealed partial class HealthAgent
{
    private readonly HealthSpec _spec;
    private readonly JobPaths _paths;
    private readonly IReadOnlyDictionary<string, string> _secrets;
    private readonly string? _sas;

    [GeneratedRegex("^[A-Za-z0-9-]{8,80}$")]
    private static partial Regex CidPattern();

    [GeneratedRegex(@"^[A-Za-z0-9 ._()+-]{1,120}$")]
    private static partial Regex SafeFileName();

    private HealthAgent(HealthSpec spec, JobPaths paths, IReadOnlyDictionary<string, string> secrets)
    {
        _spec = spec;
        _paths = paths;
        _secrets = secrets;
        try
        {
            string sas = HealthLoader.NormalizeSas(HealthLoader.ExpandSecrets(spec.Blob.Sas, secrets));
            if (HealthLoader.SasProblem(sas) is { } bad) Log.Error($"Blob key in {HealthLoader.SecretsFileName}: {bad}. Nothing can be downloaded.");
            else _sas = sas;
        }
        catch (KeyNotFoundException e) { Log.Error($"Blob key: {e.Message}. Nothing can be downloaded."); }
    }

    public static int Run(string id)
    {
        var paths = new JobPaths(id);
        Log.To(paths.HealthLogFile);
        using var single = new Mutex(true, $@"Global\ForcepointNotify-health-agent-{id}", out bool first);
        if (!first) { Log.Info("A health check is already running."); return 0; }

        long logStart = LogLength(paths);
        var load = HealthLoader.LoadFile(Path.Combine(paths.PackageDir, HealthLoader.FileName));
        if (!load.Ok) { Log.Error($"health.yaml has errors: {string.Join("; ", load.Errors)}"); return 1; }
        var agent = new HealthAgent(load.Spec!, paths, LoadSecrets(paths));
        return agent.Loop(logStart);
    }

    internal static IReadOnlyDictionary<string, string> LoadSecrets(JobPaths paths)
    {
        string file = Path.Combine(paths.SecretsDir, HealthLoader.SecretsFileName);
        try { return File.Exists(file) ? HealthLoader.ParseSecrets(File.ReadAllText(file)) : new Dictionary<string, string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Core.Yaml.YamlException)
        {
            Log.Error($"{HealthLoader.SecretsFileName} could not be read ({e.GetType().Name}).");
            return new Dictionary<string, string>();
        }
    }

    private int Loop(long logStart)
    {
        Log.Info($"Health check {typeof(HealthAgent).Assembly.GetName().Version} on {Environment.MachineName}, {WindowsUpdateProbe.Describe()}");
        if (Machine.TakeRequest(_paths, Requests.RestartNow)) Log.Info("Ignored a 'restart now' request left from before this check.");
        bool fromPortal = Machine.TakeRequest(_paths, Requests.CheckNow);
        if (fromPortal) Log.Info("This check was asked for from Company Portal (Check my device); showing its progress.");

        var state = Check(ReadState(_paths), fromPortal);
        Save(state);
        UploadLog(ref logStart);
        if (state.Phase is not (HealthPhase.RestartPending or HealthPhase.FinalWarning)) return 0;

        StartScreens();
        var nextCheck = DateTimeOffset.UtcNow.AddHours(_spec.CheckEveryHours);
        while (true)
        {
            Thread.Sleep(5000);
            var now = DateTimeOffset.UtcNow;
            if (Machine.TakeRequest(_paths, Requests.RestartNow))
            {
                Restart(state, "the user chose to restart", force: false, ref logStart);
                return 0;
            }

            var phase = HealthPolicy.PhaseAt(state, now, _spec);
            if (phase == HealthPhase.Restarting)
            {
                Restart(state, "the restart deadline has passed", force: true, ref logStart);
                return 0;
            }
            if (phase != state.Phase)
            {
                state = state with { Phase = phase };
                Save(state);
                StartScreens();
            }

            bool portal = Machine.TakeRequest(_paths, Requests.CheckNow);
            if (portal) Log.Info("Check my device was clicked in Company Portal; checking now.");
            if (portal || (now >= nextCheck && phase == HealthPhase.RestartPending))
            {
                state = Check(state, portal);
                Save(state);
                UploadLog(ref logStart);
                if (state.Phase is not (HealthPhase.RestartPending or HealthPhase.FinalWarning)) return 0;
                nextCheck = now.AddHours(_spec.CheckEveryHours);
            }
        }
    }

    private void Restart(HealthState state, string reason, bool force, ref long logStart)
    {
        Save(state with { Phase = HealthPhase.Restarting });
        Log.Info($"Restarting: {reason}");
        UploadLog(ref logStart);
        Machine.Restart($"IT Device Health: restart to finish installing required security software ({reason}).", force);
    }

    // ---------------------------------------------------------------- the check

    private HealthProgress? _progress;

    private HealthState Check(HealthState? prev, bool showToUser = false)
    {
        var items = new List<HealthItem>();
        bool arm64 = WindowsUpdateProbe.IsArm64();
        using var blob = _sas is null ? null : new BlobClient(_spec.Blob.ContainerUrl, _sas);
        var waiting = HealthPolicy.WaitingForRestart(prev, Machine.BootTime());
        var apps = _spec.Apps.Where(a => a.Supports(arm64)).ToList();
        foreach (var skipped in _spec.Apps.Where(a => !a.Supports(arm64))) Log.Info($"[{skipped.Key}] not for this PC's architecture; skipped");

        _progress = new HealthProgress
        {
            ShowToUser = showToUser,
            Items = apps.Select(a => new ProgressItem { Key = a.Key, Name = a.Name, Icon = a.Icon, Line = HealthText.LineWaiting })
                .Concat(_spec.WindowsUpdates is { } w
                    ? new[] { new ProgressItem { Key = HealthText.WindowsUpdateKey, Name = w.Name, Icon = w.Icon, Line = HealthText.LineWaiting } }
                    : Array.Empty<ProgressItem>())
                .ToList(),
        };
        SaveProgress();
        if (showToUser) StartScreens();

        foreach (var app in apps)
        {
            Progress(app.Key, ProgressStep.Checking, HealthText.LineChecking);
            HealthItem result;
            if (waiting.TryGetValue(app.Key, out var pending))
            {
                Log.Info($"[{app.Key}] installed {pending.FixedAt?.ToLocalTime():yyyy-MM-dd HH:mm}; waiting for the restart");
                result = pending;
            }
            else
            {
                try { result = CheckApp(app, blob, arm64); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    Log.Error($"[{app.Key}] check failed: {Redact(e.ToString())}");
                    result = Item(app, ItemStatus.Failed, detail: Redact(e.Message));
                }
            }
            items.Add(result);
            Progress(app.Key, ProgressStep.Done, null, result);
        }

        if (_spec.WindowsUpdates is { } wu)
        {
            Progress(HealthText.WindowsUpdateKey, ProgressStep.Checking, HealthText.LineChecking);
            string? pendingWu = WindowsUpdateProbe.RestartPending();
            Log.Info($"[windows-updates] {pendingWu ?? "no restart waiting"}");
            var wuItem = new HealthItem
            {
                Key = HealthText.WindowsUpdateKey,
                Name = wu.Name,
                Icon = wu.Icon,
                Status = pendingWu is null ? ItemStatus.Ok : ItemStatus.NeedsRestart,
                Detail = pendingWu,
            };
            items.Add(wuItem);
            Progress(HealthText.WindowsUpdateKey, ProgressStep.Done, null, wuItem);
        }

        var state = HealthPolicy.Next(prev, items, DateTimeOffset.UtcNow, Machine.BootTime(), _spec);
        // The progress rows show what this restart cycle still needs (an agent installed earlier waits for the restart).
        foreach (var row in _progress.Items)
            if (state.Items.FirstOrDefault(i => i.Key == row.Key) is { } final) row.Result = final;
        _progress.Finished = true;
        _progress.FinishedAt = DateTimeOffset.UtcNow;
        _progress.EndPhase = state.Phase;
        SaveProgress();
        Log.Info($"Result: {state.Phase}" + (state.Deadline is { } d ? $", restart by {d.ToLocalTime():yyyy-MM-dd HH:mm}" : "")
                 + $" | {string.Join(", ", state.Items.Select(i => $"{i.Key}={i.Status}"))}");
        return state;
    }

    private HealthItem CheckApp(AppCheck app, BlobClient? blob, bool arm64)
    {
        var probe = AppProbe.Probe(app);
        Log.Info($"[{app.Key}] {AppProbe.Describe(probe)}");

        BlobPick? pick = null;
        string? listProblem = null;
        if (blob is null) listProblem = "no blob key";
        else
        {
            try
            {
                string root = BlobPicker.RootFolder(app, arm64);
                var names = blob.ListAsync(root + "/", CancellationToken.None).GetAwaiter().GetResult();
                pick = BlobPicker.Pick(app, arm64, names, out listProblem);
                if (pick is not null) Log.Info($"[{app.Key}] newest ready package: {pick.Folder}{(pick.Version is { } v ? $" (version {v})" : "")}");
            }
            catch (Exception e) when (e is BlobException or HttpRequestException or TaskCanceledException or System.Xml.XmlException)
            {
                listProblem = Redact(e.Message);
            }
        }
        if (listProblem is not null) Log.Warn($"[{app.Key}] blob storage: {listProblem}");

        Version? required = Max(app.MinVersion, pick?.Version);
        bool present = probe.Present(app);
        bool outdated = present && required is not null && probe.Version is not null && probe.Version < required;

        FixReason reason;
        if (present && !outdated)
        {
            if (probe.Running(app)) return Item(app, ItemStatus.Ok);
            Progress(app.Key, ProgressStep.Installing, HealthText.LineInstalling(FixReason.ServiceStarted, null));
            foreach (var svc in probe.StoppedServices)
            {
                Log.Info($"[{app.Key}] starting service {svc}");
                Services.TryStart(svc, TimeSpan.FromSeconds(60));
            }
            if (AppProbe.Probe(app).Running(app)) return Item(app, ItemStatus.Fixed, FixReason.ServiceStarted);
            reason = FixReason.NotRunning;
        }
        else reason = present ? FixReason.Outdated : FixReason.Missing;

        Log.Info($"[{app.Key}] needs fixing: {reason}{(outdated ? $" ({probe.Version} < {required})" : "")}");
        if (pick is null || blob is null) return Item(app, ItemStatus.Failed, reason, detail: $"can't download: {listProblem}");

        Progress(app.Key, ProgressStep.Installing, HealthText.LineInstalling(reason, pick.Version?.ToString()));
        int code = Install(app, pick, blob, out string? problem);
        if (problem is not null) return Item(app, ItemStatus.Failed, reason, detail: problem);
        if (code == 1618) return Item(app, ItemStatus.Waiting, reason, detail: "another installation is running (1618)");
        if (!app.SuccessCodes.Contains(code)) return Item(app, ItemStatus.Failed, reason, detail: $"installer exit code {code}");

        bool needsRestart = code is 3010 or 1641;
        var after = WaitForApp(app, required, TimeSpan.FromMinutes(needsRestart ? 0.5 : 3));
        bool ok = after.Present(app) && (required is null || after.Version is null || after.Version >= required);
        Log.Info($"[{app.Key}] after the install: {AppProbe.Describe(after)}");
        if (!ok && !needsRestart) return Item(app, ItemStatus.Failed, reason, detail: $"exit code {code}, but it is still not installed or up to date");

        return Item(app, needsRestart ? ItemStatus.FixedNeedsRestart : ItemStatus.Fixed, reason,
            from: reason == FixReason.Outdated ? probe.DisplayVersion : null,
            to: reason == FixReason.Outdated ? pick.Version?.ToString() ?? after.DisplayVersion : null,
            detail: $"exit code {code}");
    }

    private static AppProbeResult WaitForApp(AppCheck app, Version? required, TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (true)
        {
            var p = AppProbe.Probe(app);
            bool ok = p.Present(app) && p.Running(app) && (required is null || p.Version is null || p.Version >= required);
            if (ok || DateTime.UtcNow >= until) return p;
            Thread.Sleep(10_000);
        }
    }

    private static HealthItem Item(AppCheck app, ItemStatus status, FixReason reason = FixReason.None, string? from = null, string? to = null, string? detail = null)
    {
        if (status is ItemStatus.Failed or ItemStatus.Waiting) Log.Warn($"[{app.Key}] {status}: {detail}");
        else if (status != ItemStatus.Ok) Log.Info($"[{app.Key}] {status} ({reason})");
        return new HealthItem
        {
            Key = app.Key,
            Name = app.Name,
            Icon = app.Icon,
            Status = status,
            Reason = reason,
            FromVersion = from,
            ToVersion = to,
            FixedAt = status is ItemStatus.Fixed or ItemStatus.FixedNeedsRestart ? DateTimeOffset.UtcNow : null,
            Detail = detail,
        };
    }

    private static Version? Max(Version? a, Version? b) => a is null ? b : b is null ? a : a > b ? a : b;

    // ---------------------------------------------------------------- download and install

    /// <summary>Downloads, checks and runs the installer. Returns its exit code, or sets <paramref name="problem"/>.</summary>
    private int Install(AppCheck app, BlobPick pick, BlobClient blob, out string? problem)
    {
        string dir = Path.Combine(_paths.DownloadsDir, app.Key);
        problem = null;
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.CreateDirectory(dir);

            var files = new List<string>();
            foreach (var name in new[] { pick.MainBlob }.Concat(pick.Companions))
            {
                string fileName = name[(name.LastIndexOf('/') + 1)..];
                if (!SafeFileName().IsMatch(fileName) || fileName.Contains("..", StringComparison.Ordinal))
                {
                    problem = $"'{fileName}' is not a safe file name";
                    return -1;
                }
                string local = Path.Combine(dir, fileName);
                var sw = Stopwatch.StartNew();
                blob.DownloadAsync(name, local, TimeSpan.FromMinutes(60), CancellationToken.None).GetAwaiter().GetResult();
                Log.Info($"[{app.Key}] downloaded {name} ({new FileInfo(local).Length / 1048576.0:N1} MB in {sw.Elapsed.TotalSeconds:N0} s)");
                files.Add(local);
            }

            string main = files[0];
            // Every program file must be signed by the vendor; the main file too (a .ps1 must match a known hash instead).
            foreach (var f in files.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)))
            {
                string? bad = Signature.Problem(f, app.Signer, out string? signer);
                if (bad is not null) { problem = $"{Path.GetFileName(f)} was not run: {bad}"; Log.Error($"[{app.Key}] {problem}"); return -1; }
                Log.Info($"[{app.Key}] {Path.GetFileName(f)} is signed by {signer}");
            }
            if (main.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            {
                string sha = Runner.Sha256Of(main);
                if (!app.ScriptSha256.Contains(sha, StringComparer.OrdinalIgnoreCase))
                {
                    problem = $"{Path.GetFileName(main)} was not run: its SHA-256 {sha} is not in script_sha256 in health.yaml";
                    Log.Error($"[{app.Key}] {problem}");
                    return -1;
                }
            }

            string args = ExpandArgs(app, dir, files, out problem);
            if (problem is not null) return -1;
            return RunInstaller(app, main, args, dir);
        }
        catch (Exception e) when (e is BlobException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            problem = $"download failed: {Redact(e.Message)}";
            return -1;
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"[{app.Key}] could not remove {dir}: {e.Message}"); }
        }
    }

    private string ExpandArgs(AppCheck app, string dir, List<string> files, out string? problem)
    {
        problem = null;
        string args = app.Args;
        if (args.Contains("{cid_file}", StringComparison.Ordinal))
        {
            string? txt = files.Skip(1).FirstOrDefault(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
            string cid = txt is null ? "" : File.ReadAllText(txt).Trim();
            if (!CidPattern().IsMatch(cid)) { problem = "the CID file is missing or not a CID"; return ""; }
            args = args.Replace("{cid_file}", cid, StringComparison.Ordinal);
        }
        args = args.Replace("{dir}", dir, StringComparison.Ordinal);
        try { return HealthLoader.ExpandSecrets(args, _secrets); }
        catch (KeyNotFoundException e) { problem = e.Message; return ""; }
    }

    private int RunInstaller(AppCheck app, string main, string args, string dir)
    {
        ProcessStartInfo psi;
        if (main.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/i \"{main}\" {args}");
        else if (main.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                $"-ExecutionPolicy Bypass -NoProfile -NonInteractive -File \"{main}\" {args}");
        else
            psi = new ProcessStartInfo(main, args);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = dir;
        // The log shows the arguments as written in health.yaml: the expanded ones can hold a CID or a token.
        Log.Info($"[{app.Key}] running {Path.GetFileName(main)} {app.Args}");

        using var p = Process.Start(psi) ?? throw new IOException($"could not start {Path.GetFileName(main)}");
        if (!p.WaitForExit(TimeSpan.FromMinutes(app.TimeoutMinutes)))
        {
            Log.Warn($"[{app.Key}] the installer did not finish within {app.TimeoutMinutes} minutes; stopping it");
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            return -1;
        }
        Log.Info($"[{app.Key}] installer exit code {p.ExitCode}");
        return p.ExitCode;
    }

    // ---------------------------------------------------------------- state, screens, log

    public static HealthState? ReadState(JobPaths paths)
    {
        try { return File.Exists(paths.HealthStateFile) ? HealthState.FromJson(File.ReadAllText(paths.HealthStateFile)) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void Save(HealthState state)
    {
        state = state with { UpdatedAt = DateTimeOffset.UtcNow };
        string tmp = _paths.HealthStateFile + ".tmp";
        File.WriteAllText(tmp, state.ToJson());
        File.Move(tmp, _paths.HealthStateFile, overwrite: true);
    }

    private void Progress(string key, ProgressStep step, string? line, HealthItem? result = null)
    {
        if (_progress?.Items.FirstOrDefault(i => i.Key == key) is not { } row) return;
        row.Step = step;
        row.Line = line;
        if (result is not null) row.Result = result;
        SaveProgress();
    }

    private void SaveProgress()
    {
        if (_progress is null) return;
        try
        {
            string tmp = _paths.HealthProgressFile + ".tmp";
            File.WriteAllText(tmp, _progress.ToJson());
            File.Move(tmp, _paths.HealthProgressFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"Could not save progress: {e.Message}"); }
    }

    public static HealthProgress? ReadProgress(JobPaths paths)
    {
        try { return File.Exists(paths.HealthProgressFile) ? HealthProgress.FromJson(File.ReadAllText(paths.HealthProgressFile)) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void StartScreens()
    {
        if (Machine.SomeoneSignedIn()) Tasks.Start(_paths.NotifyTaskName);
    }

    private static long LogLength(JobPaths paths)
    {
        try { return File.Exists(paths.HealthLogFile) ? new FileInfo(paths.HealthLogFile).Length : 0; }
        catch (IOException) { return 0; }
    }

    /// <summary>Uploads the lines written since <paramref name="from"/> to &lt;logs_folder&gt;/&lt;PC&gt;/&lt;time&gt;-health.log.</summary>
    private void UploadLog(ref long from)
    {
        if (_spec.Blob.LogsFolder is not { } folder || _sas is null) return;
        try
        {
            byte[] bytes;
            using (var fs = new FileStream(_paths.HealthLogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (from > fs.Length) from = 0; // the log was rotated
                long start = Math.Max(from, fs.Length - 1_048_576);
                fs.Seek(start, SeekOrigin.Begin);
                bytes = new byte[fs.Length - start];
                fs.ReadExactly(bytes);
                from = fs.Length;
            }
            if (bytes.Length == 0) return;
            string pc = new string(Environment.MachineName.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
            string name = $"{folder}/{pc}/{DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}-health.log";
            using var blob = new BlobClient(_spec.Blob.ContainerUrl, _sas);
            blob.UploadNewAsync(name, bytes, "text/plain; charset=utf-8", CancellationToken.None).GetAwaiter().GetResult();
            Log.Info($"Uploaded the log to {name}");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Never let the log upload stop the check: the restart deadline depends on this process staying up.
            Log.Warn($"Could not upload the log: {Redact(e.Message)}");
        }
    }

    /// <summary>Removes the blob key from a message, in case an error includes a URL.</summary>
    private string Redact(string message) =>
        _sas is { Length: > 8 } sas ? message.Replace(sas, "<key>", StringComparison.Ordinal).Replace(Uri.EscapeDataString(sas), "<key>", StringComparison.Ordinal) : message;
}
