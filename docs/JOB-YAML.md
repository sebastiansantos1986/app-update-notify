# job.yaml: every setting

One `job.yaml` per update, in the package folder next to ForcepointNotify.exe. `ForcepointNotify.exe validate job.yaml`
checks it: a misspelt setting is an error (with its line number), never silently ignored.

**Writing values**
- Put a value in single quotes when it starts with `{`, `#`, `[` or `'`, or when it contains `: `. For
  example: `'C:\Program Files\App\app.exe'`, `'#1D252C'`, `'{AB81D157-...}'`.
- In single quotes, backslashes are fine as they are.
- Text must fit on one line.

Placeholders you can use in `install.args` and `install.blocked_when.log_files`:
- `{logs}`: the job's log folder, `C:\ProgramData\ForcepointNotify\<id>\logs`
- `{package}`: the package folder
- `{id}`: the job id

## Top

| Setting | Required | Example | Meaning |
|---|---|---|---|
| `id` | yes | `forcepoint-vpn-6.12.1` | Unique name. Letters, digits, `.` `-` `_`. Use a new id for each new version. |
| `app_name` | yes | `Forcepoint VPN Client` | Full name, shown to users. |
| `short_name` | | `VPN` | Used in sentences: "Your **VPN** needs an update". Default: `app_name`. |
| `target_version` | yes | `6.12.1.2012` | Shown to users ("Updating to VPN 6.12.1"). |

## if_restart_needed: the install worked but needs a restart

Many installers succeed but ask for a restart to finish (exit code 3010 or 1641). The Forcepoint VPN does this.

| Setting | Default | Meaning |
|---|---|---|
| `if_restart_needed` | `prompt` | `prompt`: the user gets the same notice, reminders and countdown, and the PC restarts at the set time, or sooner on **Restart now**. If the user restarts on their own first, that counts. The timings come from `if_install_fails`. `ignore`: only report "restart pending" (3010) to Intune. |

## detect: when is a PC up to date?

The same rules are used before installing, after installing, and in the Intune detection script
(`detect-script`), so all three always agree. Give `file` (with `min_version`), `msi_product_code`, or both. If
you give both, both must match.

| Setting | Example | Meaning |
|---|---|---|
| `file` | `'C:\Program Files (x86)\Forcepoint\VPN Client\sgvpn.exe'` | A file whose version is checked. |
| `min_version` | `6.12.1.2012` | Lowest file version that counts. Default: `target_version`. |
| `msi_product_code` | `'{AB81D157-179E-4263-8983-946E14B34D76}'` | Must be registered as installed (64- or 32-bit). |

## install: the installer

| Setting | Required | Default | Meaning |
|---|---|---|---|
| `file` | yes | | Installer in the package folder, `.exe` or `.msi` (an .msi is run with `msiexec /i`). |
| `sha256` | yes | | The installer's SHA-256 (`ForcepointNotify.exe hash file`). A different file is never run. |
| `args` | | | Silent install arguments, e.g. `'/quiet /norestart /log "{logs}\install.log"'`. |
| `success_codes` | | `[0, 3010, 1641]` | Exit codes that mean success. The detect rules are checked too. |
| `timeout_minutes` | | `30` | Stops the installer after this long. |
| `try_first` | | `true` | Try a plain silent install first. `false`: go straight to `if_install_fails`. |
| `blocked_when` | | | How to tell the installer is stuck (below). |

**blocked_when**: some installers stop and wait for a click that nobody can see, because Intune runs them as
SYSTEM. Name the log line that means "stuck" and ForcepointNotify stops the installer right away instead of
waiting for the time limit.

| Setting | Example | Meaning |
|---|---|---|
| `log_files` | `'{logs}\install_*BasePackageX64*.log'` | Log files to watch. Wildcards go in the file name only. MSI (UTF-16) and UTF-8 logs both work. |
| `log_text` | `Stopping installation to prevent damage` | Text that means stuck (not case-sensitive). |
| `stop_processes` | `[msiexec.exe]` | Extra processes to stop. The installer and its child processes are always stopped. |

## if_install_fails: when the normal install doesn't work

| Setting | Default | Meaning |
|---|---|---|
| `action` | `fail` | `fail`: report the failure to Intune. `restart_and_retry`: tell the user, restart, and install after the restart. |
| `before_restart` | | `.ps1` in the package, run as SYSTEM just before the restart (e.g. a vendor clean-up). |
| `after_install` | | `.ps1` in the package, run as SYSTEM after the install that follows the restart succeeds (e.g. restore settings). |
| `restart_in_minutes` | `60` | From the first notice to the automatic restart (5 to 10080). |
| `countdown_minutes` | `15` | The final countdown, which stays on top and can't be closed (1 to 60). |
| `remind_every_minutes` | `15` | How often the notice comes back if it was closed. `0`: only once, and at each sign-in. |

The PC also restarts early if nobody has been signed in for 5 minutes. On the same PC, the
restart-and-retry path runs at most 2 times; after that the job reports failure until an admin runs `reset`.

Scripts are run with Windows PowerShell 5.1 (64-bit), for up to 30 minutes. They get these environment
variables:
- `FORCEPOINTNOTIFY_JOB_ID`
- `FORCEPOINTNOTIFY_JOB_DIR`: `C:\ProgramData\ForcepointNotify\<id>`, a safe place to keep a backup
- `FORCEPOINTNOTIFY_LOGS`
- `FORCEPOINTNOTIFY_PACKAGE`

Their output goes into the ForcepointNotify log. A non-zero exit is logged, and the job carries on.

## screens: words and branding

| Setting | Default | Meaning |
|---|---|---|
| `app_title` | `IT Software Updates` | Title bar of every screen. |
| `help_text` | `Questions? Contact the IT Service Desk.` | Bottom line. |
| `accent` | `'#1D252C'` | Colour of the main buttons. |
| `logo` | (built-in Forcepoint logo) | A `.png` in the package to use instead. |
| `open_app` | | Full path of the app's .exe. The Done screen then has an **Open** button. |
| `open_app_args` | | Arguments for `open_app`, e.g. `--logon`. |
| `start_app_after_install` | `false` | `true`: start `open_app` for the signed-in user when the update is done (after a restart, when the Done screen shows; after an install that needed no restart, straight away), if it isn't already running in their session. Use it when an installer running as SYSTEM starts the app where nobody can see it. |
| `prepare_minutes` | `3` | How long the before-restart step usually takes. After **Restart now**, a small "Getting ready to restart" window counts this down. |
| `notice_title` | `Hi Alex, your VPN needs an update` | Overrides the Update needed heading. |
| `notice_text` | the restart-time warning | Overrides the yellow warning. |
| `done_text` | `... is installed. You can use it as usual.` | Overrides the Done text. |
| `failed_text` | `Something went wrong ...` | Overrides the Didn't finish text. |

Custom text can use these placeholders:
- `{app}`: the app name
- `{short}`: the short name
- `{version}`: the target version
- `{time}`: the restart time, for example 3:00 PM

## Example

[examples/forcepoint-vpn/job.yaml](../examples/forcepoint-vpn/job.yaml): Forcepoint VPN Client 6.12.1, with
Forcepoint's clean-up before the restart and the gateway settings restored afterwards.
