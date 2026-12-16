namespace BdsManager;

// BDS Instance Manager, at the top of the Server page: creating, opening and managing instances. One instance is open
// at a time; every page shows that one.
public sealed partial class MainForm
{
    private readonly OreButton _newInstanceButton = new() { Text = T("New Instance"), AutoSize = true };
    private readonly OreButton _openInstanceButton = new() { Text = T("Open Instance"), AutoSize = true };
    private readonly OreButton _manageInstancesButton = new() { Text = T("Manage Instances"), AutoSize = true };
    private bool _showingInstance;  // the controls are being filled with the settings of another instance
    private bool _backupsToSort;    // some old backups wait for an answer about whose they are

    private static SettingsStore Store => AppSettings.Store;
    private List<Instance> AllInstances => _settings.Instances ??= [];

    /// <summary>At start-up, before any settings are used: brings settings from before there were instances across, and looks for new instances.</summary>
    private List<string> LoadInstances()
    {
        var log = new List<string>();
        try
        {
            log.AddRange(Store.Upgrade(_settings));
            if (Instances.Discover(AllInstances, AppSettings.InstancesDirectory)) _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Add($"The list of instances could not be saved: {ex.Message}"); }
        return log;
    }

    private void FindNewInstances()
    {
        if (Instances.Discover(AllInstances, AppSettings.InstancesDirectory)) SaveSettings();
    }

    // ───────────────────────────── Switching ─────────────────────────────

    /// <summary>Opens the instance in <paramref name="folder"/> (added to the list if it's new) and shows it on every page. Null: none is open.</summary>
    private void UseServerFolder(string? folder, string? name = null)
    {
        Store.Open(_settings, folder, name);
        ShowInstance();
        if (folder != null) Log($"Opened the instance \"{_settings.CurrentInstance?.Name}\" in {folder}");
    }

    /// <summary>After another instance was opened: nothing of the last one may stay behind.</summary>
    private void ShowInstance()
    {
        if (ServerDirectory is { } folder && DetectInstalledVersion(folder) is { } version) _settings.InstalledVersion = version;
        // Preview servers and full releases have their own updates.
        if (_latest?.Preview != ServerIsPreview) _latest = null;
        _autoInstallTarget = null;
        _autoInstallNotBefore = default;
        _externalServerNoted = false;
        _updateOfferWaiting = _firewallRepairWaiting = false;
        _lastOffer = null;
        _lastAutoCheckAttempt = null;
        _loadedWorld = null;
        _pending = null;
        FindPendingDownload();
        SaveSettings();
        LogDurationChange();

        // The settings are loaded already, so a control that gets the same value saves nothing.
        _showingInstance = true;
        try
        {
            _autoUpdateBox.Checked = _settings.CheckForUpdatesOnStartup;
            _autoInstallBox.Checked = _settings.AutoInstallUpdates;
            ShowDuration(_checkEveryValue, _checkEveryUnit, _settings.UpdateCheckInterval, AppSettings.MinUpdateCheckMinutes);
            ShowDuration(_quietTimeValue, _quietTimeUnit, _settings.AutoInstallQuietTime, AppSettings.MinQuietMinutes);
            EnableUpdateSettings();
            _autoBackupBox.Checked = _settings.AutoBackupEnabled;
            _autoBackupMinutes.Value = Math.Clamp(_settings.AutoBackupMinutes, 5, 1440);
            _keepBackups.Value = Math.Clamp(_settings.BackupsToKeep, 1, 999);
            (_settings.IncrementalBackups ? _incrementalRadio : _fullRadio).Checked = true;
            (_settings.PublicIpV6 ? _ipv6Radio : _ipv4Radio).Checked = true;
            _autoPublicIpBox.Checked = _settings.AutoUpdatePublicIp;
            _playersPerWorldBox.Checked = _settings.PlayersPerWorld;
        }
        finally { _showingInstance = false; }
        _aboutPublicIp = null; // it may be of the other kind
        ShowIpPlaceholder();
        ApplyBackupSchedule();
        RefreshAll();
        RefreshInternet(reset: true);
    }

    /// <summary>Opens another instance, after stopping the server that runs. False if the user changed their mind or it didn't stop.</summary>
    private async Task<bool> SwitchInstanceAsync(string folder)
    {
        if (_busy || _startChecking) return false;
        var name = Instances.Find(AllInstances, folder)?.Name ?? Path.GetFileName(Instances.Full(folder));
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return false;
        if (_server.IsRunning)
        {
            // With players online, stopping the server asks about them instead.
            if (_players.OnlineNames.Count == 0 &&
                Ask(T($"\"{_settings.CurrentInstance?.Name}\" is running. BDS Manager runs one server at a time.\n\nStop it safely and open \"{name}\"?")) != DialogResult.Yes) return false;
            SetBusy(true);
            try
            {
                if (!await StopServerAsync(T($"Opening the instance \"{name}\""))) return false;
            }
            finally { SetBusy(false); }
        }
        try { UseServerFolder(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"The instance in {folder} could not be opened: {ex.Message}");
            Error(T($"The instance could not be opened.\n\n{ex.Message}"));
            return false;
        }
        SortBackups(ask: true);
        return true;
    }

