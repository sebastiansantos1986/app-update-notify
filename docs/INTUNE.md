# Adding a job to Intune

`tools\New-UpdatePackage.ps1` prints these settings for your job. Use them like this:

**Apps > Windows > Add > Windows app (Win32)**

| Tab | Setting | Value |
|---|---|---|
| App information | App package file | `<id>.intunewin` |
| | Name | e.g. `Forcepoint VPN Client 6.12.1 (ForcepointNotify)` |
| Program | Install command | `ForcepointNotify.exe install` |
| | Uninstall command | `ForcepointNotify.exe reset --id <id>` (forgets the job; it doesn't remove the app) |
| | Install behavior | **System** |
| | Device restart behavior | **No specific action**. ForcepointNotify restarts the PC itself, after telling the user. |
| | Return codes | Keep the defaults: 0 success, 1707 success, 3010 soft reboot, 1641 hard reboot, 1618 retry. |
| Requirements | Architecture | x64 |
| | Minimum OS | Windows 10 1809 or later |
| Detection rules | Rules format | **Use a custom detection script**: `Detect-<id>.ps1` from the out folder |
| | Run script as 32-bit process | No |
| | Enforce script signature check | No |
| Assignments | Required | A pilot group first. Use device or user groups, as you usually do. |

## What Intune shows

| Exit code | Intune shows | Meaning |
|---|---|---|
| 0 | Installed | Installed silently, or was already up to date. |
| 3010 | Installed, restart pending | The user was told; the PC restarts at the set time and the update finishes after it. Intune checks detection again after the restart. |
| 1603 | Failed | The install failed and `if_install_fails.action` is `fail`, or the restart-and-retry path already failed twice on this PC, or the package is wrong (missing installer or wrong SHA-256). |

## Troubleshooting a PC

Run these on the PC, as an administrator:
- `C:\ProgramData\ForcepointNotify\<id>\logs\updatenotify.log`: every step, with times
- `C:\ProgramData\ForcepointNotify\<id>\logs\`: the installer's own logs, if `args` writes them to `{logs}`
- `ForcepointNotify.exe status | Out-Host`: where the job is
- Task Scheduler, folder `\ForcepointNotify`: the job's agent and screens tasks, while it waits for the restart
- `ForcepointNotify.exe reset --id <id> | Out-Host`: start the job again from scratch on this PC

Errors that happen before the job's log exists (for example, job.yaml can't be read) go to
`C:\Windows\Temp\ForcepointNotify-errors.log`.

## A new version of the same app

1. Copy the job folder.
2. Change `id` (e.g. `forcepoint-vpn-6.13.0`), `target_version`, `detect.min_version`, `install.file` and `install.sha256`.
3. Build a new package.
4. Use Intune supersedence if you want the new app to replace the old one.
