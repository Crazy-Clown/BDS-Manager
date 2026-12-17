namespace BdsManager;

// BDS Instance Manager, at the top of the Server page: creating, opening and managing instances. One instance is open
// at a time; every page shows that one.
public sealed partial class MainForm
{
    private readonly OreButton _newInstanceButton = new() { Text = T("New Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _openInstanceButton = new() { Text = T("Open Instance"), AutoSize = true, Kind = ButtonKind.Caution };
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
            log.AddRange(Store.FollowMoved(_settings)); // before looking for new ones, or a moved one would be listed twice
            if (Instances.Discover(AllInstances, AppSettings.InstancesDirectory, _settings.HiddenInstances)) _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Add($"The list of instances could not be saved: {ex.Message}"); }
        return log;
    }

    private void FindNewInstances()
    {
        var before = ServerDirectory;
        try { foreach (var line in Store.FollowMoved(_settings)) Log(line); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"A moved instance could not be updated: {ex.Message}"); }
        if (ServerDirectory != before) ShowInstance();
        if (Instances.Discover(AllInstances, AppSettings.InstancesDirectory, _settings.HiddenInstances)) SaveSettings();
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
            if (Instances.LooksMoved(missing, AllInstances, AppSettings.InstancesDirectory) is not { } found || !_notMoved.Add($"{missing.Folder}|{found}")) continue;
            var other = Instances.Find(AllInstances, found);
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
        if (Instances.Find(AllInstances, folder) is { } other && other != instance)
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
        var otherOpen = instance != _settings.CurrentInstance && Instances.Find(AllInstances, folder) is { } other && other == _settings.CurrentInstance;
        try
        {
            if (otherOpen)
            {
                if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
                if (_server.IsRunning)
                {
                    SetBusy(true);
                    try { if (!await StopServerAsync(T($"Opening the instance \"{instance.Name}\""))) return; }
                    finally { SetBusy(false); }
                }
            }
            Store.Relocate(_settings, instance, folder);
            Log($"The instance \"{instance.Name}\" is in {folder} now (it was in {from}).");
            if (otherOpen) UseServerFolder(folder); // it was open under its other name
            else if (instance == _settings.CurrentInstance) ShowInstance();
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
            ShowKeepRunning();
            ShowDiscord();
            ResetPerformance();
            _autoBackupBox.Checked = _settings.AutoBackupEnabled;
            _autoBackupMinutes.Value = Math.Clamp(_settings.AutoBackupMinutes, 5, 1440);
            _keepBackups.Value = Math.Clamp(_settings.BackupsToKeep, 1, 999);
            (_settings.IncrementalBackups ? _incrementalRadio : _fullRadio).Checked = true;
            (_settings.PublicIpV6 ? _ipv6Radio : _ipv4Radio).Checked = true;
            _autoPublicIpBox.Checked = _settings.AutoUpdatePublicIp;
            _playersPerWorldBox.Checked = _settings.PlayersPerWorld;
        }
        finally { _showingInstance = false; }
        OpenHistory();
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
        await OfferFirewallForInstanceAsync(); // one without a server gets its rules when it is set up
        return true;
    }

    // ───────────────────────────── New Instance ─────────────────────────────

    /// <summary>Asks for a new instance and sets it up. False if the window was cancelled.</summary>
    private async Task<bool> NewInstanceAsync()
    {
        if (_busy || _startChecking) return false;
        FindNewInstances();
        using var dialog = new NewInstanceDialog(AllInstances, AppSettings.InstancesDirectory, _appIcon, _settings.CurrentInstance?.Name);
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        if (dialog.OpenExisting) await OpenInstanceAsync();
        else await SetUpInstanceAsync(dialog.Folder, dialog.InstanceName, dialog.Preview);
        return true;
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

    /// <summary>Shown at once when the window opens again, until they are measured again.</summary>
    private readonly Dictionary<string, long> _instanceSizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The window with the instances: the open one first, then the ones opened last.</summary>
    private InstancesDialog InstancesWindow(bool manage, string? select)
    {
        FindNewInstances();
        var rows = AllInstances.OrderByDescending(i => i == _settings.CurrentInstance).ThenByDescending(i => i.LastOpened ?? DateTime.MinValue)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(Describe).ToList();
        return new InstancesDialog(rows, manage, AppSettings.InstancesDirectory, _appIcon, select, _instanceSizes, ConfirmDeleteInstance);
    }

    /// <summary>Shows Open Instance or Manage Instances until an instance is chosen to open, which is returned, or the window is closed.</summary>
    private async Task<string?> ChooseInstanceAsync(bool manage)
    {
        FindNewInstances();
        await AskAboutMovedAsync();
        for (string? select = null; ;)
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
                    if (await NewInstanceAsync()) return null;
                    break; // cancelled: back to the list
                case InstancesDialog.Choice.Locate:
                    if (Instances.Find(AllInstances, folder) is { } missing)
                    {
                        await LocateInstanceAsync(missing, located);
                        select = missing.Folder;
                    }
                    break;
                case InstancesDialog.Choice.Rename:
                    if (Instances.Find(AllInstances, folder) is { } named) RenameInstance(named);
                    select = folder;
                    break;
                case InstancesDialog.Choice.Duplicate:
                    select = Instances.Find(AllInstances, folder) is { } source && await DuplicateInstanceAsync(source) is { } copied ? copied : folder;
                    break;
                case InstancesDialog.Choice.Add:
                    try { Store.Add(_settings, folder); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(T($"The list of instances could not be changed.\n\n{ex.Message}")); }
                    select = folder;
                    break;
                default:
                    if (Instances.Find(AllInstances, folder) is { } instance && !await DeleteInstanceAsync(instance, files: action == InstancesDialog.Choice.DeleteFiles)) select = folder;
                    break;
            }
        }
    }

    private async Task OpenInstanceAsync()
    {
        if (_busy || _startChecking) return;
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
        if (await ChooseInstanceAsync(manage: true) is { } folder) await OpenInstanceAsync(folder);
    }

    // ───────────────────────────── Renaming and duplicating ─────────────────────────────

    /// <summary>Asks for another name for an instance until it can be used, or the question is cancelled.</summary>
    private void RenameInstance(Instance instance)
    {
        if (_busy || _startChecking) return;
        var old = instance.Name;
        var input = new PromptInput(T("New name:"), 80) { Text = old };
        for (string? problem = null; ;)
        {
            var rename = new TaskDialogButton(T("Rename"));
            if (Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Rename the instance \"{old}\""),
                Text = problem ?? T("Its settings, player history and backups stay with it. The server's folder on the drive keeps its name."),
                Icon = problem == null ? TaskDialogIcon.Information : TaskDialogIcon.Warning,
                Buttons = { rename, TaskDialogButton.Cancel },
                DefaultButton = rename,
                AllowCancel = true,
            }, input) != rename) return;
            var name = input.Text.Trim();
            if (name == old) return;
            if ((problem = Instances.NameProblem(AllInstances, name, instance)) != null) continue;
            try
            {
                Store.Rename(_settings, instance, name);
                if (instance == _settings.CurrentInstance)
                {
                    _history?.MovedTo(Store.FolderOf(instance));
                    RefreshAll();
                }
                Log($"The instance \"{old}\" is called \"{name}\" now.");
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
    private async Task<string?> DuplicateInstanceAsync(Instance source)
    {
        if (_busy || _startChecking) return null;
        var (name, from) = (source.Name, source.Folder);
        if (FilesToDelete(from) is not { } parts)
        {
            Error(T($"\"{name}\" can't be duplicated, because its folder isn't only a server folder:\n{from}"));
            return null;
        }
        string target, copyName;
        using (var dialog = new NewInstanceDialog(AllInstances, AppSettings.InstancesDirectory, _appIcon, null,
                   copy: new CopySource(name, source == _settings.CurrentInstance && _server.IsRunning, stop => InstanceCopy.PlanFor(from, parts, stop).Size)))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return null;
            (target, copyName) = (dialog.Folder, dialog.InstanceName);
        }

        using var cancel = new CancellationTokenSource();
        BackupProgressForm? window = null;
        var restart = false;
        string? problem = null;
        SetBusy(true);
        try
        {
            SetStatus(T($"Duplicating the instance \"{name}\""), marquee: true);
            // Looked at before the server is stopped, or it would be stopped for nothing.
            var size = await Task.Run(() => InstanceCopy.PlanFor(from, parts).Size);
            BackupTransfer.CheckSpace(target, size);
            if (source == _settings.CurrentInstance && _server.IsRunning)
            {
                if (!await StopServerAsync(T($"Duplicating the instance \"{name}\""))) return null;
                restart = true;
            }
            if (!await StopExternalServersAsync(from)) return null;

            window = new BackupProgressForm(T($"Duplicating \"{name}\""), T("Preparing the copy…"), T($"The copy is called \"{copyName}\"."), _appIcon, cancel.Cancel);
            window.Show(this);
            await Task.Run(() => InstanceCopy.Copy(InstanceCopy.PlanFor(from, parts, cancel.Token), target, window, cancel.Token));
            Store.Duplicate(_settings, source, target, copyName);
            Log($"Duplicated the instance \"{name}\" as \"{copyName}\" in {target} ({SystemSummary.FormatBytes(size)}).");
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

    // ───────────────────────────── Deleting ─────────────────────────────

    private string BackupLocationOf(Instance instance) =>
        (instance == _settings.CurrentInstance ? _settings : Store.ReadInstance(instance)).BackupLocation ?? AppSettings.AppDataDirectory;

    /// <summary>What to delete to delete the server of an instance: never BDS Manager itself, other instances or backups. Null if it can't be deleted.</summary>
    private IReadOnlyList<string>? FilesToDelete(string folder)
    {
        string[] backups = [WorldBackup.FolderName, WorldBackup.PreviewFolderName];
        var keep = new List<string> { Environment.ProcessPath!, AppSettings.AppDataDirectory, AppSettings.InstancesDirectory };
        keep.AddRange(AllInstances.Select(i => i.Folder).Where(f => !Instances.Same(f, folder)));
        keep.AddRange(AllInstances.Select(BackupLocationOf).Append(folder).SelectMany(place => backups.Select(b => Path.Combine(place, b))));
        try { return Instances.ToDelete(folder, keep); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool HasRecycleBin(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return false; } // a network folder
    }

    /// <summary>Asks whether to take an instance off the list or to delete its files too, and once more before deleting files.</summary>
    private InstancesDialog.Choice ConfirmDeleteInstance(Form owner, InstanceRow row)
    {
        var (name, folder) = (row.Name, row.Folder);
        var remove = new TaskDialogButton(T("Remove from List"));
        var opened = row.Loaded ? "\n\n" + (_server.IsRunning ? T("It is running. BDS Manager stops it safely first.") : T("It is open now. Afterwards, no instance is open.")) : "";
        if (!Instances.HasServer(folder))
        {
            return Prompt.Show(owner, new TaskDialogPage
            {
                Heading = T($"Take \"{name}\" off the list?"),
                Text = T($"Its bedrock_server.exe is missing from:\n{folder}\n\nNo files are deleted. If you open it again later, its settings are still there.") + opened,
                Icon = TaskDialogIcon.Information,
                Buttons = { remove, TaskDialogButton.Cancel },
                DefaultButton = remove,
                AllowCancel = true,
            }) == remove ? InstancesDialog.Choice.Remove : InstancesDialog.Choice.None;
        }

        var delete = new TaskDialogButton(T("Delete Server Files…"));
        var files = FilesToDelete(folder);
        var first = new TaskDialogPage
        {
            Heading = T($"Delete the instance \"{name}\"?"),
            Text = folder + opened + "\n\n" +
                   T("Remove from List keeps all its files, and its settings are there if you open it again later.") + "\n\n" +
                   (files != null ? T("Delete Server Files deletes the server and its worlds too. You are asked once more before that.")
                       : T("Its files can't be deleted here, because the folder isn't only a server folder. You can delete them in File Explorer.")),
            Icon = TaskDialogIcon.Warning,
            Buttons = { remove },
            AllowCancel = true,
        };
        if (files != null) first.Buttons.Add(delete);
        first.Buttons.Add(TaskDialogButton.Cancel);
        first.DefaultButton = TaskDialogButton.Cancel;
        var answer = Prompt.Show(owner, first);
        if (answer == remove) return InstancesDialog.Choice.Remove;
        if (answer != delete || files == null) return InstancesDialog.Choice.None;

        List<string> worlds = [], kept = [];
        try
        {
            if (Path.Combine(folder, "worlds") is var place && Directory.Exists(place)) worlds = [.. Directory.GetDirectories(place).Select(w => Path.GetFileName(w))];
            if (files is not [var only] || !Instances.Same(only, folder)) kept = [.. Directory.GetFileSystemEntries(folder).Where(e => !files.Contains(e, StringComparer.OrdinalIgnoreCase)).Select(e => Path.GetFileName(e))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        const int most = 8;
        var listed = string.Join(", ", worlds.Take(most)) + (worlds.Count > most ? ", " + T($"and {worlds.Count - most} more") : "");
        var staying = string.Join(", ", kept);
        var yes = new TaskDialogButton(T("Yes, Delete It"));
        return Prompt.Show(owner, new TaskDialogPage
        {
            Heading = T($"Are you sure you want to delete the server \"{name}\"?"),
            Text = (HasRecycleBin(folder) ? T($"Everything in this folder is moved to the Recycle Bin:\n{folder}")
                       : T($"Everything in this folder is deleted for good, because its drive has no Recycle Bin:\n{folder}")) + "\n\n" +
                   (worlds.Count > 0 ? T($"Worlds that are deleted with it: {listed}") : T("There are no worlds in it.")) +
                   (kept.Count > 0 ? "\n\n" + T($"These stay in the folder: {staying}") : "") + "\n\n" +
                   T("The backups BDS Manager made of its worlds are kept. Another instance can take them with Import… on the Backups page."),
            Icon = TaskDialogIcon.ShieldWarningYellowBar,
            Buttons = { yes, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        }) == yes ? InstancesDialog.Choice.DeleteFiles : InstancesDialog.Choice.None;
    }

    /// <summary>
    /// Takes an instance off the list, and deletes its server and settings too with <paramref name="files"/>. If it is open,
    /// its server is stopped first and no instance is open afterwards. False if it stays.
    /// </summary>
    private async Task<bool> DeleteInstanceAsync(Instance instance, bool files)
    {
        if (_busy || _startChecking) return false;
        var (name, folder, open) = (instance.Name, instance.Folder, instance == _settings.CurrentInstance);
        if (open && !files && (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync())) return false;
        SetBusy(true);
        try
        {
            if (open && _server.IsRunning && !await StopServerAsync(T($"Deleting the instance \"{name}\""))) return false;
            if (files && !await StopExternalServersAsync(folder)) return false;
            if (files)
            {
                SetStatus(T($"Deleting the instance \"{name}\""), marquee: true);
                if (open) UseServerFolder(null); // nothing of it is in use any more
                foreach (var path in FilesToDelete(folder) ?? throw new IOException(T("Its files can't be deleted here, because the folder isn't only a server folder. You can delete them in File Explorer.")))
                    await Task.Run(() => RecycleBin.Delete(path, isFolder: Directory.Exists(path)));
                Log($"Deleted the server of the instance \"{name}\" in {folder}" + (HasRecycleBin(folder) ? " (moved to the Recycle Bin)." : "."));
            }
            Store.Remove(_settings, [instance]);
            if (open) ShowInstance();
            if (!files) Log($"Taken off the list of instances (no files were deleted): \"{name}\" ({folder})");
            else
            {
                SetPreviewServer(folder, false);
                if (Store.FolderOf(instance) is var own && Directory.Exists(own)) await Task.Run(() => RecycleBin.Delete(own, isFolder: true));
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log($"Deleting the instance \"{name}\" failed: {ex.Message}");
            var listed = AllInstances.Contains(instance);
            if (listed && open && _settings.CurrentInstance == null && Instances.HasServer(folder)) UseServerFolder(folder);
            Error(T($"The instance \"{name}\" could not be deleted completely.\n\n{ex.Message}"));
            return !listed;
        }
        finally
        {
            SetStatus(T("Idle"));
            SetBusy(false);
        }
    }

    // ───────────────────────────── Backups from before there were instances ─────────────────────────────

    /// <summary>
    /// Moves backups that are directly in "world_backups" into the folder of the instance they belong to. Where that isn't
    /// clear, asks; without <paramref name="ask"/> or while the window is hidden, that waits for the next time.
    /// </summary>
    private void SortBackups(bool ask)
    {
        if (_busy) return;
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

        foreach (var place in AllInstances.GroupBy(i => Instances.Full(BackupLocationOf(i)), StringComparer.OrdinalIgnoreCase))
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
