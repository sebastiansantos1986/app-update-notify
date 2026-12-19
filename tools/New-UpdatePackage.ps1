<#
.SYNOPSIS
  Turns a job folder into an Intune package: checks it, adds UpdateNotify.exe, writes the detection
  script and builds the .intunewin. Prints the exact Intune settings to use.

.EXAMPLE
  .\tools\New-UpdatePackage.ps1 -JobFolder .\examples\forcepoint-vpn

.PARAMETER JobFolder
  Folder with job.yaml, the installer and any scripts the job names.

.PARAMETER UpdateNotifyExe
  UpdateNotify.exe from the latest build. Default: UpdateNotify.exe next to this script's folder, or in the job folder.

.PARAMETER IntuneWinAppUtil
  Microsoft's IntuneWinAppUtil.exe. Default: found in PATH or next to this script. Without it, everything
  except the .intunewin is still done.

.PARAMETER OutFolder
  Where the .intunewin and detection script go. Default: <JobFolder>\..\out\<job id>
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $JobFolder,
    [string] $UpdateNotifyExe,
    [string] $IntuneWinAppUtil,
    [string] $OutFolder
)
$ErrorActionPreference = 'Stop'

$JobFolder = (Resolve-Path $JobFolder).Path
$jobYaml = Join-Path $JobFolder 'job.yaml'
if (-not (Test-Path $jobYaml)) { throw "No job.yaml in $JobFolder" }

# 1. UpdateNotify.exe into the package
if (-not $UpdateNotifyExe) {
    $candidates = @((Join-Path (Split-Path $PSScriptRoot) 'UpdateNotify.exe'), (Join-Path $PSScriptRoot 'UpdateNotify.exe'), (Join-Path $JobFolder 'UpdateNotify.exe'))
    $UpdateNotifyExe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $UpdateNotifyExe -or -not (Test-Path $UpdateNotifyExe)) { throw 'UpdateNotify.exe not found. Pass -UpdateNotifyExe <path to the exe from the latest build>.' }
$packageExe = Join-Path $JobFolder 'UpdateNotify.exe'
if ((Resolve-Path $UpdateNotifyExe).Path -ne $packageExe) { Copy-Item $UpdateNotifyExe $packageExe -Force }
Write-Host "UpdateNotify $((Get-Item $packageExe).VersionInfo.FileVersion) is in the package."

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
    & $IntuneWinAppUtil -c $JobFolder -s 'UpdateNotify.exe' -o $OutFolder -q | Out-Host
    $built = Join-Path $OutFolder 'UpdateNotify.intunewin'
    $final = Join-Path $OutFolder "$id.intunewin"
    if (Test-Path $built) { Move-Item $built $final -Force; Write-Host "Built $final" }
} else {
    Write-Warning "IntuneWinAppUtil.exe not found: no .intunewin built. Get it from https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool and run again, or pass -IntuneWinAppUtil."
}

Write-Host ""
Write-Host "Intune settings (Apps > Windows > Add > Windows app (Win32)):" -ForegroundColor Cyan
Write-Host "  App package file:          $id.intunewin"
Write-Host "  Install command:           UpdateNotify.exe install"
Write-Host "  Uninstall command:         UpdateNotify.exe reset --id $id     (forgets the job; does not remove the app)"
Write-Host "  Install behavior:          System"
Write-Host "  Device restart behavior:   No specific action   (UpdateNotify handles the restart and tells the user)"
Write-Host "  Return codes:              keep the defaults (0 success, 3010 soft reboot, 1603 failed)"
Write-Host "  Detection rules:           custom script $(Join-Path $OutFolder "Detect-$id.ps1")"
Write-Host "                             (run as 32-bit: No, enforce signature check: No)"
