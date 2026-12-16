namespace BdsManager;

/// <summary>
/// The Players box on the Permissions page: everyone BDS Manager knows about (permissions.json, the allowlist, players
/// who have joined, and who is online now), with their permission level. Permissions are set from the controls under
/// the list or by right-clicking a player, and an online player can be kicked with a reason they see.
/// With several players selected, the player box says so and a permission is set for all of them.
/// Nothing is saved until Apply Changes is clicked.
/// </summary>
internal sealed class PlayersPanel : TableLayoutPanel
{
    private static string NoXuid => T("(set when they first join)");

    private readonly IPlayerListHost _host;
    private readonly OreListView _list = PlayerListWindow.NewList((T("Player"), 150), (T("Status"), 70), ("XUID", 150), (T("Permission"), 120), (T("Allowlist"), 70));
    private readonly OreComboBox _player = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 250 };
    private readonly OreComboBox _level = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly OreButton _set = new() { Text = T("Modify"), AutoSize = true };
    private readonly OreButton _apply = new() { Text = T("Apply Changes"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _discard = new() { Text = T("Discard"), AutoSize = true };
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
        /// <summary>What changes are kept under: the XUID, or "@gamertag" for someone who hasn't joined yet.</summary>
        public string Id => Xuid ?? Waiting(Name);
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
        Controls.Add(PlayerListWindow.Line(_remove, _discard, _apply, _kick));
        Controls.Add(_status);

        _tips.SetToolTip(_player, T("Pick a known player, or type a gamertag or an XUID."));
        _tips.SetToolTip(_level,
            T("Operator: can use commands such as /gamemode, /give and /kick.\n" +
              "Member: a normal player who can build and play.\n" +
              "Visitor: can look around but can't build or interact.\n" +
              "Players not in permissions.json get default-player-permission-level from server.properties."));
        _tips.SetToolTip(_set, T("Marks the new permission in the list. Apply Changes saves it."));
        _tips.SetToolTip(_apply, T("Saves all marked changes to permissions.json. A running server uses them at once."));
        _tips.SetToolTip(_discard, T("Forgets the marked changes. Nothing is saved."));
        _tips.SetToolTip(_kick, T("Removes the selected online player from the server, with a reason they see. They can rejoin."));

        foreach (var level in PlayerLists.PermissionLevels.Reverse())
        {
            var item = new ToolStripMenuItem(Capitalize(level));
            var chosen = level;
            item.Click += (_, _) => { SetPermissionOfSelected(chosen); };
            _menuLevels[level] = item;
            _menu.Items.Add(item);
        }
        _menu.Items.Add(_menuRemove);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_menuKick);
        _menuRemove.Click += (_, _) => RemoveSelected();
        _menuKick.Click += (_, _) => KickSelected();

        _set.Click += (_, _) => SetFromControls();
        _apply.Click += (_, _) => ApplyChanges();
        _discard.Click += (_, _) => DiscardChanges();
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
        _player.TextChanged += (_, _) =>
        {
            // Another player typed or picked: the box is about that one, no longer about the players selected in the list.
            if (!_filling && SelectedRows.Count > 1 && _player.Text != _multipleText)
            {
                _filling = true;
                _list.SelectedItems.Clear();
                _filling = false;
            }
            UpdateButtons();
        };
        _player.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || _player.DroppedDown) return;
            e.SuppressKeyPress = true;
            if (_set.Enabled) SetFromControls();
        };
    }

    /// <summary>The line under the buttons wraps at the width there is, so a long one is never cut off.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        var width = Math.Min(LogicalToDeviceUnits(820), ClientSize.Width - _status.Margin.Horizontal);
        if (width > 0 && _status.MaximumSize.Width != width) _status.MaximumSize = new Size(width, 0);
    }

    private static string Capitalize(string level) => Lang.Value(level);

    private string? PathOf(string file) => _host.ServerDirectory is { } dir ? Path.Combine(dir, file) : null;

    private List<PlayerRow> SelectedRows => [.. _list.SelectedItems.Cast<ListViewItem>().Select(i => (PlayerRow)i.Tag!)];

    /// <summary>The selected player when exactly one is selected.</summary>
    private PlayerRow? Selected => SelectedRows is [var only] ? only : null;

    private bool _filling;           // the list or the player box is being filled by the program
    private string? _multipleText;   // what the player box says while several players are selected

    // ───────────────────────────── List ─────────────────────────────

    /// <summary>Re-reads permissions.json, the allowlist and who is online.</summary>
    public void Reload()
    {
        if (_pendingFolder != _host.ServerDirectory)
        {
            _pending.Clear(); // they were for another server
            _saved.Clear();
            _pendingFolder = _host.ServerDirectory;
        }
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

        // Someone who was waiting and has joined meanwhile is known by XUID from now on.
        foreach (var (id, level) in _pending.Where(p => IsWaiting(p.Key)).ToList())
        {
            if (known.FirstOrDefault(p => p.Value.Equals(NameOf(id), StringComparison.OrdinalIgnoreCase)).Key is not { } xuid) continue;
            _pending.Remove(id);
            _pending[xuid] = level;
        }

        var keep = SelectedRows.Select(r => r.Xuid ?? r.Name).ToHashSet();
        _filling = true; // selecting the same players again leaves the permission chosen below the list alone
        _list.BeginUpdate();
        _list.Items.Clear();
        var problems = new List<string>();
        var operators = 0;
        if (_host.ServerDirectory != null)
        {
            var permissions = new List<PermissionEntry>();
            var allowlist = new List<AllowlistEntry>();
            try
            {
                permissions = PlayerLists.ReadPermissions(PathOf(PlayerLists.PermissionsFile)!);
                _saved = permissions.GroupBy(p => p.Xuid).ToDictionary(g => g.Key, g => g.Last().Permission, StringComparer.OrdinalIgnoreCase);
                foreach (var (name, level) in _host.WaitingPermissions()) _saved[Waiting(name)] = level;
                foreach (var (xuid, level) in _pending.ToList())
                    if (_saved.GetValueOrDefault(xuid) == level) _pending.Remove(xuid); // changed elsewhere meanwhile
            }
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
            var here = _host.JoinedThisWorld();
            foreach (var xuid in known.Keys.Where(k => here?.Contains(k) != false).Concat(_pending.Keys.Where(k => !IsWaiting(k)))) Row(xuid);
            foreach (var xuid in online.Keys) rows[xuid] = Row(xuid) with { Online = true };

            var waiting = new Dictionary<string, PlayerRow>(StringComparer.OrdinalIgnoreCase); // not joined yet, by gamertag
            foreach (var a in allowlist)
            {
                var match = a.Xuid is { } x && rows.ContainsKey(x) ? x
                    : rows.Values.FirstOrDefault(r => r.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))?.Xuid
                        // Someone known who isn't listed yet: they joined another world.
                        ?? (a.Xuid == null ? known.FirstOrDefault(k => k.Value.Equals(a.Name, StringComparison.OrdinalIgnoreCase)).Key : null);
                if (match != null) rows[match] = Row(match) with { Allowlisted = true };
                else if (a.Xuid is { } xuid) rows[xuid] = Row(xuid) with { Name = a.Name, Allowlisted = true };
                else waiting[a.Name] = new PlayerRow(null, a.Name, _saved.GetValueOrDefault(Waiting(a.Name)), true, false);
            }
            // A permission can wait for someone who isn't on the allowlist too.
            foreach (var name in _saved.Keys.Concat(_pending.Keys).Where(IsWaiting).Select(NameOf))
                if (!waiting.ContainsKey(name) && !rows.Values.Any(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    waiting[name] = new PlayerRow(null, name, _saved.GetValueOrDefault(Waiting(name)), false, false);

            var ordered = rows.Values.Concat(waiting.Values)
                .OrderByDescending(r => r.Online)
                .ThenBy(r => r.Permission is { } p ? Array.IndexOf(["operator", "member", "visitor"], p) : 3)
                .ThenBy(r => r.NameKnown ? 0 : 1)
                .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var r in ordered)
            {
                var changed = _pending.ContainsKey(r.Id);
                var item = new ListViewItem([
                    r.NameKnown ? r.Name : T("(unknown player)"),
                    r.Online ? T("Online") : _host.OnlineKnown ? T("Offline") : T("Unknown"),
                    r.Xuid ?? NoXuid,
                    LevelText(r.Id, defaultLevel),
                    r.Allowlisted ? T("Yes") : T("No"),
                ]) { Tag = r };
                if (r.Online) item.Font = new Font(_list.Font, FontStyle.Bold);
                if (changed) item.ForeColor = Ore.Orange;
                item.UseItemStyleForSubItems = false; // the status has its own colour
                foreach (ListViewItem.ListViewSubItem cell in item.SubItems) cell.ForeColor = item.ForeColor;
                item.SubItems[1].ForeColor = r.Online ? Ore.Green : Ore.Faint;
                _list.Items.Add(item);
                if (keep.Contains(r.Xuid ?? r.Name)) item.Selected = true;
            }
            operators = rows.Values.Count(r => r.Permission == PlayerLists.Operator);
        }
        _list.FitColumns();
        _list.EndUpdate();
        _filling = false;
        if (_multipleText != null || SelectedRows.Count > 1) FillPlayerBox();

        if (_host.ServerDirectory == null) ShowStatus(T("Choose a server folder first."));
        else if (problems.Count > 0) ShowStatus(string.Join("\n", problems), error: true);
        else if (HasChanges)
        {
            ShowStatus(T($"{_pending.Count} change(s) not saved yet. Click Apply Changes to save."));
            _status.ForeColor = Ore.Orange;
        }
        else if (_list.Items.Count == 0) ShowStatus(T("No players yet. Players appear here once they join, or when you add them to the allowlist."));
        else
            ShowStatus(T($"{operators} operator(s) · {_list.Items.Count} player(s) · {online.Count} online. Right-click a player for more.") + T(" Ctrl+click or Shift+click to select several."));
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
        var rows = SelectedRows;
        _set.Enabled = ready && (rows.Count > 1 || _player.Text.Trim().Length > 0);
        _remove.Enabled = ready && rows.Any(r => LevelOf(r.Id) != null);
        _apply.Enabled = _discard.Enabled = ready && HasChanges;
        _kick.Enabled = Selected is { Online: true } && _host.CanKick;
    }

    private void FillFromSelection()
    {
        if (_filling) return;
        FillPlayerBox();
        // The level they have now, if it is the same for everyone selected.
        if (SelectedRows.Select(r => LevelOf(r.Id)).Distinct().ToList() is [{ } level]) _level.SelectedIndex = LevelIndex(level);
        UpdateButtons();
    }

    /// <summary>Puts the selected player in the box under the list, or "Multiple Selected".</summary>
    private void FillPlayerBox()
    {
        _filling = true;
        if (SelectedRows.Count > 1)
        {
            _multipleText = T("Multiple Selected");
            _player.SelectedIndex = -1;
            _player.Text = _multipleText;
        }
        else if (Selected is { Xuid: null } waiting)
        {
            // Never joined, so no XUID yet: the permission is kept under their gamertag until they do.
            _multipleText = null;
            _player.SelectedIndex = -1;
            _player.Text = waiting.Name;
        }
        else if (Selected is { Xuid: { } xuid })
        {
            _multipleText = null;
            var known = _player.Items.Cast<KnownPlayer>().FirstOrDefault(p => p.Xuid == xuid);
            if (known != null) _player.SelectedItem = known;
            else _player.Text = xuid;
        }
        else if (_multipleText != null)
        {
            if (_player.Text == _multipleText) _player.Text = "";
            _multipleText = null;
        }
        _filling = false;
    }

    private void ShowMenu(Point at)
    {
        var rows = SelectedRows;
        if (rows.Count == 0) return;
        var canSet = _host.ServerDirectory != null;
        foreach (var (level, item) in _menuLevels)
        {
            item.Enabled = canSet;
            item.Checked = rows.All(r => LevelOf(r.Id) == level);
        }
        _menuRemove.Enabled = canSet && rows.Any(r => LevelOf(r.Id) != null);
        _menuKick.Enabled = Selected is { Online: true } && _host.CanKick;
        _menuKick.Text = Selected is not { } row ? T("Kick… (one player at a time)") : row.Online ? T($"Kick {row.Name}…") : T("Kick… (only online players)");
        _menu.Show(_list, at);
    }

    // ───────────────────────────── Permissions ─────────────────────────────
    // Modify, Remove Permission and the right-click menu only mark a change; Apply Changes saves all of them together.

    // Players are known by XUID here too, or by "@gamertag" while they haven't joined yet: their permission waits for that.

    private readonly Dictionary<string, string?> _pending = new(StringComparer.OrdinalIgnoreCase); // player → new level, null to remove it
    private string? _pendingFolder;                           // the server folder they are for
    private Dictionary<string, string> _saved = new(StringComparer.OrdinalIgnoreCase); // what permissions.json says now, and who is waited for

    private static string Waiting(string gamertag) => "@" + gamertag;
    private static bool IsWaiting(string id) => id.StartsWith('@');
    private static string NameOf(string id) => id[1..];

    /// <summary>The permission a player has once the changes are applied; null for the default.</summary>
    private string? LevelOf(string id) => _pending.TryGetValue(id, out var level) ? level : _saved.GetValueOrDefault(id);

    private string LabelOf(string id) =>
        _list.Items.Cast<ListViewItem>().Select(i => (PlayerRow)i.Tag!).FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Label
        ?? (IsWaiting(id) ? NameOf(id) : T($"XUID {id}"));

    /// <summary>"Visitor", "Member → Visitor", or with "(when they join)" for someone who hasn't joined yet.</summary>
    private string LevelText(string id, string byDefault)
    {
        var saved = _saved.GetValueOrDefault(id);
        var text = _pending.TryGetValue(id, out var level) ? Change(saved, level, byDefault) : Level(saved, byDefault);
        return IsWaiting(id) && LevelOf(id) != null ? T($"{text} (when they join)") : text;
    }

    /// <summary>Works out who is in the player box: a known player, a typed XUID, or a gamertag (which may not have joined yet).</summary>
    private (string Id, string Label)? ResolvePlayer()
    {
        if (_player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString()) return (chosen.Xuid, chosen.Name);
        var text = _player.Text.Trim();
        var known = _host.KnownPlayers();
        if (PlayerLists.IsXuid(text)) return (text, known.GetValueOrDefault(text) ?? T($"XUID {text}"));
        var byName = known.FirstOrDefault(p => p.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (byName.Key != null) return (byName.Key, byName.Value);
        // Brackets: a half-edited "Name  (XUID)" from the list.
        var problem = PlayerLists.ValidateGamertag(text, []) ?? (text.IndexOfAny(['(', ')', '@']) >= 0 ? T("Pick a known player, or type a gamertag or an XUID.") : null);
        if (problem == null) return (Waiting(text), text);
        ShowStatus(problem, error: true);
        return null;
    }

    private void SetFromControls()
    {
        var level = PlayerLists.PermissionLevels[_level.SelectedIndex];
        if (SelectedRows.Count > 1) SetPermissionOfSelected(level);
        else if (ResolvePlayer() is { } player) Mark([player.Id], [player.Label], level);
    }

    private static int LevelIndex(string level) => Math.Max(0, PlayerLists.PermissionLevels.ToList().IndexOf(level));

    /// <summary>For everyone selected in the list.</summary>
    private void SetPermissionOfSelected(string level)
    {
        var rows = SelectedRows;
        if (rows.Count > 0) Mark([.. rows.Select(r => r.Id)], [.. rows.Select(r => r.Label)], level);
    }

    private void RemoveSelected()
    {
        var rows = SelectedRows.Where(r => LevelOf(r.Id) != null).ToList();
        if (rows.Count > 0) Mark([.. rows.Select(r => r.Id)], [.. rows.Select(r => r.Label)], null);
    }

    /// <summary>Marks a new level (null: the default) for these players, to be saved by Apply Changes.</summary>
    private void Mark(IReadOnlyList<string> ids, IReadOnlyList<string> labels, string? level)
    {
        var changing = ids.Where(x => LevelOf(x) != level).ToList();
        if (changing.Count == 0)
        {
            if (level != null)
                ShowStatus(labels is [var label]
                    ? T($"{label} already has this permission: {Capitalize(level)}.")
                    : T($"They all have this permission already: {Capitalize(level)}."));
            return;
        }
        foreach (var id in changing)
        {
            if (_saved.GetValueOrDefault(id) == level) _pending.Remove(id); // back to what it was
            else _pending[id] = level;
        }
        Reload();
        _list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((PlayerRow)i.Tag!).Id.Equals(changing[0], StringComparison.OrdinalIgnoreCase))?.EnsureVisible();
    }

    private void DiscardChanges()
    {
        _pending.Clear();
        Reload();
    }

    /// <summary>Saves the marked changes in one go. False, with the reason under the list, if that didn't work; they stay marked then.</summary>
    private bool ApplyChanges()
    {
        if (_pending.Count == 0) return true;
        if (PathOf(PlayerLists.PermissionsFile) is not { } path) return false;
        try
        {
            string Done(bool notJoined) => string.Join(" ", _pending.Where(p => IsWaiting(p.Key) == notJoined).GroupBy(p => p.Value ?? "").Select(g =>
            {
                var names = PlayerLists.NameList([.. g.Select(p => LabelOf(p.Key))]);
                return (g.Key.Length > 0, notJoined) switch
                {
                    (true, false) => T($"Permission of {names}: {Capitalize(g.Key)}."),
                    (false, false) => T($"Removed {names} from permissions.json."),
                    (true, true) => T($"When they first join: {names} → {Capitalize(g.Key)}."),
                    (false, true) => T($"When they first join, {names} will get the default permission."),
                };
            }));
            var (done, doneLater) = (Done(false), Done(true));
            var now = _pending.Where(p => !IsWaiting(p.Key)).ToDictionary(p => p.Key, p => p.Value);
            var later = _pending.Where(p => IsWaiting(p.Key)).ToDictionary(p => NameOf(p.Key), p => p.Value);
            if (now.Count > 0)
            {
                var entries = PlayerLists.ReadPermissions(path);
                if (PlayerLists.ChangePermissions(entries, now)) // false: somebody else made the same changes
                {
                    PlayerLists.WritePermissions(path, entries, _host.BackupDirectory("permissions"));
                    done += " " + _host.ReloadServerList("permission reload");
                }
            }
            if (later.Count > 0) _host.ChangeWaitingPermissions(later);
            done = $"{done} {doneLater}".Trim();
            _pending.Clear();
            _host.Log(done);
            _host.PlayerListsChanged(); // reloads this list too
            ShowStatus(done);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"Couldn't update {PlayerLists.PermissionsFile}: {ex.Message}"), error: true);
            return false;
        }
    }

    public bool HasChanges => _pending.Count > 0;

    /// <summary>Asks what to do with changes that aren't applied yet. False: stay on the page, with the changes still marked.</summary>
    public bool ConfirmLeave()
    {
        if (!HasChanges) return true;
        var lines = _pending.Select(p => $"{LabelOf(p.Key)}:  {LevelText(p.Key, DefaultPermission())}").ToList();
        switch (Prompt.ApplyChanges(FindForm(), T("Apply your permission changes?"), lines))
        {
            case true: return ApplyChanges();
            case null: return false;
        }
        DiscardChanges();
        return true;
    }

    private static string Level(string? level, string byDefault) => level != null ? Capitalize(level) : T($"Default ({Capitalize(byDefault)})");

    /// <summary>"Member → Operator".</summary>
    private static string Change(string? from, string? to, string byDefault) => $"{Level(from, byDefault)} → {Level(to, byDefault)}";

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
