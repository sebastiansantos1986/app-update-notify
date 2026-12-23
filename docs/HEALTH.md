# Forcepoint Notify Health (device health check)

ForcepointNotify can also keep the required security agents on every PC. One Intune app installs a small scheduled
check that runs as SYSTEM **at startup and every 4 hours**:

1. For each app in `health.yaml` (CrowdStrike Falcon, Forcepoint DSE, BeyondTrust EPM, ...) it checks the
   Uninstall entry, the version and the services.
2. A stopped service is started. A missing, broken or out-of-date agent is installed from blob storage:
   the newest `1.2.3` folder with a `release-ready` (or `.release-ready`) marker, or the files in the app's folder.
   Every `.exe` and `.msi` must have a valid signature from the vendor in `signer`; a `.ps1` must match a hash in
   `script_sha256`. Anything else is refused, so a file swapped in blob storage never runs.
3. If an installer asks for a restart (3010/1641), or Windows Update is waiting for one, the user gets the
   compliance window and a reminder every 4 hours. They have **2 days** (`grace_days`).
4. The last hour (`final_warning_minutes`) is a warning that can't be postponed. It stays on top and can be dragged
   aside. Closing it shows a corner notice with the same timer; closing that notice restarts the PC at once
   (`close_final_toast_restarts: false` turns that off).
5. At the deadline the PC restarts. After the restart the user sees "Your PC is compliant" once.
6. Each check uploads its log to `<logs_folder>/<computer name>/<time>-health.log` in the same container.

Windows updates themselves are installed by your Intune update rings; the check only reports and enforces the
restart. Set the ring's restart deadline a little longer than the grace period (e.g. 3 days) so the health check's
screens come first.

## What users see

The window title is **IT Device Health**. All screens are in the [README](../README.md#forcepoint-notify-health-it-device-health):

| Restart needed | Check my device (Company Portal) |
|---|---|
| <img src="images/health/2-health-window.png" width="380"> | <img src="images/health/6-check-running.png" width="380"> |
| <img src="images/health/3-health-final-warning.png" width="380"> | <img src="images/health/7-check-done.png" width="380"> |

## Files

| File | Where | What |
|---|---|---|
| `ForcepointNotify.exe` | package | the program |
| `health.yaml` | package (and this repo) | apps, blob folders, grace period. **No keys or tokens**: they are refused. |
| `secrets.yaml` | package only, never the repo | `blob_sas: '...'` and any `{secret:name}` used in `args` |
| `*.png` | package | icons named in `health.yaml` |

On the PC: `C:\ProgramData\ForcepointNotify\health\` with `package\`, `logs\health.log`, `health-state.json`, and
`secrets\` and `downloads\`, which only SYSTEM and Administrators can read.

## Commands

```powershell
.\ForcepointNotify.exe health-validate | Out-Host        # checks health.yaml; with secrets.yaml here, lists what each app would install
.\ForcepointNotify.exe health-preview                     # every screen with sample results; nothing is installed or restarted
.\ForcepointNotify.exe health-detect-script | Out-Host    # writes Detect-health.ps1 for Intune
.\ForcepointNotify.exe health-status | Out-Host           # on a PC: what the last check found
```

## Intune Win32 app

| Setting | Value |
|---|---|
| Install command | `ForcepointNotify.exe health-install` |
| Uninstall command | `ForcepointNotify.exe reset --id health` |
| Install behavior | System |
| Device restart behavior | No specific action |
| Detection | custom script `Detect-health.ps1` (run as 64-bit: No, enforce signature: No) |
| Assignment | Required, devices or users |

`health-install` copies the package to the PC, registers the two scheduled tasks (`\ForcepointNotify\health agent` as
SYSTEM, `\ForcepointNotify\health screens` for the signed-in user) and starts the first check. A new exe or a changed
`health.yaml` changes the detection script, so Intune installs the new package.

## A new agent version

Upload the new version folder (for example `X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.800/`) and upload the
`release-ready` marker last. PCs with an older version update at their next check. Nothing changes in Intune.
