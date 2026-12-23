<#
  Forcepoint VPN Client: runs as SYSTEM after 6.12.1 installed (after the restart).
  Puts back the configuration (gateways) that Before-Restart.ps1 saved, then removes the backup.
#>
$ErrorActionPreference = 'Continue'

$configDir = Join-Path $env:ProgramData 'Forcepoint\VPN Client'
$backupDir = Join-Path $env:FORCEPOINTNOTIFY_JOB_DIR 'ConfigBackup'

# The installer can start the VPN window (sggui.exe) as SYSTEM, in session 0 where nobody can see it, which keeps a
# hidden copy running. Stop it: ForcepointNotify starts the window for the signed-in user (start_app_after_install).
Get-Process -Name sggui -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq 0 } | ForEach-Object {
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    Write-Output "Stopped a hidden VPN window started as SYSTEM (PID $($_.Id))"
}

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
