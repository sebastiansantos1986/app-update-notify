using System.Net.Http;
using System.Diagnostics;
using ForcepointNotify.Core.Health;
using ForcepointNotify.Engine;

namespace ForcepointNotify.Health;

/// <summary>health-install (Intune), health-validate, health-detect-script and health-status.</summary>
public static class HealthCommands
{
    /// <summary>Intune install command: "ForcepointNotify.exe health-install". Runs as SYSTEM from the Intune package folder.</summary>
    public static int Install()
    {
        string src = AppContext.BaseDirectory;
        var load = HealthLoader.LoadFile(Path.Combine(src, HealthLoader.FileName));
        if (!load.Ok)
        {
            foreach (var e in load.Errors) Log.Error($"health.yaml: {e}");
            return 1;
        }
        var spec = load.Spec!;
        var paths = new JobPaths(spec.Id);
        SecureFolders.PrepareHealth(paths);
        Log.To(paths.HealthLogFile);
        Log.Info($"health-install {typeof(HealthCommands).Assembly.GetName().Version}: setting up the health check '{spec.Id}'");

        string secretsSrc = Path.Combine(src, HealthLoader.SecretsFileName);
        byte[]? secrets = File.Exists(secretsSrc) ? File.ReadAllBytes(secretsSrc) : null;
        var missing = MissingSecrets(spec, secrets is null ? null : HealthLoader.ParseSecrets(System.Text.Encoding.UTF8.GetString(secrets)));
        if (secrets is null && missing.Count > 0) Log.Warn($"No {HealthLoader.SecretsFileName} in the package; keeping the one already on this PC.");
        else if (missing.Count > 0) { Log.Error($"{HealthLoader.SecretsFileName} has no {string.Join(", ", missing)}"); return 1; }
        else if (secrets is not null)
        {
            var parsed = HealthLoader.ParseSecrets(System.Text.Encoding.UTF8.GetString(secrets));
            string sas = HealthLoader.NormalizeSas(HealthLoader.ExpandSecrets(spec.Blob.Sas, parsed));
            if (HealthLoader.SasProblem(sas) is { } bad) Log.Warn($"Blob key in {HealthLoader.SecretsFileName}: {bad}. Installing anyway; downloads will fail until it is fixed.");
        }

        RemoveLegacyInstall(spec.Id);

        // A running check or screen holds the exe open: stop them, then replace the package.
        Tasks.End(paths.AgentTaskName);
        Tasks.End(paths.NotifyTaskName);
        StopFrom(paths.PackageDir);

        foreach (var old in Directory.GetFiles(paths.PackageDir)) File.Delete(old);
        File.Copy(Environment.ProcessPath!, paths.StagedExe);
        File.Copy(Path.Combine(src, HealthLoader.FileName), Path.Combine(paths.PackageDir, HealthLoader.FileName));
        foreach (var png in Directory.GetFiles(src, "*.png")) File.Copy(png, Path.Combine(paths.PackageDir, Path.GetFileName(png)));
        // Written, not copied, so the file takes the folder's SYSTEM-and-Administrators-only permissions.
        if (secrets is not null) File.WriteAllBytes(Path.Combine(paths.SecretsDir, HealthLoader.SecretsFileName), secrets);

        Tasks.RegisterHealth(paths, spec.CheckEveryHours);
        Tasks.Start(paths.AgentTaskName);
        Log.Info("Installed; the first check is running now.");
        return 0;
    }

