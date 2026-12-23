using System.Runtime.InteropServices;

namespace BdsManager;

// "Install BDS Manager updates after no player activity for", under "Automatic Updates" on the About page: an update of BDS
// Manager itself is installed without questions once nobody has been online on any server for the time chosen. The servers
// that run then are stopped safely, and exactly those are started again by the new version (StartAfterLaunch). It has
// nothing to do with the automatic installs of the Bedrock server (MainForm.AutoInstall.cs), which each instance has for itself.
public sealed partial class MainForm
{
    private readonly OreCheckBox _appAutoInstallBox = new()
    {
        Text = T("Install BDS Manager updates after no player activity for"),
        AutoSize = true,
        Switch = true,
        Anchor = AnchorStyles.Left,
    };
    private readonly OreNumberBox _appQuietTimeValue = DurationValueBox(T("Time without players before installing"));
    private readonly OreComboBox _appQuietTimeUnit = DurationUnitBox(T("Unit for the time without players"));
    private readonly DateTime _appStarted = DateTime.Now;
    private DateTime _appAutoInstallNotBefore;
    private bool _appAutoInstallTrying;
    private string? _appUpdateFailureTold; // the version whose failed automatic install was announced: not again at every try

#if DEBUG
    private TimeSpan AppQuietTime => TestQuietTime ?? _main.AppUpdateQuietTime.Span;
    private static TimeSpan AwayAfter => TestQuietTime ?? TimeSpan.FromMinutes(30);
#else
    private TimeSpan AppQuietTime => _main.AppUpdateQuietTime.Span;
    private static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(30);
#endif

    /// <summary>It only follows the automatic checks, so it is off with them.</summary>
    private bool AppAutoInstallOn => _main.AutoInstallAppUpdates && _main.CheckForAppUpdates;

    /// <summary>The version that is available will be installed by itself: it wasn't tried before in vain.</summary>
    private bool AppAutoInstallComing => AppAutoInstallOn && _appUpdate is { } release && _main.AppUpdateTried != release.Text;

    private Control BuildAppAutoInstallRow()
    {
        _appAutoInstallBox.Checked = _main.AutoInstallAppUpdates;
        WireDuration(_appQuietTimeValue, _appQuietTimeUnit, _main.AppUpdateQuietTime, AppSettings.MinQuietMinutes, SetAppQuietTime);
        _appUpdateTip.SetToolTip(_appAutoInstallBox, T("Only for BDS Manager itself. Servers that are running are stopped safely, and the same ones are started again once the new version runs."));
        _appAutoInstallBox.CheckedChanged += (_, _) => SetAppAutoInstall(_appAutoInstallBox.Checked);
        _autoInstallTimer.Tick += (_, _) => _ = ForAsync(null, TryAppAutoInstallAsync);
        EnableAppAutoInstall();
        return Row(_appAutoInstallBox, _appQuietTimeValue, _appQuietTimeUnit);
    }

    private void EnableAppAutoInstall()
    {
        _appAutoInstallBox.Enabled = _main.CheckForAppUpdates;
        _appQuietTimeValue.Enabled = _appQuietTimeUnit.Enabled = AppAutoInstallOn;
    }

    private void SetAppAutoInstall(bool on)
    {
        if (_main.AutoInstallAppUpdates == on) return;
        _main.AutoInstallAppUpdates = on;
        if (on) _main.AppUpdateTried = null; // switched on again: one more try
        SaveSettings();
        LeaveTimeToChoose();
        EnableAppAutoInstall();
        RefreshAppUpdate();
        Log(on
            ? $"Updates of BDS Manager will be installed automatically once no players have been online for {_main.AppUpdateQuietTime}."
            : "Automatic installs of BDS Manager updates turned off.");
    }

    private void SetAppQuietTime(DurationSetting quietTime)
    {
        if (_main.AppUpdateQuietTime == quietTime) return;
        _main.AppUpdateQuietTime = quietTime;
        SaveSettings();
        LeaveTimeToChoose();
        RefreshAppUpdate();
        QueueDurationLog(nameof(AppSettings.AppUpdateQuietTime), $"Updates of BDS Manager now wait until no players have been online for {_main.AppUpdateQuietTime}.");
    }

    /// <summary>Going from 90 minutes to 2 hours passes through 2 minutes: nothing is installed while the time is being chosen.</summary>
    private void LeaveTimeToChoose()
    {
        var settled = DateTime.Now.AddMinutes(1);
        if (_appAutoInstallNotBefore < settled) _appAutoInstallNotBefore = settled;
    }

