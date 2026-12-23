namespace ForcepointNotify.Core.Health;

/// <summary>
/// health.yaml: which agents every PC must have, where their installers are in blob storage, and how long users
/// get to restart. Read by "ForcepointNotify.exe health-*". Field names follow the Windows Setup Assistant's apps.yaml.
/// </summary>
public sealed record HealthSpec
{
    /// <summary>Job id; the PC keeps its files in C:\ProgramData\ForcepointNotify\&lt;id&gt;.</summary>
    public string Id { get; init; } = "health";

    /// <summary>Hours between checks (also runs at every startup).</summary>
    public int CheckEveryHours { get; init; } = 4;

    /// <summary>Days users get to restart once a restart is needed.</summary>
    public int GraceDays { get; init; } = 2;

    /// <summary>The last part of the grace period, in minutes: the warning that can't be postponed.</summary>
    public int FinalWarningMinutes { get; init; } = 60;

    /// <summary>Hours between reminders while a restart is pending ("Remind me in 4 hours").</summary>
    public int RemindEveryHours { get; init; } = 4;

    /// <summary>True: closing the corner notice during the final hour restarts the PC at once (the notice says so).</summary>
    public bool CloseFinalToastRestarts { get; init; } = true;

    public HealthScreensSpec Screens { get; init; } = new();
    public BlobSpec Blob { get; init; } = new();
    public IReadOnlyList<AppCheck> Apps { get; init; } = [];
    public WindowsUpdateCheck? WindowsUpdates { get; init; }
}

public sealed record HealthScreensSpec
{
    public string AppTitle { get; init; } = "IT Device Health";
    public string HelpText { get; init; } = "Questions? Contact the IT Service Desk.";
    public string Accent { get; init; } = "#1D252C";
    public string? Logo { get; init; }
}

public sealed record BlobSpec
{
    /// <summary>https://&lt;account&gt;.blob.core.windows.net/&lt;container&gt;</summary>
    public string ContainerUrl { get; init; } = "";

    /// <summary>SAS token (without '?'). Normally "{secret:blob_sas}", read from secrets.yaml on the PC.</summary>
    public string Sas { get; init; } = "";

    /// <summary>Folder in the container for logs: &lt;logs_folder&gt;/&lt;computer name&gt;/&lt;time&gt;-health.log. Empty: no upload.</summary>
    public string? LogsFolder { get; init; }
}

/// <summary>One agent that must be installed and running.</summary>
public sealed record AppCheck
{
    /// <summary>Key in health.yaml (e.g. crowdstrike); used in logs and the state file.</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }

    /// <summary>A .png in the package shown next to the name.</summary>
    public string? Icon { get; init; }

    /// <summary>Installed when an "Uninstall" entry's DisplayName starts with this.</summary>
    public required string DetectName { get; init; }

    /// <summary>At least one of these services must exist (and one must run). Empty: not checked.</summary>
    public IReadOnlyList<string> DetectServices { get; init; } = [];

    /// <summary>The installed version must be at least this (and at least the newest ready version folder).</summary>
    public Version? MinVersion { get; init; }

    public required string BlobFolder { get; init; }
    public string? BlobFolderArm64 { get; init; }

    /// <summary>True: use the highest "1.2.3" subfolder that has a release-ready marker; else the files in blob_folder.</summary>
    public bool VersionDiscovery { get; init; } = true;

    public required string MainFile { get; init; }
    public string? MainPattern { get; init; }
    public string? MainFileArm64 { get; init; }
    public IReadOnlyList<string> CompanionPatterns { get; init; } = [];

    /// <summary>Arguments. {cid_file}: text of the first companion .txt file. {secret:name}: from secrets.yaml. {dir}: download folder.</summary>
    public string Args { get; init; } = "";

    /// <summary>The installer (.exe/.msi) must be signed, and the signer's name must contain this, e.g. "CrowdStrike".</summary>
    public required string Signer { get; init; }

    /// <summary>A .ps1 main file runs only if its SHA-256 is in this list (scripts are not signed by the vendor).</summary>
    public IReadOnlyList<string> ScriptSha256 { get; init; } = [];

    public IReadOnlyList<int> SuccessCodes { get; init; } = [0, 3010, 1641];

    /// <summary>x64 and/or arm64 (default both). On other PCs the app is not checked or shown.</summary>
    public IReadOnlyList<string> SupportedArchitectures { get; init; } = ["x64", "arm64"];

    public bool Supports(bool arm64) => SupportedArchitectures.Contains(arm64 ? "arm64" : "x64", StringComparer.OrdinalIgnoreCase);
    public int TimeoutMinutes { get; init; } = 30;
}

/// <summary>The "Windows updates" row: compliant unless Windows says updates are waiting for a restart.</summary>
public sealed record WindowsUpdateCheck
{
    public string Name { get; init; } = "Windows updates";
    public string? Icon { get; init; }
}
