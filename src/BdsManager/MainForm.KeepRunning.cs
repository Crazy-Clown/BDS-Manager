using System.Globalization;

namespace BdsManager;

// "Restart and Recovery Settings" on the Server page: starting the server again after a crash, restarting it every day, and
// starting BDS Manager with Windows.
public sealed partial class MainForm
{
    private const int RestartTimeStep = 30; // minutes between the times in the drop-down

    private readonly OreCheckBox _launchStartBox = KeepRunningSwitch(LaunchStartText(ServiceLink.Current != null));
    private readonly OreCheckBox _crashRestartBox = KeepRunningSwitch(CrashRestartText(ServiceLink.Current != null));
    private readonly Label _autoStartNote = new() { Text = T("Auto start is set for each instance on its own now."), AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(23, 3, 8, 3), Visible = false };
    private readonly OreButton _autoStartButton = new() { Text = T("Open Server Actions…"), AutoSize = true, Visible = false };
    private readonly OreCheckBox _dailyRestartBox = KeepRunningSwitch(T("Restart the server every day at"));
    private readonly OreCheckBox _windowsStartBox = KeepRunningSwitch(T("Start BDS Manager when you sign in to Windows"));
    private readonly OreComboBox _restartTimeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, AccessibleName = T("Time of the daily restart") };
    private readonly OreComboBox _restartPlayersBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400, AccessibleName = T("If players are online") };
    private readonly System.Windows.Forms.Timer _keepRunningTimer = new() { Interval = 2000 };
    private readonly WindowsStart _windowsStart = new(Environment.ProcessPath ?? Application.ExecutablePath);

    /// <summary>With the service on, the servers start with it, not with the window.</summary>
    internal static string LaunchStartText(bool service) => service ? T("Auto Start Instance when the Service Starts") : T("Auto Start Instance on BDS Manager Launch");
    internal static string CrashRestartText(bool service) => service ? T("Auto start configured instances after a crash, and when the service starts")
        : T("Auto start configured instances after a crash, and when BDS Manager starts with Windows");

    private static OreCheckBox KeepRunningSwitch(string text) => new() { Text = text, AutoSize = true, Switch = true };

    private OreSection BuildKeepRunningGroup()
    {
        for (var minute = 0; minute < 24 * 60; minute += RestartTimeStep) _restartTimeBox.Items.Add(TimeText(minute));
        // In the order of RestartWithPlayers.
        _restartPlayersBox.Items.AddRange([
            T("Warn them in the chat 10, 5 and 1 minutes before"),
            T("Wait until everyone has left"),
            T("Skip the restart that day"),
        ]);
        var playersLabel = new Label { Text = T("If players are online:"), AutoSize = true, Margin = new Padding(23, 3, 8, 3) };

        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(Row(_launchStartBox));
        grid.Controls.Add(Row(_crashRestartBox));
        grid.Controls.Add(Row(_autoStartNote, _autoStartButton));
        grid.Controls.Add(Row(_dailyRestartBox, _restartTimeBox));
        grid.Controls.Add(Row(playersLabel, _restartPlayersBox));
        grid.Controls.Add(Row(_windowsStartBox));
        foreach (var row in ServiceRows()) grid.Controls.Add(row);

        ShowKeepRunning();
        _launchStartBox.CheckedChanged += (_, _) => SetStartOnLaunch(_launchStartBox.Checked);
        _crashRestartBox.CheckedChanged += (_, _) => For(null, () => SetAutoStartOfAll(_crashRestartBox.Checked));
        _autoStartButton.Click += (_, _) => For(null, ShowServerActions);
        _dailyRestartBox.CheckedChanged += (_, _) => SetDailyRestart();
        _restartTimeBox.SelectedIndexChanged += (_, _) => SetDailyRestart();
        _restartPlayersBox.SelectedIndexChanged += (_, _) => SetDailyRestart();
        _windowsStartBox.CheckedChanged += (_, _) => SetWindowsStart(_windowsStartBox.Checked);
        _keepRunningTimer.Tick += (_, _) => ForActive(KeepRunningAsync);
        _keepRunningTimer.Start();
        return Group(T("Restart and Recovery Settings"), grid);
    }

    private static string TimeText(int minute) => DateTime.Today.AddMinutes(minute).ToString("t", CultureInfo.CurrentCulture);

    // ───────────────────────────── The settings ─────────────────────────────

    /// <summary>Shows the settings of the open instance, and starts afresh with them.</summary>
    private void ShowKeepRunning()
    {
        var showing = _showingInstance;
        _showingInstance = true;
        try
        {
            _launchStartBox.Checked = _settings.StartOnLaunch;
            _dailyRestartBox.Checked = _settings.DailyRestart;
            _restartTimeBox.SelectedIndex = _settings.DailyRestartMinute / RestartTimeStep;
            _restartPlayersBox.SelectedIndex = (int)_settings.DailyRestartWithPlayers;
        }
        finally { _showingInstance = showing; }
        ShowAutoStart();
        ShowWindowsStart();
        _restartTimeBox.Enabled = _restartPlayersBox.Enabled = _settings.DailyRestart;
        if (_restartSchedule == null) ApplyDailyRestart(); // one that runs keeps its plan
    }

    private void ApplyDailyRestart()
    {
        if (!Elsewhere) _restartTimeBox.Enabled = _restartPlayersBox.Enabled = _settings.DailyRestart;
        _restartSchedule = _settings.DailyRestart
            ? new RestartSchedule(_settings.DailyRestartMinute, _settings.DailyRestartWithPlayers, DateTime.Now) : null;
    }

    /// <summary>
    /// The switch is for all instances. If some have Auto start and others don't, as chosen in Server Actions, it is grey and
    /// a button leads there.
    /// </summary>
    private void ShowAutoStart()
    {
        bool Has(Instance i) => For(RunOf(i), () => _settings.RestartAfterCrash);
        if (_main.AutoStartAll) foreach (var added in AllInstances.Where(i => !Has(i)).ToList()) For(RunOf(added), () => SetCrashRestart(true));
        var with = AllInstances.Count(Has);
        var all = AllInstances.Count > 0 ? with == AllInstances.Count : _main.AutoStartAll;
        if (_main.AutoStartAll != all)
        {
            _main.AutoStartAll = all;
            SaveSettings();
        }
        var showing = _showingInstance;
        _showingInstance = true;
        _crashRestartBox.Checked = all;
        _showingInstance = showing;
        _crashRestartBox.Enabled = true; // some with it and some without, from an older version: the switch sets them all
        _autoStartNote.Visible = _autoStartButton.Visible = false;
    }

    private void SetStartOnLaunch(bool on)
    {
        if (_showingInstance || _settings.StartOnLaunch == on) return;
        _settings.StartOnLaunch = on;
        SaveSettings();
        if (Here == Open && _launchStartBox.Checked != on) // changed in Server Actions: the switch on the page follows
        {
            _showingInstance = true;
            try { _launchStartBox.Checked = on; }
            finally { _showingInstance = false; }
        }
        RefreshInstances(); // the card of the instance shows it
        if (RunsAsService) Log(on ? "Auto Start Instance when the Service Starts is on for this instance: its server is started each time the service starts."
            : "Auto Start Instance when the Service Starts is off for this instance: when the service starts, its server is only started if it was running before and Auto start after a crash is on.");
        else Log(on ? "Auto Start Instance on BDS Manager Launch is on for this instance: its server is started each time BDS Manager is opened."
            : "Auto Start Instance on BDS Manager Launch is off for this instance: its server is not started when BDS Manager is opened by hand.");
    }

    private void SetAutoStartOfAll(bool on)
    {
        if (_showingInstance) return;
        _main.AutoStartAll = on;
        SaveSettings();
        foreach (var instance in AllInstances) For(RunOf(instance), () => SetCrashRestart(on));
        ShowAutoStart();
    }

    private void SetCrashRestart(bool on)
    {
        if (_settings.RestartAfterCrash == on) return;
        _settings.RestartAfterCrash = on;
        SaveSettings();
        Log(on ? "Auto start on: BDS Manager starts the server again if it stops unexpectedly, and when " + (RunsAsService ? "the service" : "it") + " starts" + (RunsAsService ? "" : " with Windows") + "." : "Auto start off: the server stays stopped if it stops unexpectedly, and when BDS Manager starts with Windows.");
        RefreshInstances();
        if (on || _crashRestartAt == null) return;
        _crashRestartAt = null;
        RefreshServerState();
    }

    private void SetDailyRestart()
    {
        if (_showingInstance) return;
        SetDailyRestart(_dailyRestartBox.Checked, _restartTimeBox.SelectedIndex * RestartTimeStep, (RestartWithPlayers)_restartPlayersBox.SelectedIndex);
    }

    /// <summary>The daily restart as chosen here or on the web page, for the instance at hand.</summary>
    private void SetDailyRestart(bool on, int minute, RestartWithPlayers withPlayers)
    {
        if ((on, minute, withPlayers) == (_settings.DailyRestart, _settings.DailyRestartMinute, _settings.DailyRestartWithPlayers)) return;
        _settings.DailyRestart = on;
        _settings.DailyRestartMinute = minute;
        _settings.DailyRestartWithPlayers = withPlayers;
        SaveSettings();
        ApplyDailyRestart();
        QueueDurationLog(nameof(AppSettings.DailyRestart), !on ? "The daily restart of the server is off."
            : $"The server restarts every day at {TimeText(minute)}. If players are online: " + withPlayers switch
            {
                RestartWithPlayers.Wait => "it waits until everyone has left.",
                RestartWithPlayers.Skip => "the restart is skipped that day.",
                _ => "they are warned in the chat 10, 5 and 1 minutes before.",
            });
    }

    private void ShowWindowsStart()
    {
        var showing = _showingInstance;
        _showingInstance = true;
        try { _windowsStartBox.Checked = _windowsStart.IsOn; }
        catch (Exception ex) when (IsRegistryProblem(ex)) { Log($"Couldn't read whether BDS Manager starts with Windows: {ex.Message}"); }
        finally { _showingInstance = showing; }
    }

    private void SetWindowsStart(bool on)
    {
        if (_showingInstance || ServiceLink.Headless) return; // the account of the service never signs in
        try
        {
            _windowsStart.Set(on);
            Log(on ? RunsAsService ? "BDS Manager's icon is there when you sign in to Windows. The service starts the servers." : "BDS Manager starts in the notification area when you sign in to Windows, and starts the servers with Auto start."
                : "BDS Manager no longer starts with Windows.");
        }
        catch (Exception ex) when (IsRegistryProblem(ex))
        {
            Log($"Starting with Windows could not be changed: {ex.Message}");
            Error(T($"Windows didn't allow this to be changed.\n\n{ex.Message}"));
            ShowWindowsStart();
        }
    }

    private void FollowMoveForWindowsStart()
    {
        if (ServiceLink.Headless) return;
        try
        {
            if (!_windowsStart.FollowMove()) return;
            Log("BDS Manager was moved, so Windows now starts it from its new folder when you sign in.");
            ShowWindowsStart();
        }
        catch (Exception ex) when (IsRegistryProblem(ex)) { Log($"Couldn't update how BDS Manager starts with Windows: {ex.Message}"); }
    }

    private static bool IsRegistryProblem(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    // ───────────────────────────── Crashes ─────────────────────────────

    /// <summary>The server stopped without being asked to: plans starting it again, if that is on.</summary>
    private void ServerCrashed(int exitCode)
    {
        if (_serviceStopping) return;
        Log($"The server stopped unexpectedly (exit code {exitCode}).");
        _appLog.Error($"Server stopped unexpectedly (exit code {exitCode})");
        var restart = _settings.RestartAfterCrash && !_exiting ? _crashRestarts.Next(DateTime.Now) : null;
        DiscordServerCrashed(restart != null ? _crashRestarts.Count : null);
        if (!_settings.RestartAfterCrash || _exiting) return;
        if (restart is { } wait)
        {
            _crashRestartAt = DateTime.Now + wait;
            Log($"BDS Manager starts the server again in {wait.TotalSeconds:N0} seconds.");
            _appLog.Info($"Auto start after a crash in {wait.TotalSeconds:N0} seconds");
            Notify(10000, T("The server stopped unexpectedly"), T("BDS Manager is starting it again."), ToolTipIcon.Warning);
            return;
        }
        var times = CrashRestarts.MaxPerHour;
        Log($"The server was already started again {times} times within an hour, so it stays stopped. Look for the cause in the lines above, then start it with Server Actions.");
        Notify(10000, T("The server keeps stopping"),
            T($"It was started again {times} times within an hour, so BDS Manager leaves it stopped now. The Console page shows what happened."), ToolTipIcon.Error);
    }

    // ───────────────────────────── Every 2 seconds ─────────────────────────────

    private async Task KeepRunningAsync()
    {
        if (_busy || _startChecking || _exiting || _leaving) return; // looked at again in a moment
        var now = DateTime.Now;
        if (_server.IsRunning && BackingUpHere && Here.NextBackup is { } backup && now >= backup)
        {
            ApplyBackupSchedule();
            await BackUpNowAsync(scheduled: true);
            foreach (var world in OtherWorldsToBackUp()) await BackUpNowAsync(scheduled: true, world);
            return;
        }
        if (_crashRestartAt is { } at)
        {
            if (now < at) return;
            _crashRestartAt = null;
            // Nobody may be there to answer a message, so it isn't tried when it can't work.
            if (_server.IsRunning) return;
            if (ServerExePath is not { } exe || !File.Exists(exe) || HasExternalServer()) Log("The server was not started again: it is gone, or runs outside BDS Manager.");
            else StartServer(interactive: false);
            RefreshServerState();
            return;
        }

        if (_restartSchedule is not { } schedule) return;
        if (!_server.IsRunning || _server.IsStopping)
        {
            schedule.Reset(now);
            return;
        }
        if (!_server.HasStarted) return;
        var next = schedule.Next(now, _players.OnlineCount);
        switch (next.Step)
        {
            case RestartStep.Warn:
                var minutes = next.Minutes;
                _server.SendCommand("say " + (minutes == 1 ? T("The server restarts in 1 minute.") : T($"The server restarts in {minutes} minutes.")));
                DiscordRestartWarning(minutes);
                Log($"Daily restart: told the players that the server restarts in {minutes} minute(s).");
                break;
            case RestartStep.Wait:
                Log($"Daily restart waiting: {_players.OnlineCount} player(s) online. The server restarts once everyone has left.");
                break;
            case RestartStep.Skip:
                Log($"Daily restart skipped: {_players.OnlineCount} player(s) online. The next one is {schedule.Due:g}.");
                break;
            case RestartStep.Missed:
                Log($"Daily restart skipped: its time passed while BDS Manager couldn't do it. The next one is {schedule.Due:g}.");
                break;
            case RestartStep.Restart:
                await RestartForScheduleAsync();
                break;
        }
    }

    /// <summary>Stops the server safely and starts it again: no questions, no windows.</summary>
    private async Task RestartForScheduleAsync()
    {
        SetBusy(true, "Scheduled daily restart");
        try
        {
            Log("Daily restart: stopping the server (saving worlds)…");
            DiscordBackSoon(update: false);
            SetStatus(T("Restarting the server…"), marquee: true);
            if (!await _server.StopAsync(AutoInstallStopTimeout))
            {
                _server.Kill();
                Log($"The server didn't stop within {AutoInstallStopTimeout.TotalMinutes:N0} minutes, so it was force-closed.");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log($"Daily restart: the server could not be stopped: {ex.Message}");
        }
        finally
        {
            SetStatus(T("Idle"));
            SetBusy(false);
        }
        if (_exiting) return;
        if (_server.IsRunning)
        {
            _discordBackSoon = false;
            Log("Daily restart: the server is still running, so it was not restarted.");
        }
        else StartServer(interactive: false);
    }
}
