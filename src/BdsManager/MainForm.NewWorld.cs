namespace BdsManager;

/// <summary>The New World and Delete World windows: what they need to know, and doing what was chosen in them.</summary>
public sealed partial class MainForm
{
    private string? PropertiesPath => ServerDirectory is { } dir ? Path.Combine(dir, ServerProperties.FileName) : null;

    // ───────────────────────────── New World ─────────────────────────────

    /// <param name="afterSetUp">Opened from the "server is installed" message: nothing has been played yet.</param>
    private void CreateNewWorld(bool afterSetUp = false)
    {
        if (Occupied || _startChecking) return; // the window can be filled in while a world is backed up
        if (ServerDirectory is not { } dir || PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return;
        }
        if (!ConfirmPlayerChanges()) return; // they may be for the world being left

        Dictionary<string, string> current;
        try { current = ServerProperties.Read(propertiesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not read {ServerProperties.FileName}.\n\n{ex.Message}"));
            return;
        }
        current.TryGetValue(ServerProperties.LevelName, out var oldName);

        // Start from server.properties, overlaid with the gameplay settings of the last new world. The rest is shared by
        // all worlds. The server name, the player limit and the ports belong to the instance, so they aren't asked here.
        var values = new Dictionary<string, string>(current);
        var remembered = _settings.NewWorldSettings is { Count: > 0 };
        if (remembered)
            foreach (var (key, value) in WorldSettings.Pick(_settings.NewWorldSettings!)) values[key] = value;
        var worldsDir = Path.Combine(dir, "worlds");
        List<string> taken = [.. NewWorlds.Names(_settings.NewWorlds, worldsDir)];
        if (!afterSetUp && !string.IsNullOrEmpty(oldName)) taken.Add(oldName); // in the list too, even if the server hasn't created it

        IReadOnlyList<string> listed = [];
        var permitted = 0;
        try
        {
            listed = [.. PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile)).Select(p => p.Name)];
            permitted = PlayerLists.ReadPermissions(Path.Combine(dir, PlayerLists.PermissionsFile)).Count +
                        WaitingPermissions.Get(_settings.WaitingPermissions, dir).Values.Count(l => l != WaitingPermissions.ListedOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"The allowlist or permissions could not be read: {ex.Message}");
        }

