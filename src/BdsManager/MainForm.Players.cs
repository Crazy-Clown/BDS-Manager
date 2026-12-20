namespace BdsManager;

// Permissions page: the allowlist switch and the players list, with their permissions and who is on the allowlist.
public sealed partial class MainForm : IPlayerListHost
{
    private readonly OreCheckBox _allowlistSwitch = new() { Text = T("Allowlist"), AutoSize = true, Switch = true, AutoCheck = false }; // changes once server.properties is written
    private readonly Label _allowlistSummary = PlainLabel("");
    private readonly OreCheckBox _playersPerWorldBox = new() { Text = T("Separate allowlist and permissions for each world"), AutoSize = true, Switch = true, Margin = new Padding(40, 3, 3, 3) };
    private readonly Label _playersPerWorldNote = PlainLabel("");
    private PlayersPanel? _playersPanel;
    private OrePage? _permissionsTab;

    private Control[] BuildPermissionsGroups()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _allowlistSummary.MaximumSize = new Size(820, 0);
        var state = Row(_allowlistSwitch, _playersPerWorldBox); // the switch for each world's own lists at the right of it
        grid.Controls.Add(state, 0, 0);
        grid.Controls.Add(_allowlistSummary, 0, 1);

        var note = PlainLabel(T("Choose who is on it in the list below. Switching it on or off takes effect when the server restarts."));
        note.ForeColor = Ore.Muted;
        note.MaximumSize = new Size(820, 0);
        grid.Controls.Add(note, 0, 2);

        _playersPerWorldNote.ForeColor = Ore.Muted;
        _playersPerWorldNote.MaximumSize = new Size(820, 0);
        _playersPerWorldNote.UseMnemonic = false;
        grid.Controls.Add(_playersPerWorldNote, 0, 3);
        _playersPerWorldBox.Checked = _settings.PlayersPerWorld;
        _playersPerWorldBox.CheckedChanged += (_, _) => SetPlayersPerWorld(_playersPerWorldBox.Checked);