    /// <summary>How long nobody has been online on any server. Before BDS Manager started it can't know, so it counts from then at the earliest.</summary>
    internal static TimeSpan QuietEverywhere(DateTime started, IEnumerable<PlayerActivity> servers, DateTime now) =>
        servers.Select(s => s.QuietFor(now)).Append(now > started ? now - started : TimeSpan.Zero).Min();

    private TimeSpan AppQuietFor => QuietEverywhere(_appStarted, _runs.Values.Select(r => r.Players), DateTime.Now);

    /// <summary>
    /// Something that a restart of BDS Manager would cut off: a download, install or backup, a server that is being started or
    /// restarted, a window someone is busy with, or changes that aren't saved yet. A message left open on a PC that nobody has
    /// touched for half an hour doesn't count: on a server it could stay there for weeks.
    /// </summary>
    private bool RestartWouldDisturb(InstanceRun? except = null)
    {
        var windowOpen = Application.OpenForms.Cast<Form>().Any(f => f.Modal);
        var leftOpen = windowOpen && SinceLastInput() >= AwayAfter;
        return (windowOpen && !leftOpen)
            || (_none != except && _none.Busy)
            || _runs.Values.Any(r => (r.Busy && r != except) || r.Restarting || r.RunningOnce || r.CrashRestartAt != null || r.Backup != null
                || (r.StartChecking && !leftOpen)) // a start can be waiting for the answer in that window
            || _playersPanel is { HasChanges: true } || EditedNetworks().Count > 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Tick;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput info);

    /// <summary>How long nobody has used the mouse or keyboard of this PC.</summary>
    private static TimeSpan SinceLastInput()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Tick)) : TimeSpan.Zero;
    }

    /// <summary>Runs every minute: installs the update of BDS Manager when nobody has been online anywhere for the chosen time.</summary>
    private async Task TryAppAutoInstallAsync()
    {
        if (_appAutoInstallTrying || !AppAutoInstallComing || _appUpdateChecking || _appUpdateInstalling || _exiting || _leaving) return;
        if (DateTime.Now < _appAutoInstallNotBefore || AppQuietFor < AppQuietTime || RestartWouldDisturb()) return;
        _appAutoInstallTrying = true;
        try
        {
            if (!await NobodyOnlineAnywhereAsync() || RestartWouldDisturb() || !AppAutoInstallComing || _exiting) return;
            Log($"Installing BDS Manager {_appUpdate!.Text} automatically: nobody has been online for {SystemSummary.FormatDuration(AppQuietFor)}.");
            await InstallAppUpdateAsync(automatic: true);
        }
        finally { _appAutoInstallTrying = false; }
    }

    /// <summary>Asks every running server who is on ("list"), in case a join was missed. True if nobody is.</summary>
    private async Task<bool> NobodyOnlineAnywhereAsync()
    {
        var running = RunningRuns;
        var counts = await Task.WhenAll(running.Select(run => ForAsync(run, AskPlayerCountAsync)));
        for (var i = 0; i < running.Count; i++)
        {
            if (!running[i].Server.IsRunning || counts[i] == 0) continue;
            if (counts[i] is { } online)
            {
                running[i].Players.PlayersReported(online, DateTime.Now);
                Log($"The update of BDS Manager waits: \"{running[i].Instance!.Name}\" reports {online} player(s) online, so the wait of {_main.AppUpdateQuietTime} starts again.");
            }
            else
            {
                _appAutoInstallNotBefore = DateTime.Now + AutoInstallRetryDelay;
                Log($"The update of BDS Manager waits: \"{running[i].Instance!.Name}\" didn't answer \"list\", so it isn't sure that nobody is on. It tries again in 30 minutes.");
            }
            return false;
        }
        return AppQuietFor >= AppQuietTime; // nobody joined meanwhile
    }

    /// <summary>Stops the servers without any question. One that doesn't stop is force-closed, as in the automatic installs of the Bedrock server.</summary>
    private async Task StopForAppUpdateAsync(List<InstanceRun> running) => await Task.WhenAll(running.Select(run => ForAsync(run, async () =>
    {
        Log("Stopping the server for the update of BDS Manager (saving worlds)…");
        if (await _server.StopAsync(AutoInstallStopTimeout)) return;
        _server.Kill();
        Log($"The server didn't stop within {AutoInstallStopTimeout.TotalMinutes:N0} minutes, so it was force-closed.");
    })));
}
