using System.Windows;
using System.Windows.Threading;
using UpdateNotify.Core;
using UpdateNotify.Engine;

namespace UpdateNotify.Ui;

/// <summary>
/// "UpdateNotify.exe notify --id &lt;id&gt;": runs as the signed-in user (unelevated). Reads state.json every
/// second and shows the right screen. It can't install or restart anything itself: "Restart now" only drops a
/// request file that the SYSTEM agent acts on.
/// </summary>
public sealed class ScreensController
{
    private readonly Application _app;
    private readonly JobSpec _job;
    private readonly JobPaths _paths;
    private readonly string? _firstName;
    private readonly DispatcherTimer _timer;

    private ToastWindow? _toast;
    private NoticeWindow? _notice;
    private CountdownWindow? _countdown;
    private ResultWindow? _result;
    private DateTimeOffset _lastReminder = DateTimeOffset.MinValue;
    private bool _restartRequested;

    public ScreensController(Application app, JobSpec job, JobPaths paths)
    {
        _app = app;
        _job = job;
        _paths = paths;
        _firstName = UiHost.FirstName();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
    }

    public void Start()
    {
        Tick();
        _timer.Start();
    }

    private void Tick()
    {
        var state = Machine.ReadState(_paths);
        if (state is null) { Quit(); return; }

        switch (state.Phase)
        {
            case JobPhase.WaitingForRestart:
                ShowWaiting(state);
                break;
            case JobPhase.InstallAfterRestart:
                CloseAll(); // the PC is about to restart
                break;
            case JobPhase.Done:
            case JobPhase.Failed:
                ShowResult(state.Phase == JobPhase.Done);
                break;
        }
    }

    private void ShowWaiting(JobState state)
    {
        var now = DateTimeOffset.Now;
        var restartAt = state.RestartAt.ToLocalTime();
        var left = restartAt - now;

        if (left <= TimeSpan.FromMinutes(_job.IfInstallFails.CountdownMinutes))
        {
            _toast?.Close();
            _notice?.Close();
            if (_countdown is null)
            {
                _countdown = new CountdownWindow(_job);
                _countdown.RestartNowClicked += RequestRestart;
                if (_restartRequested) _countdown.SetRestarting();
                _countdown.SetTimeLeft(left);
                _countdown.ShowQuietly(stayOnTop: true);
            }
            _countdown.SetTimeLeft(left);
            return;
        }

        _notice?.SetRestartTime(now, restartAt);
        if (_toast is not null || _notice is not null) return;

        int remind = _job.IfInstallFails.RemindEveryMinutes;
        bool firstTime = _lastReminder == DateTimeOffset.MinValue;
        if (firstTime || (remind > 0 && now - _lastReminder >= TimeSpan.FromMinutes(remind)))
        {
            _lastReminder = now;
            _toast = new ToastWindow(_job, restartAt);
            _toast.RestartNowClicked += RequestRestart;
            _toast.DetailsClicked += () => ShowNotice(state);
            _toast.Closed += (_, _) => _toast = null;
            _toast.ShowQuietly(stayOnTop: true);
        }
    }

    private void ShowNotice(JobState state)
    {
        if (_notice is null)
        {
            _notice = new NoticeWindow(_job, state.FromVersion, _firstName);
            _notice.RestartNowClicked += RequestRestart;
            _notice.Closed += (_, _) => { _notice = null; _lastReminder = DateTimeOffset.Now; };
            _notice.SetRestartTime(DateTimeOffset.Now, state.RestartAt.ToLocalTime());
            if (_restartRequested) _notice.SetRestarting();
        }
        _notice.ShowFocused();
    }

    private void ShowResult(bool success)
    {
        _toast?.Close();
        _notice?.Close();
        _countdown?.ForceClose();
        _countdown = null;
        if (_result is not null) return;
        _result = new ResultWindow(_job, success);
        _result.Closed += (_, _) =>
        {
            WriteRequest(Requests.Acknowledged);
            Quit();
        };
        _result.ShowQuietly();
    }

    private void RequestRestart()
    {
        if (_restartRequested) return;
        _restartRequested = true;
        WriteRequest(Requests.RestartNow);
        _notice?.SetRestarting();
        _countdown?.SetRestarting();
    }

    private void WriteRequest(string name)
    {
        try { File.WriteAllText(_paths.Request(name), $"{Environment.UserName} {DateTimeOffset.Now:O}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void CloseAll()
    {
        _toast?.Close();
        _notice?.Close();
        _countdown?.ForceClose();
        _countdown = null;
    }

    private void Quit()
    {
        _timer.Stop();
        CloseAll();
        _app.Shutdown();
    }

    /// <summary>Entry point for "notify --id".</summary>
    public static int Run(string id)
    {
        var paths = new JobPaths(id);
        if (!File.Exists(paths.StateFile)) return 0;
        using var single = new Mutex(true, $@"Local\UpdateNotify-screens-{id}", out bool first);
        if (!first) return 0;
        var load = JobLoader.LoadFile(Path.Combine(paths.PackageDir, JobLoader.FileName));
        if (!load.Ok) return 1;
        return UiHost.Run(app =>
        {
            Branding.Apply(load.Job!, paths.PackageDir);
            new ScreensController(app, load.Job!, paths).Start();
        });
    }
}