        _allowlistSwitch.Click += async (_, _) => await SetAllowlistAsync(!_allowlistSwitch.Checked, ask: true);
        _playersPanel = new PlayersPanel(this);
        return [WithPicture(Group(T("Allowlist"), grid), OreIcons.Allowlist), WithPicture(Group(T("Players and Permissions"), _playersPanel), OreIcons.Players)];
    }

    /// <summary>
    /// The Players and Permissions box reaches the bottom of the window: its list takes the height left on the page. It is
    /// never lower than at the start; then the page scrolls.
    /// </summary>
    private void FillPlayersToBottom(OrePage page)
    {
        if (page.Controls.OfType<TableLayoutPanel>().FirstOrDefault() is not { } stack || _playersPanel is not { } panel) return;
        void Fit()
        {
            var needed = page.Padding.Vertical + stack.Margin.Vertical + stack.Height;
            var extra = page.ClientSize.Height - needed;
            if (extra != 0) panel.ListHeight += extra;
        }
        page.SizeChanged += (_, _) => Fit();
        stack.SizeChanged += (_, _) => Fit(); // the allowlist box changes height when its text wraps
    }

    // ───────────────────────────── Each world its own lists ─────────────────────────────

    private void SetPlayersPerWorld(bool on)
    {
        if (on == _settings.PlayersPerWorld) return;
        if (!on && _settings.WorldPlayers.Count > 0 &&
            Ask(T("Use the same allowlist and permissions for all worlds?\n\nThe ones in use now stay, whichever world you load. " +
                  "Those of your other worlds are kept, and come back if you turn this on again.")) != DialogResult.Yes)
        {
            _playersPerWorldBox.Checked = true;
            return;
        }
        _settings.PlayersPerWorld = on;
        SaveSettings();
        Log(on ? "Each world now has its own allowlist and permissions. The current ones belong to the loaded world."
               : "All worlds now share the allowlist and permissions in use.");
        RefreshPlayers(); // the list shows this world's players, or everyone
    }

    /// <summary>
    /// For a world without lists of its own: copy the ones in use, or start with empty ones? Null if cancelled. Copies
    /// without asking when nobody is there to answer, or there is nothing to copy.
    /// </summary>
    private bool? AskCopyPlayers(string serverDirectory, string world, bool quiet)
    {
        if (quiet) return true;
        int listed, permitted;
        try
        {
            listed = PlayerLists.ReadAllowlist(Path.Combine(serverDirectory, PlayerLists.AllowlistFile)).Count;
            permitted = PlayerLists.ReadPermissions(Path.Combine(serverDirectory, PlayerLists.PermissionsFile)).Count +
                        WaitingPermissions.Get(_settings.WaitingPermissions, serverDirectory).Values.Count(l => l != WaitingPermissions.ListedOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return true; } // loading stops on it
        if (listed + permitted == 0) return true;

        var copy = new TaskDialogButton(T("Copy Current Players"));
        var empty = new TaskDialogButton(T("Start Empty"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"Which players for \"{world}\"?"),
            Text = T($"This world has no allowlist and permissions of its own yet.\n\nCopy the current ones ({listed} on the allowlist, {permitted} with a permission), " +
                     $"or start with empty ones? While an empty allowlist is on, nobody can join until you add players."),
            Buttons = { copy, empty, TaskDialogButton.Cancel },
            DefaultButton = copy,
            AllowCancel = true,
        });
        return answer == copy ? true : answer == empty ? false : null;
    }

    private void ShowPlayersPerWorld() =>
        _playersPerWorldNote.Text = !_settings.PlayersPerWorld ? T("Off: the lists on this page are for all worlds.")
            : ActiveWorldName() is { } world ? T($"On: the lists on this page are for \"{world}\". Another world's own lists come back when you load it.")
            : T("On: a world's own lists come back when you load it.");

    /// <summary>Notes the lists in use now as those of this world. Throws if they can't be read.</summary>
    private void KeepWorldPlayers(string serverDirectory, string? world)
    {
        if (world == null || WorldNames.Validate(world) != null) return;
        var properties = ServerProperties.Read(Path.Combine(serverDirectory, ServerProperties.FileName));
        WorldPlayers.Keep(_settings.WorldPlayers, Path.Combine(serverDirectory, "worlds", world),
            WorldPlayers.Read(serverDirectory, properties, WaitingPermissions.Get(_settings.WaitingPermissions, serverDirectory)));
        SaveSettings();
    }

    private void UseWaitingPermissions(string serverDirectory, IReadOnlyDictionary<string, string> waiting)
    {
        WaitingPermissions.Clear(_settings.WaitingPermissions, serverDirectory);
        WaitingPermissions.Change(_settings.WaitingPermissions, serverDirectory, waiting.ToDictionary(w => w.Key, w => (string?)w.Value));
        SaveSettings();
    }

    private void RefreshPlayers()
    {
        ApplyWaitingPermissions();
        if (Elsewhere) return;
        var on = ((IPlayerListHost)this).AllowListEnabled();
        _allowlistSwitch.Enabled = on != null;
        _allowlistSwitch.Checked = on == true;
        ShowPlayersPerWorld();
        _playersPanel?.Reload();

        if (ServerDirectory is not { } dir)
        {
            ShowAllowlistState("");
            return;
        }

        try
        {
            var players = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile));
            var empty = players.Count == 0;
            var count = " " + (empty ? T("The allowlist is empty.") : T($"{players.Count} player(s) on the allowlist."));
            switch (on)
            {
                case true when empty:
                    ShowAllowlistState(T("The allowlist is empty, so nobody can join the server. Add players, or turn it off."));
                    break;
                case true:
                    ShowAllowlistState(T("Only players on the allowlist can join the server.") + count);
                    break;
                case false:
                    ShowAllowlistState(T("Anyone can join the server.") + count);
                    break;
                default:
                    ShowAllowlistState(T("Setting unknown.") + count);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowAllowlistState(T($"Couldn't read {PlayerLists.AllowlistFile}"));
        }
    }

    private void ShowAllowlistState(string meaning)
    {
        _allowlistSummary.Text = meaning;
        _allowlistSummary.Visible = meaning.Length > 0;
    }

    /// <summary>The server started with the allowlist on and nobody on it: says so, and offers the two ways out.</summary>
    private async Task WarnEmptyAllowlistAsync()
    {
        if (_askingEmptyAllowlist || !_server.IsRunning) return;
        _askingEmptyAllowlist = true;
        try
        {
            await PortsWindowClosedAsync(); // one thing at a time
            if (!_server.IsRunning || _exiting) return; // stopped meanwhile
            var world = RunningWorldName() ?? "";
            var add = new TaskDialogButton(T("Add Players"));
            var off = new TaskDialogButton(T("Turn Off and Restart Server"));
            var answer = Prompt.Show(this, new TaskDialogPage
            {
                Heading = T("Nobody can join yet"),
                Text = T($"The server is running \"{world}\", but the allowlist is on and empty.\n\nAdd the players who may join, or turn the allowlist off so anyone can join. " +
                         $"Turning it off restarts the server."),
                Icon = TaskDialogIcon.Warning,
                Buttons = { add, off, TaskDialogButton.Close },
                DefaultButton = add,
                AllowCancel = true,
            });
            if (answer == add)
            {
                ShowMainWindow();
                _tabs.SelectedTab = _permissionsTab;
                _playersPanel?.StartAdding();
            }
            else if (answer == off) await SetAllowlistAsync(false, ask: false);
        }
        finally
        {
            _askingEmptyAllowlist = false;
        }
    }

    /// <summary>Turns the allowlist on or off. The server reads allow-list only when it starts, so it has to restart for it.</summary>
    /// <param name="ask">Ask before restarting the server.</param>
    private async Task SetAllowlistAsync(bool on, bool ask)
    {
        if (_busy || !((IPlayerListHost)this).SetAllowListEnabled(on)) return;
        RefreshWorld();
        if (!_server.IsRunning) return;
        if (ask && Ask((on ? T("The allowlist is on from the next time the server starts.") : T("The allowlist is off from the next time the server starts.")) +
                       T("\n\nRestart the server now for it to take effect?")) != DialogResult.Yes) return;
        if (!_server.IsRunning) return; // stopped meanwhile
        SetBusy(true, "Change allow list");
        try
        {
            if (!await StopServerAsync(on ? T("Restarting the server to turn the allowlist on") : T("Restarting the server to turn the allowlist off"))) return;
        }
        finally
        {
            SetBusy(false);
        }
        StartServer();
    }

    /// <summary>Remembers players from "Player connected: Name, xuid: 123" lines, so operators can be shown by name.</summary>
    private void RememberPlayer(string line)
    {
        if (PlayerLists.ParsePlayerLine(line) is not { } player) return;
        if (line.Contains("disconnected", StringComparison.OrdinalIgnoreCase)) return; // known since they joined, or just kicked and removed
        var newHere = WorldsDirectory is { } worlds && RunningWorldName() is { } world && WorldNames.Validate(world) == null &&
                      WorldPlayers.NoteJoined(_settings.WorldJoined, Path.Combine(worlds, world), player.Xuid);
        if (!newHere && _settings.KnownPlayers.TryGetValue(player.Xuid, out var name) && name == player.Name) return;
        _settings.KnownPlayers[player.Xuid] = player.Name;
        SaveSettings();
        RefreshPlayers();
    }

    /// <summary>Saves the permissions that were waiting for players to join, for those whose XUID is known by now.</summary>
    private void ApplyWaitingPermissions()
    {
        if (ServerDirectory is not { } dir) return;
        var waiting = WaitingPermissions.Get(_settings.WaitingPermissions, dir);
        if (waiting.Count == 0) return;
        var joined = WaitingPermissions.Joined(waiting, ((IPlayerListHost)this).KnownPlayers());
        if (joined.Count == 0) return;
        var listedOnly = joined.Where(j => j.Level == WaitingPermissions.ListedOnly).ToList();
        if (listedOnly.Count > 0)
        {
            WaitingPermissions.Change(_settings.WaitingPermissions, dir, listedOnly.ToDictionary(j => j.Name, _ => (string?)null));
            ((IPlayerListHost)this).KeepPlayers(listedOnly.ToDictionary(j => j.Xuid, j => j.Name)); // by XUID from now on
            joined = [.. joined.Except(listedOnly)];
            if (joined.Count == 0) return;
        }
        try
        {
            var path = Path.Combine(dir, PlayerLists.PermissionsFile);
            var entries = PlayerLists.ReadPermissions(path);
            var changed = PlayerLists.ChangePermissions(entries, joined.ToDictionary(j => j.Xuid, j => (string?)j.Level));
            if (changed) PlayerLists.WritePermissions(path, entries, PropertiesBackupDirectory("permissions"));
            WaitingPermissions.Change(_settings.WaitingPermissions, dir, joined.ToDictionary(j => j.Name, _ => (string?)null));
            SaveSettings();
            _waitingProblem = null;
            var names = string.Join(", ", joined.Select(j => $"{j.Name} ({j.Level})"));
            Log($"Their XUID is known now, so the permission chosen earlier was set: {names}." +
                (changed ? " " + ((IPlayerListHost)this).ReloadServerList("permission reload") : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // They stay waiting; the next refresh tries again.
            if (_waitingProblem != ex.Message) Log($"The permissions waiting for players who joined couldn't be set: {ex.Message}");
            _waitingProblem = ex.Message;
        }
    }

    // ───────────────────────────── IPlayerListHost ─────────────────────────────

    IReadOnlyDictionary<string, string> IPlayerListHost.WaitingPermissions() =>
        ServerDirectory is { } dir ? WaitingPermissions.Get(_settings.WaitingPermissions, dir) : new Dictionary<string, string>();

    void IPlayerListHost.ChangeWaitingPermissions(IReadOnlyDictionary<string, string?> changes)
    {
        if (ServerDirectory is not { } dir) return;
        WaitingPermissions.Change(_settings.WaitingPermissions, dir, changes);
        SaveSettings();
    }

    string? IPlayerListHost.ServerDirectory => ServerDirectory;

    void IPlayerListHost.Log(string message) => Log(message);

    string IPlayerListHost.BackupDirectory(string reason) => PropertiesBackupDirectory(reason);

    IReadOnlyDictionary<string, string> IPlayerListHost.OnlinePlayers() =>
        _server.IsRunning ? _players.OnlinePlayers : new Dictionary<string, string>();

    void IPlayerListHost.KeepPlayers(IReadOnlyDictionary<string, string> players)
    {
        foreach (var (xuid, name) in players)
        {
            _settings.KnownPlayers[xuid] = name;
            if (WorldsDirectory is { } worlds && ActiveWorldName() is { } world && WorldNames.Validate(world) == null)
                WorldPlayers.NoteJoined(_settings.WorldJoined, Path.Combine(worlds, world), xuid);
        }
        SaveSettings();
    }

    void IPlayerListHost.ForgetPlayers(IReadOnlyCollection<string> xuids, IReadOnlyCollection<string> names)
    {
        if (ServerDirectory is not { } dir) return;
        var folder = ActiveWorldName() is { } world && WorldNames.Validate(world) == null ? Path.Combine(dir, "worlds", world) : null;
        foreach (var xuid in xuids)
        {
            if (!_settings.PlayersPerWorld)
                foreach (var joined in _settings.WorldJoined.Values) joined.Remove(xuid);
            else if (folder != null) WorldPlayers.ForgetJoined(_settings.WorldJoined, folder, xuid);
            if (!_settings.PlayersPerWorld || !WorldPlayers.KnownElsewhere(_settings.WorldPlayers, _settings.WorldJoined, folder, xuid))
                _settings.KnownPlayers.Remove(xuid);
        }
        WaitingPermissions.Change(_settings.WaitingPermissions, dir, names.ToDictionary(n => n, _ => (string?)null));
        SaveSettings();
    }

    IReadOnlySet<string>? IPlayerListHost.JoinedThisWorld() =>
        _settings.PlayersPerWorld && WorldsDirectory is { } worlds && ActiveWorldName() is { } world && WorldNames.Validate(world) == null
            ? WorldPlayers.JoinedIn(_settings.WorldJoined, Path.Combine(worlds, world))
            : null;

    string? IPlayerListHost.LoadedWorld =>
        WorldsDirectory is { } worlds && ActiveWorldName() is { } world && WorldNames.Validate(world) == null &&
        (Directory.Exists(Path.Combine(worlds, world)) || NewWorlds.Find(_settings.NewWorlds, Path.Combine(worlds, world)) != null)
            ? world : null;

    bool IPlayerListHost.PlayersPerWorld => _settings.PlayersPerWorld;

    void IPlayerListHost.SeparatePlayersPerWorld()
    {
        if (_settings.PlayersPerWorld || ServerDirectory is not { } dir || WorldsDirectory is not { } worlds) return;
        var now = WorldPlayers.Read(dir, ServerProperties.Read(Path.Combine(dir, ServerProperties.FileName)), WaitingPermissions.Get(_settings.WaitingPermissions, dir));
        WorldPlayers.KeepForOthers(_settings.WorldPlayers, LevelDat.ListWorlds(worlds).Concat(NewWorlds.Names(_settings.NewWorlds, worlds)).Select(w => Path.Combine(worlds, w)),
            ActiveWorldName() is { } loaded ? Path.Combine(worlds, loaded) : null, now);
        _settings.PlayersPerWorld = true;
        SaveSettings();
        _playersPerWorldBox.Checked = true;
    }

    void IPlayerListHost.ShowWorlds() => _tabs.SelectedTab = _worldsTab;

    bool IPlayerListHost.OnlineKnown => _server.IsRunning || _external == null;

    bool IPlayerListHost.CanKick => _server.IsRunning;

    string? IPlayerListHost.Kick(string player, string reason)
    {
        var command = PlayerLists.KickCommand(player, reason);
        reason = PlayerLists.KickReason(reason);
        if (!_server.IsRunning || !_server.SendCommand(command)) return T($"Couldn't kick {player}: the server isn't running.");
        Log($"Kicked {player}" + (reason.Length > 0 ? $": {reason}" : ".") + $" (sent: {command})");
        return null;
    }

    void IPlayerListHost.PlayerListsChanged()
    {
        RefreshPlayers();
        RefreshWorld(); // allow-list may have changed
    }

    IReadOnlyDictionary<string, string> IPlayerListHost.KnownPlayers()
    {
        var known = new Dictionary<string, string>(_settings.KnownPlayers);
        if (ServerDirectory is { } dir)
        {
            try
            {
                foreach (var e in PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile)))
                    if (e.Xuid is { } xuid) known[xuid] = e.Name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return known;
    }

    string IPlayerListHost.ReloadServerList(string command)
    {
        if (_server.IsRunning)
            return _server.SendCommand(command) ? T("The server has reloaded it.") : T("The server will use it after a restart.");

        if (ServerDirectory is { } dir)
        {
            var sent = false;
            foreach (var (process, locationKnown) in _server.FindExternalServers(dir))
            {
                using var owned = process;
                if (locationKnown && ConsoleCommandSender.TrySend(process.Id, command)) sent = true;
            }
            if (sent) return T($"\"{command}\" was sent to the running server.");
        }
        return T("The server will use it the next time it starts.");
    }

    bool? IPlayerListHost.AllowListEnabled()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return null;
        try
        {
            return ServerProperties.Read(path).TryGetValue(NewWorldDialog.AllowList, out var value)
                ? value.Equals("true", StringComparison.OrdinalIgnoreCase)
                : false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    bool IPlayerListHost.SetAllowListEnabled(bool enabled)
    {
        if (PropertiesPath is not { } path || !File.Exists(path))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet."));
            return false;
        }
        try
        {
            ServerProperties.Update(path, new Dictionary<string, string> { [NewWorldDialog.AllowList] = enabled ? "true" : "false" },
                PropertiesBackupDirectory("allow-list"));
            Log($"Set {NewWorldDialog.AllowList}={(enabled ? "true" : "false")} in {ServerProperties.FileName}. " +
                (_server.IsRunning || HasExternalServer() ? "Restart the server for it to take effect." : ""));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
            return false;
        }
    }
}
