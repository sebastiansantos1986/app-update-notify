using System.Diagnostics;
using Microsoft.Win32;
using ForcepointNotify.Core;

namespace ForcepointNotify.Engine;

/// <summary>Checks the job's "detect" rules (the same rules the generated Intune detection script uses).</summary>
public static class Detector
{
    public static bool IsUpToDate(DetectSpec d, out string detail)
    {
        var parts = new List<string>();
        bool ok = true;
        if (d.MsiProductCode is { } code)
        {
            bool registered = IsMsiRegistered(code);
            parts.Add(registered ? $"MSI {code} is installed" : $"MSI {code} is not installed");
            ok &= registered;
        }
        if (d.File is { } file && d.MinVersion is { } min)
        {
            var v = FileVersion(file);
            if (v is null) { parts.Add($"{file} not found"); ok = false; }
            else
            {
                parts.Add($"{Path.GetFileName(file)} is {v} (need {min} or newer)");
                ok &= v >= min;
            }
        }
        detail = string.Join("; ", parts);
        return ok;
    }

    /// <summary>The version currently installed, for the screens ("You have 6.11"). Null if the file isn't there.</summary>
    public static string? CurrentVersion(DetectSpec d) => d.File is { } f ? FileVersion(f)?.ToString() : null;

    public static Version? FileVersion(string file)
    {
        if (!File.Exists(file)) return null;
        var vi = FileVersionInfo.GetVersionInfo(file);
        return new Version(vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart, vi.FilePrivatePart);
    }

    private static bool IsMsiRegistered(string productCode)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = hklm.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{productCode}");
            if (key is not null) return true;
        }
        return false;
    }
}
