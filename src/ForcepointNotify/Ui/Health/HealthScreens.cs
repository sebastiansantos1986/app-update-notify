using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ForcepointNotify.Core;
using ForcepointNotify.Core.Health;
using ForcepointNotify.Engine;
using ForcepointNotify.Health;

namespace ForcepointNotify.Ui.Health;

/// <summary>
/// "ForcepointNotify.exe health-screens --id health": runs as the signed-in user (unelevated), started at sign-in and by the
/// SYSTEM check. Reads health-state.json every second and shows the right screen. It can't restart anything itself:
/// "Restart now" (and closing the final corner notice) only drop a request file that the SYSTEM check acts on.
/// </summary>
public sealed class HealthScreens
{
    private readonly Application _app;
    private readonly HealthSpec _spec;
    private readonly JobPaths _paths;
    private readonly string? _firstName;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, ImageSource?> _icons = [];
    private readonly HealthUserPrefs _prefs;

    private ComplianceWindow? _main;
    private ReminderToast? _toast;
    private FinalWarningWindow? _final;
    private FinalToast? _finalToast;
    private CompliantWindow? _compliant;
    private ProgressWindow? _progressWin;
    private CheckDoneWindow? _doneWin;
    private string? _progressJson;
    private string? _progressHiddenRun;
    private string? _pacedRun;
    private int _shownDone;
    private DateTimeOffset? _holdUntil;
    private bool _restartRequested;
    private DateTimeOffset _finalToastHiddenUntil = DateTimeOffset.MinValue;

    private HealthScreens(Application app, HealthSpec spec, JobPaths paths)
    {
        _app = app;
        _spec = spec;
        _paths = paths;
        _firstName = UiHost.FirstName();
        _prefs = HealthUserPrefs.Load(spec.Id);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
    }

    private ImageSource? Icon(HealthItem item)
    {
        if (!_icons.TryGetValue(item.Key, out var img)) _icons[item.Key] = img = Branding.LoadPng(_paths.PackageDir, item.Icon);
        return img;
    }

    private ImageSource? Icon(ProgressItem item)
    {
        if (!_icons.TryGetValue(item.Key, out var img)) _icons[item.Key] = img = Branding.LoadPng(_paths.PackageDir, item.Icon);
        return img;
    }

    /// <summary>
    /// "Check my device" from Company Portal: shows the live progress, then "All done" (or hands over to the
    /// compliance window when a restart is needed). True while it is showing something, so nothing else interrupts.
    /// </summary>
    private bool ShowPortalCheck()
    {
        if (_doneWin is not null) return true;
        var p = HealthAgent.ReadProgress(_paths);
        if (p is not { ShowToUser: true } || p.RunId == _prefs.SeenProgressRun || DateTimeOffset.UtcNow - p.StartedAt > HealthProgress.GiveUpAfter)
        {
            _progressWin?.CloseByCode();
            return false;
        }

        bool hidden = _progressHiddenRun == p.RunId;
        if (_pacedRun != p.RunId) { _pacedRun = p.RunId; _shownDone = 0; _holdUntil = null; }
        if (hidden && !p.Finished) return true; // hidden by the user; the check keeps running
        if (!hidden)
        {
            // Reveal one finished row per tick so a fast check can still be followed, then hold the full list briefly.
            if (_shownDone < ProgressPacer.DoneCount(p)) _shownDone++;
            var view = ProgressPacer.View(p, _shownDone);
            bool holding = false;
            if (view.Finished)
            {
                _holdUntil ??= DateTimeOffset.UtcNow + ProgressPacer.HoldWhenFinished;
                holding = DateTimeOffset.UtcNow < _holdUntil;
            }
            if (!view.Finished || holding)
            {
                string json = view.ToJson();
                if (_progressWin is null)
                {
                    _progressWin = new ProgressWindow(Icon);
                    _progressWin.DismissedByUser += () => _progressHiddenRun = p.RunId;
                    _progressWin.Closed += (_, _) => _progressWin = null;
                    _progressWin.Show(view);
                    _progressJson = json;
                    _progressWin.ShowOnTop();
                }
                else if (json != _progressJson)
                {
                    _progressJson = json;
                    _progressWin.Show(view);
                }
                return true;
            }
        }

        _progressWin?.CloseByCode();
        _prefs.SeenProgressRun = p.RunId;
        _prefs.Save();
        if (p.EndPhase is HealthPhase.RestartPending or HealthPhase.FinalWarning)
        {
            // A restart is needed: show the compliance window now (not just a reminder later).
            _prefs.SeenDeadline = null;
            _prefs.Save();
            return false;
        }
        _doneWin = new CheckDoneWindow(p, Icon);
        _doneWin.Closed += (_, _) => _doneWin = null;
        _doneWin.ShowOnTop();
        return true;
    }

