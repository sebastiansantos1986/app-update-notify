namespace ForcepointNotify.Core;

/// <summary>
/// One update job, read from job.yaml. Everything an admin configures lives here; the code has
/// no app-specific knowledge. See docs/JOB-YAML.md for every setting.
/// </summary>
public sealed record JobSpec
{
    /// <summary>Unique name of this job, e.g. forcepoint-vpn-6.12.1. Letters, digits, '.', '-' and '_'.</summary>
    public required string Id { get; init; }

    /// <summary>Full app name shown to users, e.g. "Forcepoint VPN Client".</summary>
    public required string AppName { get; init; }

    /// <summary>Short name used in sentences, e.g. "VPN" ("Your VPN needs an update").</summary>
    public required string ShortName { get; init; }

    /// <summary>Version being installed, shown to users ("Updating to 6.12.1").</summary>
    public required string TargetVersion { get; init; }

    public required DetectSpec Detect { get; init; }
    public required InstallSpec Install { get; init; }
    public required FallbackSpec IfInstallFails { get; init; }

    /// <summary>
    /// When the install worked but the installer says a restart is needed (exit 3010 or 1641): true (default) shows
    /// the user the same notice and countdown and restarts at the set time (timings from if_install_fails);
    /// false just reports "restart pending" to Intune.
    /// </summary>
    public bool PromptForRestart { get; init; } = true;
    public required ScreensSpec Screens { get; init; }
}

/// <summary>How to tell that the target version is installed (used before and after installing, and by the Intune detection script).</summary>
public sealed record DetectSpec
{
    /// <summary>A file whose version is checked, e.g. the app's main .exe. Optional if <see cref="MsiProductCode"/> is set.</summary>
    public string? File { get; init; }

    /// <summary>Lowest file version that counts as up to date (default: <see cref="JobSpec.TargetVersion"/>).</summary>
    public Version? MinVersion { get; init; }

    /// <summary>MSI product code that must be registered as installed, e.g. {AB81D157-...}. Optional.</summary>
    public string? MsiProductCode { get; init; }
}

public sealed record InstallSpec
{
    /// <summary>Installer file name inside the package folder (.exe or .msi).</summary>
    public required string File { get; init; }

    /// <summary>Expected SHA-256 of the installer; the job refuses to run a file that doesn't match.</summary>
    public required string Sha256 { get; init; }

    /// <summary>Command-line arguments. Placeholders: {logs}, {package}, {id}.</summary>
    public string Args { get; init; } = "";

    public IReadOnlyList<int> SuccessCodes { get; init; } = [0, 3010, 1641];

    public int TimeoutMinutes { get; init; } = 30;

    /// <summary>Try a plain silent install first (users see nothing if it works).</summary>
    public bool TryFirst { get; init; } = true;

    /// <summary>Optional: how to notice that the installer is stuck, so it is stopped early instead of hanging.</summary>
    public BlockedSpec? BlockedWhen { get; init; }
}

public sealed record BlockedSpec
{
    /// <summary>Log file pattern to watch, e.g. {logs}\install_*BasePackageX64*.log (wildcards in the file name only).</summary>
    public required string LogFiles { get; init; }

    /// <summary>Text that means "stuck", e.g. "Stopping installation to prevent damage".</summary>
    public required string LogText { get; init; }

    /// <summary>Extra processes to stop when blocked (the installer's own process tree is always stopped), e.g. msiexec.exe.</summary>
    public IReadOnlyList<string> StopProcesses { get; init; } = [];
}

public enum FallbackAction
{
    /// <summary>Report the failure to Intune; nothing else happens.</summary>
    Fail,

    /// <summary>Tell the user, restart the PC at a set time (or sooner if they choose), install after the restart.</summary>
    RestartAndRetry,
}

public sealed record FallbackSpec
{
    public FallbackAction Action { get; init; } = FallbackAction.Fail;

    /// <summary>PowerShell script (in the package) run as SYSTEM just before the restart, e.g. a vendor cleanup.</summary>
    public string? BeforeRestart { get; init; }

    /// <summary>PowerShell script (in the package) run as SYSTEM after the install succeeds, e.g. restore settings.</summary>
    public string? AfterInstall { get; init; }

    /// <summary>Minutes from the first notice to the automatic restart.</summary>
    public int RestartInMinutes { get; init; } = 60;

    /// <summary>Length of the final countdown before the restart (shown on top, can't be closed).</summary>
    public int CountdownMinutes { get; init; } = 15;

    /// <summary>Minutes between reminders while the restart is still pending (0 = no reminders).</summary>
    public int RemindEveryMinutes { get; init; } = 15;
}

public sealed record ScreensSpec
{
    /// <summary>Title bar text on every screen.</summary>
    public string AppTitle { get; init; } = "IT Software Updates";

    /// <summary>Line at the bottom of the screens, e.g. who to contact.</summary>
    public string HelpText { get; init; } = "Questions? Contact the IT Service Desk.";

    /// <summary>Colour of the main buttons, #RRGGBB.</summary>
    public string Accent { get; init; } = "#1D252C";

    /// <summary>A .png in the package to use as the logo. Empty: the built-in Forcepoint logo.</summary>
    public string? Logo { get; init; }

    /// <summary>Full path of the app's program, for the "Open" button on the done screen. Empty: no button.</summary>
    public string? OpenApp { get; init; }

    /// <summary>Arguments for <see cref="OpenApp"/>, e.g. --logon.</summary>
    public string OpenAppArgs { get; init; } = "";

    /// <summary>
    /// Start <see cref="OpenApp"/> for the signed-in user when the update is done, if it isn't already running in their
    /// session. For apps whose installer starts their window as SYSTEM, where nobody can see it.
    /// </summary>
    public bool StartAppAfterInstall { get; init; }

    /// <summary>How long the before-restart step usually takes, for the "Getting ready to restart" timer.</summary>
    public int PrepareMinutes { get; init; } = 3;

    /// <summary>Optional text overrides. Placeholders: {app}, {short}, {version}, {time}.</summary>
    public string? NoticeTitle { get; init; }
    public string? NoticeText { get; init; }
    public string? DoneText { get; init; }
    public string? FailedText { get; init; }
}
