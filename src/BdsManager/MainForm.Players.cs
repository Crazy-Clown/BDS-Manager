namespace BdsManager;

// Permissions page: the allowlist (in its own pop-up window) and the players list with their permissions.
public sealed partial class MainForm : IPlayerListHost
{
    private readonly Label _allowlistDot = new() { Text = "■", AutoSize = true, Margin = new Padding(3, 3, 0, 0) }; // like the server's status in the sidebar
    private readonly Label _allowlistState = new() { AutoSize = true, Margin = new Padding(3, 3, 3, 0), UseMnemonic = false };
    private readonly Label _allowlistSummary = PlainLabel("");
    private readonly OreButton _allowlistButton = new() { Text = T("Show Allowlist"), AutoSize = true, MinimumSize = new Size(140, 0) };
    private readonly OreCheckBox _playersPerWorldBox = new() { Text = T("Separate allowlist and permissions for each world"), AutoSize = true, Switch = true, Margin = new Padding(3, 10, 3, 3) };
    private readonly Label _playersPerWorldNote = PlainLabel("");
    private AllowlistWindow? _allowlistWindow;
    private PlayersPanel? _playersPanel;
    private OrePage? _permissionsTab;
    private readonly EmptyAllowlistBanner _emptyAllowlist = new();
    private bool _askingEmptyAllowlist;

    private Control[] BuildPermissionsGroups()
    {
        var grid = Grid(3);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _allowlistState.Font = Ore.BodyBold;
        _allowlistSummary.MaximumSize = new Size(820, 0);
        _allowlistButton.Anchor = AnchorStyles.Right;
        var state = Row(_allowlistDot, _allowlistState);
        grid.Controls.Add(state, 0, 0);
        grid.SetColumnSpan(state, 2);
        grid.Controls.Add(_allowlistSummary, 0, 1);
        grid.SetColumnSpan(_allowlistSummary, 2);
        grid.Controls.Add(_allowlistButton, 2, 0);
        grid.SetRowSpan(_allowlistButton, 2);

        var note = PlainLabel(T("Who may join (allowlist.json). A server run by BDS Manager reloads the list when you apply changes."));
        note.ForeColor = Ore.Muted;
        note.MaximumSize = new Size(820, 0);
        grid.Controls.Add(note, 0, 2);
        grid.SetColumnSpan(note, 3);

        _playersPerWorldNote.ForeColor = Ore.Muted;
        _playersPerWorldNote.MaximumSize = new Size(820, 0);
        _playersPerWorldNote.UseMnemonic = false;
        grid.Controls.Add(_playersPerWorldBox, 0, 3);
        grid.SetColumnSpan(_playersPerWorldBox, 3);
        grid.Controls.Add(_playersPerWorldNote, 0, 4);
        grid.SetColumnSpan(_playersPerWorldNote, 3);
        _playersPerWorldBox.Checked = _settings.PlayersPerWorld;
        _playersPerWorldBox.CheckedChanged += (_, _) => SetPlayersPerWorld(_playersPerWorldBox.Checked);

        _allowlistButton.Click += (_, _) => ToggleAllowlistWindow();
        _playersPanel = new PlayersPanel(this);
        return [Group(T("Allowlist"), grid), Group(T("Players"), _playersPanel)];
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
                        WaitingPermissions.Get(_settings.WaitingPermissions, serverDirectory).Count;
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

    private void ToggleAllowlistWindow()
    {
        if (_allowlistWindow is { IsDisposed: false, Visible: true })
        {
            _allowlistWindow.Close();
            return;
        }
        _allowlistWindow = new AllowlistWindow(this, _appIcon);
        _allowlistWindow.FormClosed += (_, _) => { _allowlistWindow = null; RefreshPlayers(); };
        _allowlistWindow.Show(this);
        RefreshPlayers();
    }

    private void RefreshPlayers()
    {
        ApplyWaitingPermissions();
        _allowlistButton.Text = _allowlistWindow != null ? T("Hide Allowlist") : T("Show Allowlist");
        _allowlistButton.Enabled = ServerDirectory != null;
        ShowPlayersPerWorld();
        _playersPanel?.Reload();

        if (ServerDirectory is not { } dir)
        {
            ShowAllowlistState("—", "", Ore.Muted);
            return;
        }

        try
        {
            var players = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile));
            var on = ((IPlayerListHost)this).AllowListEnabled();
            var empty = players.Count == 0;
            var count = " " + (empty ? T("The allowlist is empty.") : T($"{players.Count} player(s) on the allowlist."));
            switch (on)
            {
                case true when empty:
                    ShowAllowlistState(T("Allowlist is on"), T("The allowlist is empty, so nobody can join the server. Add players, or turn it off."), Ore.Orange);
                    break;
                case true:
                    ShowAllowlistState(T("Allowlist is on"), T("Only players on the allowlist can join the server.") + count, Ore.Green);
                    break;
                case false:
                    ShowAllowlistState(T("Allowlist is off"), T("Anyone can join the server.") + count, Ore.Faint);
                    break;
                default:
                    ShowAllowlistState(T("Setting unknown"), count.Trim(), Ore.Faint);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowAllowlistState(T($"Couldn't read {PlayerLists.AllowlistFile}"), "", Ore.Red);
        }
    }

    private void ShowAllowlistState(string state, string meaning, Color colour)
    {
        _allowlistDot.ForeColor = colour;
        _allowlistState.Text = state;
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
                if (_allowlistWindow is { IsDisposed: false, Visible: true }) _allowlistWindow.Activate();
                else ToggleAllowlistWindow();
            }
            else if (answer == off) await TurnAllowlistOffAsync();
        }
        finally
        {
            _askingEmptyAllowlist = false;
        }
    }

    /// <summary>The server reads allow-list only when it starts, so it is restarted.</summary>
    private async Task TurnAllowlistOffAsync()
    {
        if (_busy || !((IPlayerListHost)this).SetAllowListEnabled(false)) return;
        RefreshWorld();
        _allowlistWindow?.Reload();
        if (!_server.IsRunning) return; // stopped meanwhile
        SetBusy(true);
        try
        {
            if (!await StopServerAsync(T("Restarting the server to turn the allowlist off"))) return;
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
        var newHere = WorldsDirectory is { } worlds && RunningWorldName() is { } world && WorldNames.Validate(world) == null &&
                      WorldPlayers.NoteJoined(_settings.WorldJoined, Path.Combine(worlds, world), player.Xuid);
        if (!newHere && _settings.KnownPlayers.TryGetValue(player.Xuid, out var name) && name == player.Name) return;
        _settings.KnownPlayers[player.Xuid] = player.Name;
        SaveSettings();
        RefreshPlayers();
    }

    private string? _waitingProblem; // why a waiting permission couldn't be saved, so it's logged once

    /// <summary>Saves the permissions that were waiting for players to join, for those whose XUID is known by now.</summary>
    private void ApplyWaitingPermissions()
    {
        if (ServerDirectory is not { } dir) return;
        var waiting = WaitingPermissions.Get(_settings.WaitingPermissions, dir);
        if (waiting.Count == 0) return;
        var joined = WaitingPermissions.Joined(waiting, ((IPlayerListHost)this).KnownPlayers());
        if (joined.Count == 0) return;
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

    IReadOnlySet<string>? IPlayerListHost.JoinedThisWorld() =>
        _settings.PlayersPerWorld && WorldsDirectory is { } worlds && ActiveWorldName() is { } world && WorldNames.Validate(world) == null
            ? WorldPlayers.JoinedIn(_settings.WorldJoined, Path.Combine(worlds, world))
            : null;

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
