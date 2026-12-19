<#
  Forcepoint VPN Client: runs as SYSTEM after 6.12.1 installed (after the restart).
  Puts back the configuration (gateways) that Before-Restart.ps1 saved, then removes the backup.
#>
$ErrorActionPreference = 'Continue'

$configDir = Join-Path $env:ProgramData 'Forcepoint\VPN Client'
$backupDir = Join-Path $env:UPDATENOTIFY_JOB_DIR 'ConfigBackup'

if (-not (Test-Path $backupDir)) {
    Write-Output "No configuration backup to restore"
    exit 0
}

Stop-Service -Name sgipsecvpn -Force -ErrorAction SilentlyContinue
Get-Process -Name sggui, sgpm -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $configDir -Force | Out-Null
Copy-Item -Path (Join-Path $backupDir '*') -Destination $configDir -Recurse -Force
Start-Service -Name sgipsecvpn -ErrorAction SilentlyContinue
Remove-Item -Path $backupDir -Recurse -Force -ErrorAction SilentlyContinue
Write-Output "Restored the VPN configuration to $configDir"
exit 0