    // ───────────────────────────── New Instance ─────────────────────────────

    private async Task NewInstanceAsync()
    {
        if (_busy || _startChecking) return;
        FindNewInstances();
        using var dialog = new NewInstanceDialog(AllInstances, AppSettings.InstancesDirectory, _appIcon, _settings.CurrentInstance?.Name);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (dialog.OpenExisting) await OpenInstanceAsync();
        else await SetUpInstanceAsync(dialog.Folder, dialog.InstanceName, dialog.Preview);
    }

    /// <summary>
    /// Downloads a server, installs it in a new folder and opens it. It is downloaded before anything is stopped or
    /// changed, and if installing it fails, BDS Manager goes back to the instance it had. True if it is ready.
    /// </summary>
    /// <param name="forImport">A world is imported into it next, so there is no message about what to do with it.</param>
    private async Task<bool> SetUpInstanceAsync(string folder, string name, bool preview, bool forImport = false)
    {
        if (_busy || !ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return false;
        var old = ServerDirectory;
        bool switched = false, wasRunning = false, started = false;
        ServerRelease? installed = null;
        string? problem = null;
        await RunUpdateOperationAsync(async () =>
        {
            try
            {
                SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
                var release = await UpdateChecker.GetLatestAsync(Http, preview);
                var zipPath = await DownloadReleaseAsync(release);
                Directory.CreateDirectory(folder); // fails here if it can't be written to, before the server is stopped

                wasRunning = _server.IsRunning;
                if (old != null && !await EnsureServerStoppedAsync(old, T($"Opening the instance \"{name}\"")))
                {
                    Log($"Creating the instance \"{name}\" cancelled: the server is still running.");
                    SetStatus(T("Idle"));
                    return;
                }
                switched = true;
                SetPreviewServer(folder, preview);
                UseServerFolder(folder, name);
                Log($"Setting up Bedrock Dedicated Server {release.DisplayText} in {folder}…");
                _latest = release;
                await InstallPackageAsync(release, zipPath, folder);
                installed = release;
                RefreshAll();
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
            if (problem != null) Error(problem);
            else SetStatus(T($"Bedrock Dedicated Server {installed.DisplayText} is set up."), percent: 100);
            if (!forImport) await ShowSetupCompleteAsync(installed, started);
            return true;
        }

        if (switched)
        {
            SetPreviewServer(folder, false);
            UseServerFolder(old);
            if (Instances.Find(AllInstances, folder) is { } failed) Store.Remove(_settings, [failed]);
        }
        DeleteIfEmpty(folder);
        if (problem != null)
            Error(T($"The instance \"{name}\" could not be set up.\n\n{problem}") +
                  (switched && _settings.CurrentInstance is { } back ? "\n\n" + T($"\"{back.Name}\" is open again.") : ""));
        if (wasRunning && !_server.IsRunning) StartServer(interactive: false);
        return false;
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

    private InstanceRow Describe(Instance instance) => new(instance.Name, instance.Folder, PreviewServers.Contains(_settings.PreviewServers, instance.Folder),
        DetectInstalledVersion(instance.Folder) ?? (instance == _settings.CurrentInstance ? _settings : Store.ReadInstance(instance)).InstalledVersion,
        instance.Created, instance == _settings.CurrentInstance);

    /// <summary>The window with the instances: the open one first, then the ones opened last.</summary>
    private InstancesDialog InstancesWindow(bool manage)
    {
        FindNewInstances();
        var rows = AllInstances.OrderByDescending(i => i == _settings.CurrentInstance).ThenByDescending(i => i.LastOpened ?? DateTime.MinValue)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(Describe).ToList();
        return new InstancesDialog(rows, manage, AppSettings.InstancesDirectory, _appIcon, folder => Describe(Instances.Add([.. AllInstances], folder)));
    }

    private async Task OpenInstanceAsync()
    {
        if (_busy || _startChecking) return;
        string folder;
        using (var dialog = InstancesWindow(manage: false))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.ChosenFolder is not { } chosen) return;
            folder = chosen;
        }
        await OpenInstanceAsync(folder);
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
                var latest = await UpdateChecker.GetLatestAsync(Http, ServerIsPreview);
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

    private async Task ManageInstancesAsync()
    {
        if (_busy || _startChecking) return;
        string? open;
        using (var dialog = InstancesWindow(manage: true))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            open = dialog.ChosenFolder;
            var removed = dialog.Removed.Select(f => Instances.Find(AllInstances, f)).OfType<Instance>().ToList();
            var hadOne = _settings.CurrentInstance != null;
            try
            {
                foreach (var folder in dialog.Added) Store.Add(_settings, folder);
                if (removed.Count > 0)
                {
                    Store.Remove(_settings, removed);
                    Log($"Taken off the list of instances (no files were deleted): {string.Join(", ", removed.Select(i => $"\"{i.Name}\" ({i.Folder})"))}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(T($"The list of instances could not be changed.\n\n{ex.Message}")); }
            if (hadOne && _settings.CurrentInstance == null) ShowInstance();
        }
        if (open != null) await OpenInstanceAsync(open);
    }

    // ───────────────────────────── Backups from before there were instances ─────────────────────────────

    /// <summary>
    /// Moves backups that are directly in "world_backups" into the folder of the instance they belong to. Where that isn't
    /// clear, asks; without <paramref name="ask"/> or while the window is hidden, that waits for the next time.
    /// </summary>
    private void SortBackups(bool ask)
    {
        if (_busy) return;
        string LocationOf(Instance i) => (i == _settings.CurrentInstance ? _settings : Store.ReadInstance(i)).BackupLocation ?? AppSettings.AppDataDirectory;
        var moved = false;
        var unclear = new List<(UnsortedBackups Backups, List<Instance> Instances)>();
        void Move(UnsortedBackups backups, Instance instance)
        {
            try
            {
                Log($"Backups of \"{backups.World}\" moved to the instance \"{instance.Name}\": {InstanceBackups.Move(backups, instance)}");
                moved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log($"The backups of \"{backups.World}\" could not be moved to the instance \"{instance.Name}\" (they stay in {backups.Folder}): {ex.Message}");
            }
        }

        foreach (var place in AllInstances.GroupBy(i => Instances.Full(LocationOf(i)), StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<UnsortedBackups> found;
            try { found = InstanceBackups.Find(place.Key); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"The backups in {place.Key} could not be read: {ex.Message}"); continue; }
            // A world with the name of an instance first: the instance's own folder has to take its place.
            foreach (var backups in found.OrderByDescending(b => place.Any(i => i.BackupFolder.Equals(b.World, StringComparison.OrdinalIgnoreCase))))
            {
                if (_settings.BackupsLeft.Contains(backups.Folder, StringComparer.OrdinalIgnoreCase)) continue;
                var owners = place.Where(i => PreviewServers.Contains(_settings.PreviewServers, i.Folder) == backups.Preview).ToList();
                if (owners.Count == 0) continue;
                if (InstanceBackups.OwnerOf(backups, owners) is { } owner) Move(backups, owner);
                else unclear.Add((backups, owners));
            }
        }

        _backupsToSort = unclear.Count > 0;
        if (_backupsToSort && ask && Visible) _backupsToSort = !AskAboutBackups(unclear, Move);
        if (!moved) return;
        RefreshBackupList();
        RefreshBackupUi();
    }

    /// <summary>Asks about each world's backups in turn. False if the user put it off: then they are asked again next time.</summary>
    private bool AskAboutBackups(List<(UnsortedBackups Backups, List<Instance> Instances)> unclear, Action<UnsortedBackups, Instance> move)
    {
        (Instance? Instance, bool All)? last = null;
        for (var n = 0; n < unclear.Count; n++)
        {
            var (backups, owners) = unclear[n];
            var sameAgain = last is { All: true } && (last.Value.Instance is not { } same || owners.Contains(same));
            if (!sameAgain && (last = AskBackupOwner(backups, owners, unclear.Count - n - 1)) == null) return false;
            if (last!.Value.Instance is { } instance) move(backups, instance);
            else _settings.BackupsLeft.Add(backups.Folder);
            SaveSettings();
        }
        return true;
    }

    /// <summary>Asks which instance gets a world's backups. A null instance: they stay where they are. Null: not decided now.</summary>
    private (Instance? Instance, bool All)? AskBackupOwner(UnsortedBackups backups, List<Instance> owners, int others)
    {
        var having = owners.Where(i => InstanceBackups.HasWorld(i, backups.World)).ToList();
        var choices = owners.OrderByDescending(having.Contains).Select(i => (Instance: i, Button: new TaskDialogRadioButton($"{i.Name}   ({i.Folder})"))).ToList();
        choices[0].Button.Checked = true;
        var move = new TaskDialogButton(T("Move Backups"));
        var leave = new TaskDialogButton(T("Leave Them There"));
        var page = new TaskDialogPage
        {
            Heading = T($"Which instance do the backups of \"{backups.World}\" belong to?"),
            Text = T($"Each instance has its own backups folder now. These were made before that:\n{backups.Folder}") + "\n\n" +
                   (having.Count == 0 ? T("None of your instances has a world with this name.") : T("More than one of your instances has a world with this name.")) + "\n\n" +
                   T("They are listed on the Backups page of the instance you choose. Nothing is deleted."),
            Icon = TaskDialogIcon.Information,
            Buttons = { move, leave },
            DefaultButton = move,
            AllowCancel = true,
        };
        foreach (var choice in choices) page.RadioButtons.Add(choice.Button);
        if (others > 0) page.Verification = new TaskDialogVerificationCheckBox(T($"Do the same for the other {others} world(s)"));
        var answer = Prompt.Show(this, page);
        var all = page.Verification?.Checked == true;
        return answer == move ? (choices.First(c => c.Button.Checked).Instance, all) : answer == leave ? (null, all) : null;
    }
}
