<#
  Forcepoint VPN Client: runs as SYSTEM just before ForcepointNotify restarts the PC.

  1. Backs up the VPN configuration (gateways) so After-Install.ps1 can put it back.
  2. Stops the client and deletes the old sgipsecvpn service through Windows. Forcepoint's script only
     removes the service's registry key, which left it "marked for deletion" and made the next install
     fail with error 1923/1920.
  3. Runs Forcepoint's own clean-up, forcepoint_vpn_client_uninstaller.ps1 (KB 000012180): removes the
     old client, its virtual adapter, its drivers and registry entries.
  The restart that follows releases the removed drivers, so 6.12.1 installs cleanly afterwards.

  ForcepointNotify sets: FORCEPOINTNOTIFY_JOB_DIR, FORCEPOINTNOTIFY_LOGS, FORCEPOINTNOTIFY_PACKAGE. Output goes to its log.
#>
$ErrorActionPreference = 'Continue'

$configDir = Join-Path $env:ProgramData 'Forcepoint\VPN Client'
$backupDir = Join-Path $env:FORCEPOINTNOTIFY_JOB_DIR 'ConfigBackup'
$cleanup   = Join-Path $env:FORCEPOINTNOTIFY_PACKAGE 'forcepoint_vpn_client_uninstaller.ps1'

if (-not (Test-Path $cleanup)) {
    Write-Output "forcepoint_vpn_client_uninstaller.ps1 is missing from the package; nothing removed."
    exit 1
}

# 1. Back up the configuration once (a backup from an earlier attempt is kept: the folder may be empty now)
if ((Test-Path (Join-Path $configDir '*')) -and -not (Test-Path $backupDir)) {
    Copy-Item -Path $configDir -Destination $backupDir -Recurse -Force
    Write-Output "Backed up $configDir to $backupDir"
} elseif (Test-Path $backupDir) {
    Write-Output "Keeping the configuration backup from an earlier attempt"
} else {
    Write-Output "No VPN configuration found to back up"
}

# 2. Stop the client and delete the old service through Windows
Stop-Service -Name sgipsecvpn -Force -ErrorAction SilentlyContinue
Get-Process -Name sggui, sgpm, sgvpn, sgcrypto -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
& sc.exe query sgipsecvpn *> $null
if ($LASTEXITCODE -ne 1060) {
    & sc.exe delete sgipsecvpn | ForEach-Object { Write-Output "sc delete: $_" }
}

# 3. Forcepoint's clean-up (KB 000012180)
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$p = Start-Process -FilePath $ps -ArgumentList "-ExecutionPolicy Bypass -NoProfile -NonInteractive -File `"$cleanup`"" `
     -WorkingDirectory $env:FORCEPOINTNOTIFY_LOGS -WindowStyle Hidden -PassThru
if (-not $p.WaitForExit(20 * 60 * 1000)) {
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    Write-Output "Forcepoint's clean-up did not finish within 20 minutes"
    exit 1
}
Write-Output "Forcepoint's clean-up finished (exit $($p.ExitCode)); details in C:\Windows\Temp\fp_trace.log"
exit 0
