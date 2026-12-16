namespace BdsManager;

/// <summary>
/// Automatic installs: an update found by the automatic checks is installed without any questions once no players
/// have been online for the time chosen in the Bedrock Server Updater section (90 minutes unless changed). The server
/// is stopped safely, updated (keeping every settings file) and started again if it was running.
/// </summary>
public sealed partial class MainForm
{
#if DEBUG
    // Debug builds only, for trying automatic installs without waiting or needing an older server:
    // BDSUPDATER_TEST_QUIET_MINUTES shortens the quiet time; BDSUPDATER_TEST_FORCE_UPDATE=1 treats the latest version
    // as an update even when it's installed (it is reinstalled). Release builds have neither.
    private static readonly TimeSpan? TestQuietTime =
        double.TryParse(Environment.GetEnvironmentVariable("BDSUPDATER_TEST_QUIET_MINUTES"), out var testMinutes)
            ? TimeSpan.FromMinutes(testMinutes) : null;
    private TimeSpan AutoInstallQuietTime => TestQuietTime ?? _settings.AutoInstallQuietTime.Span;
    private static readonly bool TestForceUpdate = Environment.GetEnvironmentVariable("BDSUPDATER_TEST_FORCE_UPDATE") == "1";
#else
    private TimeSpan AutoInstallQuietTime => _settings.AutoInstallQuietTime.Span;
    private const bool TestForceUpdate = false;
#endif
    private static readonly TimeSpan AutoInstallStopTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutoInstallRetryDelay = TimeSpan.FromMinutes(30);

    private readonly OreCheckBox _autoInstallBox = new()
    {
        Text = T("Install them once nobody has been online for"),
        AutoSize = true,
        Switch = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(23, 3, 3, 3), // under "Check for updates automatically", as part of it
    };
    private readonly OreNumberBox _quietTimeValue = DurationValueBox(T("Time without players before installing"));
    private readonly OreComboBox _quietTimeUnit = DurationUnitBox(T("Unit for the time without players"));
    private readonly PlayerActivity _players = new(DateTime.Now);
    private readonly System.Windows.Forms.Timer _autoInstallTimer = new() { Interval = 60_000 };
    private ServerRelease? _autoInstallTarget;  // an update waiting for a quiet server
    private bool _autoInstallRunning;
    private DateTime _autoInstallNotBefore;     // after a failure or an unanswered "list", wait before trying again
    private bool _externalServerNoted;

    private bool AutoInstallOn => _settings.AutoInstallUpdates && _settings.CheckForUpdatesOnStartup;

    private void SetUpAutoInstall()
    {
        _autoInstallBox.Checked = _settings.AutoInstallUpdates;
        WireDuration(_checkEveryValue, _checkEveryUnit, _settings.UpdateCheckInterval, AppSettings.MinUpdateCheckMinutes, SetUpdateCheckInterval);
        WireDuration(_quietTimeValue, _quietTimeUnit, _settings.AutoInstallQuietTime, AppSettings.MinQuietMinutes, SetAutoInstallQuietTime);
        EnableUpdateSettings();
        _durationLogTimer.Tick += (_, _) => LogDurationChange();
        _autoInstallBox.CheckedChanged += (_, _) => SetAutoInstall(_autoInstallBox.Checked);
        _autoInstallTimer.Tick += async (_, _) => await TryAutoInstallAsync();
        _autoInstallTimer.Start();
    }

    // ───────────────────────────── The durations chosen in the Bedrock Server Updater section ─────────────────────────────

    // Clicking the arrows changes the number many times: the log gets one line, once it has settled.
    private readonly System.Windows.Forms.Timer _durationLogTimer = new() { Interval = 1500 };
    private readonly SortedDictionary<string, string> _durationLog = []; // setting → its latest message

    private static OreNumberBox DurationValueBox(string accessibleName) => new()
    {
        Minimum = 1,
        Maximum = DurationSetting.MaxValue,
        Width = 130,
        Anchor = AnchorStyles.Left,
        AccessibleName = accessibleName,
    };