    /// <summary>
    /// Before the rename to Forcepoint Notify the health check lived in C:\ProgramData\UpdateNotify\&lt;id&gt; with tasks
    /// in \UpdateNotify\. Remove that copy so two checks don't run side by side. Other UpdateNotify jobs (the VPN
    /// update) are left alone.
    /// </summary>
    private static void RemoveLegacyInstall(string id)
    {
        const string legacy = "Update" + "Notify"; // spelled in two parts so a rename never touches it
        string legacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), legacy, id);
        bool found = false;
        foreach (var suffix in new[] { "agent", "screens", "open app" })
        {
            string task = $@"\{legacy}\{id} {suffix}";
            if (!Tasks.Exists(task)) continue;
            found = true;
            Tasks.End(task);
            Tasks.Delete(task);
        }
        if (Directory.Exists(legacyDir))
        {
            found = true;
            StopFrom(Path.Combine(legacyDir, "package"));
            try { Directory.Delete(legacyDir, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"Could not remove {legacyDir}: {e.Message}"); }
        }
        if (found) Log.Info($"Removed the earlier {legacy} copy of the health check ('{id}').");
    }

    private static List<string> MissingSecrets(HealthSpec spec, IReadOnlyDictionary<string, string>? secrets)
    {
        var names = HealthLoader.SecretNames(spec.Blob.Sas).Concat(spec.Apps.SelectMany(a => HealthLoader.SecretNames(a.Args))).Distinct();
        return names.Where(n => secrets is null || !secrets.ContainsKey(n)).ToList();
    }

    private static void StopFrom(string dir)
    {
        foreach (var p in Process.GetProcessesByName("ForcepointNotify"))
        {
            try
            {
                if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } f && f.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill(entireProcessTree: false);
                    p.WaitForExit(10_000);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally { p.Dispose(); }
        }
    }

    /// <summary>"ForcepointNotify.exe health-validate [health.yaml]": checks the file; with secrets.yaml next to it, also what each app would install.</summary>
    public static int Validate(string file)
    {
        var load = HealthLoader.LoadFile(file);
        Cli.Line($"Checking {file}");
        foreach (var e in load.Errors) Cli.Line($"  ERROR    {e}");
        foreach (var w in load.Warnings) Cli.Line($"  WARNING  {w}");
        if (!load.Ok) { Cli.Line($"{load.Errors.Count} error(s)."); return 1; }
        var spec = load.Spec!;
        string dir = Path.GetDirectoryName(file)!;
        int problems = 0;
        foreach (var png in spec.Apps.Select(a => a.Icon).Append(spec.WindowsUpdates?.Icon).Append(spec.Screens.Logo).OfType<string>())
            if (!File.Exists(Path.Combine(dir, png))) { Cli.Line($"  ERROR    {png} is not next to health.yaml"); problems++; }

        Cli.Line("");
        Cli.Line($"Checks every {spec.CheckEveryHours} h and at startup. A needed restart gets {spec.GraceDays} day(s), the last {spec.FinalWarningMinutes} min as a warning that can't be postponed.");
        Cli.Line(spec.CloseFinalToastRestarts ? "Closing the corner notice in the final warning restarts the PC at once." : "Closing the corner notice in the final warning does not restart the PC.");

        string secretsFile = Path.Combine(dir, HealthLoader.SecretsFileName);
        IReadOnlyDictionary<string, string>? secrets = null;
        if (File.Exists(secretsFile))
        {
            try { secrets = HealthLoader.ParseSecrets(File.ReadAllText(secretsFile)); }
            catch (Core.Yaml.YamlException e) { Cli.Line($"  ERROR    {HealthLoader.SecretsFileName}: {e.Message}"); problems++; }
        }
        var missing = MissingSecrets(spec, secrets);
        if (missing.Count > 0) Cli.Line($"  {(secrets is null ? "NOTE   " : "ERROR  ")}  {HealthLoader.SecretsFileName} {(secrets is null ? "is not here; it must be in the Intune package and have" : "has no")}: {string.Join(", ", missing)}");
        if (secrets is not null && missing.Count > 0) problems++;

        bool arm64 = WindowsUpdateProbe.IsArm64();
        string? sasToken = secrets is not null && missing.Count == 0 ? HealthLoader.NormalizeSas(HealthLoader.ExpandSecrets(spec.Blob.Sas, secrets)) : null;
        if (sasToken is not null && HealthLoader.SasProblem(sasToken) is { } sasBad)
        {
            Cli.Line($"  ERROR    blob key in {HealthLoader.SecretsFileName}: {sasBad}");
            problems++;
            sasToken = null;
        }
        BlobClient? blob = sasToken is null ? null : new BlobClient(spec.Blob.ContainerUrl, sasToken);
        using (blob)
        {
            foreach (var app in spec.Apps)
            {
                if (!app.Supports(arm64)) { Cli.Line(""); Cli.Line($"{app.Name} ({app.Key}): not for this PC's architecture"); continue; }
                var probe = AppProbe.Probe(app);
                Cli.Line("");
                Cli.Line($"{app.Name} ({app.Key}), signed by {app.Signer}");
                Cli.Line($"  This PC: {AppProbe.Describe(probe)}");
                if (blob is null) { Cli.Line($"  Installs from {BlobPicker.RootFolder(app, arm64)}/ (add {HealthLoader.SecretsFileName} here to see which files)"); continue; }
                try
                {
                    string root = BlobPicker.RootFolder(app, arm64);
                    var names = blob.ListAsync(root + "/", CancellationToken.None).GetAwaiter().GetResult();
                    var pick = BlobPicker.Pick(app, arm64, names, out var why);
                    if (pick is null) { Cli.Line($"  ERROR    {why}"); problems++; continue; }
                    Cli.Line($"  Would install {pick.MainBlob}{(pick.Version is { } v ? $" (version {v})" : "")}");
                    foreach (var c in pick.Companions) Cli.Line($"           with {c}");
                    if (pick.MainFileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                    {
                        // Scripts run only with a known hash: show it, so it can be added to script_sha256.
                        string tmp = Path.Combine(Path.GetTempPath(), $"updatenotify-{Guid.NewGuid():N}.ps1");
                        try
                        {
                            blob.DownloadAsync(pick.MainBlob, tmp, TimeSpan.FromMinutes(2), CancellationToken.None).GetAwaiter().GetResult();
                            string sha = Runner.Sha256Of(tmp);
                            bool known = app.ScriptSha256.Contains(sha, StringComparer.OrdinalIgnoreCase);
                            Cli.Line($"  {(known ? "OK      " : "ACTION  ")} {pick.MainFileName} SHA-256 {sha}{(known ? " is in script_sha256" : ": add it to script_sha256 or it will not run")}");
                            if (!known) problems++;
                        }
                        finally { Runner.TryDelete(tmp); }
                    }
                }
                catch (Exception e) when (e is BlobException or HttpRequestException or TaskCanceledException or System.Xml.XmlException)
                {
                    Cli.Line($"  ERROR    blob storage: {e.Message.Split('?')[0]}");
                    problems++;
                }
            }
        }
        Cli.Line("");
        Cli.Line(problems == 0 ? "OK. Next: ForcepointNotify.exe health-preview, then health-detect-script." : $"{problems} problem(s).");
        return problems == 0 ? 0 : 1;
    }

    /// <summary>"ForcepointNotify.exe health-detect-script [health.yaml]": writes Detect-&lt;id&gt;.ps1 for Intune next to health.yaml.</summary>
    public static int DetectScript(string file)
    {
        var load = HealthLoader.LoadFile(file);
        if (!load.Ok) return Validate(file);
        string version = FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion ?? "0.0.0.0";
        string script = HealthDetectScript.Build(load.Spec!.Id, version, Runner.Sha256Of(file));
        string outFile = Path.Combine(Path.GetDirectoryName(file)!, $"Detect-{load.Spec.Id}.ps1");
        File.WriteAllText(outFile, script);
        Cli.Line($"Wrote {outFile} (ForcepointNotify.exe {version} + this health.yaml).");
        Cli.Line("Upload it in Intune: Detection rules > Use a custom detection script. Keep it OUT of the package folder.");
        return 0;
    }

    /// <summary>"ForcepointNotify.exe health-status [--id health]": what the last check found on this PC.</summary>
    public static int Status(string id)
    {
        var paths = new JobPaths(id);
        var s = HealthAgent.ReadState(paths);
        if (s is null) { Cli.Line($"No health check '{id}' state on this PC."); return 0; }
        Cli.Line($"{id}: {s.Phase}, last check {s.LastCheckAt.ToLocalTime():yyyy-MM-dd HH:mm}" +
                 (s.Deadline is { } d ? $", restart by {d.ToLocalTime():yyyy-MM-dd HH:mm}" : ""));
        foreach (var i in s.Items) Cli.Line($"  {i.Name,-34} {i.Status,-18} {i.Detail}");
        Cli.Line($"  log: {paths.HealthLogFile}");
        return 0;
    }
}
