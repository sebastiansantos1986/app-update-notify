using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ForcepointNotify.Core.Health;

namespace ForcepointNotify.Health;

/// <summary>What is on the PC for one app: its "Uninstall" entry and its services.</summary>
public sealed record AppProbeResult(bool Installed, string? DisplayVersion, Version? Version, bool ServiceFound, bool ServiceRunning, IReadOnlyList<string> StoppedServices)
{
    /// <summary>True when the app needs no service, or one of its services runs.</summary>
    public bool Running(AppCheck app) => app.DetectServices.Count == 0 || ServiceRunning;

    /// <summary>Installed means the Uninstall entry and (if listed) a real service: an uninstaller can leave a stale entry behind.</summary>
    public bool Present(AppCheck app) => Installed && (app.DetectServices.Count == 0 || ServiceFound);
}

public static partial class AppProbe
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [GeneratedRegex(@"^\d+(\.\d+){0,3}")]
    private static partial Regex LeadingVersion();

    public static AppProbeResult Probe(AppCheck app)
    {
        string? display = null;
        Version? best = null;
        bool installed = false;
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var root = hklm.OpenSubKey(UninstallKey);
            if (root is null) continue;
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k?.GetValue("DisplayName") is not string dn || !dn.StartsWith(app.DetectName, StringComparison.OrdinalIgnoreCase)) continue;
                installed = true;
                string? dv = k.GetValue("DisplayVersion") as string;
                var v = ParseVersion(dv);
                if (display is null || (v is not null && (best is null || v > best))) { display = dv; best = v; }
            }
        }

        bool found = false, running = false;
        var stopped = new List<string>();
        foreach (var svc in app.DetectServices)
        {
            var s = Services.Query(svc);
            if (s is null) continue;
            found = true;
            if (s == Services.State.Running) running = true;
            else stopped.Add(svc);
        }
        return new AppProbeResult(installed, display, best, found, running, stopped);
    }

    /// <summary>"30.9.760", "7.20.17308.0", "25.8.840.0 (x64)" → a version; null if there are no digits at the start.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = LeadingVersion().Match(text.Trim());
        if (!m.Success) return null;
        string v = m.Value.Contains('.') ? m.Value : m.Value + ".0";
        return Version.TryParse(v, out var ver) ? ver : null;
    }

    public static string Describe(AppProbeResult p) =>
        $"installed={p.Installed} version={p.DisplayVersion ?? "-"} service found={p.ServiceFound} running={p.ServiceRunning}" +
        (p.StoppedServices.Count > 0 ? $" stopped=[{string.Join(", ", p.StoppedServices)}]" : "");
}

/// <summary>Service state and start, through the Service Control Manager (no extra packages, same in every language).</summary>
public static class Services
{
    public enum State { Stopped = 1, StartPending = 2, StopPending = 3, Running = 4, ContinuePending = 5, PausePending = 6, Paused = 7 }

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;

    /// <summary>Null if the service doesn't exist (or can't be opened).</summary>
    public static State? Query(string name)
    {
        IntPtr scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero) return null;
        try
        {
            IntPtr svc = OpenServiceW(scm, name, ServiceQueryStatus);
            if (svc == IntPtr.Zero) return null;
            try { return QueryServiceStatus(svc, out var st) ? (State)st.dwCurrentState : null; }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    /// <summary>Starts the service and waits up to <paramref name="wait"/> for it to run.</summary>
    public static bool TryStart(string name, TimeSpan wait)
    {
        IntPtr scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, name, ServiceStart | ServiceQueryStatus);
            if (svc == IntPtr.Zero) return false;
            try
            {
                StartServiceW(svc, 0, IntPtr.Zero); // fails harmlessly if it is already starting
                var until = DateTime.UtcNow + wait;
                while (DateTime.UtcNow < until)
                {
                    if (QueryServiceStatus(svc, out var st) && (State)st.dwCurrentState == State.Running) return true;
                    Thread.Sleep(1000);
                }
                return false;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, out SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(IntPtr service, uint argc, IntPtr argv);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}

/// <summary>Whether Windows has installed updates that are waiting for a restart.</summary>
public static class WindowsUpdateProbe
{
    /// <summary>Null when no restart is waiting; otherwise which flag says so (for the log).</summary>
    public static string? RestartPending()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            if (k is not null) return "Windows Update: RebootRequired";
        using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            if (k is not null) return "Component Based Servicing: RebootPending";
        if (WuApiRebootRequired() == true) return "Windows Update API: RebootRequired";
        return null;
    }

    /// <summary>Microsoft.Update.SystemInfo.RebootRequired: the Windows Update agent's own answer. Null if it can't be asked.</summary>
    private static bool? WuApiRebootRequired()
    {
        object? info = null;
        try
        {
            var type = Type.GetTypeFromProgID("Microsoft.Update.SystemInfo");
            if (type is null) return null;
            info = Activator.CreateInstance(type);
            if (info is null) return null;
            return type.InvokeMember("RebootRequired", System.Reflection.BindingFlags.GetProperty, null, info, null) as bool?;
        }
        catch (Exception e) when (e is COMException or System.Reflection.TargetInvocationException or MissingMethodException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (info is not null && Marshal.IsComObject(info)) Marshal.FinalReleaseComObject(info);
        }
    }

    public static bool IsArm64() => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    public static string Describe() => string.Create(CultureInfo.InvariantCulture, $"{Environment.OSVersion.VersionString} {RuntimeInformation.OSArchitecture}");
}
