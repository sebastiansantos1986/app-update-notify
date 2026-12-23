using System.Text.RegularExpressions;
using ForcepointNotify.Core.Yaml;

namespace ForcepointNotify.Core.Health;

public sealed record HealthLoadResult(HealthSpec? Spec, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool Ok => Spec is not null && Errors.Count == 0;
}

/// <summary>Reads and checks health.yaml. Strict, like job.yaml: unknown settings are errors.</summary>
public static partial class HealthLoader
{
    public const string FileName = "health.yaml";
    public const string SecretsFileName = "secrets.yaml";

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^https://[a-z0-9]{3,24}\.blob\.core\.windows\.net/[a-z0-9](?:[a-z0-9-]{1,61})[a-z0-9]$")]
    private static partial Regex ContainerUrlPattern();

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColourPattern();

    [GeneratedRegex(@"\{secret:([A-Za-z0-9_.-]+)\}")]
    private static partial Regex SecretRef();

    /// <summary>Text that looks like a SAS signature or a token typed straight into health.yaml.</summary>
    [GeneratedRegex(@"(?i)(^|[?&\s])sig=|eyJ[A-Za-z0-9_-]{20,}")]
    private static partial Regex LooksSecret();

    public static HealthLoadResult LoadFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return Fail($"{path} was not found");
        if (info.Length > JobLoader.MaxFileBytes) return Fail($"{path} is larger than {JobLoader.MaxFileBytes / 1024} KB");
        return Parse(File.ReadAllText(path));
    }

    public static HealthLoadResult Parse(string text)
    {
        YamlMap root;
        try { root = YamlLite.Parse(text); }
        catch (YamlException e) { return Fail(e.Message); }

        // health.yaml goes in a public repo and in the package; keys and tokens belong in secrets.yaml.
        var lines = text.Split('\n');
        for (int n = 0; n < lines.Length; n++)
        {
            string line = lines[n];
            int hash = line.IndexOf(" #", StringComparison.Ordinal);
            if (line.TrimStart().StartsWith('#')) continue;
            if (LooksSecret().IsMatch(hash >= 0 ? line[..hash] : line))
                return Fail($"line {n + 1}: this looks like a key or token. Put it in {SecretsFileName} and write {{secret:name}} here instead.");
        }

        var r = new JobLoader.Reader();
        var top = r.Map(root, "", ["id", "check_every_hours", "grace_days", "final_warning_minutes", "remind_every_hours",
            "close_final_toast_restarts", "screens", "blob", "windows_updates", "apps"]);

        string id = r.Text(top, "id") ?? "health";
        if (!IdPattern().IsMatch(id)) r.Error(top, "id", "may only contain letters, digits, '.', '-' and '_'");
        int every = r.Int(top, "check_every_hours", 1, 24) ?? 4;
        int grace = r.Int(top, "grace_days", 0, 14) ?? 2;
        int final = r.Int(top, "final_warning_minutes", 5, 240) ?? 60;
        int remind = r.Int(top, "remind_every_hours", 1, 24) ?? 4;
        if (grace == 0 && final > 60) r.Warn(top, "final_warning_minutes", "is the whole grace period when grace_days is 0");

        var screens = new HealthScreensSpec();
        var s = r.SubMap(top, "screens", required: false, ["app_title", "help_text", "accent", "logo"]);
        if (s is not null)
        {
            string accent = r.Text(s, "accent") ?? screens.Accent;
            if (!ColourPattern().IsMatch(accent)) r.Error(s, "accent", "must be a colour like #1D252C");
            screens = new HealthScreensSpec
            {
                AppTitle = r.Text(s, "app_title") ?? screens.AppTitle,
                HelpText = r.Text(s, "help_text") ?? screens.HelpText,
                Accent = accent,
                Logo = PngName(r, s, "logo"),
            };
        }

        var blob = new BlobSpec();
        var b = r.SubMap(top, "blob", required: true, ["container_url", "sas", "logs_folder"]);
        if (b is not null)
        {
            string url = (r.Text(b, "container_url", required: true) ?? "").TrimEnd('/');
            if (url.Length > 0 && !ContainerUrlPattern().IsMatch(url))
                r.Error(b, "container_url", "must look like https://account.blob.core.windows.net/container (no '?' or key)");
            string sas = r.Text(b, "sas", required: true) ?? "";
            if (sas.Length > 0 && !SecretRef().IsMatch(sas))
                r.Error(b, "sas", $"must be {{secret:blob_sas}}; put the key itself in {SecretsFileName}");
            string? logs = r.Text(b, "logs_folder");
            if (logs is not null && !SafeFolder(logs)) r.Error(b, "logs_folder", "must be a folder name like Logs");
            blob = new BlobSpec { ContainerUrl = url, Sas = sas, LogsFolder = string.IsNullOrEmpty(logs) ? null : logs.Trim('/') };
        }

        WindowsUpdateCheck? wu = null;
        var w = r.SubMap(top, "windows_updates", required: false, ["name", "icon"]);
        if (w is not null) wu = new WindowsUpdateCheck { Name = r.Text(w, "name") ?? "Windows updates", Icon = PngName(r, w, "icon") };

        var apps = new List<AppCheck>();
        var a = r.Group(top, "apps", required: true);
        if (a is not null)
        {
            if (a.Entries.Count == 0) r.Error(top, "apps", "needs at least one app");
            foreach (var kv in a.Entries)
            {
                if (!IdPattern().IsMatch(kv.Key)) { r.Error(a, kv.Key, "app keys may only contain letters, digits, '.', '-' and '_'"); continue; }
                var app = ReadApp(r, a, kv.Key);
                if (app is not null) apps.Add(app);
            }
        }

        bool closeRestarts = r.Bool(top, "close_final_toast_restarts") ?? true;
        if (r.Errors.Count > 0) return new HealthLoadResult(null, r.Errors, r.Warnings);
        return new HealthLoadResult(new HealthSpec
        {
            Id = id,
            CheckEveryHours = every,
            GraceDays = grace,
            FinalWarningMinutes = final,
            RemindEveryHours = remind,
            CloseFinalToastRestarts = closeRestarts,
            Screens = screens,
            Blob = blob,
            Apps = apps,
            WindowsUpdates = wu,
        }, r.Errors, r.Warnings);
    }

    private static AppCheck? ReadApp(JobLoader.Reader r, YamlMap apps, string key)
    {
        var m = r.SubMap(apps, key, required: true, ["name", "icon", "detect_name", "detect_services", "min_version",
            "blob_folder", "blob_folder_arm64", "version_discovery", "main_file", "main_pattern", "main_file_arm64",
            "companion_patterns", "args", "signer", "script_sha256", "success_codes", "timeout_minutes", "supported_architectures"]);
        if (m is null) return null;
        int errors = r.Errors.Count;

        string name = r.Text(m, "name", required: true) ?? "";
        string detect = r.Text(m, "detect_name", required: true) ?? "";
        string folder = r.Text(m, "blob_folder", required: true) ?? "";
        if (folder.Length > 0 && !SafeFolder(folder)) r.Error(m, "blob_folder", "must be a folder path in the container like 'X64 Intel/FalconSensor_Windows'");
        string? folderArm = r.Text(m, "blob_folder_arm64");
        if (folderArm is not null && !SafeFolder(folderArm)) r.Error(m, "blob_folder_arm64", "must be a folder path in the container");

        string main = r.Text(m, "main_file", required: true) ?? "";
        if (main.Length > 0 && !InstallerName(main)) r.Error(m, "main_file", "must be a file name ending in .exe, .msi or .ps1");
        string? mainArm = r.Text(m, "main_file_arm64");
        if (mainArm is not null && !InstallerName(mainArm)) r.Error(m, "main_file_arm64", "must be a file name ending in .exe, .msi or .ps1");
        string? pattern = r.Text(m, "main_pattern");
        if (pattern is not null && !SafePattern(pattern)) r.Error(m, "main_pattern", "must be a pattern like *.exe");
        var companions = r.TextList(m, "companion_patterns") ?? [];
        foreach (var c in companions) if (!SafePattern(c)) r.Error(m, "companion_patterns", $"'{c}' must be a pattern like *.txt");

        string signer = r.Text(m, "signer", required: true) ?? "";
        if (signer.Length is > 0 and < 4) r.Error(m, "signer", "is too short to identify the vendor (e.g. CrowdStrike)");

        var hashes = r.TextList(m, "script_sha256") ?? [];
        foreach (var h in hashes) if (!Sha256Pattern().IsMatch(h)) r.Error(m, "script_sha256", $"'{h}' is not a SHA-256");
        if (main.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) && hashes.Count == 0)
            r.Warn(m, "script_sha256", $"is empty, so {main} will not run. The PC's log shows its SHA-256 to add here.");

        string args = r.Text(m, "args") ?? "";
        if (args.Contains("{cid_file}", StringComparison.Ordinal) && !companions.Any(c => c.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            r.Error(m, "args", "uses {cid_file}, so companion_patterns needs a *.txt pattern");

        var services = r.TextList(m, "detect_services") ?? [];
        foreach (var svc in services)
            if (svc.Length > 80 || svc.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' or ' ')))
                r.Error(m, "detect_services", $"'{svc}' is not a service name");

        var arch = r.TextList(m, "supported_architectures") ?? ["x64", "arm64"];
        foreach (var x in arch)
            if (!x.Equals("x64", StringComparison.OrdinalIgnoreCase) && !x.Equals("arm64", StringComparison.OrdinalIgnoreCase))
                r.Error(m, "supported_architectures", $"'{x}' must be x64 or arm64");

        var app = new AppCheck
        {
            Key = key,
            Name = name,
            Icon = PngName(r, m, "icon"),
            DetectName = detect,
            DetectServices = services,
            MinVersion = r.VersionValue(m, "min_version"),
            BlobFolder = folder.Trim('/'),
            BlobFolderArm64 = folderArm?.Trim('/'),
            VersionDiscovery = r.Bool(m, "version_discovery") ?? true,
            MainFile = main,
            MainPattern = pattern,
            MainFileArm64 = mainArm,
            CompanionPatterns = companions,
            Args = args,
            Signer = signer,
            ScriptSha256 = hashes.Select(h => h.ToUpperInvariant()).ToList(),
            SuccessCodes = r.IntList(m, "success_codes") ?? [0, 3010, 1641],
            TimeoutMinutes = r.Int(m, "timeout_minutes", 1, 240) ?? 30,
            SupportedArchitectures = arch,
        };
        return r.Errors.Count == errors ? app : null;
    }

    private static string? PngName(JobLoader.Reader r, YamlMap map, string key)
    {
        string? v = r.Text(map, key);
        if (string.IsNullOrEmpty(v)) return null;
        if (v != Path.GetFileName(v) || !v.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            r.Error(map, key, "must be a .png file name in the package folder");
        return v;
    }

    private static bool InstallerName(string v) =>
        v == Path.GetFileName(v) && !v.Contains("..", StringComparison.Ordinal) &&
        (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || v.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || v.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase));

    /// <summary>A folder path inside the container: no "..", no query characters, no backslashes.</summary>
    internal static bool SafeFolder(string v)
    {
        v = v.Trim('/');
        if (v.Length is 0 or > 400) return false;
        if (v.IndexOfAny(['?', '#', '\\', '%', '"', '*', '<', '>', '|']) >= 0) return false;
        return v.Split('/').All(part => part.Length > 0 && part != "." && part != ".." && part.Trim() == part);
    }

    private static bool SafePattern(string v) =>
        v.Length is > 0 and <= 64 && v == Path.GetFileName(v) && v.IndexOfAny(['?', '/', '\\', '"']) < 0;

    /// <summary>secrets.yaml: "name: value" lines. Kept on the PC where only SYSTEM and Administrators can read it.</summary>
    public static IReadOnlyDictionary<string, string> ParseSecrets(string text)
    {
        var root = YamlLite.Parse(text);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in root.Entries)
        {
            if (kv.Value is not YamlScalar s || s.IsNull) throw new YamlException($"'{kv.Key}' must be a single value", kv.Value.Line);
            result[kv.Key] = s.Value.Trim();
        }
        return result;
    }

    /// <summary>
    /// The SAS token from what was pasted: a bare token ("sv=...&amp;sig=..."), the same with a leading '?', or the full
    /// link as the Windows Setup Assistant keeps it ("https://account.blob.core.windows.net/container?sv=...").
    /// </summary>
    public static string NormalizeSas(string value)
    {
        value = value.Trim().Trim('"', '\'');
        int q = value.IndexOf('?', StringComparison.Ordinal);
        return q >= 0 ? value[(q + 1)..] : value;
    }

    /// <summary>Null if the token looks complete; otherwise why not (never quotes the token).</summary>
    public static string? SasProblem(string token)
    {
        var parts = token.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        if (!parts.TryGetValue("sig", out var sig)) return "the key has no signature (sig=)";
        string raw = Uri.UnescapeDataString(sig);
        if (raw.Length < 40) return $"the key's signature is only {raw.Length} characters (a full one is about 44): it looks cut off or masked";
        if (!parts.ContainsKey("sv")) return "the key has no version (sv=)";
        if (parts.TryGetValue("se", out var se) && DateTimeOffset.TryParse(Uri.UnescapeDataString(se), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var expiry) && expiry < DateTimeOffset.UtcNow)
            return $"the key expired on {expiry:yyyy-MM-dd}";
        return null;
    }

    /// <summary>Names used as {secret:name} in a value.</summary>
    public static IEnumerable<string> SecretNames(string value) => SecretRef().Matches(value).Select(m => m.Groups[1].Value);

    /// <summary>Replaces every {secret:name}. Throws <see cref="KeyNotFoundException"/> naming the missing secret (never its value).</summary>
    public static string ExpandSecrets(string value, IReadOnlyDictionary<string, string> secrets) =>
        SecretRef().Replace(value, m => secrets.TryGetValue(m.Groups[1].Value, out var v)
            ? v
            : throw new KeyNotFoundException($"{SecretsFileName} has no '{m.Groups[1].Value}'"));

    private static HealthLoadResult Fail(string message) => new(null, [message], []);
}
