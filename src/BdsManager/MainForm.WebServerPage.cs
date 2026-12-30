using System.Globalization;

namespace BdsManager;

// The Server page of the web pages, for any instance: Status, Bedrock Server Updater, and Restart and Recovery Settings, built
// here from the same values and texts as BDS Manager's own Server page (in its language), and sent as sections whenever they
// change (looked at with the instances, every 2 seconds). What is changed there comes back as "set" (a setting, through the
// same methods as the controls on this PC) or "do" (a button), for the instance the page is about, whether or not it is the
// one open on the PC. Left out on purpose: Reset Server Configurations, Advanced Server Configurations and Discord.
public sealed partial class MainForm
{
    private readonly Dictionary<string, string> _webPagesSent = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Server page of every instance, each sent when it changed since the last time.</summary>
    private void SendWebPages()
    {
        foreach (var instance in AllInstances)
        {
            var message = new WebMessage(WebMessage.Page) { Instance = instance.Name, PageName = "server", Sections = WebServerSections(instance) };
            var encoded = WebBridge.Encode(message);
            if (_webPagesSent.TryGetValue(instance.Name, out var sent) && sent == encoded) continue;
            if (_webUi.Send(message)) _webPagesSent[instance.Name] = encoded;
        }
    }

    private List<WebSection> WebServerSections(Instance instance) => For(RunOf(instance), () =>
    {
        // ─── Status ───
        var running = _server.IsRunning;
        var external = !running && _external != null;
        var info = InfoOf(instance);
        List<WebRow> status =
        [
            new(T("Installed version:"), InstalledText ?? (ServerDirectory == null ? "—"
                : File.Exists(Path.Combine(ServerDirectory, ServerInstaller.ServerExe)) ? T("Unknown (start the server once to detect it)")
                : T($"Not installed (no {ServerInstaller.ServerExe} in the server folder)"))),
            new(T("Latest on minecraft.net:"), _latest == null ? T("Not checked yet")
                : _latest.DisplayText + (!IsUpdateAvailable() ? ""
                    : _autoInstallTarget != null && AutoInstallOn ? T($"   ← update available; installs automatically when no players have been on for {_settings.AutoInstallQuietTime}")
                    : T("   ← update available")), IsUpdateAvailable() ? "green" : null),
            new(T("Players:"), running && _server.HasStarted
                ? (_players.OnlineNames is var names && names.Count == 0
                    ? T($"{names.Count + (MaxPlayers() is { } m ? $"/{m}" : "")}   (nobody online)")
                    : $"{names.Count}{(MaxPlayers() is { } max ? $"/{max}" : "")}:  {string.Join(", ", names)}")
                : running ? T("—   (starting)") : external ? T("Not known") : "—"),
            new(T("Uptime:"), (running ? _server.StartedAt : _external?.Started) is { } since
                ? T($"{SystemSummary.FormatDuration(DateTime.Now - since)}   (since {since.ToString(since.Date == DateTime.Today ? "t" : "g", CultureInfo.CurrentCulture)})")
                : external ? T("Not known") : "—"),
            new(T("Private IP:"), AdapterOf()?.Ip ?? "—"),
            new(T("Public IP:"), PublicIpHere() ?? "—"),
            new(T("TCP Ports:"), info.Tcp),
            new(T("UDP Ports:"), info.Udp),
            new(T("Server:"), running ? T($"Running (process {_server.ProcessId})") : T("Not running under BDS Manager"), running ? "green" : null),
            new(T("World:"), (running ? _loadedWorld ?? ActiveWorldName() : ActiveWorldName()) is { } world
                ? T($"{world}   (seed: {SeedOf(world)})") + (running || external ? "" : T("   (loads when the server starts)"))
                : "—"),
        ];
        List<WebField> statusFields = [];
        if (_pending is { } pending && !(Version.TryParse(_settings.InstalledVersion, out var has) && has >= pending.Release.Version))
        {
            var version = pending.Release.DisplayText;
            statusFields.Add(new("installPending", "button", T($"Install downloaded {version}"), "primary", !_busy) { ConfirmPlayers = true });
        }

        // ─── Bedrock Server Updater ───
        var checks = _settings.CheckForUpdatesOnStartup;
        List<WebField> updater = [new("checkUpdates", "button", T("Check for Updates"), null, !_busy)];
        if (IsUpdateAvailable() && _latest is { } latest)
        {
            var version = latest.DisplayText;
            updater.Add(new("installUpdate", "button", T($"Update to {version}"), "primary", !_busy && !_startChecking) { ConfirmPlayers = true });
        }
        updater.AddRange(
        [
            new("autoUpdate", "switch", T("Automatic Bedrock server update check every"), Bool(checks)),
            Duration("checkEvery", _settings.UpdateCheckInterval, AppSettings.MinUpdateCheckMinutes, checks),
            new("checkAtStartup", "switch", T("Check on startup"), Bool(_settings.CheckAtStartup), checks),
            new("autoInstall", "switch", T("Install updates after no player activity for"), Bool(_settings.AutoInstallUpdates), checks),
            Duration("quietTime", _settings.AutoInstallQuietTime, AppSettings.MinQuietMinutes, checks && _settings.AutoInstallUpdates),
        ]);

        // ─── Restart and Recovery Settings ───
        var daily = _settings.DailyRestart;
        List<WebField> keepRunning =
        [
            new("startOnLaunch", "switch", T("Auto Start Instance on BDS Manager Launch"), Bool(_settings.StartOnLaunch)),
            new("autoStartAll", "switch", T("Auto start configured instances after a crash, and when BDS Manager starts with Windows"), Bool(_main.AutoStartAll)),
            new("dailyRestart", "switch", T("Restart the server every day at"), Bool(daily)),
            new("restartTime", "choice", T("Time of the daily restart"), $"{_settings.DailyRestartMinute}", daily)
            {
                Options = [.. Enumerable.Range(0, 24 * 60 / RestartTimeStep).Select(i => new WebOption($"{i * RestartTimeStep}", TimeText(i * RestartTimeStep)))],
            },
            new("restartPlayers", "choice", T("If players are online:"), $"{(int)_settings.DailyRestartWithPlayers}", daily)
            {
                Options = [new("0", T("Warn them in the chat 10, 5 and 1 minutes before")), new("1", T("Wait until everyone has left")), new("2", T("Skip the restart that day"))],
            },
        ];
        // It is a setting of the person who uses this PC: the BDS Manager without a window, which has the service's account, can't change it.
        if (!ServiceLink.Headless) keepRunning.Add(new("windowsStart", "switch", T("Start BDS Manager when you sign in to Windows"), Bool(_windowsStartBox.Checked)));

        return new List<WebSection>
        {
            new("status", T($"Status of \"{instance.Name}\""), null, status, statusFields),
            new("updater", T("Bedrock Server Updater"), IsUpdateAvailable() ? T("Update Available") : null, [], updater),
            new("keep-running", T("Restart and Recovery Settings"), null, [], keepRunning),
        };
    });