        var run = Here;
        // No warning about ports another running server uses: the server gets ports of its own when it starts.
        string? clash = null;
        var facts = new NewWorldFacts(HereName, run.Instance is { } instance ? InstanceColours.Of(instance) : Ore.Green, worldsDir, taken, values, remembered,
            _server.IsRunning || HasExternalServer(), _settings.PlayersPerWorld, listed, permitted,
            clash);
        NewWorldWindow window = null!;
        using (window = TitleStrip.OnTopOf(new NewWorldWindow(facts, _appIcon) { Run = plan => ForAsync(run, () => MakeWorldAsync(plan, window, facts)) }, OreIcons.Worlds))
        {
            window.ShowDialog(this);
        }
    }

    /// <summary>Does what was chosen in the New World window, which shows each step and what came of it.</summary>
    private async Task MakeWorldAsync(NewWorldPlan plan, NewWorldWindow window, NewWorldFacts facts)
    {
        // A world of this instance is being backed up: the new world is made as soon as that has ended, as the server may
        // have to be stopped for it.
        if (Here is { Backup: { } backup } waiting)
        {
            window.Begin(NewWorldStage.List, T($"Waiting for the backup of \"{backup.World}\" to finish…"));
            while (waiting.Backup != null)
            {
                await Task.Delay(250);
                if (_exiting || IsDisposed || window.IsDisposed) return;
            }
        }
        if (_busy || _startChecking || ServerDirectory is not { } dir || PropertiesPath is not { } propertiesPath)
        {
            window.ShowChoices();
            Info(T("Please wait for the current task to finish."));
            return;
        }
        var name = plan.Name;
        var folder = Path.Combine(dir, "worlds", name);
        SetBusy(true, "Create world");
        try
        {
            window.Begin(NewWorldStage.List);
            AddNewWorld(plan, folder, ServerProperties.Read(propertiesPath));
            window.End(NewWorldStage.List);

            AddPlayersOfNewWorld(plan, window, dir, folder);
            RefreshWorldList(select: name);
            if (plan.Use == NewWorldUse.ListOnly)
            {
                window.Begin(NewWorldStage.Load);
                window.End(NewWorldStage.Load);
                window.Succeed(T($"\"{name}\" is in the list"), T("Load it on the Worlds page when you want to play it. Until then nothing changes for the server."));
                return;
            }

            var notLoaded = T($"\"{name}\" is in the list, but not loaded");
            if (_server.IsRunning || HasExternalServer())
            {
                window.Begin(NewWorldStage.Stop, T("Prepping the server…"));
                if (!await EnsureServerStoppedAsync(dir, T($"Switching to \"{name}\""), [.. _players.OnlineNames]))
                {
                    Log("World switch cancelled: the server is still running.");
                    window.Fail(notLoaded, T("The server is still running. You can load the world on the Worlds page later."));
                    return;
                }
            }
            window.End(NewWorldStage.Stop);

            window.Begin(NewWorldStage.Load, T("Loading the world…"));
            string? problem = null;
            if (!await LoadWorldAsync(name, quiet: true, failed: p => problem = p))
            {
                window.Fail(notLoaded, problem ?? T("You can load the world on the Worlds page later."));
                return;
            }
            window.End(NewWorldStage.Load, T("Its settings are in use"));

            window.Begin(NewWorldStage.Start, T("Starting the server, which creates the world…"));
            if (await StartAndWaitAsync())
            {
                window.End(NewWorldStage.Start, T("The server is running"));
                window.Succeed(T($"\"{name}\" is ready to play"), T("The server is running with the new world."));
            }
            else window.Fail(T($"\"{name}\" is loaded, but the server did not start"), T("The Console page says why. The server creates the world the next time it starts."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            Log($"Creating the world \"{name}\" failed: {ex.Message}");
            window.Fail(T($"\"{name}\" is not ready"), ex.Message);
        }
        finally
        {
            SetBusy(false);
            RefreshAll();
            SetStatus(T("Idle"));
        }
    }

    /// <summary>Puts the world in the list. server.properties is for the world being played, so what was chosen waits until this one is loaded.</summary>
    private void AddNewWorld(NewWorldPlan plan, string folder, Dictionary<string, string> current)
    {
        NewWorlds.Add(_settings.NewWorlds, folder, new NewWorld { Seed = plan.Seed, Shared = NewWorlds.SharedChanges(plan.Settings, current) });
        WorldSettings.Remember(_settings.WorldSettings, folder, plan.Settings);
        WorldPlayers.Remove(_settings.WorldPlayers, folder); // of an earlier world with this name
        WorldPlayers.Remove(_settings.WorldJoined, folder);
        ImportedWorlds.Remove(_settings.ImportedWorlds, folder);
        _settings.NewWorldSettings = new Dictionary<string, string>(plan.Settings); // what the window starts with next time
        SaveSettings();
        Log($"New world \"{plan.Name}\" added (seed: {(plan.Seed.Length == 0 ? "random" : plan.Seed)}). Its settings are used once it is loaded.");

        // Empty pack lists in the new world's folder, so add-ons can be managed before the server first loads it.
        try
        {
            var created = AddonPacks.CreateWorldLists(folder);
            if (created.Count > 0)
                Log($"Created {string.Join(" and ", created.Select(Path.GetFileName))} in \"{plan.Name}\", ready for add-ons before the server creates the world.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Could not create the pack lists for \"{plan.Name}\": {ex.Message}. The server creates the world without them.");
        }
    }

    /// <summary>
    /// Adds the players to the allowlist: the one in use, or, if each world has its own, the one that waits for the new
    /// world, which then starts with a copy of the current players or without them.
    /// </summary>
    private void AddPlayersOfNewWorld(NewWorldPlan plan, NewWorldWindow window, string dir, string folder)
    {
        window.Begin(NewWorldStage.Players);
        var waiting = WaitingPermissions.Get(_settings.WaitingPermissions, dir);
        try
        {
            int listed;
            if (_settings.PlayersPerWorld && !plan.Name.Equals(ActiveWorldName(), StringComparison.OrdinalIgnoreCase))
            {
                var own = plan.StartEmpty ? new WorldPlayers() : WorldPlayers.Read(dir, plan.Settings, waiting);
                own.AllowListOn = plan.Settings[NewWorldDialog.AllowList];
                own.Allowlist.AddRange(plan.Allowlist().Where(p => !own.Allowlist.Any(a => a.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))); // an imported player can be on it already
                foreach (var (player, level) in plan.Permissions()) own.Waiting[player] = level!;
                WorldPlayers.Keep(_settings.WorldPlayers, folder, own);
                listed = own.Allowlist.Count;
            }
            else
            {
                var path = Path.Combine(dir, PlayerLists.AllowlistFile);
                var all = PlayerLists.ReadAllowlist(path);
                all.AddRange(plan.Allowlist().Where(p => !all.Any(a => a.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))); // an imported player can be on it already
                if (plan.Players.Count > 0)
                {
                    PlayerLists.WriteAllowlist(path, all, PropertiesBackupDirectory("new-world"));
                    WaitingPermissions.Change(_settings.WaitingPermissions, dir, plan.Permissions());
                    ((IPlayerListHost)this).ReloadServerList("allowlist reload");
                }
                listed = all.Count;
            }
            SaveSettings();
            ReloadPlayersPanel();
            var (added, names) = (plan.Players.Count, string.Join(", ", plan.Players.Select(p => p.Name)));
            if (added > 0) Log($"Added {added} player(s) to the allowlist for \"{plan.Name}\": {names}.");
            window.End(NewWorldStage.Players, added == 0 ? "" : (added == 1 ? T("1 player added") : T($"{added} players added")) + "  ·  " + T($"{listed} on the allowlist"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"The players could not be added to the allowlist: {ex.Message}");
            window.Warn(NewWorldStage.Players, T("The players were not added"), T("The players could not be added. Add them on the Permissions page.") + " " + ex.Message);
        }
    }

    /// <summary>Starts the server without questions and waits until it is up. False if it didn't start.</summary>
    private async Task<bool> StartAndWaitAsync()
    {
        var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLine(string line)
        {
            if (line.Contains("Server started", StringComparison.OrdinalIgnoreCase)) up.TrySetResult(true);
        }
        void OnExit(int code) => up.TrySetResult(false);
        _server.OutputReceived += OnLine;
        _server.Exited += OnExit;
        try
        {
            await StartServerAsync(interactive: false);
            if (!_server.IsRunning) return false;
            return await Task.WhenAny(up.Task, Task.Delay(FirstRunTimeout)) == up.Task ? up.Task.Result : _server.IsRunning;
        }
        finally
        {
            _server.OutputReceived -= OnLine;
            _server.Exited -= OnExit;
        }
    }

    // ───────────────────────────── Delete World ─────────────────────────────

    /// <summary>Deletes the selected worlds, after the Delete World window has shown what happens and it was confirmed there.</summary>
    private void DeleteSelectedWorlds()
    {
        if (_busy || _startChecking || WorldsDirectory is not { } worlds || ServerDirectory is not { } dir) return;
        var chosen = SelectedWorlds;
        if (chosen.Count == 0) return;
        var active = chosen.Find(w => w.Active);
        if (active != null && !ConfirmPlayerChanges()) return; // they are for the world being deleted
        // The server always needs a world: when the active one goes, the last played of the others is the first choice to take its place.
        var successors = active == null ? [] : _worldList.Items.Cast<ListViewItem>().Select(i => (WorldRow)i.Tag!).Where(w => !chosen.Contains(w))
            .OrderByDescending(w => w.Exists).ThenByDescending(w => LevelDat.TryReadDetails(Path.Combine(worlds, w.Name))?.LastPlayed ?? DateTime.MinValue).Select(w => w.Name).ToList();
        var mustStop = active != null && (_server.IsRunning || HasExternalServer());
        var run = Here;
        var facts = new DeleteWorldFacts(HereName, run.Instance is { } instance ? InstanceColours.Of(instance) : Ore.Green,
            [.. chosen.Select(w => new DoomedWorld(w.Name, w.Exists, BackupsHere.Count(b => b.World.Equals(w.Name, StringComparison.OrdinalIgnoreCase))))],
            active?.Name, successors, mustStop, mustStop ? [.. _players.OnlineNames] : [], HasRecycleBin(dir), HasRecycleBin(BackupLocation)) { BackupsOff = !_main.BackupsOn, NoNewBackup = StrategyHere.Off };
        TaskDialogButton? Tell(Form owner, string heading, string text, TaskDialogButton? start = null)
        {
            var page = new TaskDialogPage
            {
                Caption = facts.Worlds.Count == 1 ? T("Delete World") : T("Delete Worlds"),
                Heading = heading,
                Text = text,
                Icon = TaskDialogIcon.Information,
            };
            if (start != null) page.Buttons.Add(start);
            page.Buttons.Add(TaskDialogButton.Close);
            return Prompt.Show(owner, page, about: (facts.Instance, facts.Colour), bold: facts.Worlds.Count == 1 ? facts.Worlds[0].Name : null);
        }
        DeleteWorldWindow window = null!;
        window = TitleStrip.OnTopOf(new DeleteWorldWindow(facts, _appIcon)
        {
            Run = plan => ForAsync(run, () => DeleteWorldsAsync(facts, plan, window, worlds, dir)),
            Done = (heading, text) => Tell(window, heading, text),
        }, OreIcons.Worlds);

        // Run in Background: the window hides, and its notice is at the top of the main window until it has ended.
        window.RanInBackground += () =>
        {
            Log($"{window.WorkHeading} goes on in the background. Click the notice at the top of the window to see it again.");
            FollowDeletion(window, facts.Colour);
        };
        window.Ended += () =>
        {
            FollowDeletion(null, facts.Colour);
            if (!window.InBackground || window.Visible) return; // the window tells it itself
            if (window.Succeeded)
            {
                // Done while hidden: said over the main window, which is shown for it. The window isn't needed any more.
                ShowMainWindow();
                var (heading, text) = window.DoneText();
                var start = window.OffersStart ? new TaskDialogButton(T("Start Server")) : null;
                var answer = Tell(this, heading, text, start);
                window.Dispose();
                if (start != null && answer == start) StartServer(askFirewall: false);
            }
            else
            {
                ShowMainWindow();
                window.Show(this); // what went wrong is in it; closing it ends it
            }
        };
        // Shown again from the notice, it is a window of its own: closing it ends it, also when Start Server was chosen there.
        window.FormClosed += (_, _) =>
        {
            if (!window.InBackground || window.Working) return; // the dialog only went to the background
            if (window.StartWanted) StartServer(askFirewall: false);
            BeginInvoke(window.Dispose);
        };

        window.ShowDialog(this);
        if (window.InBackground) return; // it goes on: the notice follows it, and it ends itself
        if (window.StartWanted) StartServer(askFirewall: false);
        window.Dispose();
    }

    // ───────────────────────────── A deletion in the background ─────────────────────────────

    private readonly BackupNotice _deleteNotice = new() { AccessibleDescription = T("Show the deletion") };
    private readonly System.Windows.Forms.Timer _deleteTimer = new() { Interval = 150 };
    private DeleteWorldWindow? _deleteWindow;
    private Color _deleteColour;

    /// <summary>
    /// While worlds are deleted in the background, a notice at the top of the window shows it, where the one of the
    /// backups is, with its progress. Clicking it shows the window again. Null: it has ended.
    /// </summary>
    private void FollowDeletion(DeleteWorldWindow? window, Color colour)
    {
        if (_deleteNotice.Tag == null)
        {
            _deleteNotice.Tag = true;
            _deleteNotice.Click += (_, _) =>
            {
                if (_deleteWindow is not { IsDisposed: false } shown) return;
                _deleteTimer.Stop();
                _deleteNotice.ShowWork(null, "", 0);
                shown.Show(this);
                shown.Activate();
            };
            _deleteTimer.Tick += (_, _) => ShowDeleteNotice();
            Disposed += (_, _) => _deleteTimer.Dispose();
        }
        (_deleteWindow, _deleteColour) = (window, colour);
        if (window == null)
        {
            _deleteTimer.Stop();
            _deleteNotice.ShowWork(null, "", 0);
            return;
        }
        ShowDeleteNotice();
        _deleteTimer.Start();
    }

    private void ShowDeleteNotice()
    {
        if (_deleteWindow is not { IsDisposed: false } window || window.Visible || !window.Working) return;
        _deleteNotice.ShowWork(_deleteColour, window.Doing ?? window.WorkHeading, window.Percent);
    }

    /// <summary>Does what was chosen in the Delete World window. A world that can't be backed up isn't deleted, and keeps its earlier backups.</summary>
    private async Task DeleteWorldsAsync(DeleteWorldFacts facts, DeleteWorldPlan plan, DeleteWorldWindow window, string worlds, string dir)
    {
        if (_busy || _startChecking)
        {
            window.ShowChoices();
            Info(T("Please wait for the current task to finish."));
            return;
        }
        var problems = new List<string>();
        var deleted = new List<DoomedWorld>();
        var backedUp = 0;
        var earlier = BackupsHere.Where(b => facts.Worlds.Any(w => w.Name.Equals(b.World, StringComparison.OrdinalIgnoreCase))).ToList();
        string Failed(string world, string why) => T($"\"{world}\" could not be deleted.\n\n{why}");
        SetBusy(true, "Delete world");
        try
        {
            if (facts.MustStop)
            {
                window.Begin(DeleteWorldStage.Server, T("Stopping the server…"));
                if (!await EnsureServerStoppedAsync(dir, T("Deleting the active world"), facts.Online))
                {
                    Log($"Delete cancelled: the server is still running \"{facts.Active}\".");
                    window.ShowChoices();
                    return;
                }
                window.End(DeleteWorldStage.Server, T("The server is stopped"));
            }

            var doomed = facts.Worlds.ToList();
            if (plan.BackUp)
            {
                window.Begin(DeleteWorldStage.BackUp);
                var toBackUp = facts.Worlds.Where(w => w.Exists).ToList();
                foreach (var world in toBackUp)
                {
                    var (text, done) = (T($"Backing up \"{world.Name}\""), toBackUp.IndexOf(world));
                    window.Doing = text; // the notice says so too, while it runs in the background
                    window.Status(text, done * 100 / toBackUp.Count);
                    try
                    {
                        if (BackupRoot is not { } root) throw new IOException(T("Create or open an instance first (on the Server page)."));
                        Log($"Backing up \"{world.Name}\" before deleting it…");
                        var progress = new Progress<BackupProgress>(p => { if (window.Working) window.Status(text, (done * 100 + p.Percent) / toBackUp.Count); });
                        var backup = await Task.Run(() => WorldBackup.BackupStoppedServer(worlds, world.Name, root, keep: int.MaxValue, progress: progress));
                        Log($"Backed up \"{world.Name}\" to {backup.ArchivePath} before deleting it.");
                        backedUp++;
                        window.BackedUp = backedUp;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
                    {
                        Log($"Backing up \"{world.Name}\" failed, so it is not deleted: {ex.Message}");
                        problems.Add(Failed(world.Name, ex.Message));
                        doomed.Remove(world);
                    }
                }
                if (problems.Count > 0) window.End(DeleteWorldStage.BackUp, T("Not all could be backed up"), SetupState.Warning);
                else window.End(DeleteWorldStage.BackUp, NewBackups(backedUp));
                window.Doing = null; // from here, deleting: what the heading says
            }

            window.Begin(DeleteWorldStage.Files);
            foreach (var world in doomed)
            {
                var folder = Path.Combine(worlds, world.Name);
                window.Status(world.Name, doomed.IndexOf(world) * 100 / doomed.Count);
                try
                {
                    if (world.Exists || Directory.Exists(folder)) await Task.Run(() => RecycleBin.Delete(folder, isFolder: true, forGood: plan.SkipBin));
                    if (NewWorlds.Remove(_settings.NewWorlds, folder) | ImportedWorlds.Remove(_settings.ImportedWorlds, folder)) SaveSettings();
                    deleted.Add(world);
                    Log($"Deleted the world \"{world.Name}\"" + (!world.Exists ? ", which the server hadn't created yet." : facts.RecycleBin && !plan.SkipBin ? " (moved to the Recycle Bin)." : "."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
                {
                    Log($"Deleting \"{world.Name}\" failed: {ex.Message}");
                    problems.Add(Failed(world.Name, ex.Message));
                }
            }
            if (deleted.Count == 0)
            {
                window.Fail(facts.Worlds.Count == 1 ? T($"\"{facts.Worlds[0].Name}\" was not deleted") : T("The worlds were not deleted"), string.Join("\n\n", problems));
                return;
            }
            window.End(DeleteWorldStage.Files, PlayerLists.NameList([.. deleted.Select(w => w.Name)], 3), problems.Count > 0 ? SetupState.Warning : SetupState.Done);

            if (plan.Backups) await DeleteEarlierBackupsAsync([.. earlier.Where(b => deleted.Any(w => w.Name.Equals(b.World, StringComparison.OrdinalIgnoreCase)))], window, facts.BackupsRecycleBin && !plan.SkipBin, backedUp > 0 ? NewBackups(backedUp) + "  ·  " : "");

            var loaded = false;
            if (plan.Successor is { } next)
            {
                if (!deleted.Any(w => w.Name == facts.Active)) window.End(DeleteWorldStage.Next, T("The loaded world stays the same."), SetupState.Skipped);
                else
                {
                    window.Begin(DeleteWorldStage.Next, next);
                    string? problem = null;
                    loaded = await LoadWorldAsync(next, quiet: true, failed: p => problem = p);
                    if (loaded) window.End(DeleteWorldStage.Next, T($"\"{next}\" is the active world now"));
                    else window.Warn(DeleteWorldStage.Next, T("Not loaded"), problem ?? T("You can load the world on the Worlds page later."));
                }
            }
            var (count, name) = (deleted.Count, deleted[0].Name);
            var result = backedUp > 0 ? T("The new backup is on the Backups page.") : "";
            if (facts.MustStop) result = (result + " " + T("The server is stopped.")).Trim();
            if (!facts.MustStop && loaded) result = (result + " " + T($"\"{plan.Successor}\" is the active world now") + ".").Trim(); // it has no step then
            if (problems.Count > 0) window.Fail(T("Not everything was deleted"), string.Join("\n\n", problems));
            else window.Succeed(count == 1 ? T($"\"{name}\" is deleted") : T($"{count} worlds are deleted"), result, canStart: facts.MustStop && loaded);
        }
        finally
        {
            SetBusy(false);
            RefreshBackupList(); // also refreshes the world list
            RefreshWorld();
        }
    }

    private static string NewBackups(int count) => count == 1 ? T("New backup made") : T($"{count} new backups made");

    /// <summary>Deletes the backups the deleted worlds had, but not the ones that were just made.</summary>
    /// <param name="made">What the step says already about those.</param>
    private async Task DeleteEarlierBackupsAsync(IReadOnlyList<WorldBackupInfo> backups, DeleteWorldWindow window, bool bin, string made)
    {
        window.Begin(DeleteWorldStage.Backups);
        var (done, failed) = (0, 0);
        string? why = null;
        foreach (var backup in backups.OrderBy(b => b.Type == BackupType.Full)) // those that need a full backup go first
        {
            window.Status($"{backup.World}  ·  {backup.Created:g}", done * 100 / backups.Count);
            try
            {
                await Task.Run(() =>
                {
                    WorldBackup.Unlock(backup.Path); // a full backup is read-only
                    RecycleBin.Delete(backup.Path, isFolder: false, forGood: !bin);
                });
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                Log($"Deleting the backup {backup.Path} failed: {ex.Message}");
                (failed, why) = (failed + 1, ex.Message);
            }
        }
        if (backups.Count > 0) Log($"Deleted {done} earlier backup(s) of the deleted worlds" + (bin ? " (moved to the Recycle Bin)." : "."));
        if (backups.Count == 0) window.End(DeleteWorldStage.Backups, made + T("Historical backups:") + " " + T("none")); // gone since the window was opened
        else if (failed == 0) window.End(DeleteWorldStage.Backups, made + T("Historical backups:") + " " + (bin ? T("moved to the Recycle Bin") : T("deleted for good")));
        else window.Warn(DeleteWorldStage.Backups, made + T("Historical backups:") + " " + T("not all were deleted"), T("Not all historical backups could be deleted. You can delete them on the Backups page.") + " " + why);
    }
}
