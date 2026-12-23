<#
.SYNOPSIS
  Turns a job folder into an Intune package: checks it, adds ForcepointNotify.exe, writes the detection
  script and builds the .intunewin. Prints the exact Intune settings to use.

.EXAMPLE
  .\tools\New-UpdatePackage.ps1 -JobFolder .\examples\forcepoint-vpn

.PARAMETER JobFolder
  Folder with job.yaml, the installer and any scripts the job names.

.PARAMETER ForcepointNotifyExe
  ForcepointNotify.exe from the latest build. Default: ForcepointNotify.exe next to this script's folder, or in the job folder.

.PARAMETER IntuneWinAppUtil
  Microsoft's IntuneWinAppUtil.exe. Default: found in PATH or next to this script. Without it, everything
  except the .intunewin is still done.

.PARAMETER OutFolder
  Where the .intunewin and detection script go. Default: <JobFolder>\..\out\<job id>
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $JobFolder,
    [string] $ForcepointNotifyExe,
    [string] $IntuneWinAppUtil,
    [string] $OutFolder
)
$ErrorActionPreference = 'Stop'

$JobFolder = (Resolve-Path $JobFolder).Path
$jobYaml = Join-Path $JobFolder 'job.yaml'
if (-not (Test-Path $jobYaml)) { throw "No job.yaml in $JobFolder" }

# 1. ForcepointNotify.exe into the package
if (-not $ForcepointNotifyExe) {
    $candidates = @((Join-Path (Split-Path $PSScriptRoot) 'ForcepointNotify.exe'), (Join-Path $PSScriptRoot 'ForcepointNotify.exe'), (Join-Path $JobFolder 'ForcepointNotify.exe'))
    $ForcepointNotifyExe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $ForcepointNotifyExe -or -not (Test-Path $ForcepointNotifyExe)) { throw 'ForcepointNotify.exe not found. Pass -ForcepointNotifyExe <path to the exe from the latest build>.' }
$packageExe = Join-Path $JobFolder 'ForcepointNotify.exe'
if ((Resolve-Path $ForcepointNotifyExe).Path -ne $packageExe) { Copy-Item $ForcepointNotifyExe $packageExe -Force }
Write-Host "ForcepointNotify $((Get-Item $packageExe).VersionInfo.FileVersion) is in the package."

# 2. Check job.yaml and the files it names (piped so PowerShell waits for the output)
& $packageExe validate $jobYaml | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'job.yaml or the package has problems (see above). Nothing was built.' }

$id = (Select-String -Path $jobYaml -Pattern '^id:\s*(\S+)').Matches[0].Groups[1].Value.Trim("'", '"')
if (-not $OutFolder) { $OutFolder = Join-Path (Split-Path $JobFolder) "out\$id" }
New-Item -ItemType Directory -Path $OutFolder -Force | Out-Null

# 3. Detection script (kept out of the package folder)
& $packageExe detect-script $jobYaml | Out-Host
Move-Item (Join-Path $JobFolder "Detect-$id.ps1") (Join-Path $OutFolder "Detect-$id.ps1") -Force

# 4. .intunewin
if (-not $IntuneWinAppUtil) {
    $IntuneWinAppUtil = @((Get-Command IntuneWinAppUtil.exe -ErrorAction SilentlyContinue).Source, (Join-Path $PSScriptRoot 'IntuneWinAppUtil.exe')) |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if ($IntuneWinAppUtil) {
    & $IntuneWinAppUtil -c $JobFolder -s 'ForcepointNotify.exe' -o $OutFolder -q | Out-Host
    $built = Join-Path $OutFolder 'ForcepointNotify.intunewin'
    $final = Join-Path $OutFolder "$id.intunewin"
    if (Test-Path $built) { Move-Item $built $final -Force; Write-Host "Built $final" }
} else {
    Write-Warning "IntuneWinAppUtil.exe not found: no .intunewin built. Get it from https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool and run again, or pass -IntuneWinAppUtil."
}

Write-Host ""
Write-Host "Intune settings (Apps > Windows > Add > Windows app (Win32)):" -ForegroundColor Cyan
Write-Host "  App package file:          $id.intunewin"
Write-Host "  Install command:           ForcepointNotify.exe install"
Write-Host "  Uninstall command:         ForcepointNotify.exe reset --id $id     (forgets the job; does not remove the app)"
Write-Host "  Install behavior:          System"
Write-Host "  Device restart behavior:   No specific action   (ForcepointNotify handles the restart and tells the user)"
Write-Host "  Return codes:              keep the defaults (0 success, 3010 soft reboot, 1603 failed)"
Write-Host "  Detection rules:           custom script $(Join-Path $OutFolder "Detect-$id.ps1")"
Write-Host "                             (run as 32-bit: No, enforce signature check: No)"
