namespace BdsManager;

// BDS Instance Manager, at the top of the Server page: creating, opening and managing instances. One instance is open
// at a time, which is the one the pages show. The servers of the others keep running (see MainForm.Running.cs).
public sealed partial class MainForm
{
    private readonly OreButton _newInstanceButton = new() { Text = T("New Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _manageInstancesButton = new() { Text = T("Manage Instances"), AutoSize = true };
    /// <summary>Above Manage Instances, only while an instance has no server any more ("Not installed").</summary>
    private readonly OreButton _refreshInstancesButton = new()
    {
        Text = T("Refresh Instances"), AutoSize = true, Visible = false, Margin = new Padding(3, 0, 3, 0),
        AccessibleDescription = T("Take the instances whose server is missing off the list, and find new ones"),
    };

    /// <summary>The instances whose server is gone, such as after their folder was emptied in File Explorer, and that nothing is being done with.</summary>
    private List<Instance> MissingInstances =>
        [.. AllInstances.Where(i => !Instances.HasServer(i.Folder) && RunOf(i) is { Busy: false, StartChecking: false } run && !run.Server.IsRunning)];

    /// <summary>
    /// Refresh Instances: takes the instances whose server is missing off the list, as Delete does with "only off the list": their
    /// settings and backups are kept, for if the server comes back. Moved ones are followed first, and new ones found.
    /// </summary>
    private void ForgetMissingInstances()
    {
        FindNewInstances();
        var missing = MissingInstances;
        if (missing.Count > 0)
        {
            Store.Remove(_main, missing);
            foreach (var instance in missing) Log($"Refresh Instances: taken off the list, because its server is missing: \"{instance.Name}\" ({instance.Folder})");
            TidyRuns();
            // An instance is always open: after the open one, the newest of the others.
            if (_main.CurrentInstance == null && NewestOtherInstance(null) is { } next) UseServerFolder(next.Folder);
            ShowInstance();
        }
        else Log("Refresh Instances: no instance is missing its server.");
        ShowInstanceList();
    }

    /// <summary>Refresh Instances is there only while it has something to do.</summary>
    private void ShowRefreshInstances() => _refreshInstancesButton.Visible = MissingInstances.Count > 0;
    private bool _showingInstance;  // the controls are being filled with the settings of another instance

    private static SettingsStore Store => AppSettings.Store;
    /// <summary>The instances that are shown and run: all of them, or in Single-Instance Mode the one that is open.</summary>
    private List<Instance> AllInstances => SingleMode && EveryInstance.Count > 1 ? [.. EveryInstance.Where(i => i == _main.CurrentInstance)] : EveryInstance;

    /// <summary>Every instance there is, also those that Single-Instance Mode hides.</summary>
    private List<Instance> EveryInstance => _main.Instances ??= [];

    /// <summary>At start-up, before any settings are used: prepares them, follows instances that were moved, and looks for new instances.</summary>
    private List<string> LoadInstances()
    {
        var log = new List<string>();
        try
        {
            Store.Prepare(_main);
            log.AddRange(Store.FollowMoved(_main)); // before looking for new ones, or a moved one would be listed twice
            if (Instances.Discover(EveryInstance, AppSettings.InstancesDirectory, _main.HiddenInstances))
            {
                InstanceColours.Assign(EveryInstance);
                _main.Save();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Add($"The list of instances could not be saved: {ex.Message}"); }
        if (_main.BackupStrategies is not { Count: > 0 }) _main.BackupStrategies = BackupStrategies.ForNew(); // the settings could not be saved
        if (!_main.DefaultNoneMadeDefault)
        {
            _main.DefaultNoneMadeDefault = true;
            var before = _main.BackupStrategies[0].Name;
            if (BackupStrategies.MakeDefaultNoneTheDefault(_main.BackupStrategies, EveryInstance))
                log.Add($"\"Default (No backup)\" is the default backup strategy now. The instances that followed the default before keep \"{before}\" as their own strategy, so they are backed up as before.");
            try { _main.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Add($"The settings could not be saved: {ex.Message}"); }
        }
        return log;
    }

    private void FindNewInstances()
    {
        var before = _main.ServerDirectory;
        IReadOnlyList<string> moved = [];
        try
        {
            moved = Store.FollowMoved(_main);
            foreach (var line in moved) Log(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"A moved instance could not be updated: {ex.Message}"); }
        if (moved.Count > 0) TidyRuns();
        if (_main.ServerDirectory != before) ShowInstance();
        if (!Instances.Discover(EveryInstance, AppSettings.InstancesDirectory, _main.HiddenInstances)) return;
        InstanceColours.Assign(EveryInstance);
        SaveSettings();
        ShowInstanceList();
    }

    // ───────────────────────────── Moved instances ─────────────────────────────

    private readonly HashSet<string> _notMoved = new(StringComparer.OrdinalIgnoreCase); // folders the user said no to, until BDS Manager restarts

    /// <summary>
    /// Asks about missing instances that seem to be in the Instances folder now. It only asks where it can't be sure:
    /// after a move from another drive, or one from before BDS Manager kept track of the folders.
    /// </summary>
    private async Task AskAboutMovedAsync()
    {
        foreach (var missing in AllInstances.Where(i => !Instances.HasServer(i.Folder)).ToList())
        {
            if (Instances.LooksMoved(missing, EveryInstance, AppSettings.InstancesDirectory) is not { } found || !_notMoved.Add($"{missing.Folder}|{found}")) continue;
            var other = Instances.Find(EveryInstance, found);
            var (name, folder) = (missing.Name, missing.Folder);
            var use = new TaskDialogButton(T("Use This Folder"));
            if (Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Was \"{name}\" moved?"),
                Text = T($"It is missing from:\n{folder}\n\nA server that looks like it is in:\n{found}") + "\n\n" +
                       T("Use This Folder keeps the instance with its settings, players and backups, in the new place.") + ListedText(other),
                Icon = TaskDialogIcon.Information,
                Buttons = { use, new TaskDialogButton(T("No")) },
                DefaultButton = use,
                AllowCancel = true,
            }) == use) await RelocateInstanceAsync(missing, found);
        }
    }

    private static string ListedText(Instance? other) => other is not { Name: var listed } ? ""
        : "\n\n" + T($"That folder is listed as the instance \"{listed}\" now. \"{listed}\" is taken off the list; no files are deleted.");