    private void Tick()
    {
        if (ShowPortalCheck()) return;
        var state = HealthAgent.ReadState(_paths);
        if (state is null) { Quit(); return; }
        var now = DateTimeOffset.Now;
        var phase = HealthPolicy.PhaseAt(state, now, _spec);

        // A restart state written before the last restart is stale: the check at startup (2 minutes after boot)
        // decides again. Until then show nothing, rather than a warning for a restart that already happened.
        if (phase is HealthPhase.RestartPending or HealthPhase.FinalWarning or HealthPhase.Restarting && state.UpdatedAt < Machine.BootTime())
        {
            CloseAll();
            return;
        }

        switch (phase)
        {
            case HealthPhase.RestartPending:
                ShowPending(state, now);
                break;
            case HealthPhase.FinalWarning:
                ShowFinal(state, now);
                break;
            case HealthPhase.Restarting:
                CloseAll(); // the PC is restarting
                break;
            default:
                ShowCompliantOrQuit(state);
                break;
        }
    }

    private void ShowPending(HealthState state, DateTimeOffset now)
    {
        var deadline = state.Deadline!.Value;
        _main?.SetTime(now);
        _toast?.SetTime(now);
        if (_main is not null || _toast is not null || _restartRequested) return;

        if (_prefs.SeenDeadline != deadline)
        {
            // First time this user hears about this restart: the full window.
            _prefs.SeenDeadline = deadline;
            _prefs.SnoozeUntil = now.AddHours(_spec.RemindEveryHours);
            _prefs.Save();
            ShowMain(state, focused: false);
        }
        else if (now >= _prefs.SnoozeUntil)
        {
            _prefs.SnoozeUntil = now.AddHours(_spec.RemindEveryHours);
            _prefs.Save();
            _toast = new ReminderToast(state.Items, deadline);
            _toast.RestartNowClicked += RequestRestart;
            _toast.DetailsClicked += () => { _toast?.CloseByCode(); ShowMain(state, focused: true); };
            _toast.Closed += (_, _) => _toast = null;
            _toast.ShowQuietly(stayOnTop: true);
        }
    }

    private void ShowMain(HealthState state, bool focused)
    {
        if (_main is null)
        {
            _main = new ComplianceWindow(_spec, state.Items, Icon, state.Deadline!.Value, _firstName);
            _main.RestartNowClicked += RequestRestart;
            _main.RemindClicked += () => { Snooze(); _main?.CloseByCode(); };
            _main.DismissedByUser += Snooze;
            _main.Closed += (_, _) => _main = null;
            if (_restartRequested) _main.SetRestarting();
        }
        if (focused) _main.ShowFocused();
        else _main.ShowQuietly();
    }

    private void Snooze()
    {
        _prefs.SnoozeUntil = DateTimeOffset.Now.AddHours(_spec.RemindEveryHours);
        _prefs.Save();
    }

    private void ShowFinal(HealthState state, DateTimeOffset now)
    {
        _main?.CloseByCode();
        _toast?.CloseByCode();
        var left = state.Deadline!.Value - now;
        _final?.SetTimeLeft(left);
        _finalToast?.SetTimeLeft(left);
        if (_final is not null || _finalToast is not null) return;
        if (now < _finalToastHiddenUntil) return;

        if (!_prefs.FinalWarningDismissed(state.Deadline.Value)) ShowFinalWindow(left);
        else ShowFinalToast(left);
    }

    private void ShowFinalWindow(TimeSpan left)
    {
        _final = new FinalWarningWindow(_spec);
        _final.SetTimeLeft(left);
        _final.RestartNowClicked += RequestRestart;
        _final.DismissedByUser += () =>
        {
            // X on the 1-hour warning: it goes, and the corner notice with the same timer takes its place.
            _prefs.FinalDismissedFor = HealthAgent.ReadState(_paths)?.Deadline;
            _prefs.Save();
            _final = null;
            ShowFinalToast(FinalLeft());
        };
        _final.Closed += (_, _) => _final = null;
        if (_restartRequested) _final.SetRestarting();
        _final.ShowQuietly(stayOnTop: true);
    }

