# Forcepoint Notify

Forcepoint IT's endpoint tool, in one exe (`ForcepointNotify.exe`):

- **Update jobs**: push an app update through Intune with friendly restart screens (below).
- **Forcepoint Notify Health**: keeps required security agents installed and enforces restarts (users see it as
  "IT Device Health"). See [docs/HEALTH.md](docs/HEALTH.md).

Push an app update through Intune. If it installs silently, users never notice. If it needs a restart,
users get a clear, Forcepoint-branded notice and the PC restarts at a set time (or sooner if they choose).
The update then finishes after the restart, and they see "done".

**One exe and one settings file per update.** ForcepointNotify.exe has no app-specific code. Each update is
an Intune package folder:

```
forcepoint-vpn\
  ForcepointNotify.exe                         the same file for every update
  job.yaml                                 what to install and what to tell users
  Forcepoint-VPN-Client-6.12.1.2012.exe    the vendor installer
  Before-Restart.ps1, After-Install.ps1    optional steps (here: Forcepoint's clean-up, restore settings)
```

## What users see

Users see nothing at all when the normal silent install works. If the update needs a restart, they see these four
screens. There is no postpone. The times, the words, the logo and the colour all come from job.yaml.

**1. A notice in the bottom-right corner**, right away, then every 15 minutes if closed:

<img src="docs/images/user-guide/1-notice.png" alt="The notice in the bottom-right corner" width="460">

**2. The update window** (Details): what they have, what they're getting, the restart time:

<img src="docs/images/user-guide/2-update-window.png" alt="The update window" width="700">

**3. The countdown**, for the last 15 minutes. It stays on top and can't be closed:

<img src="docs/images/user-guide/3-countdown.png" alt="The restart countdown" width="700">

**4. Done**, after the restart:

<img src="docs/images/user-guide/4-done.png" alt="Your VPN is up to date" width="700">

User guide to share with users, same screenshots: [docs/USER-GUIDE.md](docs/USER-GUIDE.md).
Run `ForcepointNotify.exe preview job.yaml` to see every screen on your own PC; it installs and restarts nothing.

## Make a package (5 minutes)

1. Download the latest build: **[latest successful builds](https://github.com/sebastiansantos1986/forcepoint-notify/actions/workflows/build.yml?query=branch%3Amain+is%3Asuccess)**.
   Open the top run, scroll to **Artifacts** at the bottom of the page and click **ForcepointNotify-1.0.N** (you must be
   signed in to GitHub). It contains ForcepointNotify.exe, these docs, `tools\` and `examples\`.
2. Copy an example folder (e.g. `examples\forcepoint-vpn`) and add the vendor installer to it.
3. Edit `job.yaml`. Every setting is explained in [docs/JOB-YAML.md](docs/JOB-YAML.md). For the installer's
   SHA-256: `.\ForcepointNotify.exe hash .\Setup.exe | Out-Host`.
4. Build the package:
   ```powershell
   .\tools\New-UpdatePackage.ps1 -JobFolder .\my-update -ForcepointNotifyExe .\ForcepointNotify.exe
   ```
   This checks job.yaml and every file it names, writes the Intune detection script and builds the
   `.intunewin` file (with Microsoft's IntuneWinAppUtil.exe). It then prints the exact Intune settings.
5. In Intune, add the Win32 app with those settings ([docs/INTUNE.md](docs/INTUNE.md)) and assign it to a
   pilot group first.

## IT Device Health (required agents)

The same exe can keep CrowdStrike Falcon, Forcepoint DSE, BeyondTrust EPM and other required agents on every PC:
a SYSTEM check at startup and every 4 hours installs what is missing or out of date from blob storage (signed
installers only), and when a restart is needed users get 2 days, then a 1-hour warning, then the restart.
See [docs/HEALTH.md](docs/HEALTH.md) and [examples/health-check/health.yaml](examples/health-check/health.yaml).

## Admin commands

Run these in PowerShell and add `| Out-Host` so PowerShell waits for the output:

| Command | What it does |
|---|---|
| `ForcepointNotify.exe validate job.yaml` | Finds mistakes (with line numbers) and explains, step by step, what the job will do |
| `ForcepointNotify.exe preview job.yaml` | Shows every screen with this job's words and branding |
| `ForcepointNotify.exe detect-script job.yaml` | Writes the Intune detection script |
| `ForcepointNotify.exe hash <file>` | SHA-256 for `install.sha256` |
| `ForcepointNotify.exe status` | Where each job is on this PC (as admin) |
| `ForcepointNotify.exe reset --id <id>` | Forgets a job on this PC: tasks, state, package copy (as admin) |

## How it works on a PC

Intune runs `ForcepointNotify.exe install` as SYSTEM:

1. Already up to date: exit 0.
2. Runs the installer silently. If `install.blocked_when` is set and the installer log shows it is stuck,
   it is stopped right away instead of hanging until the time limit. If the install works, exit 0.
   If it works but the installer says a restart is needed (3010/1641), the user gets the notice and countdown and
   the PC restarts at the set time (`if_restart_needed: prompt`, the default). A restart they do themselves counts.
3. If it doesn't work and `if_install_fails.action` is `restart_and_retry`:
   - The package is copied to `C:\ProgramData\ForcepointNotify\<id>\package`.
   - Two scheduled tasks are registered under `\ForcepointNotify\` in Task Scheduler:
     - an **agent** that runs as SYSTEM, now and at startup
     - **screens** that run as the signed-in user, now and at sign-in
   - The install command exits 3010 (restart pending).
4. The agent restarts the PC when any of these happens:
   - the user clicks Restart now
   - the restart time comes
   - nobody has been signed in for 5 minutes

   Just before the restart it runs `before_restart`. After the restart it installs, checks the result,
   runs `after_install`, and the user sees **Done**, or **Didn't finish** if the install failed. Once the
   user closes that screen, the tasks and the package copy are removed. Logs stay.

Everything is logged to `C:\ProgramData\ForcepointNotify\<id>\logs\updatenotify.log`, along with the
installer's own logs.

**Safety:**
- The screens run unelevated. All they can do is ask the agent to restart sooner, by leaving a file in
  the only folder users can write to.
- The installer runs only if its SHA-256 matches job.yaml.
- Job folders that a non-admin could have prepared are moved aside, not trusted.
- After 2 failed restart-and-retry attempts on a PC, the job stops and reports failure until an admin
  runs `reset`.

## Build from source

GitHub Actions builds and tests every push on Windows (`.github/workflows/build.yml`). Pushing a tag like
`v1.0.0` also creates a release. Locally, with the .NET 10 SDK:

```
dotnet test ForcepointNotify.slnx
dotnet publish src/ForcepointNotify/ForcepointNotify.csproj -c Release -o out
```

The screens and the YAML parser come from [PUSH for Windows](https://github.com/sebastiansantos1986/push-windows).
