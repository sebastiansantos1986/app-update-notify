using System.Globalization;
using System.Text.RegularExpressions;

namespace ForcepointNotify.Core.Health;

/// <summary>The files to download for one app: the installer and its companions, from one folder of the container.</summary>
public sealed record BlobPick(string Folder, Version? Version, string MainBlob, IReadOnlyList<string> Companions)
{
    public string MainFileName => MainBlob[(MainBlob.LastIndexOf('/') + 1)..];
}

/// <summary>
/// Picks which files to install from a blob listing, the way the Windows Setup Assistant does: the highest
/// "1.2.3" subfolder that has a release-ready marker (release-ready or .release-ready), or else the files
/// directly in the app's folder. So a new version is just a new folder plus its marker, uploaded last.
/// </summary>
public static partial class BlobPicker
{
    public static readonly string[] ReadyMarkers = ["release-ready", ".release-ready"];

    [GeneratedRegex(@"^\d{1,9}(\.\d{1,9}){1,3}$")]
    private static partial Regex VersionFolder();

    public static string RootFolder(AppCheck app, bool arm64) => arm64 && app.BlobFolderArm64 is { } a ? a : app.BlobFolder;

    /// <summary>
    /// <paramref name="blobNames"/>: full blob names under <see cref="RootFolder"/> (as listed with that prefix).
    /// Returns null and a reason when nothing usable is there.
    /// </summary>
    public static BlobPick? Pick(AppCheck app, bool arm64, IEnumerable<string> blobNames, out string? problem)
    {
        string root = RootFolder(app, arm64);
        string mainFile = arm64 && app.MainFileArm64 is { } m ? m : app.MainFile;
        string prefix = root + "/";
        var relative = blobNames
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => n[prefix.Length..])
            .Where(n => n.Length > 0)
            .ToList();

        string folder = root;
        Version? version = null;
        if (app.VersionDiscovery)
        {
            var ready = relative
                .Select(n => n.Split('/'))
                .Where(p => p.Length == 2 && VersionFolder().IsMatch(p[0]) && ReadyMarkers.Contains(p[1], StringComparer.OrdinalIgnoreCase))
                .Select(p => p[0])
                .Distinct(StringComparer.Ordinal)
                .Select(f => (Folder: f, Version: Version.Parse(f)))
                .OrderByDescending(x => x.Version)
                .ToList();
            if (ready.Count > 0)
            {
                folder = $"{root}/{ready[0].Folder}";
                version = ready[0].Version;
            }
        }

        string sub = folder.Length > root.Length ? folder[(root.Length + 1)..] + "/" : "";
        var files = relative
            .Where(n => n.StartsWith(sub, StringComparison.Ordinal) && !n[sub.Length..].Contains('/'))
            .Select(n => n[sub.Length..])
            .Where(n => n.Length > 0)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? main = files.FirstOrDefault(f => f.Equals(mainFile, StringComparison.OrdinalIgnoreCase));
        string? pattern = arm64 && app.MainFileArm64 is not null ? null : app.MainPattern;
        main ??= pattern is null ? null : files.FirstOrDefault(f => Glob(f, pattern));
        if (main is null)
        {
            problem = files.Count == 0 ? $"no files in '{folder}'" : $"'{folder}' has no {mainFile}";
            return null;
        }

        var companions = files
            .Where(f => f != main && !ReadyMarkers.Contains(f, StringComparer.OrdinalIgnoreCase) && app.CompanionPatterns.Any(p => Glob(f, p)))
            .Select(f => $"{folder}/{f}")
            .ToList();
        problem = null;
        return new BlobPick(folder, version, $"{folder}/{main}", companions);
    }

    /// <summary>Case-insensitive file name match with * and ? wildcards.</summary>
    public static bool Glob(string name, string pattern)
    {
        string rx = "^" + Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(name, rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