    private TimeSpan FinalLeft() =>
        HealthAgent.ReadState(_paths)?.Deadline is { } d ? d - DateTimeOffset.Now : TimeSpan.Zero;

    private void ShowFinalToast(TimeSpan left)
    {
        _finalToast = new FinalToast(_spec.CloseFinalToastRestarts);
        _finalToast.SetTimeLeft(left);
        _finalToast.RestartNowClicked += RequestRestart;
        _finalToast.DetailsClicked += () =>
        {
            _finalToast?.CloseByCode();
            _prefs.FinalDismissedFor = null;
            _prefs.Save();
            ShowFinalWindow(FinalLeft());
        };
        _finalToast.DismissedByUser += () =>
        {
            _finalToast = null;
            if (_spec.CloseFinalToastRestarts)
            {
                // The notice said so: closing it restarts the PC now.
                Log.Info("The user closed the final notice; asking for the restart now.");
                RequestRestart();
            }
            else _finalToastHiddenUntil = DateTimeOffset.Now.AddMinutes(10);
        };
        _finalToast.Closed += (_, _) => _finalToast = null;
        if (_restartRequested) _finalToast.SetRestarting();
        _finalToast.ShowQuietly(stayOnTop: true);
    }

    private void ShowCompliantOrQuit(HealthState state)
    {
        CloseAll();
        if (HealthAgent.ReadProgress(_paths) is { ShowToUser: true, Finished: false } p && p.RunId != _prefs.SeenProgressRun
            && DateTimeOffset.UtcNow - p.StartedAt < HealthProgress.GiveUpAfter)
            return; // a check from Company Portal is starting or running: stay to show it
        if (_compliant is not null) return;
        if (state.CompliantNoticeId is { } id && id != _prefs.SeenCompliantNotice)
        {
            _compliant = new CompliantWindow(state.Items, Icon);
            _compliant.Closed += (_, _) =>
            {
                _prefs.SeenCompliantNotice = id;
                _prefs.Save();
                Quit();
            };
            _compliant.ShowQuietly();
            return;
        }
        Quit();
    }

    private void RequestRestart()
    {
        if (_restartRequested) return;
        _restartRequested = true;
        try { File.WriteAllText(_paths.Request(Requests.RestartNow), $"{Environment.UserName} {DateTimeOffset.Now:O}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _main?.SetRestarting();
        _toast?.SetRestarting();
        _final?.SetRestarting();
        _finalToast?.SetRestarting();
    }

    private void CloseAll()
    {
        _main?.CloseByCode();
        _toast?.CloseByCode();
        _final?.CloseByCode();
        _finalToast?.CloseByCode();
    }

    private void Quit()
    {
        _timer.Stop();
        CloseAll();
        _progressWin?.CloseByCode();
        _app.Shutdown();
    }

    /// <summary>Entry point for "health-screens --id".</summary>
    public static int Run(string id)
    {
        var paths = new JobPaths(id);
        if (!File.Exists(paths.HealthStateFile) && !File.Exists(paths.HealthProgressFile)) return 0;
        using var single = new Mutex(true, $@"Local\ForcepointNotify-health-screens-{id}", out bool first);
        if (!first) return 0;
        var load = HealthLoader.LoadFile(Path.Combine(paths.PackageDir, HealthLoader.FileName));
        if (!load.Ok) return 1;
        return UiHost.Run(app =>
        {
            Branding.Apply(load.Spec!.Screens, paths.PackageDir);
            var s = new HealthScreens(app, load.Spec!, paths);
            s.Tick();
            s._timer.Start();
        });
    }
}

/// <summary>What this user has already seen, in %LOCALAPPDATA%\ForcepointNotify\&lt;id&gt;-screens.json.</summary>
internal sealed class HealthUserPrefs
{
    public DateTimeOffset? SeenDeadline { get; set; }
    public DateTimeOffset SnoozeUntil { get; set; }
    public DateTimeOffset? FinalDismissedFor { get; set; }
    public string? SeenCompliantNotice { get; set; }
    public string? SeenProgressRun { get; set; }

    private string? _file;

    public bool FinalWarningDismissed(DateTimeOffset deadline) => FinalDismissedFor == deadline;

    public static HealthUserPrefs Load(string id)
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForcepointNotify", $"{id}-screens.json");
        HealthUserPrefs? p = null;
        try { if (File.Exists(file)) p = JsonSerializer.Deserialize<HealthUserPrefs>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        p ??= new HealthUserPrefs();
        p._file = file;
        return p;
    }

    public void Save()
    {
        if (_file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
