namespace BdsManager;

// BDS Instance Manager, at the top of the Server page: creating, opening and managing instances. One instance is open
// at a time, which is the one the pages show. The servers of the others keep running (see MainForm.Running.cs).
public sealed partial class MainForm
{
    private readonly OreButton _newInstanceButton = new() { Text = T("New Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _manageInstancesButton = new() { Text = T("Manage Instances"), AutoSize = true };
    private bool _showingInstance;  // the controls are being filled with the settings of another instance

    private static SettingsStore Store => AppSettings.Store;
    private List<Instance> AllInstances => _main.Instances ??= [];

    /// <summary>At start-up, before any settings are used: brings settings from before there were instances across, and looks for new instances.</summary>
    private List<string> LoadInstances()
    {
        var log = new List<string>();
        try
        {
            log.AddRange(Store.Upgrade(_main));
            log.AddRange(Store.UpgradeToSeveral(_main));
            log.AddRange(Store.FollowMoved(_main)); // before looking for new ones, or a moved one would be listed twice
            if (Instances.Discover(AllInstances, AppSettings.InstancesDirectory, _main.HiddenInstances))
            {
                InstanceColours.Assign(AllInstances);
                _main.Save();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Add($"The list of instances could not be saved: {ex.Message}"); }
        if (_main.BackupStrategies is not { Count: > 0 }) _main.BackupStrategies = [BackupStrategies.From(_main, T("Normal"))];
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
        if (!Instances.Discover(AllInstances, AppSettings.InstancesDirectory, _main.HiddenInstances)) return;
        InstanceColours.Assign(AllInstances);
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
        var other = Instances.Find(AllInstances, folder) is { } found && found != instance ? found : null;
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
        var (before, moveBusy) = (Open, AtHand.Value == null && Open.Busy && Open.Backup == null);
        For(null, () =>
        {
            LogDurationChange();
            Store.Open(_main, folder, name);
            foreach (var run in _runs.Values) run.Settings = null; // those of the one open before are in its file now
            if (InstanceColours.Assign(AllInstances)) SaveSettings();
            if (moveBusy && Open != before) (before.Busy, Open.Busy) = (false, true);
            ShowInstance();
            if (folder != null) Log($"Opened the instance \"{_main.CurrentInstance?.Name}\" in {folder}");
        });
    }

    private Instance? _shownEverywhere, _backupsFor, _networkFor;

    /// <summary>The pages with a choice or a list of instances go along with the one that was opened: Discord, Backups and Network Settings.</summary>
    private void FollowOpenInstance()
    {
        if (_main.CurrentInstance is not { } open || open == _shownEverywhere) return;
        _shownEverywhere = open;
        if (AllInstances.Count < 2) return;
        _discordAll = false;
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
            _autoInstallBox.Checked = _settings.AutoInstallUpdates;
            ShowDuration(_checkEveryValue, _checkEveryUnit, _settings.UpdateCheckInterval, AppSettings.MinUpdateCheckMinutes);
            ShowDuration(_quietTimeValue, _quietTimeUnit, _settings.AutoInstallQuietTime, AppSettings.MinQuietMinutes);
            EnableUpdateSettings();
            ShowKeepRunning();
            _discordInstance = _main.CurrentInstance;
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
    private async Task<bool> SwitchInstanceAsync(string folder)
    {
        if (!SwitchInstance(folder)) return false;
        await OfferFirewallForInstanceAsync(); // one without a server gets its rules when it is set up
        return true;
    }

    /// <summary>True while something goes on in the window that another instance can't be opened for. A backup goes on by itself.</summary>
    private bool OpenBlocked => Open.Busy && Open.Backup == null || Open.StartChecking || _none.Busy;

    private bool SwitchInstance(string folder)
    {
        if (OpenBlocked)
        {
            Info(T("Please wait for the current task to finish."));
            return false;
        }
        if (!ConfirmPlayerChanges()) return false;
        try { UseServerFolder(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"The instance in {folder} could not be opened: {ex.Message}");
            Error(T($"The instance could not be opened.\n\n{ex.Message}"));
            return false;
        }
        return true;
    }

    // ───────────────────────────── New Instance ─────────────────────────────

    /// <summary>Asks for a new instance and sets it up. False if the window was cancelled.</summary>
    private async Task<bool> NewInstanceAsync()
    {
        if (_busy || _startChecking) return false;
        FindNewInstances();
        await ReadAdaptersNowAsync();
        using var dialog = InColourOfNext(new NewInstanceDialog(AllInstances, AppSettings.InstancesDirectory, _appIcon, _settings.CurrentInstance?.Name, interfaces: InterfaceChoices()));
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        if (dialog.OpenExisting) await OpenInstanceAsync();
        else await SetUpInstanceAsync(dialog.Folder, dialog.InstanceName, dialog.Preview, dialog.Adapter);
        return true;
    }

    /// <summary>Puts a strip on top of the window in the colour the new instance will get.</summary>
    private NewInstanceDialog InColourOfNext(NewInstanceDialog dialog) =>
        TitleStrip.OnTopOf(dialog, OreIcons.Instances, [InstanceColours.All[InstanceColours.Next(AllInstances)]]);

    /// <summary>
    /// Downloads a server, installs it in a new folder and opens it. It is downloaded before anything is changed, and if
    /// installing it fails, BDS Manager goes back to the instance it had. Servers that run keep running. True if it is ready.
    /// </summary>
    /// <param name="adapter">The network interface chosen for it; null for the default one.</param>
    /// <param name="forImport">A world is imported into it next, so there is no message about what to do with it.</param>
    private async Task<bool> SetUpInstanceAsync(string folder, string name, bool preview, NetworkAdapter? adapter, bool forImport = false)
    {
        if (_busy || !ConfirmPlayerChanges()) return false;
        var old = ServerDirectory;
        bool switched = false, started = false;
        ServerRelease? installed = null;
        string? problem = null;
        await RunUpdateOperationAsync(async () =>
        {
            try
            {
                SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
                var release = await LookUpReleaseAsync(preview, SharedAnswer);
                var zipPath = await DownloadReleaseAsync(release);
                Directory.CreateDirectory(folder); // fails here if it can't be written to, before anything is changed
                switched = true;
                SetPreviewServer(folder, preview);
                UseServerFolder(folder, name);
                Log($"Setting up Bedrock Dedicated Server {release.DisplayText} in {folder}…");
                _latest = release;
                await InstallPackageAsync(release, zipPath, folder);
                installed = release;
                if (_main.CurrentInstance is { } made)
                {
                    For(RunOf(made), () => UseAdapter(adapter)); // before its ports, public IP and firewall rules, which depend on it
                    await SetUpNetworkAsync(made);
                }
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
            if (adapter != null) await WarnAboutSeparateInternetAsync();
            if (!forImport) await ShowSetupCompleteAsync(installed, started);
            return true;
        }

        if (switched)
        {
            SetPreviewServer(folder, false);
            UseServerFolder(old);
            if (Instances.Find(AllInstances, folder) is { } failed) Store.Remove(_main, [failed]);
            TidyRuns();
            ShowInstanceList();
        }
        DeleteIfEmpty(folder);
        if (problem != null)
            Error(T($"The instance \"{name}\" could not be set up.\n\n{problem}") +
                  (switched && _main.CurrentInstance is { } back ? "\n\n" + T($"\"{back.Name}\" is open again.") : ""));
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

    private InstanceRow Describe(Instance instance)
    {
        var info = InfoOf(instance);
        return new InstanceRow(instance.Name, instance.Folder, PreviewServers.Contains(_main.PreviewServers, instance.Folder),
            DetectInstalledVersion(instance.Folder) ?? For(RunOf(instance), () => _settings.InstalledVersion), instance.Created, info.IsOpen)
        {
            Colour = info.Colour, ColourNumber = instance.Colour ?? -1, Tags = [.. instance.Tags], Running = info.Running, State = info.State, StateColour = info.StateColour,
            Tcp = info.Tcp, Udp = info.Udp, Process = info.Process, Update = info.Update != null,
        };
    }

    /// <summary>Shown at once when the window opens again, until they are measured again.</summary>
    private readonly Dictionary<string, long> _instanceSizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The instances for the windows: the open one first, then the ones opened last.</summary>
    private List<InstanceRow> DescribeAll() =>
        [.. AllInstances.OrderByDescending(i => i == _main.CurrentInstance).ThenByDescending(i => i.LastOpened ?? DateTime.MinValue)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(Describe)];

    private InstancesDialog InstancesWindow(bool manage, string? select)
    {
        FindNewInstances();
        foreach (var instance in AllInstances) For(RunOf(instance), FindExternal); // servers started outside BDS Manager
        return TitleStrip.OnTopOf(new InstancesDialog(DescribeAll(), manage, AppSettings.InstancesDirectory, _appIcon, select, _instanceSizes, ConfirmDeleteInstance)
        {
            Refreshed = DescribeAll,
            SetColour = (row, colour) => { if (Instances.Find(AllInstances, row.Folder) is { } instance) SetInstanceColour(instance, colour); },
            SetTags = (row, tags) => { if (Instances.Find(AllInstances, row.Folder) is { } instance) SetInstanceTags(instance, tags); },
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
                    if (Instances.Find(AllInstances, folder) is { } named) await RenameInstanceAsync(named);
                    select = folder;
                    break;
                case InstancesDialog.Choice.Duplicate:
                    select = Instances.Find(AllInstances, folder) is { } source && await DuplicateInstanceAsync(source) is { } copied ? copied : folder;
                    break;
                case InstancesDialog.Choice.Network:
                    if (Instances.Find(AllInstances, folder) is { } networked) ShowNetworkOf(networked);
                    return null;
                default:
                    if (Instances.Find(AllInstances, folder) is { } instance && !await DeleteInstanceAsync(instance, files: action == InstancesDialog.Choice.DeleteFiles)) select = folder;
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

    private async Task ManageInstancesAsync()
    {
        if (_busy || _startChecking) return;
        if (await ChooseInstanceAsync(manage: true) is { } folder) await OpenInstanceAsync(folder);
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
            if ((problem = Instances.NameProblem(AllInstances, name, instance)) != null) continue;
            try
            {
                Store.Rename(_main, instance, name);
                run.History?.MovedTo(Store.FolderOf(instance));
                Log($"The instance \"{old}\" is called \"{name}\" now.");
                try
                {
                    InstanceBackups.FollowName(BackupLocation, instance, AllInstances);
                    SaveSettings();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log($"The folder with the backups of \"{name}\" keeps its old name \"{instance.BackupFolder}\": {ex.Message}");
                }
                For(null, RefreshAll);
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
        using (var dialog = InstanceMark.OnTopOf(new NewInstanceDialog(AllInstances, AppSettings.InstancesDirectory, _appIcon, null,
                   copy: new CopySource(name, _server.IsRunning, stop => InstanceCopy.PlanFor(from, parts, stop).Size)), (name, InstanceColours.Of(source)), OreIcons.Instances))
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
            if (_server.IsRunning)
            {
                if (!await StopServerAsync(T($"Duplicating the instance \"{name}\""))) return null;
                restart = true;
            }
            if (!await StopExternalServersAsync(from)) return null;

            window = new BackupProgressForm(T($"Duplicating \"{name}\""), T("Preparing the copy…"), T($"The copy is called \"{copyName}\"."), _appIcon, cancel.Cancel, instance: (name, InstanceColours.Of(source)));
            window.Show(this);
            await Task.Run(() => InstanceCopy.Copy(InstanceCopy.PlanFor(from, parts, cancel.Token), target, window, cancel.Token));
            var copy = Store.Duplicate(_main, source, target, copyName);
            if (InstanceColours.Assign(AllInstances)) SaveSettings();
            Log($"Duplicated the instance \"{name}\" as \"{copyName}\" in {target} ({SystemSummary.FormatBytes(size)}).");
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

    // ───────────────────────────── Deleting ─────────────────────────────

    /// <summary>What to delete to delete the server of an instance: never BDS Manager itself, other instances or backups. Null if it can't be deleted.</summary>
    private IReadOnlyList<string>? FilesToDelete(string folder)
    {
        string[] backups = [WorldBackup.FolderName, WorldBackup.PreviewFolderName];
        var keep = new List<string> { Environment.ProcessPath!, AppSettings.AppDataDirectory, AppSettings.InstancesDirectory };
        keep.AddRange(AllInstances.Select(i => i.Folder).Where(f => !Instances.Same(f, folder)));
        keep.AddRange(new[] { BackupLocation, folder }.SelectMany(place => backups.Select(b => Path.Combine(place, b))));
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
        var opened = Instances.Find(AllInstances, folder) is { } listedAs && RunOf(listedAs).Server.IsRunning ? "\n\n" + T("It is running. BDS Manager stops it safely first.")
            : row.Loaded ? "\n\n" + T("It is open now. Afterwards, no instance is open.") : "";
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
        var (name, program) = (instance.Name, Path.Combine(instance.Folder, ServerInstaller.ServerExe));
        var rules = For(RunOf(instance), () => _settings.Firewall) != null;
        var gone = await ForAsync(RunOf(instance), () => DeleteThisInstanceAsync(instance, files));
        TidyRuns();
        ShowInstance();
        if (gone && files && rules) await OfferFirewallRemovalAsync(name, program);
        return gone;
    }

    private async Task<bool> DeleteThisInstanceAsync(Instance instance, bool files)
    {
        if (_busy || _startChecking) return false;
        var run = Here;
        var (name, folder, open) = (instance.Name, instance.Folder, instance == _main.CurrentInstance);
        if (open && !files && !ConfirmPlayerChanges()) return false;
        SetBusy(true);
        try
        {
            if (_server.IsRunning && !await StopServerAsync(T($"Deleting the instance \"{name}\""))) return false;
            if (files && !await StopExternalServersAsync(folder)) return false;
            if (files)
            {
                For(null, () => SetStatus(T($"Deleting the instance \"{name}\""), marquee: true));
                if (open) UseServerFolder(null); // nothing of it is in use any more
                foreach (var path in FilesToDelete(folder) ?? throw new IOException(T("Its files can't be deleted here, because the folder isn't only a server folder. You can delete them in File Explorer.")))
                    await Task.Run(() => RecycleBin.Delete(path, isFolder: Directory.Exists(path)));
                Log($"Deleted the server of the instance \"{name}\" in {folder}" + (HasRecycleBin(folder) ? " (moved to the Recycle Bin)." : "."));
            }
            Store.Remove(_main, [instance]);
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
            if (listed && open && _main.CurrentInstance == null && Instances.HasServer(folder)) UseServerFolder(folder);
            Error(T($"The instance \"{name}\" could not be deleted completely.\n\n{ex.Message}"));
            return !listed;
        }
        finally
        {
            run.Busy = false;
            For(null, () => SetStatus(T("Idle")));
        }
    }
}
