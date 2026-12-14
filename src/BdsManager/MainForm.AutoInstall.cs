namespace BdsManager;

/// <summary>
/// Automatic installs: an update found by the automatic checks is installed without any questions once no players
/// have been online for 90 minutes. The server is stopped safely, updated (keeping every settings file) and started
/// again if it was running.
/// </summary>
public sealed partial class MainForm
{
#if DEBUG
    // Debug builds only, for trying automatic installs without waiting 90 minutes or needing an older server:
    // BDSUPDATER_TEST_QUIET_MINUTES shortens the quiet time; BDSUPDATER_TEST_FORCE_UPDATE=1 treats the latest version
    // as an update even when it's installed (it is reinstalled). Release builds have neither.
    private static readonly TimeSpan AutoInstallQuietTime =
        double.TryParse(Environment.GetEnvironmentVariable("BDSUPDATER_TEST_QUIET_MINUTES"), out var testMinutes)
            ? TimeSpan.FromMinutes(testMinutes) : TimeSpan.FromMinutes(90);
    private static readonly bool TestForceUpdate = Environment.GetEnvironmentVariable("BDSUPDATER_TEST_FORCE_UPDATE") == "1";
#else
    private static readonly TimeSpan AutoInstallQuietTime = TimeSpan.FromMinutes(90);
    private const bool TestForceUpdate = false;
#endif
    private static readonly TimeSpan AutoInstallStopTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutoInstallRetryDelay = TimeSpan.FromMinutes(30);

    private readonly CheckBox _autoInstallBox = new()
    {
        Text = "Install updates automatically once no players have been online for 90 minutes",
        AutoSize = true,
        Margin = new Padding(23, 2, 3, 0), // under "Check for updates automatically", as part of it
    };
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
        _autoInstallBox.Enabled = _settings.CheckForUpdatesOnStartup;
        _autoInstallBox.CheckedChanged += (_, _) => SetAutoInstall(_autoInstallBox.Checked);
        _autoInstallTimer.Tick += async (_, _) => await TryAutoInstallAsync();
        _autoInstallTimer.Start();
    }

    private void SetAutoInstall(bool enabled)
    {
        if (_settings.AutoInstallUpdates == enabled) return;
        _settings.AutoInstallUpdates = enabled;
        SaveSettings();
        Log(enabled
            ? "Updates found by the automatic checks will be installed automatically once no players have been online for 90 minutes."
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
        Log($"Update {release.VersionText} will be installed automatically once no players have been online for 90 minutes" +
            (quiet >= AutoInstallQuietTime ? " (already the case)." : $" (quiet for {SystemSummary.FormatDuration(quiet)} so far)."));
        RefreshVersions();
    }

    /// <summary>Runs every minute: installs the waiting update when nobody has been online for 90 minutes.</summary>
    private async Task TryAutoInstallAsync()
    {
        if (_autoInstallTarget is not { } target || _autoInstallRunning || !AutoInstallOn) return;
        if (!Version.TryParse(_settings.InstalledVersion, out var installed) || (installed >= target.Version && !TestForceUpdate))
        {
            _autoInstallTarget = null; // installed meanwhile (or the version is unknown): nothing to do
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
            if (!await ConfirmNoPlayersAsync()) return;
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
            Log($"Automatic install waiting: the server reports {count} player(s) online, so the 90 minutes start again.");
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
        var installedVersion = _settings.InstalledVersion;
        try
        {
            Log($"Installing update {target.VersionText} automatically: nobody has been online for " +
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
                Log($"Automatic install postponed. Version {release.VersionText} is downloaded and waits until nobody has been online for 90 minutes.");
                SetStatus("Idle");
                return;
            }

            if (_server.IsRunning)
            {
                SetStatus("Stopping the server for the update…", marquee: true);
                Log("Stopping the server for the update (saving worlds)…");
                if (!await _server.StopAsync(AutoInstallStopTimeout))
                {
                    _server.Kill();
                    Log($"The server didn't stop within {AutoInstallStopTimeout.TotalMinutes:N0} minutes, so it was force-closed.");
                }
                stopped = true;
            }

            // Every settings file is kept: an automatic install never replaces your configuration.
            await InstallPackageAsync(release, zipPath, serverDir, new HashSet<string>(StringComparer.OrdinalIgnoreCase), quiet: true);
            _autoInstallTarget = null;
            Log($"Automatic update complete: {installedVersion} → {release.VersionText}." +
                (stopped ? " Starting the server again." : ""));
            _tray.ShowBalloonTip(5000, "Bedrock server updated",
                $"Updated to {release.VersionText} automatically while no players were online.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log($"Automatic update failed: {ex.Message} " +
                (_installStarted
                    ? "Any files already replaced were restored from the backup, and your worlds were not touched."
                    : "Your server folder was not changed.") +
                " BDS Manager tries again in 30 minutes.");
            SetStatus("Automatic update failed.");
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
