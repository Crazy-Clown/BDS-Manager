namespace BdsManager;

// Permissions page: the allowlist (in its own pop-up window) and the players list with their permissions.
public sealed partial class MainForm : IPlayerListHost
{
    private readonly Label _allowlistSummary = ValueLabel();
    private readonly OreButton _allowlistButton = new() { Text = T("Show Allowlist"), AutoSize = true, MinimumSize = new Size(140, 0) };
    private AllowlistWindow? _allowlistWindow;
    private PlayersPanel? _playersPanel;

    private Control[] BuildPermissionsGroups()
    {
        var grid = Grid(3);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var allowLabel = NameLabel(T("Allowlist:"));
        allowLabel.Anchor = AnchorStyles.Left;
        _allowlistSummary.Anchor = AnchorStyles.Left;
        grid.Controls.Add(allowLabel, 0, 0);
        grid.Controls.Add(_allowlistSummary, 1, 0);
        grid.Controls.Add(_allowlistButton, 2, 0);

        var note = PlainLabel(T("Who may join (allowlist.json). Changes are saved straight away, and a server run by BDS Manager reloads them."));
        note.ForeColor = Ore.Muted;
        note.MaximumSize = new Size(820, 0);
        grid.Controls.Add(note, 0, 1);
        grid.SetColumnSpan(note, 3);

        _allowlistButton.Click += (_, _) => ToggleAllowlistWindow();
        _playersPanel = new PlayersPanel(this);
        return [Group(T("Allowlist"), grid), Group(T("Players"), _playersPanel)];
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
        _allowlistButton.Text = _allowlistWindow != null ? T("Hide Allowlist") : T("Show Allowlist");
        _allowlistButton.Enabled = ServerDirectory != null;
        _playersPanel?.Reload();

        if (ServerDirectory is not { } dir)
        {
            _allowlistSummary.Text = "—";
            return;
        }

        try
        {
            var players = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile));
            var on = ((IPlayerListHost)this).AllowListEnabled();
            _allowlistSummary.Text = T($"{players.Count} player(s)  ·  ") +
                                     (on switch { true => T("on: only these players can join"), false => T("off: anyone can join"), _ => T("setting unknown") });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _allowlistSummary.Text = T($"Couldn't read {PlayerLists.AllowlistFile}");
        }
    }

    /// <summary>Remembers players from "Player connected: Name, xuid: 123" lines, so operators can be shown by name.</summary>
    private void RememberPlayer(string line)
    {
        if (PlayerLists.ParsePlayerLine(line) is not { } player) return;
        if (_settings.KnownPlayers.TryGetValue(player.Xuid, out var name) && name == player.Name) return;
        _settings.KnownPlayers[player.Xuid] = player.Name;
        SaveSettings();
        RefreshPlayers();
    }

    // ───────────────────────────── IPlayerListHost ─────────────────────────────

    string? IPlayerListHost.ServerDirectory => ServerDirectory;

    void IPlayerListHost.Log(string message) => Log(message);

    string IPlayerListHost.BackupDirectory(string reason) => PropertiesBackupDirectory(reason);

    IReadOnlyDictionary<string, string> IPlayerListHost.OnlinePlayers() =>
        _server.IsRunning ? _players.OnlinePlayers : new Dictionary<string, string>();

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
