namespace ForcepointNotify.Core.Health;

/// <summary>
/// The Intune detection script for the health check package: "installed" when this exe version and this exact
/// health.yaml are in the PC's package folder and the check's scheduled task exists. A new exe or a changed
/// health.yaml makes Intune install the package again.
/// </summary>
public static class HealthDetectScript
{
    public static string Build(string id, string exeVersion, string healthYamlSha256) => $$"""
        # Intune detection for the ForcepointNotify health check '{{id}}'. Written by ForcepointNotify.exe health-detect-script.
        # Installed = ForcepointNotify.exe {{exeVersion}} and this health.yaml in the package folder, and the check's task exists.
        $ErrorActionPreference = 'SilentlyContinue'
        $pkg = Join-Path $env:ProgramData 'ForcepointNotify\{{id}}\package'
        $exe = Get-Item -LiteralPath (Join-Path $pkg 'ForcepointNotify.exe')
        if (-not $exe -or $exe.VersionInfo.FileVersion -ne '{{exeVersion}}') { exit 1 }
        $yaml = Get-FileHash -LiteralPath (Join-Path $pkg 'health.yaml') -Algorithm SHA256
        if (-not $yaml -or $yaml.Hash -ne '{{healthYamlSha256.ToUpperInvariant()}}') { exit 1 }
        & "$env:SystemRoot\System32\schtasks.exe" /Query /TN '\ForcepointNotify\{{id}} agent' *> $null
        if ($LASTEXITCODE -ne 0) { exit 1 }
        Write-Output 'Health check {{id}} is installed'
        exit 0

        """.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
}