    /// <summary>The minutes / hours / days drop-down; its items are in the order of <see cref="DurationUnit"/>.</summary>
    private static OreComboBox DurationUnitBox(string accessibleName)
    {
        var box = new OreComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 120,
            Anchor = AnchorStyles.Left,
            AccessibleName = accessibleName,
        };
        box.Items.AddRange([.. Enum.GetValues<DurationUnit>().Select(DurationSetting.UnitName)]);
        return box;
    }

    /// <summary>Shows a duration in its number box and drop-down, and calls <paramref name="changed"/> when either is changed.</summary>
    private void WireDuration(OreNumberBox value, OreComboBox unit, DurationSetting current, int minMinutes, Action<DurationSetting> changed)
    {
        ShowDuration(value, unit, current, minMinutes);
        void Changed()
        {
            if (!_showingInstance) changed(new DurationSetting((int)value.Value, (DurationUnit)unit.SelectedIndex));
        }
        value.ValueChanged += (_, _) => Changed();
        unit.SelectedIndexChanged += (_, _) =>
        {
            value.Minimum = DurationSetting.MinimumFor((DurationUnit)unit.SelectedIndex, minMinutes); // may raise the number
            Changed();
        };
    }

    private static void ShowDuration(OreNumberBox value, OreComboBox unit, DurationSetting current, int minMinutes)
    {
        unit.SelectedIndex = (int)current.Unit;
        value.Minimum = DurationSetting.MinimumFor(current.Unit, minMinutes);
        value.Value = current.Value;
    }

    private void SetUpdateCheckInterval(DurationSetting interval)
    {
        if (_settings.UpdateCheckInterval == interval) return;
        _settings.UpdateCheckInterval = interval;
        SaveSettings();
        QueueDurationLog(nameof(AppSettings.UpdateCheckInterval), $"Automatic update checks now run at start-up and every {_settings.UpdateCheckInterval}.");
    }

    private void SetAutoInstallQuietTime(DurationSetting quietTime)
    {
        if (_settings.AutoInstallQuietTime == quietTime) return;
        _settings.AutoInstallQuietTime = quietTime;
        SaveSettings();
        // Going from 90 minutes to 2 hours passes through 2 minutes: leave time to finish before an install can start.
        var settled = DateTime.Now.AddMinutes(1);
        if (_autoInstallNotBefore < settled) _autoInstallNotBefore = settled;
        RefreshVersions();
        QueueDurationLog(nameof(AppSettings.AutoInstallQuietTime), $"Automatic installs now wait until no players have been online for {_settings.AutoInstallQuietTime}.");
    }

    private void QueueDurationLog(string setting, string text)
    {
        _durationLog[setting] = text;
        _durationLogTimer.Stop();
        _durationLogTimer.Start();
    }

    private void LogDurationChange()
    {
        _durationLogTimer.Stop();
        foreach (var text in _durationLog.Values) Log(text);
        _durationLog.Clear();
    }

    /// <summary>Each duration can be changed while the option it belongs to is ticked.</summary>
    private void EnableUpdateSettings()
    {
        _checkEveryValue.Enabled = _checkEveryUnit.Enabled = _settings.CheckForUpdatesOnStartup;
        _autoInstallBox.Enabled = _settings.CheckForUpdatesOnStartup; // automatic installs only follow the automatic checks
        _quietTimeValue.Enabled = _quietTimeUnit.Enabled = AutoInstallOn;
    }

    private void SetAutoInstall(bool enabled)
    {
        if (_settings.AutoInstallUpdates == enabled) return;
        _settings.AutoInstallUpdates = enabled;
        SaveSettings();
        EnableUpdateSettings();
        Log(enabled
            ? $"Updates found by the automatic checks will be installed automatically once no players have been online for {_settings.AutoInstallQuietTime}."
            : "Automatic installs turned off: BDS Manager will ask before installing an update.");
        // An update already known (from an earlier check) can wait for a quiet server straight away.
        if (enabled && IsUpdateAvailable() && _latest != null) QueueAutoInstall(_latest);
        RefreshVersions();
    }

    /// <summary>Remembers an update to install once the server has been quiet long enough.</summary>
    private void QueueAutoInstall(ServerRelease release)
    {
        if (_autoInstallTarget is { } queued && queued.Version >= release.Version) return;
        _autoInstallTarget = release;
        var quiet = _players.QuietFor(DateTime.Now);
        Log($"Update {release.DisplayText} will be installed automatically once no players have been online for {_settings.AutoInstallQuietTime}" +
            (quiet >= AutoInstallQuietTime ? " (already the case)." : $" (quiet for {SystemSummary.FormatDuration(quiet)} so far)."));
        RefreshVersions();
    }

    /// <summary>Runs every minute: installs the waiting update when nobody has been online for the chosen time.</summary>
    private async Task TryAutoInstallAsync()
    {
        if (_autoInstallTarget is not { } target || _autoInstallRunning || !AutoInstallOn) return;
        if (!Version.TryParse(_settings.InstalledVersion, out var installed) || target.Preview != ServerIsPreview || (installed >= target.Version && !TestForceUpdate))
        {
            _autoInstallTarget = null; // installed meanwhile, for another server (or the version is unknown): nothing to do
            RefreshVersions();
            return;
        }
        if (_busy || ServerDirectory is not { } dir || DateTime.Now < _autoInstallNotBefore) return;
        if (_players.QuietFor(DateTime.Now) < AutoInstallQuietTime) return;
        if (HasExternalServer())
        {
            if (!_externalServerNoted)
                Log("Automatic install waiting: the server is running outside BDS Manager, so BDS Manager can't see whether players are on it.");
            _externalServerNoted = true;
            return;
        }
        _externalServerNoted = false;

        _autoInstallRunning = true;
        try
        {
            if (!await ConfirmNoPlayersAsync() || _busy || ServerDirectory != dir) return;
            await RunAutoInstallAsync(target, dir);
        }
        finally
        {
            _autoInstallRunning = false;
        }
    }

    /// <summary>
    /// Asks a running server how many players are on ("list"), in case a join was missed. True when nobody is on or
    /// the server isn't running.
    /// </summary>
    private async Task<bool> ConfirmNoPlayersAsync()
    {
        if (!_server.IsRunning) return true;
        var count = await AskPlayerCountAsync();
        if (count == null)
        {
            Log("Automatic install waiting: the server didn't answer \"list\", so BDS Manager couldn't confirm nobody is on. It tries again in 30 minutes.");
            _autoInstallNotBefore = DateTime.Now + AutoInstallRetryDelay;
            return false;
        }
        if (count > 0)
        {
            _players.PlayersReported(count.Value, DateTime.Now);
            Log($"Automatic install waiting: the server reports {count} player(s) online, so the wait of {_settings.AutoInstallQuietTime} starts again.");
            return false;
        }
        return true;
    }

    /// <summary>Sends "list" and reads the count from "There are 0/10 players online:". Null if there's no answer.</summary>
    private async Task<int?> AskPlayerCountAsync()
    {
        var reply = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLine(string line)
        {
            if (PlayerActivity.ParseListCount(line) is { } n) reply.TrySetResult(n);
        }
        _server.OutputReceived += OnLine;
        try
        {
            if (!_server.SendCommand("list")) return null;
            var done = await Task.WhenAny(reply.Task, Task.Delay(TimeSpan.FromSeconds(15)));
            return done == reply.Task ? await reply.Task : null;
        }
        finally
        {
            _server.OutputReceived -= OnLine;
        }
    }

    /// <summary>Downloads, stops the server, installs and starts it again: no questions, no windows.</summary>
    private async Task RunAutoInstallAsync(ServerRelease target, string serverDir)
    {
        SetBusy(true);
        _installStarted = false;
        var stopped = false;
        var installedVersion = InstalledText;
        try
        {
            Log($"Installing update {target.DisplayText} automatically: nobody has been online for " +
                $"{SystemSummary.FormatDuration(_players.QuietFor(DateTime.Now))}.");

            // A download kept from earlier is used if it's this version or newer.
            ServerRelease release;
            string zipPath;
            if (_pending is { } pending && pending.Release.Version >= target.Version && Downloader.IsServerPackage(pending.ZipPath))
                (release, zipPath) = (pending.Release, pending.ZipPath);
            else
                (release, zipPath) = (target, await DownloadReleaseAsync(target));

            // Someone may have joined while it downloaded.
            if (_players.QuietFor(DateTime.Now) < AutoInstallQuietTime || !await ConfirmNoPlayersAsync())
            {
                SetPending(release, zipPath);
                Log($"Automatic install postponed. Version {release.DisplayText} is downloaded and waits until nobody has been online for {_settings.AutoInstallQuietTime}.");
                SetStatus(T("Idle"));
                return;
            }

            if (_server.IsRunning)
            {
                SetStatus(T("Stopping the server for the update…"), marquee: true);
                Log("Stopping the server for the update (saving worlds)…");
                if (!await _server.StopAsync(AutoInstallStopTimeout))
                {
                    _server.Kill();
                    Log($"The server didn't stop within {AutoInstallStopTimeout.TotalMinutes:N0} minutes, so it was force-closed.");
                }
                stopped = true;
            }

            await InstallPackageAsync(release, zipPath, serverDir, quiet: true);
            _autoInstallTarget = null;
            Log($"Automatic update complete: {installedVersion} → {release.DisplayText}." +
                (stopped ? " Starting the server again." : ""));
            _tray.ShowBalloonTip(5000, T("Bedrock server updated"),
                T($"Updated to {release.DisplayText} automatically while no players were online."), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log($"Automatic update failed: {ex.Message} " +
                (_installStarted
                    ? "Any files already replaced were restored from the backup, and your worlds were not touched."
                    : "Your server folder was not changed.") +
                " BDS Manager tries again in 30 minutes.");
            SetStatus(T("Automatic update failed."));
            _autoInstallNotBefore = DateTime.Now + AutoInstallRetryDelay;
        }
        finally
        {
            SetBusy(false);
            // Players get their server back whether or not the update worked.
            if (stopped && !_server.IsRunning) StartServer(interactive: false);
            RefreshVersions();
        }
    }
}
