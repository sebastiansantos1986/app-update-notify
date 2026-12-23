using System.Globalization;
using System.Text.RegularExpressions;
using ForcepointNotify.Core.Yaml;

namespace ForcepointNotify.Core;

/// <summary>The result of reading a job.yaml: the job (when there are no errors), errors and warnings, each with its line number.</summary>
public sealed record JobLoadResult(JobSpec? Job, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool Ok => Job is not null && Errors.Count == 0;
}

/// <summary>
/// Reads and checks job.yaml. Strict on purpose: a typo in a setting name is an error, not something
/// silently ignored, so a mistake shows up when the admin runs "ForcepointNotify validate", not on users' PCs.
/// </summary>
public static partial class JobLoader
{
    public const string FileName = "job.yaml";
    public const int MaxFileBytes = 64 * 1024;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex GuidPattern();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColourPattern();

    public static JobLoadResult LoadFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return Fail($"{path} was not found");
        if (info.Length > MaxFileBytes) return Fail($"{path} is larger than {MaxFileBytes / 1024} KB");
        return Parse(File.ReadAllText(path));
    }

    public static JobLoadResult Parse(string text)
    {
        YamlMap root;
        try { root = YamlLite.Parse(text); }
        catch (YamlException e) { return Fail(e.Message); }

        var r = new Reader();
        var top = r.Map(root, "", ["id", "app_name", "short_name", "target_version", "detect", "install", "if_install_fails", "if_restart_needed", "screens"]);

        string id = r.Text(top, "id", required: true) ?? "";
        if (id.Length > 0 && !IdPattern().IsMatch(id))
            r.Error(top, "id", "may only contain letters, digits, '.', '-' and '_' (up to 64), e.g. forcepoint-vpn-6.12.1");
        string appName = r.Text(top, "app_name", required: true) ?? "";
        string shortName = r.Text(top, "short_name") ?? appName;
        string target = r.Text(top, "target_version", required: true) ?? "";

        // detect
        var d = r.SubMap(top, "detect", required: true, ["file", "min_version", "msi_product_code"]);
        var detect = new DetectSpec();
        if (d is not null)
        {
            string? file = r.Text(d, "file");
            if (file is not null && !Path.IsPathFullyQualified(file))
                r.Error(d, "file", "must be a full path, e.g. 'C:\\Program Files\\App\\app.exe'");
            Version? min = r.VersionValue(d, "min_version");
            if (file is not null && min is null)
            {
                if (Version.TryParse(target, out var tv)) min = tv;
                else r.Error(d, "min_version", "is needed when target_version is not a version number like 6.12.1.2012");
            }
            string? code = r.Text(d, "msi_product_code");
            if (code is not null && !GuidPattern().IsMatch(code))
                r.Error(d, "msi_product_code", "must look like {AB81D157-179E-4263-8983-946E14B34D76} (in quotes)");
            if (file is null && code is null)
                r.Error(top, "detect", "needs 'file' (with 'min_version') or 'msi_product_code', or both");
            detect = new DetectSpec { File = file, MinVersion = file is null ? null : min, MsiProductCode = code?.ToUpperInvariant() };
        }

        // install
        var i = r.SubMap(top, "install", required: true, ["file", "sha256", "args", "success_codes", "timeout_minutes", "try_first", "blocked_when"]);
        InstallSpec? install = null;
        if (i is not null)
        {
            string file = r.Text(i, "file", required: true) ?? "";
            if (file.Length > 0 && (file != Path.GetFileName(file) || file.Contains("..")))
                r.Error(i, "file", "must be a file name in the package folder (no folders)");
            if (file.Length > 0 && !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                r.Error(i, "file", "must be an .exe or .msi");
            string sha = r.Text(i, "sha256", required: true) ?? "";
            if (sha.Length > 0 && !Sha256Pattern().IsMatch(sha))
                r.Error(i, "sha256", "must be the 64-character SHA-256 of the installer (Get-FileHash in PowerShell)");

            BlockedSpec? blocked = null;
            var b = r.SubMap(i, "blocked_when", required: false, ["log_files", "log_text", "stop_processes"]);
            if (b is not null)
            {
                blocked = new BlockedSpec
                {
                    LogFiles = r.Text(b, "log_files", required: true) ?? "",
                    LogText = r.Text(b, "log_text", required: true) ?? "",
                    StopProcesses = r.TextList(b, "stop_processes") ?? [],
                };
                foreach (var p in blocked.StopProcesses)
                    if (p != Path.GetFileName(p) || !p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        r.Error(b, "stop_processes", $"'{p}' must be a process name like msiexec.exe");
            }

            install = new InstallSpec
            {
                File = file,
                Sha256 = sha.ToUpperInvariant(),
                Args = r.Text(i, "args") ?? "",
                SuccessCodes = r.IntList(i, "success_codes") ?? [0, 3010, 1641],
                TimeoutMinutes = r.Int(i, "timeout_minutes", 1, 240) ?? 30,
                TryFirst = r.Bool(i, "try_first") ?? true,
                BlockedWhen = blocked,
            };
        }

        // if_install_fails
        var f = r.SubMap(top, "if_install_fails", required: false,
            ["action", "before_restart", "after_install", "restart_in_minutes", "countdown_minutes", "remind_every_minutes"]);
        var fallback = new FallbackSpec();
        if (f is not null)
        {
            string action = r.Text(f, "action") ?? "fail";
            var act = action switch
            {
                "fail" => FallbackAction.Fail,
                "restart_and_retry" => FallbackAction.RestartAndRetry,
                _ => (FallbackAction?)null,
            };
            if (act is null) r.Error(f, "action", "must be 'fail' or 'restart_and_retry'");
            string? before = r.ScriptName(f, "before_restart");
            string? after = r.ScriptName(f, "after_install");
            int restartIn = r.Int(f, "restart_in_minutes", 5, 7 * 24 * 60) ?? 60;
            int countdown = r.Int(f, "countdown_minutes", 1, 60) ?? 15;
            if (countdown > restartIn) r.Error(f, "countdown_minutes", "can't be longer than restart_in_minutes");
            fallback = new FallbackSpec
            {
                Action = act ?? FallbackAction.Fail,
                BeforeRestart = before,
                AfterInstall = after,
                RestartInMinutes = restartIn,
                CountdownMinutes = countdown,
                RemindEveryMinutes = r.Int(f, "remind_every_minutes", 0, 24 * 60) ?? 15,
            };
            if (fallback.Action == FallbackAction.Fail && (before is not null || after is not null))
                r.Warn(f, "action", "is 'fail', so before_restart and after_install are not used");
        }
        else r.Warn(top, "if_install_fails", "is not set: if the normal install fails, the job just reports the failure");

        string restartNeeded = r.Text(top, "if_restart_needed") ?? "prompt";
        if (restartNeeded is not ("prompt" or "ignore"))
            r.Error(top, "if_restart_needed", "must be 'prompt' (tell the user and restart at the set time) or 'ignore'");

        if (install is { TryFirst: false } && fallback.Action == FallbackAction.Fail)
            r.Error(top, "install", "try_first is false and if_install_fails.action is 'fail', so the job would never install anything");

        // screens
        var s = r.SubMap(top, "screens", required: false,
            ["app_title", "help_text", "accent", "logo", "open_app", "open_app_args", "start_app_after_install", "prepare_minutes", "notice_title", "notice_text", "done_text", "failed_text"]);
        var screens = new ScreensSpec();
        if (s is not null)
        {
            string? accent = r.Text(s, "accent");
            if (accent is not null && !ColourPattern().IsMatch(accent)) r.Error(s, "accent", "must be a colour like '#1D252C' (in quotes)");
            string? logo = r.Text(s, "logo");
            if (logo is { Length: > 0 } && (logo != Path.GetFileName(logo) || !logo.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                r.Error(s, "logo", "must be a .png file name in the package folder");
            string? openApp = r.Text(s, "open_app");
            if (openApp is { Length: > 0 } && (!Path.IsPathFullyQualified(openApp) || !openApp.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                r.Error(s, "open_app", "must be the full path of an .exe, e.g. 'C:\\Program Files\\App\\app.exe'");
            screens = new ScreensSpec
            {
                OpenApp = string.IsNullOrEmpty(openApp) ? null : openApp,
                OpenAppArgs = r.Text(s, "open_app_args") ?? "",
                StartAppAfterInstall = r.Bool(s, "start_app_after_install") ?? false,
                PrepareMinutes = r.Int(s, "prepare_minutes", 1, 30) ?? 3,
                AppTitle = r.Text(s, "app_title") ?? screens.AppTitle,
                HelpText = r.Text(s, "help_text") ?? screens.HelpText,
                Accent = accent ?? screens.Accent,
                Logo = string.IsNullOrEmpty(logo) ? null : logo,
                NoticeTitle = r.Text(s, "notice_title"),
                NoticeText = r.Text(s, "notice_text"),
                DoneText = r.Text(s, "done_text"),
                FailedText = r.Text(s, "failed_text"),
            };
        }

        if (screens.StartAppAfterInstall && screens.OpenApp is null)
            r.Error(s!, "start_app_after_install", "needs screens.open_app (the program to start)");

        if (r.Errors.Count > 0 || install is null) return new JobLoadResult(null, r.Errors, r.Warnings);
        var job = new JobSpec
        {
            Id = id,
            AppName = appName,
            ShortName = shortName,
            TargetVersion = target,
            Detect = detect,
            Install = install,
            IfInstallFails = fallback,
            PromptForRestart = restartNeeded != "ignore",
            Screens = screens,
        };
        return new JobLoadResult(job, r.Errors, r.Warnings);
    }

    private static JobLoadResult Fail(string message) => new(null, [message], []);

    /// <summary>Reads typed values from the YAML tree and collects friendly errors ("line 12: install.sha256 ...").</summary>
    internal sealed class Reader
    {
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];
        private readonly Dictionary<YamlMap, string> _paths = new(ReferenceEqualityComparer.Instance);

        public YamlMap Map(YamlMap map, string path, string[] known)
        {
            _paths[map] = path;
            foreach (var kv in map.Entries)
                if (Array.IndexOf(known, kv.Key) < 0)
                    Errors.Add($"line {kv.Value.Line}: unknown setting '{Name(map, kv.Key)}' (allowed here: {string.Join(", ", known)})");
            return map;
        }

        public YamlMap? SubMap(YamlMap parent, string key, bool required, string[] known)
        {
            var node = parent[key];
            if (node is null || node is YamlScalar { IsNull: true })
            {
                if (required) Errors.Add($"'{Name(parent, key)}' is missing");
                return null;
            }
            if (node is not YamlMap m)
            {
                Error(parent, key, "must be a group of settings (indented lines under it)");
                return null;
            }
            return Map(m, Name(parent, key), known);
        }

        /// <summary>A group whose setting names are free (e.g. one entry per app); its entries are not checked.</summary>
        public YamlMap? Group(YamlMap parent, string key, bool required)
        {
            var node = parent[key];
            if (node is null || node is YamlScalar { IsNull: true })
            {
                if (required) Errors.Add($"'{Name(parent, key)}' is missing");
                return null;
            }
            if (node is not YamlMap m)
            {
                Error(parent, key, "must be a group of settings (indented lines under it)");
                return null;
            }
            _paths[m] = Name(parent, key);
            return m;
        }

        public string? Text(YamlMap map, string key, bool required = false)
        {
            var node = map[key];
            if (node is null || node is YamlScalar { IsNull: true })
            {
                if (required) Errors.Add($"'{Name(map, key)}' is missing");
                return null;
            }
            if (node is not YamlScalar s) { Error(map, key, "must be a single value"); return null; }
            string v = s.Value.Trim();
            if (v.Length == 0 && required) { Errors.Add($"line {s.Line}: '{Name(map, key)}' is empty"); return null; }
            return v;
        }

        public string? ScriptName(YamlMap map, string key)
        {
            string? v = Text(map, key);
            if (string.IsNullOrEmpty(v)) return null;
            if (v != Path.GetFileName(v) || !v.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                Error(map, key, "must be a .ps1 file name in the package folder");
            return v;
        }

        public int? Int(YamlMap map, string key, int min, int max)
        {
            string? v = Text(map, key);
            if (v is null) return null;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < min || n > max)
            {
                Error(map, key, $"must be a whole number from {min} to {max}");
                return null;
            }
            return n;
        }

        public bool? Bool(YamlMap map, string key)
        {
            string? v = Text(map, key);
            if (v is null) return null;
            if (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase)) return false;
            Error(map, key, "must be true or false");
            return null;
        }

        public Version? VersionValue(YamlMap map, string key)
        {
            string? v = Text(map, key);
            if (v is null) return null;
            if (!Version.TryParse(v, out var ver)) { Error(map, key, "must be a version like 6.12.1.2012"); return null; }
            return ver;
        }

        public IReadOnlyList<string>? TextList(YamlMap map, string key)
        {
            var node = map[key];
            if (node is null || node is YamlScalar { IsNull: true }) return null;
            if (node is YamlScalar one) return [one.Value.Trim()];
            if (node is YamlList list) return list.Items.Select(x => x.Value.Trim()).Where(x => x.Length > 0).ToList();
            Error(map, key, "must be a list like [a, b]");
            return null;
        }

        public IReadOnlyList<int>? IntList(YamlMap map, string key)
        {
            var items = TextList(map, key);
            if (items is null) return null;
            var result = new List<int>();
            foreach (var s in items)
            {
                if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                {
                    Error(map, key, $"'{s}' is not a whole number");
                    return null;
                }
                result.Add(n);
            }
            if (result.Count == 0) { Error(map, key, "needs at least one exit code"); return null; }
            return result;
        }

        public void Error(YamlMap map, string key, string message) =>
            Errors.Add($"line {LineOf(map, key)}: '{Name(map, key)}' {message}");

        public void Warn(YamlMap map, string key, string message) =>
            Warnings.Add($"line {LineOf(map, key)}: '{Name(map, key)}' {message}");

        private static int LineOf(YamlMap map, string key) => map[key]?.Line ?? map.Line;

        private string Name(YamlMap map, string key) =>
            _paths.TryGetValue(map, out var p) && p.Length > 0 ? $"{p}.{key}" : key;
    }
}