    /// <summary>For Locate: the folder the user chose for a missing instance. Asks first if it is listed as another one.</summary>
    private async Task LocateInstanceAsync(Instance instance, string folder)
    {
        if (Instances.Find(EveryInstance, folder) is { } other && other != instance)
        {
            var name = instance.Name;
            var use = new TaskDialogButton(T("Use This Folder"));
            if (Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Use this folder for \"{name}\"?"),
                Text = folder + ListedText(other),
                Icon = TaskDialogIcon.Information,
                Buttons = { use, TaskDialogButton.Cancel },
                DefaultButton = use,
                AllowCancel = true,
            }) != use) return;
        }
        await RelocateInstanceAsync(instance, folder);
    }

    private async Task RelocateInstanceAsync(Instance instance, string folder)
    {
        if (_busy || _startChecking) return;
        var from = instance.Folder;
        var other = Instances.Find(EveryInstance, folder) is { } found && found != instance ? found : null;
        var otherOpen = other != null && other == _main.CurrentInstance;
        try
        {
            if (otherOpen && !ConfirmPlayerChanges()) return;
            // The other one is taken off the list, so its server can't go on under that name.
            if (other != null && RunOf(other).Server.IsRunning && !await ForAsync(RunOf(other), () => StopServerAsync(T($"Opening the instance \"{instance.Name}\"")))) return;
            Store.Relocate(_main, instance, folder);
            TidyRuns();
            Log($"The instance \"{instance.Name}\" is in {folder} now (it was in {from}).");
            if (otherOpen) UseServerFolder(folder); // it was open under its other name
            else if (instance == _main.CurrentInstance) ShowInstance();
            else ShowInstanceList();
            // Its firewall rules name the program in the old folder: Windows would ask about the server, or block it.
            // Repairing the service, which is offered next then, makes them anew.
            if (!ServiceSetup.NeedsRepair()) await ForAsync(RunOf(instance), () => OfferFirewallRepairAsync(quietWhenFine: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"The folder of the instance \"{instance.Name}\" could not be changed: {ex.Message}");
            Error(T($"The list of instances could not be changed.\n\n{ex.Message}"));
        }
    }

    // ───────────────────────────── Switching ─────────────────────────────

    /// <summary>Opens the instance in <paramref name="folder"/> (added to the list if it's new) and shows it on every page. Null: none is open.</summary>
    private void UseServerFolder(string? folder, string? name = null)
    {
        // What goes on in the window goes on with the instance that is opened for it.
        var (before, moveBusy) = (Open, AtHand.Value == null && (Open.Busy && Open.Backup == null || _besideBackup));
        For(null, () =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            LogDurationChange();
            Store.Open(_main, folder, name);
            foreach (var run in _runs.Values) run.Settings = null; // those of the one open before are in its file now
            if (InstanceColours.Assign(EveryInstance)) SaveSettings();
            if (moveBusy && Open != before)
            {
                if (before.Backup == null) before.Busy = false; // one that is backed up stays busy with that
                Open.Busy = true;
                _besideBackup = false;
            }
            var opened = watch.Elapsed.TotalSeconds;
            ShowInstance();
            // No names of instances in the log of BDS Manager itself.
            if (watch.Elapsed.TotalSeconds >= 0.25) _appLog.Info($"Opening another instance held the window for {Seconds(watch.Elapsed.TotalSeconds)}: its settings {Seconds(opened)}, the pages {Seconds(watch.Elapsed.TotalSeconds - opened)}");
            if (folder != null) Log($"Opened the instance \"{_main.CurrentInstance?.Name}\" in {folder}");
        });
    }

    private Instance? _shownEverywhere, _backupsFor, _networkFor;

    /// <summary>The pages with a choice or a list of instances go along with the one that was opened: Backups and Network Settings.</summary>
    private void FollowOpenInstance()
    {
        if (_main.CurrentInstance is not { } open || open == _shownEverywhere) return;
        _shownEverywhere = open;
        if (AllInstances.Count < 2) return;
        _backupsFor = _networkFor = open; // once their list is read, or their page is opened
    }

    /// <summary>An instance was chosen in a list on one of the pages: the other pages show it too, if it can be opened now.</summary>
    private void FollowChoice(Instance chosen)
    {
        if (chosen == _main.CurrentInstance || OpenBlocked || !Instances.HasServer(chosen.Folder)) return;
        BeginInvoke(async () => await ForAsync(null, () => ShowInstanceAsync(chosen))); // once the list has closed
    }

    /// <summary>After another instance was opened: every page shows that one. What goes on with its server is in its InstanceRun already.</summary>
    private void ShowInstance() => For(null, ShowOpenInstance);

    private void ShowOpenInstance()
    {
        if (ServerDirectory is { } folder && DetectInstalledVersion(folder) is { } version) _settings.InstalledVersion = version;
        // Preview servers and full releases have their own updates.
        if (_latest?.Preview != ServerIsPreview) _latest = null;
        if (_pending?.Release.Preview != ServerIsPreview) _pending = null;
        if (_pending == null) FindPendingDownload();
        if (_latest == null && _releases.TryGetValue(ServerIsPreview, out var known)) _latest = known.Release;
        SaveSettings();
        _updateButton.Enabled = _trayUpdate.Enabled = _installPendingButton.Enabled = _trayInstallPending.Enabled = !_busy; // a backup of it may be running
        ShowConsole();
        FollowOpenInstance();

        // The settings are loaded already, so a control that gets the same value saves nothing.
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
            ShowDiscord();
            _playersPerWorldBox.Checked = _settings.PlayersPerWorld;
        }
        finally { _showingInstance = false; }
        OpenHistory();
        _aboutPublicIp = null; // it may be of the other kind
        if (Here.NextBackup == null) ApplyBackupSchedule();
        BuildNetworkSections();
        SetStatus(T("Idle"));
        RefreshAll();
        ShowInstanceList();
    }

    /// <summary>Opens another instance. Servers that run keep running. False if the user changed their mind or it can't be opened now.</summary>
    private async Task<bool> SwitchInstanceAsync(string folder, string? name = null)
    {
        if (!SwitchInstance(folder, name)) return false;
        await OfferFirewallForInstanceAsync(); // one without a server gets its rules when it is set up
        return true;
    }

    /// <summary>True while something goes on in the window that another instance can't be opened for. A backup goes on by itself.</summary>
    private bool OpenBlocked => Open.Busy && Open.Backup == null || Open.StartChecking || _none.Busy;

    private bool SwitchInstance(string folder, string? name = null)
    {
        if (OpenBlocked)
        {
            Info(T("Please wait for the current task to finish."));
            return false;
        }
        if (!ConfirmPlayerChanges()) return false;
        try { UseServerFolder(folder, name); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"The instance in {folder} could not be opened: {ex.Message}");
            Error(T($"The instance could not be opened.\n\n{ex.Message}"));
            return false;
        }
        return true;
    }

    // ───────────────────────────── New Instance ─────────────────────────────

    private NewInstanceWindow? _newInstanceWindow;

    /// <summary>The release a new instance gets: the latest one. If minecraft.net can't be reached, the newest package that was downloaded before.</summary>
    private async Task<(ServerRelease Release, bool Checked)> ReleaseForNewAsync(bool preview)
    {
        try { return (await LookUpReleaseAsync(preview, SharedAnswer), true); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            if (await Task.Run(() => Downloader.Stored(AppSettings.DownloadsDirectory, preview)) is not { } stored) throw;
            Log($"The latest version could not be looked up ({ex.Message}), so version {stored.DisplayText} from the downloads is used.");
            return (stored, false);
        }
    }

    /// <summary>For the New Instance window: which server there is, and whether it is in the downloads already. Null if that isn't known.</summary>
    private async Task<ServerSource?> SourceForNewAsync(bool preview)
    {
        try
        {
            var (release, isLatest) = await ReleaseForNewAsync(preview);
            return new ServerSource(release.VersionText, await Task.Run(() => Downloader.Has(AppSettings.DownloadsDirectory, release)), isLatest);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException) { return null; }
    }

    /// <summary>Shows the window that creates a new instance, and sets it up. False if the window was cancelled.</summary>
    private async Task<bool> NewInstanceAsync()
    {
        if (_newInstanceWindow is { Working: true } working)
        {
            working.Show();
            working.Activate();
            return true;
        }
        if (Occupied || _startChecking || !ConfirmPlayerChanges()) return false;
        _newInstanceWindow?.Close(); // one that is still there from the last time
        FindNewInstances();
        await ReadAdaptersNowAsync();
        var firewall = await UsesFirewallAsync();
        var (tcpInUse, udpInUse) = PortsInUse();
        var others = EveryInstance.Where(i => Instances.HasServer(i.Folder)).Select(i => (i.Name, Ports: For(RunOf(i), PortsHere))).ToList();
        var here = new NewInstanceSurroundings([.. EveryInstance], AppSettings.InstancesDirectory, InterfaceChoices(), others,
            InstancePorts.Of(new Dictionary<string, string>()).ForNew([.. others.Select(o => o.Ports)], tcpInUse, udpInUse), tcpInUse, OtherFirewall != null || !firewall ? null : true, null, SourceForNewAsync, Strategies) { BackupsOff = !_main.BackupsOn, Worlds = KnownWorldNames() };
        var window = InColourOfNext(new NewInstanceWindow(here, _appIcon));
        return await ShowNewInstanceAsync(window);
    }

    /// <summary>The names of the world folders of every instance, for the name a new instance's world gets.</summary>
    private List<string> KnownWorldNames() =>
        [.. EveryInstance.Select(i => i.Folder).SelectMany(folder =>
        {
            try { return Path.Combine(folder, "worlds") is var worlds && Directory.Exists(worlds) ? Directory.GetDirectories(worlds).Select(Path.GetFileName).OfType<string>() : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        })];

    /// <summary>The window is in front of everything while the user chooses. While the instance is set up, the other servers can be used.</summary>
    private async Task<bool> ShowNewInstanceAsync(NewInstanceWindow window)
    {
        if (window.ShowDialog(this) != DialogResult.OK)
        {
            window.Dispose();
            return false;
        }
        var plan = window.Plan();
        _newInstanceWindow = window;
        window.ShowProgress();
        window.Owner = this;
        window.Show();
        var made = await SetUpInstanceAsync(plan.Folder, plan.Name, plan.Preview, plan.Adapter, plan: plan, window: window) ? _main.CurrentInstance : null;
        _ = NewInstanceClosedAsync(window, made);
        return true;
    }

    /// <summary>After the set-up, once the user closes the window: starts the server, or shows the choices again if it failed.</summary>
    private async Task NewInstanceClosedAsync(NewInstanceWindow window, Instance? made)
    {
        var after = await window.ClosedAsync();
        if (_newInstanceWindow == window) _newInstanceWindow = null;
        if (_exiting || IsDisposed) return;
        if (after == NewInstanceWindow.After.Back && !Occupied)
        {
            window.ShowChoices();
            await ShowNewInstanceAsync(window);
            return;
        }
        window.Dispose();
        if (after == NewInstanceWindow.After.Network && made != null && EveryInstance.Contains(made)) For(null, () => ShowNetworkOf(made));
        if (after == NewInstanceWindow.After.Start && made != null && EveryInstance.Contains(made)) For(RunOf(made), () => StartServer());
    }

    /// <summary>Puts a strip on top of the window in the colour the new instance will get.</summary>
    private TWindow InColourOfNext<TWindow>(TWindow dialog) where TWindow : Form =>
        TitleStrip.OnTopOf(dialog, OreIcons.Instances, [InstanceColours.All[InstanceColours.Next(EveryInstance)]]);

    /// <summary>Writes what was chosen for the new instance, which is at hand, before its server runs for the first time. The server then creates the world with it.</summary>
    private void ApplyPlan(InstancePlan plan, Instance made)
    {
        if (PropertiesPath is not { } path || ServerDirectory is not { } folder) return;
        ServerProperties.Update(path, plan.Properties(), PropertiesBackupDirectory("new-world"));
        RememberWorldSettings();
        Log($"The new world is \"{plan.World}\" (seed: {(plan.Seed.Length > 0 ? plan.Seed : "random")}).");
        if (plan.Players.Count > 0)
        {
            PlayerLists.WriteAllowlist(Path.Combine(folder, PlayerLists.AllowlistFile), plan.Allowlist(), null);
            WaitingPermissions.Change(_settings.WaitingPermissions, folder, plan.Permissions());
            SaveSettings();
            Log($"Added {plan.Players.Count} player(s) to the allowlist.");
        }
        if (plan.OwnStrategy is { } own)
        {
            if (BackupStrategies.Named(Strategies, own.Name) is { } same) own = same; // made in the meantime: that one
            else
            {
                Strategies.Add(own);
                Log($"The backup strategy \"{own.Name}\" was saved: {own.Summary()}.");
            }
            if (plan.OwnDefault && Strategies[0] != own)
            {
                BackupStrategies.MakeDefault(Strategies, own);
                StrategiesChanged($"\"{own.Name}\" is the default backup strategy now.");
            }
        }
        UseStrategy(made, plan.OwnStrategy?.Name ?? plan.Strategy);
        ReloadPlayersPanel();
    }

    /// <summary>
    /// Downloads a server, installs it in a new folder and opens it. It is downloaded before anything is changed, and if
    /// installing it fails, BDS Manager goes back to the instance it had. Servers that run keep running. True if it is ready.
    /// </summary>
    /// <param name="adapter">The network interface chosen for it; null for the default one.</param>
    /// <param name="forImport">A world is imported into it next, so there is no message about what to do with it.</param>
    /// <param name="plan">What else was chosen for it in the New Instance window.</param>
    /// <param name="window">That window, which shows how far it is and how it ended, instead of messages.</param>
    private async Task<bool> SetUpInstanceAsync(string folder, string name, bool preview, NetworkAdapter? adapter, bool forImport = false, InstancePlan? plan = null, NewInstanceWindow? window = null)
    {
        if (Occupied || !ConfirmPlayerChanges())
        {
            window?.Fail(T("The set-up did not finish."), canGoBack: true);
            return false;
        }
        var old = ServerDirectory;
        bool switched = false, started = false;
        ServerRelease? installed = null;
        string? problem = null;
        await RunUpdateOperationAsync("Install BDS", async () =>
        {
            try
            {
                window?.Begin(SetupStage.Download);
                SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
                var (release, _) = await ReleaseForNewAsync(preview);
                var stored = await Task.Run(() => Downloader.Has(AppSettings.DownloadsDirectory, release)); // kept from an earlier instance or update
                if (stored) Log($"Version {release.DisplayText} was downloaded before, so that package is used.");
                var zipPath = await DownloadReleaseAsync(release);
                window?.End(SetupStage.Download, T("Version") + $" {release.DisplayText}" + (stored ? "  ·  " + T("no download needed") : ""));
                window?.Begin(SetupStage.Install);
                Directory.CreateDirectory(folder); // fails here if it can't be written to, before anything is changed
                switched = true;
                SetPreviewServer(folder, preview);
                UseServerFolder(folder, name);
                if (plan?.Colour is { } colour && _main.CurrentInstance is { } coloured) SetInstanceColour(coloured, colour);
                Log($"Setting up Bedrock Dedicated Server {release.DisplayText} in {folder}…");
                _latest = release;
                await InstallPackageAsync(release, zipPath, folder, quiet: window != null);
                installed = release;
                window?.End(SetupStage.Install, folder);
                if (_main.CurrentInstance is { } made)
                {
                    window?.Begin(SetupStage.Network, T("Setting the ports and the public IP address…"));
                    For(RunOf(made), () => UseAdapter(adapter)); // before its ports, public IP and firewall rules, which depend on it
                    await SetUpNetworkAsync(made, plan);
                }
                RefreshAll();
                if (plan != null && window != null)
                {
                    started = await FinishPlanAsync(plan, window);
                    return;
                }
                // Set before its first run, so Windows doesn't ask about it.
                await SetFirewallForNewServerAsync();
                started = await RunServerOnceAsync(T("Creating the server's files"));
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                Log($"Setting up the instance \"{name}\" failed: {ex.Message}");
                SetStatus(T("Update failed."));
            }
        }, needsServer: false);

        if (installed != null)
        {
            RefreshAll();
            if (problem == null) SetStatus(T($"Bedrock Dedicated Server {installed.DisplayText} is set up."), percent: 100);
            if (window != null)
            {
                if (problem != null) window.Fail(T("The server is installed, but not everything could be set. The instance is open, so you can set the rest on its pages.") + "\n\n" + problem, canGoBack: false);
                else window.Succeed(T("Start the server now, or close this window and start it later on the Server page. Everything you chose can be changed in BDS Manager at any time."));
                return problem == null;
            }
            if (problem != null) Error(problem);
            if (adapter != null) await WarnAboutSeparateInternetAsync();
            if (!forImport) await ShowSetupCompleteAsync(installed, started);
            return true;
        }

        if (switched)
        {
            SetPreviewServer(folder, false);
            UseServerFolder(old);
            if (Instances.Find(EveryInstance, folder) is { } failed) Store.Remove(_main, [failed]);
            TidyRuns();
            ShowInstanceList();
        }
        DeleteIfEmpty(folder);
        if (window != null)
            window.Fail((problem ?? T("The set-up did not finish.")) + (switched && _main.CurrentInstance is { Name: var open } ? "\n\n" + T($"\"{open}\" is open again.") : ""), canGoBack: true);
        else if (problem != null)
            Error(T($"The instance \"{name}\" could not be set up.\n\n{problem}") +
                  (switched && _main.CurrentInstance is { } back ? "\n\n" + T($"\"{back.Name}\" is open again.") : ""));
        return false;
    }

    /// <summary>The steps of the New Instance window after the server is installed and has its ports. True if its server ran, which creates the world.</summary>
    private async Task<bool> FinishPlanAsync(InstancePlan plan, NewInstanceWindow window)
    {
        if (_main.CurrentInstance is not { } made) return false;
        var (tcp, udp) = (PortsHere().Tcp, PortsHere().Local);
        window.End(SetupStage.Network, $"TCP {tcp}  ·  UDP {udp}" + (plan.Adapter is { Name: var adapter } ? $"  ·  {adapter}" : ""));
        if (plan.Adapter != null)
        {
            await CheckInternetPathsAsync();
            if (SeparateInternetHere) window.Warn(SetupStage.Network, SeparateInternetTitle, SeparateInternetTitle + ". " + SeparateInternetText);
        }

        window.Begin(SetupStage.Firewall, T("Checking the Windows Firewall rules…"));
        await SetFirewallAsync(plan.Firewall, window); // before its first run, so Windows doesn't ask about it

        window.Begin(SetupStage.Players);
        ApplyPlan(plan, made);
        var strategy = BackupStrategies.Of(Strategies, made);
        var count = plan.Players.Count;
        window.End(SetupStage.Players, (count == 0 ? T("No players added") : count == 1 ? T("1 player added") : T($"{count} players added")));

        window.Begin(SetupStage.World);
        var world = plan.World;
        var started = await RunServerOnceAsync(T($"Creating the world \"{world}\""));
        if (LevelDat.IsCreated(Path.Combine(plan.Folder, "worlds", world))) window.End(SetupStage.World, T($"\"{world}\" is created"));
        else
            window.Warn(SetupStage.World, T("Not created yet"), started ? T($"The server creates the world \"{world}\" when you start it.")
                : T($"The server couldn't be run in the background, so it creates the world \"{world}\" when you start it. The Console page says why."));

        if (_main.BackupsOn)
        {
            window.Begin(SetupStage.Backups);
            window.End(SetupStage.Backups, strategy.Name + ": " + strategy.Summary());
        }
        return started;
    }

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ───────────────────────────── Open Instance ─────────────────────────────

    private InstanceRow Describe(Instance instance)
    {
        var info = InfoOf(instance);
        return new InstanceRow(instance.Name, instance.Folder, PreviewServers.Contains(_main.PreviewServers, instance.Folder),
            DetectInstalledVersion(instance.Folder) ?? For(RunOf(instance), () => _settings.InstalledVersion), instance.Created, info.IsOpen)
        {
            Colour = info.Colour, ColourNumber = instance.Colour ?? -1, Tags = [.. instance.Tags], Running = info.Running, State = info.State, StateColour = info.StateColour,
            Tcp = info.Tcp, Udp = info.Udp, World = info.World, Update = info.Update != null, CanStart = info.CanStart, CanStop = info.CanStop,
        };
    }

    /// <summary>Shown at once when the window opens again, until they are measured again.</summary>
    private readonly Dictionary<string, long> _instanceSizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The instances for the windows, in the order of the list: the one the user gave them.</summary>
    private List<InstanceRow> DescribeAll() => [.. AllInstances.Select(Describe)];

    /// <summary>
    /// Puts an instance at another place in the list. That order is the one everywhere: in Instance Management, in Manage
    /// Instances, in the sidebar and in the menu of the icon in the notification area.
    /// </summary>
    private void MoveInstance(Instance instance, int place)
    {
        var all = EveryInstance;
        var from = all.IndexOf(instance);
        place = Math.Clamp(place, 0, all.Count - 1);
        if (from < 0 || from == place) return;
        all.RemoveAt(from);
        all.Insert(place, instance);
        SaveSettings();
        _networkShown = []; // the sections of the instances are put together again, in the new order
        ShowInstanceList();
    }

    private InstancesDialog InstancesWindow(bool manage, string? select)
    {
        FindNewInstances();
        foreach (var instance in AllInstances) For(RunOf(instance), FindExternal); // servers started outside BDS Manager
        return TitleStrip.OnTopOf(new InstancesDialog(DescribeAll(), manage, AppSettings.InstancesDirectory, _appIcon, select, _instanceSizes)
        {
            Refreshed = DescribeAll,
            SetColour = (row, colour) => { if (Instances.Find(AllInstances, row.Folder) is { } instance) SetInstanceColour(instance, colour); },
            SetTags = (row, tags) => { if (Instances.Find(AllInstances, row.Folder) is { } instance) SetInstanceTags(instance, tags); },
            StartServer = async row => { if (Instances.Find(AllInstances, row.Folder) is { } instance) await ForAsync(RunOf(instance), StartChosenWorldAsync); },
            MoveRow = (row, by) => { if (Instances.Find(EveryInstance, row.Folder) is { } instance) MoveInstance(instance, EveryInstance.IndexOf(instance) + by); },
            StopServer = async row => { if (Instances.Find(AllInstances, row.Folder) is { } instance) await ForAsync(RunOf(instance), () => StopServerAsync()); },
            RefreshInstances = () => For(null, ForgetMissingInstances),
        }, OreIcons.Instances);
    }

    private void SetInstanceTags(Instance instance, List<string> tags)
    {
        if (instance.Tags.SequenceEqual(tags)) return;
        instance.Tags = tags;
        SaveSettings();
        ShowInstanceList();
    }

    /// <summary>Shows Open Instance or Manage Instances until an instance is chosen to open, which is returned, or the window is closed.</summary>
    private async Task<string?> ChooseInstanceAsync(bool manage, string? select = null)
    {
        FindNewInstances();
        await AskAboutMovedAsync();
        for (; ;)
        {
            InstancesDialog.Choice action;
            string folder, located;
            using (var dialog = InstancesWindow(manage, select))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                (action, folder, located) = (dialog.Action, dialog.ChosenFolder, dialog.LocatedFolder);
            }
            select = null;
            switch (action)
            {
                case InstancesDialog.Choice.Open:
                    return folder;
                case InstancesDialog.Choice.New:
                    if (!await NewInstanceAsync()) break; // cancelled: back to the list
                    if (!manage || _newInstanceWindow is not { } wizard) return null;
                    // From Manage Instances: once the window of the new instance is closed, Manage Instances is there again, with it selected.
                    // Not if Network Settings was chosen there, which is shown instead, or Back to the Choices, which shows that window again.
                    if (await wizard.ClosedAsync() is NewInstanceWindow.After.Network or NewInstanceWindow.After.Back) return null;
                    await Task.Yield(); // after what the window's closing does, such as starting the server
                    if (_exiting || IsDisposed || Application.OpenForms.OfType<InstancesDialog>().Any()) return null; // opened again meanwhile
                    select = _main.CurrentInstance?.Folder;
                    continue;
                case InstancesDialog.Choice.Import:
                    // From Manage Instances: the window is there again afterwards, with the imported one selected.
                    if (await ImportServerAsync() is { } imported) select = imported;
                    continue;
                case InstancesDialog.Choice.Locate:
                    if (Instances.Find(AllInstances, folder) is { } missing)
                    {
                        await LocateInstanceAsync(missing, located);
                        select = missing.Folder;
                    }
                    break;
                case InstancesDialog.Choice.Rename:
                    if (Instances.Find(AllInstances, folder) is { } named) await RenameInstanceAsync(named);
                    select = folder;
                    break;
                case InstancesDialog.Choice.Duplicate:
                    select = Instances.Find(AllInstances, folder) is { } source && await DuplicateInstanceAsync(source) is { } copied ? copied : folder;
                    break;
                case InstancesDialog.Choice.Network:
                    if (Instances.Find(AllInstances, folder) is { } networked) ShowNetworkOf(networked);
                    return null;
                case InstancesDialog.Choice.Worlds:
                    if (Instances.Find(AllInstances, folder) is { } withWorlds) await ShowWorldsOfAsync(withWorlds);
                    return null;
                default:
                    if (Instances.Find(AllInstances, folder) is { } instance && !DeleteInstance(instance)) select = folder;
                    break;
            }
        }
    }

    private async Task OpenInstanceAsync()
    {
        if (OpenBlocked) return;
        if (await ChooseInstanceAsync(manage: false) is { } folder) await OpenInstanceAsync(folder);
    }

    private async Task OpenInstanceAsync(string folder)
    {
        if (ServerDirectory is { } now && Instances.Same(now, folder) && !ServerNeedsSetup)
        {
            Info(T($"\"{_settings.CurrentInstance?.Name}\" is open already."));
            return;
        }
        if (Instances.HasServer(folder))
        {
            if (await SwitchInstanceAsync(folder)) await CheckOpenedInstanceAsync();
            return;
        }

        var root = Path.GetPathRoot(folder);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Error(T($"This folder is on a drive that isn't available right now:\n{folder}"));
            return;
        }
        if (AskToSetUp(folder, heading: T("Bedrock Dedicated Server isn't installed in this folder"),
                intro: T($"There is no {ServerInstaller.ServerExe} in:\n{folder}"), other: null) != SetupChoice.SetUp) return;
        if (await SwitchInstanceAsync(folder)) await SetUpServerAsync();
    }

    /// <summary>After Open Instance: looks on minecraft.net for a newer version of its kind and offers the update, even if automatic checks are off.</summary>
    private async Task CheckOpenedInstanceAsync()
    {
        if (ServerDirectory is not { } folder || _settings.CurrentInstance is not { } instance) return;
        try
        {
            SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
            for (var asked = false; ; asked = true)
            {
                var latest = await LookUpReleaseAsync(ServerIsPreview, SharedAnswer);
                if (_busy || ServerDirectory != folder) return; // another one was opened, or something was started meanwhile
                _latest = latest;
                _settings.LastUpdateCheck = DateTime.Now;
                SaveSettings();
                RefreshVersions();
                if (asked || !LooksLikePreview || !ConfirmLooksLikePreview()) break; // once more if it turns out to be a Preview server
            }
            SetStatus(T("Idle"));
            if (IsUpdateAvailable()) await OfferUpdateAsync();
            else if (InstalledText is { } installed)
            {
                Log($"\"{instance.Name}\" has the latest version, {installed}.");
                SetStatus(T($"\"{instance.Name}\" has the latest version, {installed}."));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            Log($"Couldn't look for a newer version for \"{instance.Name}\": {ex.Message}");
            SetStatus(T("Could not check for a newer version."));
        }
    }

    // ───────────────────────────── Manage Instances ─────────────────────────────

    /// <summary>Opens the instance manager, with the given instance selected if there is one.</summary>
    private async Task ManageInstancesAsync(Instance? selected = null)
    {
        if (_busy || _startChecking) return;
        if (await ChooseInstanceAsync(manage: true, selected?.Folder) is { } folder) await OpenInstanceAsync(folder);
    }

    // ───────────────────────────── Renaming and duplicating ─────────────────────────────

    /// <summary>Asks for another name for an instance until it can be used, or the question is cancelled.</summary>
    private async Task RenameInstanceAsync(Instance instance)
    {
        var run = RunOf(instance);
        if (run.Busy || run.StartChecking) return;
        var old = instance.Name;
        var input = new PromptInput(T("New name:"), 80) { Text = old };
        for (string? problem = null; ;)
        {
            var rename = new TaskDialogButton(T("Rename"));
            if (Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Rename the instance \"{old}\""),
                Text = problem ?? T("Its settings, player history and backups stay with it, and the folder with its backups gets the new name too. The server's folder on the drive keeps its name."),
                Icon = problem == null ? TaskDialogIcon.Information : TaskDialogIcon.Warning,
                Buttons = { rename, TaskDialogButton.Cancel },
                DefaultButton = rename,
                AllowCancel = true,
            }, input) != rename) return;
            var name = input.Text.Trim();
            if (name == old) return;
            if ((problem = Instances.NameProblem(EveryInstance, name, instance)) != null) continue;
            try
            {
                Store.Rename(_main, instance, name);
                run.History?.MovedTo(Store.FolderOf(instance));
                Log($"The instance \"{old}\" is called \"{name}\" now.");
                try
                {
                    InstanceBackups.FollowName(BackupLocation, instance, EveryInstance);
                    SaveSettings();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log($"The folder with the backups of \"{name}\" keeps its old name \"{instance.BackupFolder}\": {ex.Message}");
                }
                For(null, () => RefreshAll());
                ShowInstanceList();
                await OfferFirewallRenameAsync(instance);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log($"The instance \"{old}\" could not be renamed: {ex.Message}");
                Error(T($"The instance could not be renamed.\n\n{ex.Message}"));
            }
            return;
        }
    }

    /// <summary>
    /// Copies an instance with its server, worlds and settings to a new one, which isn't opened. If it is running, it is
    /// stopped for the copy and started again. Returns the folder of the copy; null if there is none.
    /// </summary>
    private Task<string?> DuplicateInstanceAsync(Instance source) => ForAsync(RunOf(source), () => DuplicateThisInstanceAsync(source));

    private async Task<string?> DuplicateThisInstanceAsync(Instance source)
    {
        if (_busy || _startChecking) return null;
        var (name, from) = (source.Name, source.Folder);
        if (FilesToDelete(from) is not { } parts)
        {
            Error(T($"\"{name}\" can't be duplicated, because its folder isn't only a server folder:\n{from}"));
            return null;
        }
        string target, copyName;
        using (var dialog = InstanceMark.OnTopOf(new NewInstanceDialog(EveryInstance, AppSettings.InstancesDirectory, _appIcon, null,
                   copy: new CopySource(name, _server.IsRunning, stop => InstanceCopy.PlanFor(from, parts, stop).Size)), (name, InstanceColours.Of(source)), OreIcons.Instances))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return null;
            (target, copyName) = (dialog.Folder, dialog.InstanceName);
        }

        using var cancel = new CancellationTokenSource();
        BackupProgressForm? window = null;
        var restart = false;
        string? problem = null;
        SetBusy(true, "Duplicate instance");
        try
        {
            SetStatus(T($"Duplicating the instance \"{name}\""), marquee: true);
            // Looked at before the server is stopped, or it would be stopped for nothing.
            var size = await Task.Run(() => InstanceCopy.PlanFor(from, parts).Size);
            BackupTransfer.CheckSpace(target, size);
            if (_server.IsRunning)
            {
                if (!await StopServerAsync(T($"Duplicating the instance \"{name}\""))) return null;
                restart = true;
            }
            if (!await StopExternalServersAsync(from)) return null;

            window = new BackupProgressForm(T($"Duplicating \"{name}\""), T("Preparing the copy…"), T($"The copy is called \"{copyName}\"."), _appIcon, cancel.Cancel, instance: (name, InstanceColours.Of(source)));
            window.ShowOver(this);
            await Task.Run(() => InstanceCopy.Copy(InstanceCopy.PlanFor(from, parts, cancel.Token), target, window, cancel.Token));
            var copy = Store.Duplicate(_main, source, target, copyName);
            if (InstanceColours.Assign(EveryInstance)) SaveSettings();
            Log($"Duplicated the instance \"{name}\" as \"{copyName}\" in {target} ({SystemSummary.FormatBytes(size)}).");
            window.Finish(); // before anything is asked
            window = null;
            await SetUpNetworkAsync(copy);
            ShowInstanceList();
            return target;
        }
        catch (OperationCanceledException)
        {
            Log($"Duplicating the instance \"{name}\" was cancelled. Nothing of the copy was kept.");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Duplicating the instance \"{name}\" failed: {ex.Message}");
            problem = ex.Message;
            return null;
        }
        finally
        {
            window?.Finish();
            SetStatus(T("Idle"));
            SetBusy(false);
            if (restart && !_server.IsRunning) StartServer(interactive: false);
            if (problem != null) Error(T($"The instance \"{name}\" could not be duplicated.\n\n{problem}"));
        }
    }

    // ───────────────────────────── Import Instance ─────────────────────────────

    /// <summary>
    /// Import existing Server to BDS Manager: the user picks the bedrock_server.exe of a server on this PC, which is then
    /// linked where it is, or copied into the instances folder as a new instance (the original stays as it is). A copy of it
    /// that runs outside BDS Manager is stopped first, if the user agrees. Returns the folder of the instance that was opened.
    /// </summary>
    private async Task<string?> ImportServerAsync()
    {
        if (OpenBlocked || _busy || _startChecking)
        {
            Info(T("Please wait for the current task to finish."));
            return null;
        }
        string folder;
        using (var dialog = new OpenFileDialog
               {
                   Title = T("Import existing Server to BDS Manager"),
                   Filter = T("Bedrock Dedicated Server|bedrock_server.exe"),
                   CheckFileExists = true,
               })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return null;
            folder = Instances.Full(Path.GetDirectoryName(dialog.FileName)!);
        }
        if (Instances.Find(EveryInstance, folder) is { } known)
        {
            var name = known.Name;
            Info(T($"This server is already the instance \"{name}\"."));
            await OpenInstanceAsync(folder);
            return folder;
        }

        // One in the instances folder is in BDS Manager's own place already: it is only linked.
        var copy = false;
        if (!Instances.Inside(folder, AppSettings.InstancesDirectory))
        {
            var link = new TaskDialogButton(T("Link It Where It Is")) { Tag = ButtonKind.Primary };
            var copyIt = new TaskDialogButton(T("Copy It into BDS Manager")) { Tag = ButtonKind.Primary };
            var page = new TaskDialogPage
            {
                Heading = T("Import existing Server to BDS Manager"),
                Text = T($"{folder}\n\nLink it: the server stays in this folder, and BDS Manager runs it from there.\n\nCopy it: its files, worlds, add-ons and settings are copied into BDS Manager's instances folder as a new instance. The original folder stays as it is."),
                Icon = TaskDialogIcon.Information,
                Buttons = { link, copyIt, new TaskDialogButton(T("Cancel")) },
                DefaultButton = link,
                AllowCancel = true,
            };
            var answer = Prompt.Show(this, page);
            if (answer != link && answer != copyIt) return null;
            copy = answer == copyIt;
        }

        // Running outside BDS Manager: stopped first (asked), whether it is linked or copied.
        if (!await StopExternalServersAsync(folder, forInstall: false)) return null;
        if (!copy)
        {
            Log($"Importing the server in {folder}: linked where it is.");
            await OpenInstanceAsync(folder);
            return Instances.Find(EveryInstance, folder) != null ? folder : null;
        }
        return await CopyServerInAsync(folder);
    }

    /// <summary>Import Instance, by copying: the name and place of the new instance, then the copy, then it is opened.</summary>
    private async Task<string?> CopyServerInAsync(string from)
    {
        string? problem = null;
        if (FilesToDelete(from) is not { } parts)
        {
            problem = T($"The server can't be copied, because its folder isn't only a server folder:\n{from}\n\nLink it where it is instead.");
            Error(T($"The server could not be imported.\n\n{problem}"));
            return null;
        }
        string target, name;
        using (var dialog = InstanceMark.OnTopOf(new NewInstanceDialog(EveryInstance, AppSettings.InstancesDirectory, _appIcon, null,
                   copy: new CopySource(Path.GetFileName(from), false, stop => InstanceCopy.PlanFor(from, parts, stop).Size), importFrom: from), null, OreIcons.Instances))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return null;
            (target, name) = (dialog.Folder, dialog.InstanceName);
        }

        using var cancel = new CancellationTokenSource();
        BackupProgressForm? window = null;
        var copied = false;
        SetBusy(true, "Import instance");
        try
        {
            SetStatus(T($"Importing \"{name}\""), marquee: true);
            var size = await Task.Run(() => InstanceCopy.PlanFor(from, parts).Size);
            BackupTransfer.CheckSpace(target, size);
            var copyName = name;
            window = new BackupProgressForm(T($"Importing \"{name}\""), T("Preparing the copy…"), T($"The copy is called \"{copyName}\"."), _appIcon, cancel.Cancel);
            window.ShowOver(this);
            await Task.Run(() => InstanceCopy.Copy(InstanceCopy.PlanFor(from, parts, cancel.Token), target, window, cancel.Token));
            Log($"Imported the server in {from} as the instance \"{name}\" in {target} ({SystemSummary.FormatBytes(size)}).");
            copied = true;
        }
        catch (OperationCanceledException)
        {
            Log($"Importing the server in {from} was cancelled. Nothing of the copy was kept.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Importing the server in {from} failed: {ex.Message}");
            problem = ex.Message;
        }
        finally
        {
            window?.Finish();
            SetStatus(T("Idle"));
            SetBusy(false);
        }
        if (problem != null) Error(T($"The server could not be imported.\n\n{problem}"));
        if (!copied) return null;
        if (await SwitchInstanceAsync(target, name)) await CheckOpenedInstanceAsync();
        ShowInstanceList();
        return target;
    }

    // ───────────────────────────── Deleting ─────────────────────────────

    /// <summary>What to delete to delete the server of an instance: never BDS Manager itself, other instances or backups. Null if it can't be deleted.</summary>
    private IReadOnlyList<string>? FilesToDelete(string folder)
    {
        string[] backups = [WorldBackup.FolderName];
        var keep = new List<string> { Environment.ProcessPath!, AppSettings.AppDataDirectory, AppSettings.InstancesDirectory };
        keep.AddRange(EveryInstance.Select(i => i.Folder).Where(f => !Instances.Same(f, folder)));
        keep.AddRange(new[] { BackupLocation, folder }.SelectMany(place => backups.Select(b => Path.Combine(place, b))));
        try { return Instances.ToDelete(folder, keep); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool HasRecycleBin(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return false; } // a network folder
    }

    /// <summary>What there is of an instance to delete, for the Delete Instance window.</summary>
    private DeleteInstanceFacts DeleteFactsOf(Instance instance)
    {
        var (folder, run) = (instance.Folder, RunOf(instance));
        var missing = !Instances.HasServer(folder);
        var files = missing ? null : FilesToDelete(folder);
        List<string> worlds = [], staying = [], backedUp = [];
        try
        {
            if (Path.Combine(folder, "worlds") is var place && Directory.Exists(place)) worlds = [.. Directory.GetDirectories(place).Select(w => Path.GetFileName(w))];
            if (files != null && (files is not [var only] || !Instances.Same(only, folder)))
                staying = [.. Directory.GetFileSystemEntries(folder).Where(e => !files.Contains(e, StringComparer.OrdinalIgnoreCase)).Select(e => Path.GetFileName(e))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var backups = OwnBackupsOf(instance);
        try { if (backups != null) backedUp = [.. WorldBackup.ListAllBackups(backups).Select(b => b.World).Distinct()]; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new DeleteInstanceFacts(instance.Name, folder, instance == _main.CurrentInstance, run.Server.IsRunning,
            run.Server.IsRunning ? [.. run.Players.OnlineNames] : [], missing, files != null, worlds, staying,
            _instanceSizes.TryGetValue(folder, out var size) ? size : null, HasRecycleBin(folder),
            backups, backedUp, HasRecycleBin(BackupLocation),
            InstanceLogs.ArchiveFor(_activityLog.Directory, instance.Name), EveryInstance.Count == 1, InstanceColours.Of(instance), () => FirewallRulesToRemoveAsync(instance)) { BackupsOff = !_main.BackupsOn, FirewallOff = !UsesFirewall, Next = instance == _main.CurrentInstance ? NewestOtherInstance(instance)?.Name : null };
    }

    /// <summary>The instance opened when the open one is deleted: the newest of the others whose server is there.</summary>
    private Instance? NewestOtherInstance(Instance? deleted) =>
        EveryInstance.Select((instance, index) => (instance, index))
            .Where(i => i.instance != deleted && Instances.HasServer(i.instance.Folder))
            .OrderByDescending(i => i.instance.Created ?? DateTime.MinValue).ThenByDescending(i => i.index)
            .Select(i => i.instance).FirstOrDefault();

    /// <summary>The folder with the backups of only this instance; null if there is none.</summary>
    private string? OwnBackupsOf(Instance instance)
    {
        if (instance.BackupFolder.Length == 0 || EveryInstance.Any(i => i != instance && i.BackupFolder.Equals(instance.BackupFolder, StringComparison.OrdinalIgnoreCase))) return null;
        return InstanceBackups.RootOf(BackupLocation, instance) is var root && Directory.Exists(root) ? root : null;
    }

    private async Task<FirewallRemoval> FirewallRulesToRemoveAsync(Instance instance)
    {
        var program = Path.Combine(instance.Folder, ServerInstaller.ServerExe);
        if (await FirewallRules.QueryAsync(program) is { } rules)
            return FirewallRules.ToRemove(rules, instance.Name, program, [.. EveryInstance.Where(i => i != instance).Select(i => Path.Combine(i.Folder, ServerInstaller.ServerExe))]);
        Log("The Windows Firewall rules couldn't be read.");
        return new FirewallRemoval([], await UsesFirewallAsync() ? [program] : []);
    }

    /// <summary>Shows what there is to delete of an instance, and deletes what is chosen. False if it stays in the list.</summary>
    private bool DeleteInstance(Instance instance)
    {
        var run = RunOf(instance);
        if (run.Busy || run.StartChecking)
        {
            Info(T("Please wait for the current task to finish."));
            return false;
        }
        var facts = DeleteFactsOf(instance);
        DeleteInstanceWindow window = null!;
        using (window = TitleStrip.OnTopOf(new DeleteInstanceWindow(facts, _appIcon)
        {
            Run = async plan =>
            {
                await ForAsync(RunOf(instance), () => DeleteThisInstanceAsync(instance, plan, window, facts));
                TidyRuns();
                // An instance is always open: after the open one, the newest of the others.
                if (_main.CurrentInstance == null && NewestOtherInstance(null) is { } next) UseServerFolder(next.Folder);
                ShowInstance();
            },
            Done = (heading, text) => Prompt.Show(window, new TaskDialogPage
            {
                Caption = T("Delete Instance"),
                Heading = heading,
                Text = text,
                Icon = TaskDialogIcon.Information,
                Buttons = { TaskDialogButton.Close },
            }, about: (facts.Name, facts.Colour), bold: facts.Name),
        }, OreIcons.Instances, [InstanceColours.Of(instance)], [(instance.Name, InstanceColours.Of(instance))]))
            window.ShowDialog(this);
        return !EveryInstance.Contains(instance);
    }

    /// <summary>
    /// Takes an instance, which is at hand, off the list, and deletes of it what was chosen. If it is open, its server is
    /// stopped first and no instance is open afterwards. The window shows each step and how it ended.
    /// </summary>
    private async Task DeleteThisInstanceAsync(Instance instance, DeletePlan plan, DeleteInstanceWindow window, DeleteInstanceFacts facts)
    {
        var run = Here;
        var (name, folder, open) = (instance.Name, instance.Folder, instance == _main.CurrentInstance);
        if (_busy || _startChecking || open && !plan.Files && !ConfirmPlayerChanges())
        {
            window.ShowChoices();
            return;
        }
        SetBusy(true, "Delete instance");
        var gone = folder;
        try
        {
            window.Begin(DeleteStage.Server, _server.IsRunning ? T("Stopping the server…") : "");
            var wasRunning = _server.IsRunning;
            if (wasRunning && !await StopServerAsync(T($"Deleting the instance \"{name}\""), facts.Online) || plan.Files && !await StopExternalServersAsync(folder))
            {
                window.ShowChoices();
                return;
            }
            window.End(DeleteStage.Server, wasRunning ? T("The server is stopped") : T("It wasn't running"));

            var bin = HasRecycleBin(folder) && !plan.SkipBin;
            if (plan.Files)
            {
                window.Begin(DeleteStage.Files, folder);
                if (open) UseServerFolder(null); // nothing of it is in use any more
                foreach (var path in FilesToDelete(folder) ?? throw new IOException(T("Its files can't be deleted here, because the folder isn't only a server folder. You can delete them in File Explorer.")))
                {
                    gone = path;
                    await Task.Run(() => RecycleBin.Delete(path, isFolder: Directory.Exists(path), forGood: plan.SkipBin));
                }
                Log($"Deleted the server of the instance \"{name}\" in {folder}" + (bin ? " (moved to the Recycle Bin)." : "."));
                window.End(DeleteStage.Files, bin ? T("Moved to the Recycle Bin") : T("Deleted for good"));
            }
            else window.End(DeleteStage.Files, T("Kept"), SetupState.Skipped);

            if (plan.Firewall is { } rules) await RemoveFirewallRulesAsync(name, rules, window);
            else window.End(DeleteStage.Firewall, T("No rules were removed"), SetupState.Skipped);

            if (plan.Backups && OwnBackupsOf(instance) is { } backups)
            {
                window.Begin(DeleteStage.Backups, backups);
                var backupsBin = HasRecycleBin(backups) && !plan.SkipBin;
                try
                {
                    await Task.Run(() => RecycleBin.Delete(backups, isFolder: true, forGood: plan.SkipBin));
                    Log($"Deleted the backups of the instance \"{name}\" in {backups}" + (backupsBin ? " (moved to the Recycle Bin)." : "."));
                    window.End(DeleteStage.Backups, backupsBin ? T("Moved to the Recycle Bin") : T("Deleted for good"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    Log($"The backups of the instance \"{name}\" could not be deleted: {ex.Message}");
                    window.Warn(DeleteStage.Backups, T("Not all were deleted"), T($"Its backups could not all be deleted. You can delete them in File Explorer:\n{backups}\n\n{ex.Message}"));
                }
            }
            else window.End(DeleteStage.Backups, OwnBackupsOf(instance) == null ? T("It has no backups.") : T("Kept"), SetupState.Skipped);

            await TakeLogsAsync(name, plan.Logs, window, facts);

            window.Begin(DeleteStage.List, "");
            Store.Remove(_main, [instance]);
            if (!plan.Files) Log($"Taken off the list of instances (no server files were deleted): \"{name}\" ({folder})");
            else
            {
                SetPreviewServer(folder, false);
                if (Store.FolderOf(instance) is var own && Directory.Exists(own)) await Task.Run(() => RecycleBin.Delete(own, isFolder: true, forGood: plan.SkipBin));
            }
            window.End(DeleteStage.List, plan.Files ? T("Taken off the list, and its settings are deleted") : T("Taken off the list"));
            window.Succeed(!plan.Files ? T("Its files are still in their folder. If you open it again later, its settings are still there.")
                : bin ? T("If that was a mistake, you can restore the server's folder from the Recycle Bin.") : ""); // the message says it is deleted
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log($"Deleting the instance \"{name}\" failed: {ex.Message}");
            var listed = EveryInstance.Contains(instance);
            if (listed && open && _main.CurrentInstance == null && Instances.HasServer(folder)) UseServerFolder(folder);
            window.Fail(gone + "\n\n" + ex.Message, canGoBack: listed && Instances.HasServer(folder));
        }
        finally
        {
            run.Busy = false;
            if (run.AppProcess is { } process) _appLog.End(process); // the instance may be gone, so not with SetBusy
            run.AppProcess = null;
            For(null, () => SetStatus(T("Idle")));
        }
    }

    private async Task TakeLogsAsync(string name, LogsPlan plan, DeleteInstanceWindow window, DeleteInstanceFacts facts)
    {
        if (plan == LogsPlan.Keep)
        {
            window.End(DeleteStage.Logs, T("Its lines stay in the log files"), SetupState.Skipped);
            return;
        }
        var archive = plan == LogsPlan.Archive ? facts.LogArchive : null;
        window.Begin(DeleteStage.Logs, archive ?? "");
        try
        {
            var count = await Task.Run(() => InstanceLogs.Take(_activityLog, name, facts.Only, archive));
            Log(archive != null ? $"Moved {count} log line(s) of the instance \"{name}\" to {archive}." : $"Deleted {count} log line(s) of the instance \"{name}\".");
            window.End(DeleteStage.Logs, count == 0 ? T("There were none") : archive != null ? T("Moved to the archive") + $"  ·  {archive}" : T("Deleted for good"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"The log lines of the instance \"{name}\" could not all be {(archive != null ? "archived" : "deleted")}: {ex.Message}");
            window.Warn(DeleteStage.Logs, T("Not all were moved or deleted"), T($"Some of its log lines are still in the log files, because a file could not be changed:\n{ex.Message}"));
        }
    }

    private async Task RemoveFirewallRulesAsync(string name, FirewallRemoval rules, DeleteInstanceWindow window)
    {
        window.Begin(DeleteStage.Firewall, FirewallRules.IsAdministrator() ? T("Removing its rules…") : T("Windows asks for permission: click Yes"));
        var result = await FirewallRules.ApplyAsync([], rules.Programs);
        if (result.Outcome == FirewallOutcome.Updated)
        {
            Log($"Network: the Windows Firewall rules of \"{name}\" were removed.");
            window.End(DeleteStage.Firewall, T("Its rules are removed"));
            return;
        }
        Log($"Network: the Windows Firewall rules of \"{name}\" were not removed{(result.Error == null ? "" : $": {result.Error}")}.");
        window.Warn(DeleteStage.Firewall, T("Its rules were not removed"),
            T("The Windows Firewall rules are still there. They do no harm without the server, and you can delete them in Windows Defender Firewall (Advanced settings, Inbound Rules).") +
            (result.Error == null ? "" : "\n\n" + result.Error));
    }
}
