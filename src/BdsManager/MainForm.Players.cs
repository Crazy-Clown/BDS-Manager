namespace BdsManager;

// Permissions tab: the allowlist and server operators, each in its own pop-up window.
public sealed partial class MainForm : IPlayerListHost
{
    private readonly Label _allowlistSummary = ValueLabel();
    private readonly Label _operatorsSummary = ValueLabel();
    private readonly Button _allowlistButton = new() { Text = "Show Allowlist", AutoSize = true, MinimumSize = new Size(140, 0) };
    private readonly Button _operatorsButton = new() { Text = "Player Permissions", AutoSize = true, MinimumSize = new Size(140, 0) };
    private AllowlistWindow? _allowlistWindow;
    private OperatorsWindow? _operatorsWindow;

    private GroupBox BuildPlayersGroup()
    {
        var grid = Grid(3);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var allowLabel = NameLabel("Allowlist:");
        allowLabel.Anchor = AnchorStyles.Left;
        _allowlistSummary.Anchor = AnchorStyles.Left;
        grid.Controls.Add(allowLabel, 0, 0);
        grid.Controls.Add(_allowlistSummary, 1, 0);
        grid.Controls.Add(_allowlistButton, 2, 0);

        var opsLabel = NameLabel("Player Permissions:");
        opsLabel.Anchor = AnchorStyles.Left;
        _operatorsSummary.Anchor = AnchorStyles.Left;
        grid.Controls.Add(opsLabel, 0, 1);
        grid.Controls.Add(_operatorsSummary, 1, 1);
        grid.Controls.Add(_operatorsButton, 2, 1);

        var note = PlainLabel("Who may join (allowlist.json) and who may use commands (permissions.json). " +
                              "Changes are saved straight away, and a server run by BDS Manager reloads them.");
        note.ForeColor = SystemColors.GrayText;
        note.MaximumSize = new Size(680, 0);
        grid.Controls.Add(note, 0, 2);
        grid.SetColumnSpan(note, 3);

        _allowlistButton.Click += (_, _) => ToggleAllowlistWindow();
        _operatorsButton.Click += (_, _) => ToggleOperatorsWindow();
        return Group("Players", grid);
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

    private void ToggleOperatorsWindow()
    {
        if (_operatorsWindow is { IsDisposed: false, Visible: true })
        {
            _operatorsWindow.Close();
            return;
        }
        _operatorsWindow = new OperatorsWindow(this, _appIcon);
        _operatorsWindow.FormClosed += (_, _) => { _operatorsWindow = null; RefreshPlayers(); };
        _operatorsWindow.Show(this);
        RefreshPlayers();
    }

    private void RefreshPlayers()
    {
        _allowlistButton.Text = _allowlistWindow != null ? "Hide Allowlist" : "Show Allowlist";
        _allowlistButton.Enabled = _operatorsButton.Enabled = ServerDirectory != null;

        if (ServerDirectory is not { } dir)
        {
            _allowlistSummary.Text = _operatorsSummary.Text = "—";
            return;
        }

        try
        {
            var players = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile));
            var on = ((IPlayerListHost)this).AllowListEnabled();
            _allowlistSummary.Text = $"{players.Count} player(s)  ·  " +
                                     (on switch { true => "on: only these players can join", false => "off: anyone can join", _ => "setting unknown" });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _allowlistSummary.Text = $"Couldn't read {PlayerLists.AllowlistFile}";
        }

        try
        {
            var permissions = PlayerLists.ReadPermissions(Path.Combine(dir, PlayerLists.PermissionsFile));
            var ops = permissions.Count(p => p.Permission == PlayerLists.Operator);
            var known = ((IPlayerListHost)this).KnownPlayers();
            var names = permissions.Where(p => p.Permission == PlayerLists.Operator)
                .Select(p => known.GetValueOrDefault(p.Xuid)).OfType<string>().Take(3).ToList();
            _operatorsSummary.Text = ops == 0 ? "No operators" :
                $"{ops} operator(s)" + (names.Count > 0 ? ": " + string.Join(", ", names) + (ops > names.Count ? ", …" : "") : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _operatorsSummary.Text = $"Couldn't read {PlayerLists.PermissionsFile}";
        }
    }

    /// <summary>Remembers players from "Player connected: Name, xuid: 123" lines, so operators can be shown by name.</summary>
    private void RememberPlayer(string line)
    {
        if (PlayerLists.ParsePlayerLine(line) is not { } player) return;
        if (_settings.KnownPlayers.TryGetValue(player.Xuid, out var name) && name == player.Name) return;
        _settings.KnownPlayers[player.Xuid] = player.Name;
        SaveSettings();
        _operatorsWindow?.Reload();
        RefreshPlayers();
    }

    // ───────────────────────────── IPlayerListHost ─────────────────────────────

    string? IPlayerListHost.ServerDirectory => ServerDirectory;

    void IPlayerListHost.Log(string message) => Log(message);

    string IPlayerListHost.BackupDirectory(string reason) => PropertiesBackupDirectory(reason);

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
            return _server.SendCommand(command) ? "The server has reloaded it." : "The server will use it after a restart.";

        if (ServerDirectory is { } dir)
        {
            var sent = false;
            foreach (var (process, locationKnown) in _server.FindExternalServers(dir))
            {
                using var owned = process;
                if (locationKnown && ConsoleCommandSender.TrySend(process.Id, command)) sent = true;
            }
            if (sent) return $"\"{command}\" was sent to the running server.";
        }
        return "The server will use it the next time it starts.";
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
            Info($"There is no {ServerProperties.FileName} in the server folder yet.");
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
            Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
            return false;
        }
    }
}