    private static string Bool(bool value) => value ? "true" : "false";

    /// <summary>A number and a unit: "5|0" is 5 minutes (the unit is a DurationUnit).</summary>
    private static WebField Duration(string key, DurationSetting value, int minMinutes, bool enabled) =>
        new(key, "duration", "", $"{value.Value}|{(int)value.Unit}", enabled)
        {
            Min = minMinutes,
            Options = [.. Enum.GetValues<DurationUnit>().Select(u => new WebOption($"{(int)u}", DurationSetting.UnitName(u)))],
        };

    internal static DurationSetting? ParseDuration(string? value, int minMinutes)
    {
        var parts = (value ?? "").Split('|');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var unit) || !Enum.IsDefined((DurationUnit)unit)) return null;
        var duration = new DurationSetting(number, (DurationUnit)unit);
        return number < DurationSetting.MinimumFor(duration.Unit, minMinutes) || number > DurationSetting.MaxValue ? null : duration;
    }

    // ───────────────────────────── Changes from the web ─────────────────────────────

    /// <summary>A setting of the Server page, changed on the web. Null if done; otherwise why not, in English.</summary>
    private string? SetFromWeb(InstanceRun run, string key, string? value)
    {
        bool? on = value switch { "true" => true, "false" => false, _ => null };
        var problem = For(run, () =>
        {
            switch (key)
            {
                case "autoUpdate" when on is { } v: _ = SetAutoUpdateAsync(v); return null;
                case "checkAtStartup" when on is { } v: SetCheckAtStartup(v); return null;
                case "autoInstall" when on is { } v: SetAutoInstall(v); return null;
                case "checkEvery":
                    if (ParseDuration(value, AppSettings.MinUpdateCheckMinutes) is not { } every) return "That time between checks isn't allowed.";
                    SetUpdateCheckInterval(every);
                    return null;
                case "quietTime":
                    if (ParseDuration(value, AppSettings.MinQuietMinutes) is not { } quiet) return "That time without players isn't allowed.";
                    SetAutoInstallQuietTime(quiet);
                    return null;
                case "startOnLaunch" when on is { } v: SetStartOnLaunch(v); return null;
                case "autoStartAll" when on is { } v: SetAutoStartOfAll(v); return null;
                case "dailyRestart" when on is { } v: SetDailyRestart(v, _settings.DailyRestartMinute, _settings.DailyRestartWithPlayers); return null;
                case "restartTime":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minute) || minute % RestartTimeStep != 0 || minute >= 24 * 60) return "That time isn't one of the choices.";
                    SetDailyRestart(_settings.DailyRestart, minute, _settings.DailyRestartWithPlayers);
                    return null;
                case "restartPlayers":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var choice) || !Enum.IsDefined((RestartWithPlayers)choice)) return "That isn't one of the choices.";
                    SetDailyRestart(_settings.DailyRestart, _settings.DailyRestartMinute, (RestartWithPlayers)choice);
                    return null;
                case "windowsStart" when on is { } v:
                    SetWindowsStart(v);
                    ShowWindowsStart(); // the web page shows this PC's switch, which otherwise only follows for the open instance
                    return null;
                case "colour":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var colour) || colour >= InstanceColours.All.Length) return "That colour isn't one of the choices.";
                    SetInstanceColour(run.Instance!, colour);
                    return null;
                default: return "BDS Manager doesn't know that setting.";
            }
        });
        if (problem == null && run == Open) ShowServerSettings(); // the switches on this PC follow
        return problem;
    }

    /// <summary>The Server page's switches on this PC show the open instance's settings again, after a change from the web.</summary>
    private void ShowServerSettings()
    {
        _showingInstance = true;
        try
        {
            _autoUpdateBox.Checked = _settings.CheckForUpdatesOnStartup;
            _checkAtStartupBox.Checked = _settings.CheckAtStartup;
            _autoInstallBox.Checked = _settings.AutoInstallUpdates;
            ShowDuration(_checkEveryValue, _checkEveryUnit, _settings.UpdateCheckInterval, AppSettings.MinUpdateCheckMinutes);
            ShowDuration(_quietTimeValue, _quietTimeUnit, _settings.AutoInstallQuietTime, AppSettings.MinQuietMinutes);
            EnableUpdateSettings();
            ShowKeepRunning();
        }
        finally { _showingInstance = false; }
    }

    /// <summary>A button of the Server page, clicked on the web. The reply says what came of it.</summary>
    private async Task<WebMessage> DoFromWebAsync(InstanceRun run, string key, string who)
    {
        static WebMessage No(string why) => new(WebMessage.Reply) { Error = why };
        var instance = run.Instance!;
        switch (key)
        {
            case "checkUpdates":
                return await ForAsync(run, async () =>
                {
                    if (_busy) return No("The instance is busy. Try again in a moment.");
                    try
                    {
                        var latest = await LookUpReleaseAsync(ServerIsPreview, TimeSpan.Zero);
                        if (latest.Preview != ServerIsPreview) return No("The server folder changed meanwhile.");
                        _latest = latest;
                        _settings.LastUpdateCheck = DateTime.Now;
                        SaveSettings();
                        RefreshVersions();
                        var version = latest.DisplayText;
                        if (IsUpdateAvailable())
                        {
                            Log($"Update available: {InstalledText} → {version} (checked by {who} in the Web Management UI).");
                            DiscordUpdateFound(latest);
                            return new WebMessage(WebMessage.Reply) { Ok = true, Info = T($"Version {version} is available.") };
                        }
                        Log($"Latest version on minecraft.net: {version} (checked by {who} in the Web Management UI).");
                        return new WebMessage(WebMessage.Reply) { Ok = true, Info = T($"The server is up to date ({version}).") };
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
                    {
                        Log($"Update check failed: {ex.Message}");
                        return No($"Could not check for updates: {ex.Message}");
                    }
                });
            case "installUpdate" or "installPending":
            {
                var (release, busy, dir) = For(run, () => (key == "installPending" ? _pending?.Release : IsUpdateAvailable() ? _latest : null, _busy || _startChecking, ServerDirectory));
                if (release == null || dir == null) return No("There is no update to install.");
                if (busy) return No("The instance is busy. Try again in a moment.");
                _ = ForAsync(run, () => WebInstallAsync(release, dir, who)); // takes minutes: the page follows it on the card
                var version = release.DisplayText;
                return new WebMessage(WebMessage.Reply) { Ok = true, Info = T($"Installing version {version}. The server is stopped for it and started again.") };
            }
            case "moveUp" or "moveDown":
            {
                var at = EveryInstance.IndexOf(instance);
                MoveInstance(instance, key == "moveUp" ? at - 1 : at + 1);
                return new WebMessage(WebMessage.Reply) { Ok = true };
            }
            default:
                return No("BDS Manager doesn't know that button.");
        }
    }

    /// <summary>An update asked for on the web: like an automatic one (no questions on this PC), whoever is online; the page asked first.</summary>
    private async Task WebInstallAsync(ServerRelease target, string serverDir, string who)
    {
        SetBusy(true, "BDS update from the web");
        _installStarted = false;
        var stopped = false;
        var installedVersion = InstalledText;
        try
        {
            Log($"Installing update {target.DisplayText}, as {who} asked in the Web Management UI.");
            ServerRelease release;
            string zipPath;
            if (_pending is { } pending && pending.Release.Version >= target.Version && Downloader.IsServerPackage(pending.ZipPath))
                (release, zipPath) = (pending.Release, pending.ZipPath);
            else
                (release, zipPath) = (target, await DownloadReleaseAsync(target));
            if (_server.IsRunning)
            {
                SetStatus(T("Stopping the server for the update…"), marquee: true);
                Log("Stopping the server for the update (saving worlds)…");
                DiscordBackSoon(update: true);
                if (!await _server.StopAsync(AutoInstallStopTimeout))
                {
                    _server.Kill();
                    Log($"The server didn't stop within {AutoInstallStopTimeout.TotalMinutes:N0} minutes, so it was force-closed.");
                }
                stopped = true;
            }
            await InstallPackageAsync(release, zipPath, serverDir, quiet: true);
            _autoInstallTarget = null;
            Log($"Update complete: {installedVersion} → {release.DisplayText}." + (stopped ? " Starting the server again." : ""));
        }
        catch (Exception ex)
        {
            Log($"The update failed: {ex.Message} " + (_installStarted
                ? "Any files already replaced were restored from the backup, and your worlds were not touched."
                : "Your server folder was not changed."));
            SetStatus(T("The update failed."));
        }
        finally
        {
            SetBusy(false);
            if (stopped && !_server.IsRunning) StartServer(interactive: false);
            RefreshVersions();
        }
    }
}
