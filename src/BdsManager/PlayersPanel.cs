namespace BdsManager;

/// <summary>
/// The Players box on the Permissions page: everyone BDS Manager knows about (permissions.json, the allowlist, players
/// who have joined, and who is online now), with their permission level. Permissions are set from the controls under
/// the list or by right-clicking a player, and an online player can be kicked with a reason they see.
/// </summary>
internal sealed class PlayersPanel : TableLayoutPanel
{
    private static string NoXuid => T("(set when they first join)");

    private readonly IPlayerListHost _host;
    private readonly OreListView _list = PlayerListWindow.NewList((T("Player"), 150), ("XUID", 150), (T("Permission"), 120), (T("Allowlist"), 70), (T("Status"), 70));
    private readonly OreComboBox _player = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 250 };
    private readonly OreComboBox _level = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly OreButton _set = new() { Text = T("Add / Change"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _remove = new() { Text = T("Remove Permission"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _kick = new() { Text = T("Kick…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(820, 0), Margin = new Padding(3, 6, 3, 0) };
    private readonly ToolTip _tips = Ore.NewToolTip();

    private readonly ContextMenuStrip _menu = new();

    /// <summary>The menu for a right-click on a player.</summary>
    internal ToolStrip Menu => _menu;
    private readonly ToolStripMenuItem _menuRemove = new(T("Remove Permission (use default)"));
    private readonly ToolStripMenuItem _menuKick = new(T("Kick…"));
    private readonly Dictionary<string, ToolStripMenuItem> _menuLevels = new();

    /// <summary>One line of the list. Xuid is null for an allowlist player who hasn't joined yet.</summary>
    private sealed record PlayerRow(string? Xuid, string Name, string? Permission, bool Allowlisted, bool Online)
    {
        public bool NameKnown => Xuid == null || Name != Xuid;
        public string Label => NameKnown ? Name : T($"XUID {Xuid}");
    }

    private sealed record KnownPlayer(string Xuid, string Name)
    {
        public override string ToString() => $"{Name}  ({Xuid})";
    }

    public PlayersPanel(IPlayerListHost host)
    {
        _host = host;
        ColumnCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Controls.Add(new OreFrame(_list) { Dock = DockStyle.None, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Height = 300 });

        foreach (var level in PlayerLists.PermissionLevels) _level.Items.Add(Capitalize(level));
        _level.SelectedIndex = LevelIndex(PlayerLists.Member);
        var playerLabel = new Label { Text = T("Player:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 3, 6, 3) };
        var levelLabel = new Label { Text = T("Permission:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(12, 3, 6, 3) };
        Controls.Add(PlayerListWindow.Line(playerLabel, _player, levelLabel, _level, _set));
        Controls.Add(PlayerListWindow.Line(_remove, _kick));
        Controls.Add(_status);

        _tips.SetToolTip(_player, T("Pick a known player, or type an XUID."));
        _tips.SetToolTip(_level,
            T("Operator: can use commands such as /gamemode, /give and /kick.\n" +
              "Member: a normal player who can build and play.\n" +
              "Visitor: can look around but can't build or interact.\n" +
              "Players not in permissions.json get default-player-permission-level from server.properties."));
        _tips.SetToolTip(_kick, T("Removes the selected online player from the server, with a reason they see. They can rejoin."));

        foreach (var level in PlayerLists.PermissionLevels.Reverse())
        {
            var item = new ToolStripMenuItem(Capitalize(level));
            var chosen = level;
            item.Click += (_, _) => { if (Selected is { Xuid: { } xuid } row) SetPermission(xuid, row.Label, chosen); };
            _menuLevels[level] = item;
            _menu.Items.Add(item);
        }
        _menu.Items.Add(_menuRemove);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_menuKick);
        _menuRemove.Click += (_, _) => RemoveSelected();
        _menuKick.Click += (_, _) => KickSelected();

        _set.Click += (_, _) => SetFromControls();
        _remove.Click += (_, _) => RemoveSelected();
        _kick.Click += (_, _) => KickSelected();
        _list.SelectedIndexChanged += (_, _) => FillFromSelection();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _list.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            if (_list.HitTest(e.Location).Item is not { } hit) return;
            hit.Selected = true;
            ShowMenu(e.Location);
        };
        _list.KeyUp += (_, e) =>
        {
            if ((e.KeyCode == Keys.Apps || e is { KeyCode: Keys.F10, Shift: true }) && _list.SelectedItems.Count > 0)
                ShowMenu(_list.SelectedItems[0].Bounds.Location + new Size(20, 10));
        };
        _player.TextChanged += (_, _) => UpdateButtons();
        _player.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || _player.DroppedDown) return;
            e.SuppressKeyPress = true;
            if (_set.Enabled) SetFromControls();
        };
    }

    private static string Capitalize(string level) => Lang.Value(level);

    private string? PathOf(string file) => _host.ServerDirectory is { } dir ? Path.Combine(dir, file) : null;

    private PlayerRow? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as PlayerRow : null;

    // ───────────────────────────── List ─────────────────────────────

    /// <summary>Re-reads permissions.json, the allowlist and who is online.</summary>
    public void Reload()
    {
        var known = _host.KnownPlayers();
        var online = _host.OnlinePlayers();

        if (!_player.DroppedDown)
        {
            var typed = _player.Text;
            _player.BeginUpdate();
            _player.Items.Clear();
            foreach (var (xuid, name) in known.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase))
                _player.Items.Add(new KnownPlayer(xuid, name));
            _player.EndUpdate();
            _player.Text = typed;
        }

        var keep = Selected is { } current ? current.Xuid ?? current.Name : null;
        _list.BeginUpdate();
        _list.Items.Clear();
        var problems = new List<string>();
        var operators = 0;
        if (_host.ServerDirectory != null)
        {
            var permissions = new List<PermissionEntry>();
            var allowlist = new List<AllowlistEntry>();
            try { permissions = PlayerLists.ReadPermissions(PathOf(PlayerLists.PermissionsFile)!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add(T($"Couldn't read {PlayerLists.PermissionsFile}: {ex.Message}"));
            }
            try { allowlist = PlayerLists.ReadAllowlist(PathOf(PlayerLists.AllowlistFile)!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add(T($"Couldn't read {PlayerLists.AllowlistFile}: {ex.Message}"));
            }
            var defaultLevel = DefaultPermission();

            var rows = new Dictionary<string, PlayerRow>(StringComparer.Ordinal); // XUID → row
            PlayerRow Row(string xuid) => rows.TryGetValue(xuid, out var row) ? row
                : rows[xuid] = new PlayerRow(xuid, online.GetValueOrDefault(xuid) ?? known.GetValueOrDefault(xuid) ?? xuid, null, false, false);
            foreach (var p in permissions) rows[p.Xuid] = Row(p.Xuid) with { Permission = p.Permission };
            foreach (var xuid in known.Keys) Row(xuid);
            foreach (var xuid in online.Keys) rows[xuid] = Row(xuid) with { Online = true };

            var waiting = new List<PlayerRow>(); // on the allowlist, not joined yet
            foreach (var a in allowlist)
            {
                var match = a.Xuid is { } x && rows.ContainsKey(x) ? x
                    : rows.Values.FirstOrDefault(r => r.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))?.Xuid;
                if (match != null) rows[match] = rows[match] with { Allowlisted = true };
                else if (a.Xuid is { } xuid) rows[xuid] = Row(xuid) with { Name = a.Name, Allowlisted = true };
                else waiting.Add(new PlayerRow(null, a.Name, null, true, false));
            }

            var ordered = rows.Values.Concat(waiting)
                .OrderByDescending(r => r.Online)
                .ThenBy(r => r.Permission is { } p ? Array.IndexOf(["operator", "member", "visitor"], p) : 3)
                .ThenBy(r => r.NameKnown ? 0 : 1)
                .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var r in ordered)
            {
                var item = new ListViewItem([
                    r.NameKnown ? r.Name : T("(unknown player)"),
                    r.Xuid ?? NoXuid,
                    r.Permission is { } p ? Capitalize(p) : T($"Default ({Capitalize(defaultLevel)})"),
                    r.Allowlisted ? T("Yes") : T("No"),
                    r.Online ? T("Online") : "",
                ]) { Tag = r };
                if (r.Online) item.Font = new Font(_list.Font, FontStyle.Bold);
                _list.Items.Add(item);
                if ((r.Xuid ?? r.Name) == keep) item.Selected = true;
            }
            operators = rows.Values.Count(r => r.Permission == PlayerLists.Operator);
        }
        _list.FitColumns();
        _list.EndUpdate();

        if (_host.ServerDirectory == null) ShowStatus(T("Choose a server folder first."));
        else if (problems.Count > 0) ShowStatus(string.Join("\n", problems), error: true);
        else if (_list.Items.Count == 0) ShowStatus(T("No players yet. Players appear here once they join, or when you add them to the allowlist."));
        else
            ShowStatus(T($"{operators} operator(s) · {_list.Items.Count} player(s) · {online.Count} online. Right-click a player for more."));
        UpdateButtons();
    }

    /// <summary>default-player-permission-level from server.properties ("member" if it isn't set).</summary>
    private string DefaultPermission()
    {
        try
        {
            if (PathOf(ServerProperties.FileName) is { } path && File.Exists(path) &&
                ServerProperties.Read(path).TryGetValue(NewWorldDialog.DefaultPermission, out var value) && value.Length > 0)
                return value.Trim().ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return PlayerLists.Member;
    }

    private void ShowStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.ForeColor = error ? Ore.Red : Ore.Text;
    }

    private void UpdateButtons()
    {
        var ready = _host.ServerDirectory != null;
        var row = Selected;
        _set.Enabled = ready && _player.Text.Trim().Length > 0;
        _remove.Enabled = ready && row?.Permission != null;
        _kick.Enabled = row is { Online: true } && _host.CanKick;
    }

    private void FillFromSelection()
    {
        if (Selected is { Xuid: { } xuid } row)
        {
            var known = _player.Items.Cast<KnownPlayer>().FirstOrDefault(p => p.Xuid == xuid);
            if (known != null) _player.SelectedItem = known;
            else _player.Text = xuid;
            if (row.Permission is { } level) _level.SelectedIndex = LevelIndex(level);
        }
        UpdateButtons();
    }

    private void ShowMenu(Point at)
    {
        if (Selected is not { } row) return;
        var canSet = _host.ServerDirectory != null && row.Xuid != null;
        foreach (var (level, item) in _menuLevels)
        {
            item.Enabled = canSet;
            item.Checked = row.Permission == level;
        }
        _menuRemove.Enabled = canSet && row.Permission != null;
        _menuKick.Enabled = row.Online && _host.CanKick;
        _menuKick.Text = row.Online ? T($"Kick {row.Name}…") : T("Kick… (only online players)");
        _menu.Show(_list, at);
    }

    // ───────────────────────────── Permissions ─────────────────────────────

    /// <summary>Works out the XUID from the player box: a known player, a typed XUID, or a known gamertag.</summary>
    private (string Xuid, string Label)? ResolvePlayer()
    {
        if (_player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString()) return (chosen.Xuid, chosen.Name);
        var text = _player.Text.Trim();
        var known = _host.KnownPlayers();
        if (PlayerLists.IsXuid(text)) return (text, known.GetValueOrDefault(text) ?? T($"XUID {text}"));
        var byName = known.FirstOrDefault(p => p.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (byName.Key != null) return (byName.Key, byName.Value);
        ShowStatus(T($"BDS Manager doesn't know {text}'s XUID yet. Ask them to join once while BDS Manager runs the server " +
                     $"(or add them to the allowlist and let them join), or type their XUID."), error: true);
        return null;
    }

    private void SetFromControls()
    {
        if (ResolvePlayer() is not { } player) return;
        SetPermission(player.Xuid, player.Label, PlayerLists.PermissionLevels[_level.SelectedIndex]);
    }

    private static int LevelIndex(string level) => Math.Max(0, PlayerLists.PermissionLevels.ToList().IndexOf(level));

    private void SetPermission(string xuid, string label, string level) =>
        Change(entries =>
        {
            var i = entries.FindIndex(e => e.Xuid == xuid);
            if (i >= 0 && entries[i].Permission == level)
            {
                ShowStatus(T($"{label} already has this permission: {Capitalize(level)}."));
                return null;
            }
            if (i >= 0) entries[i] = entries[i] with { Permission = level };
            else entries.Add(new PermissionEntry(xuid, level));
            return T($"Permission of {label}: {Capitalize(level)}.");
        });

    private void RemoveSelected()
    {
        if (Selected is not { Xuid: { } xuid, Permission: not null } row) return;
        if (!Prompt.YesNo(FindForm(), T($"Remove {row.Label} from permissions.json?\n\nThey'll get the default permission level from server.properties."),
                yesIsDefault: false))
            return;
        Change(entries => entries.RemoveAll(e => e.Xuid == xuid) > 0 ? T($"Removed {row.Label} from permissions.json.") : null);
    }

    private void Change(Func<List<PermissionEntry>, string?> change)
    {
        if (PathOf(PlayerLists.PermissionsFile) is not { } path) return;
        try
        {
            var entries = PlayerLists.ReadPermissions(path);
            if (change(entries) is not { } done) return;
            PlayerLists.WritePermissions(path, entries, _host.BackupDirectory("permissions"));
            var reload = _host.ReloadServerList("permission reload");
            _host.Log($"{done} {reload}");
            _host.PlayerListsChanged(); // reloads this list too
            ShowStatus($"{done} {reload}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"Couldn't update {PlayerLists.PermissionsFile}: {ex.Message}"), error: true);
        }
    }

    // ───────────────────────────── Kick ─────────────────────────────

    private void KickSelected()
    {
        if (Selected is not { Online: true } row || !_host.CanKick) return;
        if (KickDialog.Ask(FindForm(), row.Name) is not { } reason) return;
        if (_host.Kick(row.Name, reason) is { } problem) ShowStatus(problem, error: true);
        else ShowStatus(T($"Kicked {row.Name}") + (reason.Length > 0 ? $": {reason}" : ".") + T(" Their status updates once the server reports they left."));
    }
}

/// <summary>Asks for the reason a kicked player sees. Returns null if cancelled; an empty reason is allowed.</summary>
internal sealed class KickDialog : OreForm
{
    private readonly OreTextBox _reason = new() { Width = 360, MaxLength = 200 };

    private KickDialog(string player, Icon? icon)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T($"{Prompt.Caption}: Kick Player");
        if (icon != null) Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var kick = new OreButton { Text = T("Kick"), AutoSize = true, MinimumSize = new Size(100, 0), DialogResult = DialogResult.OK, Kind = ButtonKind.Destructive };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, MinimumSize = new Size(100, 0), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(kick);

        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Padding = new Padding(12), Dock = DockStyle.Fill };
        grid.Controls.Add(new Label { Text = T($"Kick \"{player}\"?"), AutoSize = true, Font = Ore.Heading, UseMnemonic = false, Margin = new Padding(3, 0, 3, 8) });
        grid.Controls.Add(new Label { Text = T("Reason (shown to the player, optional):"), AutoSize = true });
        grid.Controls.Add(_reason);
        grid.Controls.Add(buttons);
        Controls.Add(grid);
        AcceptButton = kick;
        CancelButton = cancel;
        ResumeLayout(performLayout: true);
    }

    public static string? Ask(IWin32Window? owner, string player)
    {
        using var dialog = new KickDialog(player, (owner as Form)?.Icon);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._reason.Text.Trim() : null;
    }
}
