namespace BdsManager;

/// <summary>
/// The Players box on the Permissions page: everyone BDS Manager knows about (permissions.json, the allowlist, players
/// who have joined, and who is online now), with their permission level. Permissions are set from the controls under
/// the list or by right-clicking a player, and an online player can be kicked with a reason they see.
/// With several players selected, the player box says so and a permission is set for all of them.
/// Nothing is saved until Apply Changes is clicked.
/// </summary>
internal sealed partial class PlayersPanel : TableLayoutPanel
{
    private static string NoXuid => T("(set when they first join)");

    private readonly IPlayerListHost _host;
    private readonly OreListView _list = NewList((T("Player"), 150), (T("Status"), 70), ("XUID", 150), (T("Permission"), 120), (T("Allowlist"), 70), (T("Last online"), 120), (T("Total time"), 90));
    private readonly OreComboBox _player;
    private readonly OreComboBox _level = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly OreButton _set = new() { Text = T("Modify"), AutoSize = true };
    private readonly OreButton _add = new() { Text = T("Add Player"), AutoSize = true };
    private readonly OreButton _allow = new() { Text = T("Add to Allowlist"), OtherTexts = [T("Remove from Allowlist")], AutoSize = true };
    private readonly OreButton _apply = new() { Text = T("Apply Changes"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _discard = new() { Text = T("Discard Changes"), AutoSize = true, Kind = ButtonKind.Caution };
    private readonly OreButton _remove = new() { Text = T("Set Default Permission"), AutoSize = true };
    private readonly OreButton _delete = new() { Text = T("Remove Player"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _kick = new() { Text = T("Kick…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(820, 0), Margin = new Padding(3, 6, 3, 0) };
    private readonly ToolTip _tips = Ore.NewToolTip();

    private readonly ContextMenuStrip _menu = new();

    /// <summary>The menu for a right-click on a player.</summary>
    internal ToolStrip Menu => _menu;
    private readonly ToolStripMenuItem _menuRemove = new(T("Set Default Permission"));
    private readonly ToolStripMenuItem _menuAllow = new(T("Add to Allowlist"));
    private readonly ToolStripMenuItem _menuLimit = new(T("Ignores player limit"));
    private readonly ToolStripMenuItem _menuDelete = new(T("Remove Player"));
    private readonly ToolStripMenuItem _menuKick = new(T("Kick…"));
    private readonly ToolStripMenuItem _menuHistory = new(T("Player History"));
    private readonly Dictionary<string, ToolStripMenuItem> _menuLevels = new();

    /// <summary>One line of the list. Xuid is null for an allowlist player who hasn't joined yet.</summary>
    private sealed record PlayerRow(string? Xuid, string Name, string? Permission, AllowlistEntry? Allow, bool Online)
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

    private readonly OreFrame _listFrame;

    /// <summary>The list was filled again.</summary>
    internal event Action? Listed;

    /// <summary>How many players the list has.</summary>
    internal int ListedCount => _list.Items.Count;

    /// <summary>How high the list is. It is never lower than at the start.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int ListHeight
    {
        get => _listFrame.Height;
        set
        {
            var height = Math.Max(LogicalToDeviceUnits(246), value);
            if (_listFrame.Height != height) _listFrame.Height = height;
        }
    }

    /// <summary>Makes the list as high as it takes to show this many players without a scroll bar.</summary>
    internal void FitList(int rows)
    {
        var (heading, row) = _list.Items.Count > 0 ? (_list.Items[0].Bounds.Top, _list.Items[0].Bounds.Height) : (LogicalToDeviceUnits(26), LogicalToDeviceUnits(27));
        var height = heading + rows * row + LogicalToDeviceUnits(8);
        if (_listFrame.Height != height) _listFrame.Height = height;
        _list.FitColumns();
    }

    /// <param name="forWizard">
    /// The box of the new instance wizard's import window: the permission and Modify at the left, then Remove Player and
    /// Apply Changes, with the window's own buttons after them. Players come from the file the window asks for, so there
    /// is no box to add one and no Import… or Export…, and closing the window discards.
    /// </param>
    public PlayersPanel(IPlayerListHost host, bool forWizard = false)
    {
        _host = host;
        _forWizard = forWizard;
        _player = new OreComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 250, Complete = typed => PlayerLists.Suggest(typed, NamesToSuggest()) };
        ColumnCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Controls.Add(_listFrame = new OreFrame(_list) { Dock = DockStyle.None, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Height = 246 });

        foreach (var level in PlayerLists.PermissionLevels) _level.Items.Add(Capitalize(level));
        _level.SelectedIndex = LevelIndex(PlayerLists.Member);
        var playerLabel = new Label { Text = T("Player:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 3, 6, 3) };
        var levelLabel = new Label { Text = T("Permission:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(12, 3, 6, 3) };
        if (forWizard)
        {
            // A server that is still to be created: nobody has been online, so those two columns would stay empty.
            _list.Columns.RemoveAt(_list.Columns.Count - 1);
            _list.Columns.RemoveAt(_list.Columns.Count - 1);
            levelLabel.Margin = new Padding(3, 3, 6, 3);
            _level.Width = 220;
            _lines = [Line(levelLabel, _level, _set), Line(_delete, _apply)];
        }
        else _lines = [Line(playerLabel, _player, _add, levelLabel, _level, _set), Line(_remove, _allow, _delete, _kick), Line(_discard, _apply)];
        foreach (var line in _lines[..^1]) Controls.Add(line);
        Controls.Add(forWizard ? _lines[^1] : BottomLine(_lines[^1]));
        Controls.Add(_status);

        _tips.SetToolTip(_player, T("Pick a known player, or type a gamertag or an XUID.") + "\n" + T("Tab fills in the name suggested in gray."));
        _tips.SetToolTip(_level,
            T("Operator: can use commands such as /gamemode, /give and /kick.\n" +
              "Member: a normal player who can build and play.\n" +
              "Visitor: can look around but can't build or interact.\n" +
              "Players not in permissions.json get default-player-permission-level from server.properties."));
        _tips.SetToolTip(_set, T("Marks the new permission in the list. Apply Changes saves it."));
        _tips.SetToolTip(_apply, T("Saves all marked changes to the allowlist and the permissions. A running server uses them at once."));
        _tips.SetToolTip(_discard, T("Forgets the marked changes. Nothing is saved."));
        _tips.SetToolTip(_remove, T("Gives the selected players the default permission again."));
        _tips.SetToolTip(_add, T("Puts the player in the box on the allowlist, with the permission chosen here. Apply Changes saves it."));
        _tips.SetToolTip(_allow, T("Puts the selected players on the allowlist, or takes them off it. Apply Changes saves it."));
        _tips.SetToolTip(_delete, T("Marks the selected players to be removed from this list, the allowlist and the permissions. Apply Changes saves it."));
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
        _menu.Items.Add(_menuAllow);
        _menu.Items.Add(_menuLimit);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_menuDelete);
        _menu.Items.Add(_menuKick);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_menuHistory);
        _menuHistory.Click += (_, _) => { if (Selected is { Xuid: { } xuid, Name: var name }) _host.ShowHistory(xuid, name); };
        _menuRemove.Click += (_, _) => RemoveSelected();
        _menuAllow.Click += (_, _) => ToggleAllowed();
        _menuLimit.Click += (_, _) => ToggleLimit();
        _menuDelete.Click += (_, _) => DeleteSelected();
        _menuKick.Click += (_, _) => KickSelected();

        _set.Click += (_, _) => SetFromControls();
        _add.Click += (_, _) => AddPlayer();
        _allow.Click += (_, _) => ToggleAllowed();
        _apply.Click += (_, _) => ApplyChanges();
        _discard.Click += (_, _) => DiscardChanges();
        _remove.Click += (_, _) => RemoveSelected();
        _delete.Click += (_, _) => DeleteSelected();
        _kick.Click += (_, _) => KickSelected();
        _list.SelectedIndexChanged += (_, _) => FillFromSelection();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); };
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
            // Another player typed or picked: the buttons are for that one, no longer for those selected in the list.
            if (!_filling && _player.Text != _multipleText)
            {
                SelectInList(_player.SelectedItem is KnownPlayer picked && _player.Text == picked.ToString() ? picked.Xuid : null);
                LevelForBox();
            }
            UpdateButtons();
        };
        _player.Completed += FillIn;
        _level.SelectedIndexChanged += (_, _) => { if (!_settingLevel) _levelChosen = true; };
        _player.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || _player.DroppedDown) return;
            e.SuppressKeyPress = true;
            if (_add.Enabled && !BoxIsListed) AddPlayer();
            else if (_set.Enabled) SetFromControls();
        };
    }

    private readonly FlowLayoutPanel[] _lines;
    private readonly bool _forWizard;

    /// <summary>A button of the window this box is in, after the box's own in the last line.</summary>
    internal void AddButton(Control button)
    {
        button.Anchor = AnchorStyles.Left;
        _lines[^1].Controls.Add(button);
    }

    /// <summary>A line of controls, which goes on below when the window is narrow.</summary>
    private static FlowLayoutPanel Line(params Control[] controls)
    {
        var row = new WrappingLine { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 2) };
        foreach (var c in controls)
        {
            c.Anchor = AnchorStyles.Left; // centred on the line
            row.Controls.Add(c);
        }
        return row;
    }

    /// <summary>
    /// Its height is always that at the width it has (MaximumSize, set in OnSizeChanged). Windows Forms also asks for the
    /// height at narrow widths while it lays out the page, and would keep room for more lines than there are.
    /// </summary>
    private sealed class WrappingLine : FlowLayoutPanel
    {
        public override Size GetPreferredSize(Size proposedSize) => base.GetPreferredSize(new Size(MaximumSize.Width, 0));
    }

    private static OreListView NewList(params (string Title, int Width)[] columns)
    {
        var list = new OreListView
        {
            MultiSelect = true, // Ctrl+click and Shift+click select several players
            Dock = DockStyle.Fill,
        };
        foreach (var (title, width) in columns) list.Columns.Add(title, width);
        list.KeyDown += (_, e) =>
        {
            if (e is not { Control: true, KeyCode: Keys.A }) return;
            e.SuppressKeyPress = true;
            foreach (ListViewItem item in list.Items) item.Selected = true;
        };
        return list;
    }

    /// <summary>Ready to type the next player.</summary>
    public void StartAdding()
    {
        _list.SelectedItems.Clear();
        _player.Text = "";
        _boxFilled = _levelChosen = false;
        SetLevel(null); // a permission chosen for one new player isn't for the next
        _player.Focus();
    }

    // ───────────────────────────── The player box ─────────────────────────────

    private bool _boxFilled;    // the box names a player picked in a list, rather than one being typed
    private bool _levelChosen;  // the permission beside it was chosen by the user for the player in the box
    private bool _settingLevel;

    /// <summary>Shows this permission beside the box; Member for someone without one.</summary>
    private void SetLevel(string? level)
    {
        _settingLevel = true;
        _level.SelectedIndex = LevelIndex(level ?? PlayerLists.Member);
        _settingLevel = false;
    }

    /// <summary>
    /// The box names someone else: their permission is shown, or Member for a new player, so that nobody gets the one of
    /// the player named before. A permission chosen since is kept.
    /// </summary>
    private void LevelForBox()
    {
        if (_boxFilled) _boxFilled = _levelChosen = false;
        var picked = _player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString() ? chosen.Xuid : null;
        if (!_levelChosen)
        {
            var name = _player.Text.Trim();
            var id = picked
                ?? Rows.FirstOrDefault(r => r.Xuid == name || r.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
                ?? _player.Items.Cast<KnownPlayer>().FirstOrDefault(p => p.Xuid == name || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Xuid;
            SetLevel(id == null ? null : LevelOf(id));
        }
        _boxFilled = picked != null;
    }

    /// <summary>Selects only this player, or nobody, without changing the box.</summary>
    private void SelectInList(string? id)
    {
        _filling = true;
        _list.SelectedItems.Clear();
        if (id != null && _list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((PlayerRow)i.Tag!).Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } item)
        {
            item.Selected = true;
            item.EnsureVisible();
        }
        _filling = false;
    }

    private IEnumerable<string> NamesToSuggest() =>
        Rows.Where(r => r.NameKnown).Select(r => r.Name).Concat(_player.Items.Cast<KnownPlayer>().Select(p => p.Name));

    /// <summary>Tab: puts the suggested player in the box, as if picked from its list.</summary>
    private void FillIn(string name)
    {
        if (_player.Items.Cast<KnownPlayer>().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } known) _player.SelectedItem = known;
        else
        {
            _player.Text = name; // not joined yet
            SelectInList(Waiting(name));
            UpdateButtons();
        }
    }

    /// <summary>The line under the buttons wraps at the width there is, so a long one is never cut off.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_lines == null) return; // still being made
        var width = Math.Min(LogicalToDeviceUnits(820), ClientSize.Width - _status.Margin.Horizontal);
        if (ClientSize.Width > 0)
            foreach (var line in _lines)
            {
                var room = ClientSize.Width - (line == _lines[^1] && !_forWizard ? _transferButtons.GetPreferredSize(Size.Empty).Width : 0);
                if (line.MaximumSize.Width != room) line.MaximumSize = new Size(Math.Max(1, room), 0);
            }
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
        if (_pendingFolder != _host.ServerDirectory || _importedFor != null && _importedFor != _host.LoadedWorld)
        {
            _pending.Clear(); // they were for another server
            _deleting.Clear();
            _pendingAllow.Clear();
            _savedAllow.Clear();
            _saved.Clear();
            ForgetImport();
            _pendingFolder = _host.ServerDirectory;
        }
        var known = KnownWithImported();
        var online = _host.OnlinePlayers();
        var times = _host.PlayerTimes();

        if (!_player.DroppedDown)
        {
            var (typed, cursor) = (_player.Text, _player.SelectionStart);
            _filling = true; // the same player stays in the box
            _player.BeginUpdate();
            _player.Items.Clear();
            foreach (var (xuid, name) in known.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase))
                _player.Items.Add(new KnownPlayer(xuid, name));
            _player.EndUpdate();
            _player.Text = typed;
            _player.SelectionStart = cursor; // someone may be typing
            _filling = false;
        }

        // Someone who was waiting and has joined meanwhile is known by XUID from now on.
        foreach (var (id, level) in _pending.Where(p => IsWaiting(p.Key)).ToList())
        {
            if (known.FirstOrDefault(p => p.Value.Equals(NameOf(id), StringComparison.OrdinalIgnoreCase)).Key is not { } xuid) continue;
            _pending.Remove(id);
            _pending[xuid] = level;
        }
        foreach (var (id, allowed) in _pendingAllow.Where(p => IsWaiting(p.Key)).ToList())
        {
            if (known.FirstOrDefault(p => p.Value.Equals(NameOf(id), StringComparison.OrdinalIgnoreCase)).Key is not { } xuid) continue;
            _pendingAllow.Remove(id);
            _pendingAllow[xuid] = allowed;
        }
        _deleting.RemoveWhere(id => IsWaiting(id) && known.Values.Contains(NameOf(id), StringComparer.OrdinalIgnoreCase)); // joined after all: ask again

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
            var listedOnly = new List<string>(); // not joined yet, and on neither list
            try
            {
                permissions = PlayerLists.ReadPermissions(PathOf(PlayerLists.PermissionsFile)!);
                _saved = permissions.GroupBy(p => p.Xuid).ToDictionary(g => g.Key, g => g.Last().Permission, StringComparer.OrdinalIgnoreCase);
                foreach (var (name, level) in _host.WaitingPermissions())
                    if (level == WaitingPermissions.ListedOnly) listedOnly.Add(name);
                    else _saved[Waiting(name)] = level;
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
                : rows[xuid] = new PlayerRow(xuid, online.GetValueOrDefault(xuid) ?? known.GetValueOrDefault(xuid) ?? xuid, null, null, false);
            foreach (var p in permissions) rows[p.Xuid] = Row(p.Xuid) with { Permission = p.Permission };
            var here = _host.JoinedThisWorld();
            foreach (var xuid in known.Keys.Where(k => here?.Contains(k) != false).Concat(_pending.Keys.Concat(_pendingAllow.Keys).Where(k => !IsWaiting(k)))) Row(xuid);
            foreach (var xuid in online.Keys) rows[xuid] = Row(xuid) with { Online = true };

            var waiting = new Dictionary<string, PlayerRow>(StringComparer.OrdinalIgnoreCase); // not joined yet, by gamertag
            foreach (var a in allowlist)
            {
                var match = a.Xuid is { } x && rows.ContainsKey(x) ? x
                    : rows.Values.FirstOrDefault(r => r.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))?.Xuid
                        // Someone known who isn't listed yet: they joined another world.
                        ?? (a.Xuid == null ? known.FirstOrDefault(k => k.Value.Equals(a.Name, StringComparison.OrdinalIgnoreCase)).Key : null);
                if (match != null) rows[match] = Row(match) with { Allow = a };
                else if (a.Xuid is { } xuid) rows[xuid] = Row(xuid) with { Name = a.Name, Allow = a };
                else waiting[a.Name] = new PlayerRow(null, a.Name, _saved.GetValueOrDefault(Waiting(a.Name)), a, false);
            }
            // A permission can wait for someone who isn't on the allowlist too.
            foreach (var name in _saved.Keys.Concat(_pending.Keys).Concat(_pendingAllow.Keys).Where(IsWaiting).Select(NameOf).Concat(listedOnly))
                if (!waiting.ContainsKey(name) && !rows.Values.Any(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    waiting[name] = new PlayerRow(null, name, _saved.GetValueOrDefault(Waiting(name)), null, false);

            _savedAllow = rows.Values.Concat(waiting.Values).Where(r => r.Allow != null)
                .ToDictionary(r => r.Id, r => r.Allow!.IgnoresPlayerLimit ? Allowed.Always : Allowed.Yes, StringComparer.OrdinalIgnoreCase);
            if (problems.Count == 0)
                foreach (var (id, allowed) in _pendingAllow.ToList())
                    if (_savedAllow.GetValueOrDefault(id) == allowed) _pendingAllow.Remove(id); // changed elsewhere meanwhile

            var ordered = rows.Values.Concat(waiting.Values)
                .OrderByDescending(r => r.Online)
                .ThenBy(r => r.Permission is { } p ? Array.IndexOf(["operator", "member", "visitor"], p) : 3)
                .ThenBy(r => r.NameKnown ? 0 : 1)
                .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
            if (problems.Count == 0) _deleting.IntersectWith(ordered.Select(r => r.Id)); // gone already
            foreach (var r in ordered)
            {
                var changed = Changed.Contains(r.Id);
                var time = r.Xuid is { } id ? times.GetValueOrDefault(id) : null;
                var item = new ListViewItem([
                    r.NameKnown ? r.Name : T("(unknown player)"),
                    r.Online ? T("Online") : _host.OnlineKnown ? T("Offline") : T("Unknown"),
                    r.Xuid ?? NoXuid,
                    LevelText(r.Id, defaultLevel),
                    AllowText(r.Id),
                    r.Online ? T("Online now") : time?.LastSeen.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? "—",
                    time == null ? "—" : SystemSummary.FormatDuration(time.Total),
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
        if (!HasChanges) ForgetImport();
        _list.FitColumns();
        _list.EndUpdate();
        _filling = false;
        Listed?.Invoke();
        if (_multipleText != null || SelectedRows.Count > 1) FillPlayerBox();

        if (_host.ServerDirectory == null) ShowStatus(T("Choose a server folder first."));
        else if (problems.Count > 0) ShowStatus(string.Join("\n", problems), error: true);
        else if (HasChanges)
        {
            ShowStatus(T($"{Changed.Count} change(s) not saved yet. Click Apply Changes to save."));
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
        _delete.Enabled = ready && rows.Count > 0;
        _add.Enabled = ready && rows.Count <= 1 && _player.Text.Trim().Length > 0;
        var named = rows.Where(r => r.NameKnown).ToList(); // the allowlist is by gamertag
        _allow.Enabled = ready && named.Count > 0;
        _allow.Text = AllowAction(named);
        _import.Enabled = ready;
        _export.Enabled = ready && HasPlayersToExport;
        _apply.Enabled = _discard.Enabled = ready && HasChanges;
        _kick.Enabled = Selected is { Online: true } && _host.CanKick;
    }

    /// <summary>What the allowlist button and menu item do for these players: take them off it once all of them are on it.</summary>
    private string AllowAction(List<PlayerRow> rows) =>
        rows.Count > 0 && rows.All(r => AllowOf(r.Id) != Allowed.No) ? T("Remove from Allowlist") : T("Add to Allowlist");

    private void FillFromSelection()
    {
        if (_filling) return;
        FillPlayerBox();
        // The level they have now, if it is the same for everyone selected.
        if (SelectedRows.Count > 0)
        {
            if (SelectedRows.Select(r => LevelOf(r.Id)).Distinct().ToList() is [var level]) SetLevel(level);
            _boxFilled = true;
            _levelChosen = false;
        }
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
        var named = rows.Where(r => r.NameKnown).ToList();
        _menuAllow.Enabled = canSet && named.Count > 0;
        _menuAllow.Text = AllowAction(named);
        _menuLimit.Enabled = canSet && named.Any(r => AllowOf(r.Id) != Allowed.No);
        _menuLimit.Checked = _menuLimit.Enabled && named.Where(r => AllowOf(r.Id) != Allowed.No).All(r => AllowOf(r.Id) == Allowed.Always);
        _menuDelete.Enabled = canSet;
        _menuHistory.Enabled = Selected is { Xuid: not null };
        _menuKick.Enabled = Selected is { Online: true } && _host.CanKick;
        _menuKick.Text = Selected is not { } row ? T("Kick… (one player at a time)") : row.Online ? T($"Kick {row.Name}…") : T("Kick… (only online players)");
        _menu.Show(_list, at);
    }

    // ───────────────────────────── Permissions ─────────────────────────────
    // Modify, Set Default Permission, Remove Player and the right-click menu only mark a change; Apply Changes saves all of them together.

    // Players are known by XUID here too, or by "@gamertag" while they haven't joined yet: their permission waits for that.

    private readonly Dictionary<string, string?> _pending = new(StringComparer.OrdinalIgnoreCase); // player → new level, null to remove it
    private readonly HashSet<string> _deleting = new(StringComparer.OrdinalIgnoreCase); // players to remove altogether
    private string? _pendingFolder;                           // the server folder they are for
    private Dictionary<string, string> _saved = new(StringComparer.OrdinalIgnoreCase); // what permissions.json says now, and who is waited for

    /// <summary>Whether a player is on the allowlist; Always: they can join even when the server is full.</summary>
    private enum Allowed { No, Yes, Always }

    private readonly Dictionary<string, Allowed> _pendingAllow = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Allowed> _savedAllow = new(StringComparer.OrdinalIgnoreCase); // what allowlist.json says now

    private Allowed AllowOf(string id) => _pendingAllow.TryGetValue(id, out var allowed) ? allowed : _savedAllow.GetValueOrDefault(id);

    /// <summary>Everyone with a change that isn't saved yet.</summary>
    private HashSet<string> Changed => _pending.Keys.Concat(_pendingAllow.Keys).Concat(_deleting).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string AllowName(Allowed allowed) => allowed switch { Allowed.No => T("No"), Allowed.Yes => T("Yes"), _ => T("Yes (ignores limit)") };

    private string AllowText(string id)
    {
        var saved = AllowName(_savedAllow.GetValueOrDefault(id));
        if (_deleting.Contains(id)) return _savedAllow.GetValueOrDefault(id) == Allowed.No ? saved : $"{saved} → {AllowName(Allowed.No)}";
        return _pendingAllow.TryGetValue(id, out var allowed) ? $"{saved} → {AllowName(allowed)}" : saved;
    }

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
        if (_deleting.Contains(id)) return T("Will be removed");
        var saved = _saved.GetValueOrDefault(id);
        var text = _pending.TryGetValue(id, out var level) ? Change(saved, level, byDefault) : Level(saved, byDefault);
        return IsWaiting(id) && LevelOf(id) != null ? T($"{text} (when they join)") : text;
    }

    /// <summary>Works out who is in the player box: a known player, a typed XUID, or a gamertag (which may not have joined yet).</summary>
    private (string Id, string Label)? ResolvePlayer()
    {
        if (_player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString()) return (chosen.Xuid, chosen.Name);
        var text = _player.Text.Trim();
        var known = KnownWithImported();
        if (PlayerLists.IsXuid(text)) return (text, known.GetValueOrDefault(text) ?? T($"XUID {text}"));
        var byName = known.FirstOrDefault(p => p.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (byName.Key != null) return (byName.Key, byName.Value);
        // Brackets: a half-edited "Name  (XUID)" from the list.
        var problem = PlayerLists.ValidateGamertag(text, []) ?? (text.IndexOfAny(['(', ')', '@']) >= 0 ? T("Pick a known player, or type a gamertag or an XUID.") : null);
        if (problem == null) return (Waiting(text), text);
        ShowStatus(problem, error: true);
        return null;
    }

    // ───────────────────────────── Allowlist ─────────────────────────────

    /// <summary>True if the player in the box is in the list already.</summary>
    private bool BoxIsListed => _list.Items.Cast<ListViewItem>().Select(i => (PlayerRow)i.Tag!).Any(r =>
        _player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString() ? r.Xuid == chosen.Xuid
            : r.Name.Equals(_player.Text.Trim(), StringComparison.OrdinalIgnoreCase) || r.Xuid == _player.Text.Trim());

    /// <summary>Marks the player in the box to go on the allowlist, with the permission chosen beside it.</summary>
    private void AddPlayer()
    {
        if (ResolvePlayer() is not { } player) return;
        if (!IsWaiting(player.Id) && !KnownWithImported().ContainsKey(player.Id))
        {
            ShowStatus(T("Type the player's Xbox gamertag."), error: true); // an XUID alone: the allowlist needs the name
            return;
        }
        if (AllowOf(player.Id) != Allowed.No && !_deleting.Contains(player.Id))
        {
            ShowStatus(T($"{player.Label} is already on the allowlist."));
            return;
        }
        var level = PlayerLists.PermissionLevels[_level.SelectedIndex];
        if (LevelOf(player.Id) is { } has ? has != level : level != DefaultPermission()) SetPending(player.Id, level);
        MarkAllowed([player.Id], _ => AllowOf(player.Id) == Allowed.No ? Allowed.Yes : AllowOf(player.Id));
        StartAdding();
    }

    /// <summary>Puts the selected players on the allowlist, or takes them off it if all of them are on it.</summary>
    private void ToggleAllowed()
    {
        var ids = SelectedRows.Where(r => r.NameKnown).Select(r => r.Id).ToList();
        var off = ids.All(id => AllowOf(id) != Allowed.No);
        MarkAllowed(ids, id => off ? Allowed.No : AllowOf(id) == Allowed.Always ? Allowed.Always : Allowed.Yes);
    }

    /// <summary>Lets the selected players who are on the allowlist join a full server; if all of them can, turns that off.</summary>
    private void ToggleLimit()
    {
        var ids = SelectedRows.Select(r => r.Id).Where(id => AllowOf(id) != Allowed.No).ToList();
        var off = ids.All(id => AllowOf(id) == Allowed.Always);
        MarkAllowed(ids, _ => off ? Allowed.Yes : Allowed.Always);
    }

    private void MarkAllowed(IReadOnlyList<string> ids, Func<string, Allowed> become)
    {
        if (ids.Count == 0) return;
        foreach (var id in ids)
        {
            _deleting.Remove(id);
            var allowed = become(id);
            if (_savedAllow.GetValueOrDefault(id) == allowed) _pendingAllow.Remove(id); // back to what it was
            else _pendingAllow[id] = allowed;
        }
        Reload();
        Show(ids[0]);
    }

    /// <summary>The marked allowlist changes, by gamertag, as the file needs them.</summary>
    private Dictionary<string, AllowlistEntry?> AllowlistChanges()
    {
        var changes = new Dictionary<string, AllowlistEntry?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows.Where(r => _pendingAllow.ContainsKey(r.Id)))
        {
            var name = row.Allow?.Name ?? row.Name;
            changes[name] = _pendingAllow[row.Id] is Allowed.No ? null : new AllowlistEntry(name, row.Xuid, _pendingAllow[row.Id] == Allowed.Always);
        }
        return changes;
    }

    private IEnumerable<PlayerRow> Rows => _list.Items.Cast<ListViewItem>().Select(i => (PlayerRow)i.Tag!);

    private void Show(string id) =>
        _list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((PlayerRow)i.Tag!).Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.EnsureVisible();

    private void SetPending(string id, string? level)
    {
        if (_saved.GetValueOrDefault(id) == level) _pending.Remove(id); // back to what it was
        else _pending[id] = level;
    }

    // ───────────────────────────── Changing permissions ─────────────────────────────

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
        var kept = ids.Count(_deleting.Remove) > 0; // a permission for someone marked for removal: they stay
        var changing = ids.Where(x => LevelOf(x) != level).ToList();
        if (changing.Count == 0)
        {
            if (kept) Reload();
            if (level != null)
                ShowStatus(labels is [var label]
                    ? T($"{label} already has this permission: {Capitalize(level)}.")
                    : T($"They all have this permission already: {Capitalize(level)}."));
            return;
        }
        foreach (var id in changing) SetPending(id, level);
        Reload();
        Show(changing[0]);
    }

    /// <summary>
    /// Marks the selected players to be removed from the list, the allowlist and the permissions by Apply Changes.
    /// If some are online, they can be kicked and removed at once instead.
    /// </summary>
    private void DeleteSelected()
    {
        var rows = SelectedRows;
        if (rows.Count == 0) return;
        if (rows.Any(r => r.Online))
        {
            KickAndRemove(rows);
            return;
        }
        foreach (var row in rows)
        {
            _pending.Remove(row.Id);
            _pendingAllow.Remove(row.Id);
            _deleting.Add(row.Id);
        }
        Reload();
    }

    /// <summary>
    /// Offers to kick those of these players who are online, and then removes all of them without Apply Changes. Every
    /// question is asked before the first kick, so Cancel leaves everyone as they are.
    /// </summary>
    private void KickAndRemove(List<PlayerRow> rows)
    {
        var online = rows.Where(r => r.Online).ToList();
        var kick = new TaskDialogButton(T("Kick and Remove"));
        var answer = Prompt.Show(FindForm() as Form, new TaskDialogPage
        {
            Heading = T("Kick before removing?"),
            Text = T($"Online now: {PlayerLists.NameList([.. online.Select(r => r.Label)])}.") + "\n\n" +
                   T("Players can't be removed while they're online. Kick and remove them now, or cancel to change nothing."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { kick, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        });
        if (answer != kick) return;

        var answers = new List<(PlayerRow Row, KickAnswer How)>();
        foreach (var row in online)
        {
            if (AskToKick(row, disallow: true, offerRemoval: true) is not { } how) return;
            answers.Add((row, how));
        }
        var done = new List<string>();
        var removing = new List<string>();
        var ok = true;
        foreach (var (row, how) in answers)
        {
            if (_host.OnlinePlayers().ContainsKey(row.Xuid!)) // not if they left meanwhile
            {
                (ok, var text) = Kick(row, how.Reason, how.Disallow, removing: how.Remove);
                done.Add(text);
                if (!ok) break;
            }
            if (how.Remove) removing.Add(row.Id);
        }
        if (ok) removing.AddRange(rows.Where(r => !r.Online).Select(r => r.Id));
        if (removing.Count > 0)
        {
            ok &= RemoveNow(removing);
            done.Add(_status.Text);
        }
        ShowStatus(string.Join(" ", done), error: !ok);
    }

    /// <summary>
    /// Removes these players at once; changes marked for others stay marked. What was done, or why it didn't work, is under
    /// the list then. If it didn't work, the players stay marked to be removed.
    /// </summary>
    private bool RemoveNow(IReadOnlyCollection<string> ids)
    {
        var levels = _pending.Where(p => !ids.Contains(p.Key)).ToList();
        var allowed = _pendingAllow.Where(p => !ids.Contains(p.Key)).ToList();
        var deleting = _deleting.Where(id => !ids.Contains(id)).ToList();
        _pending.Clear();
        _pendingAllow.Clear();
        _deleting.Clear();
        _deleting.UnionWith(ids);
        var ok = ApplyChanges();
        var text = _status.Text;
        foreach (var (id, level) in levels) _pending[id] = level;
        foreach (var (id, allow) in allowed) _pendingAllow[id] = allow;
        _deleting.UnionWith(deleting);
        if (HasChanges) Reload();
        ShowStatus(text, error: !ok);
        return ok;
    }

    private void DiscardChanges()
    {
        _deleting.Clear();
        _pendingAllow.Clear();
        _pending.Clear();
        ForgetImport();
        Reload();
    }

    /// <summary>Saves the marked changes in one go. False, with the reason under the list, if that didn't work; they stay marked then.</summary>
    private bool ApplyChanges()
    {
        if (!HasChanges) return true;
        if (_importedFor is { } world && world != _host.LoadedWorld)
        {
            Reload(); // forgets the import: it was for a world that isn't loaded any more
            ShowStatus(T($"Nothing was saved: the import was for \"{world}\", which isn't loaded any more. Load a world and import again."), error: true);
            return false;
        }
        if (PathOf(PlayerLists.PermissionsFile) is not { } permissionsPath || PathOf(PlayerLists.AllowlistFile) is not { } allowlistPath) return false;
        try
        {
            // Both files are read before either is written.
            var allowlist = PlayerLists.ReadAllowlist(allowlistPath); // fresh: the server may have filled in XUIDs meanwhile
            var permissions = PlayerLists.ReadPermissions(permissionsPath);
            var allow = AllowlistChanges();
            var now = _pending.Where(p => !IsWaiting(p.Key)).ToDictionary(p => p.Key, p => p.Value);
            var later = _pending.Where(p => IsWaiting(p.Key)).ToDictionary(p => NameOf(p.Key), p => p.Value);
            var gone = Rows.Where(r => _deleting.Contains(r.Id)).ToList();
            var goneXuids = gone.Where(r => r.Xuid != null).Select(r => r.Xuid!).ToHashSet();
            var goneNames = gone.Where(r => r.NameKnown).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var done = new List<string>();
            if (_importedFor != null && !_host.PlayersPerWorld)
            {
                // Before the lists are changed: an import is for the loaded world only.
                _host.SeparatePlayersPerWorld();
                done.Add(T("Each world now has its own allowlist and permissions. The other worlds keep the ones they had."));
            }
            string Names(Func<KeyValuePair<string, AllowlistEntry?>, bool> which) => PlayerLists.NameList([.. allow.Where(which).Select(p => p.Key)]);
            bool WasOn(string name) => allowlist.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var (added, removed) = (Names(p => p.Value != null && !WasOn(p.Key)), Names(p => p.Value == null));
            var (free, counted) = (Names(p => p.Value is { IgnoresPlayerLimit: true }), Names(p => p.Value is { IgnoresPlayerLimit: false } && WasOn(p.Key)));
            if (added.Length > 0) done.Add(T($"Added {added} to the allowlist."));
            if (removed.Length > 0) done.Add(T($"Removed {removed} from the allowlist."));
            if (free.Length > 0) done.Add(T($"These players can now join even when the server is full: {free}."));
            if (counted.Length > 0) done.Add(T($"These players now count towards the player limit: {counted}."));
            foreach (var g in now.GroupBy(p => p.Value ?? ""))
            {
                var names = PlayerLists.NameList([.. g.Select(p => LabelOf(p.Key))]);
                done.Add(g.Key.Length > 0 ? T($"Permission of {names}: {Capitalize(g.Key)}.") : T($"Default permission again: {names}."));
            }
            if (gone.Count > 0) done.Add(T($"Removed from the list of players: {PlayerLists.NameList([.. gone.Select(r => r.Label)])}."));

            var backup = _host.BackupDirectory("permissions");
            var allowlistChanged = PlayerLists.ChangeAllowlist(allowlist, allow) |
                                   allowlist.RemoveAll(a => goneNames.Contains(a.Name) || (a.Xuid is { } x && goneXuids.Contains(x))) > 0;
            var permissionsChanged = PlayerLists.ChangePermissions(permissions, now) | permissions.RemoveAll(p => goneXuids.Contains(p.Xuid)) > 0;
            var reload = "";
            if (allowlistChanged)
            {
                PlayerLists.WriteAllowlist(allowlistPath, allowlist, backup);
                reload = _host.ReloadServerList("allowlist reload");
            }
            if (permissionsChanged)
            {
                PlayerLists.WritePermissions(permissionsPath, permissions, backup);
                reload = _host.ReloadServerList("permission reload");
            }
            if (reload.Length > 0) done.Add(reload);

            foreach (var g in later.GroupBy(p => p.Value ?? ""))
            {
                var names = PlayerLists.NameList([.. g.Select(p => p.Key)]);
                done.Add(g.Key.Length > 0 ? T($"When they first join: {names} → {Capitalize(g.Key)}.") : T($"When they first join, {names} will get the default permission."));
            }
            // Off the allowlist or back to the default permission: they stay in this list until Remove Player.
            var stay = Rows.Where(r => r.NameKnown && LevelOf(r.Id) == null &&
                (_pendingAllow.TryGetValue(r.Id, out var a) && a == Allowed.No || _pending.ContainsKey(r.Id))).ToList();
            foreach (var row in stay.Where(r => r.Xuid == null)) later[row.Name] = WaitingPermissions.ListedOnly;
            // Their XUID came with an import, so nothing has to wait for them to join any more.
            var imported = _imported.Where(p => now.ContainsKey(p.Key) || _pendingAllow.ContainsKey(p.Key)).ToList();
            foreach (var (_, player) in imported)
                if (player.Permission && _host.WaitingPermissions().ContainsKey(player.Name)) later[player.Name] = null;
            if (imported.Count > 0) _host.KeepPlayers(imported.ToDictionary(p => p.Key, p => _host.KnownPlayers().GetValueOrDefault(p.Key) ?? p.Value.Name));
            if (later.Count > 0) _host.ChangeWaitingPermissions(later);
            if (stay.Any(r => r.Xuid != null)) _host.KeepPlayers(stay.Where(r => r.Xuid != null).ToDictionary(r => r.Xuid!, r => r.Name));
            if (gone.Count > 0)
            {
                _host.ForgetPlayers(goneXuids, [.. goneNames]);
                _list.SelectedItems.Clear();
                _player.Text = ""; // it may name someone who is gone
            }
            _pending.Clear();
            _pendingAllow.Clear();
            _deleting.Clear();
            ForgetImport();

            var text = string.Join(" ", done);
            _host.Log(text);
            _host.PlayerListsChanged(); // reloads this list too
            ShowStatus(text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"Couldn't save the changes: {ex.Message}"), error: true);
            return false;
        }
    }

    public bool HasChanges => _pending.Count + _pendingAllow.Count + _deleting.Count > 0;

    /// <summary>Asks what to do with changes that aren't applied yet. False: stay on the page, with the changes still marked.</summary>
    public bool ConfirmLeave()
    {
        if (!HasChanges) return true;
        var lines = Changed.Select(id =>
        {
            var what = new List<string>();
            if (_pending.ContainsKey(id) || _deleting.Contains(id)) what.Add(LevelText(id, DefaultPermission()));
            if (_pendingAllow.ContainsKey(id)) what.Add($"{T("Allowlist")}: {AllowText(id)}");
            return $"{LabelOf(id)}:  {string.Join(",  ", what)}";
        }).ToList();
        switch (Prompt.ApplyChanges(FindForm(), T("Apply your changes to the players?"), lines))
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
        if (AskToKick(row, disallow: AllowOf(row.Id) == Allowed.No) is not { } answer) return;
        var (kicked, text) = Kick(row, answer.Reason, answer.Disallow);
        ShowStatus(text + (kicked ? T(" Their status updates once the server reports they left.") : ""), error: !kicked);
    }

    /// <summary>The Kick window; null if cancelled. <paramref name="disallow"/>: taking them off the allowlist is switched on at first.</summary>
    private KickAnswer? AskToKick(PlayerRow row, bool disallow, bool offerRemoval = false) =>
        KickDialog.Ask(FindForm(), row.Name, _savedAllow.GetValueOrDefault(row.Id) != Allowed.No, disallow, _host.AllowListEnabled(), offerRemoval);

    /// <summary>
    /// Kicks a player at once, and takes them off the allowlist if asked. Returns whether they were kicked, and what to say
    /// about it: not the allowlist when they are being removed, as that is said then.
    /// </summary>
    private (bool Kicked, string Text) Kick(PlayerRow row, string reason, bool disallow, bool removing = false)
    {
        var done = new List<string>();
        var reload = false;
        if (disallow)
        {
            // Saved before the kick, so that nobody is kicked if it can't be; the server reloads it right after, so the
            // player leaves with the reason typed here and can't come back.
            try
            {
                var path = PathOf(PlayerLists.AllowlistFile)!;
                var allowlist = PlayerLists.ReadAllowlist(path);
                if (allowlist.RemoveAll(a => a.Xuid == row.Xuid || a.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase)) > 0)
                {
                    PlayerLists.WriteAllowlist(path, allowlist, _host.BackupDirectory("permissions"));
                    reload = true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return (false, T($"{row.Name} was not kicked, because the allowlist couldn't be changed: {ex.Message}"));
            }
            _pendingAllow.Remove(row.Id);
            _host.KeepPlayers(new Dictionary<string, string> { [row.Xuid!] = row.Name }); // still listed
        }
        var problem = _host.Kick(row.Name, reason);
        if (problem != null) done.Add(problem);
        else done.Add(T($"Kicked {row.Name}") + (reason.Length == 0 ? "." : $": {reason}" + (".!?".Contains(reason[^1]) ? "" : ".")));
        if (reload)
        {
            var removed = T($"Removed {row.Name} from the allowlist.") + " " + _host.ReloadServerList("allowlist reload");
            _host.Log(removed);
            if (!removing || problem != null) done.Add(removed);
            _host.PlayerListsChanged(); // reloads this list too
        }
        return (problem == null, string.Join(" ", done));
    }
}

/// <summary>What was chosen in the Kick window. Remove: from the players list, with their permission and from the allowlist.</summary>
internal sealed record KickAnswer(string Reason, bool Disallow, bool Remove);

/// <summary>
/// Asks for the reason a kicked player sees (may be empty), and whether to take them off the allowlist too, and says
/// whether they can join again. After Remove Player it also asks whether to remove them. Returns null if cancelled.
/// </summary>
internal sealed class KickDialog : OreForm
{
    private readonly OreTextBox _reason = new() { Width = 360, MaxLength = 200 };
    private readonly OreCheckBox _remove = new() { Text = T("Remove them from the players list"), Switch = true, AutoSize = true, Margin = new Padding(3, 12, 3, 0) };
    private readonly OreCheckBox _disallow = new() { Text = T("Also remove them from the allowlist"), Switch = true, AutoSize = true, Margin = new Padding(3, 12, 3, 0) };
    private readonly Label _after = new() { AutoSize = true, MaximumSize = new Size(360, 0), ForeColor = Ore.Muted, Margin = new Padding(3, 6, 3, 3) };

    internal KickDialog(string player, bool onAllowlist, bool disallow, bool? allowlistOn, bool offerRemoval, Icon? icon)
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

        var kick = new OreButton { Text = offerRemoval ? T("Kick and Remove") : T("Kick"), AutoSize = true, MinimumSize = new Size(100, 0), DialogResult = DialogResult.OK, Kind = ButtonKind.Destructive };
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
        _remove.Checked = offerRemoval;
        if (offerRemoval) grid.Controls.Add(_remove);
        var choose = onAllowlist && allowlistOn != false; // while the allowlist is off, taking them off it changes nothing
        _disallow.Checked = choose && disallow || onAllowlist && offerRemoval;
        _disallow.Enabled = !offerRemoval; // a removed player is off the allowlist too
        _remove.CheckedChanged += (_, _) =>
        {
            kick.Text = _remove.Checked ? T("Kick and Remove") : T("Kick");
            if (_remove.Checked || !choose) _disallow.Checked = onAllowlist && _remove.Checked;
            _disallow.Enabled = !_remove.Checked;
        };
        if (choose) grid.Controls.Add(_disallow);
        void ShowAfter() => _after.Text = allowlistOn switch
        {
            true when onAllowlist && !_disallow.Checked => T("They can join again at any time."),
            true => T("They can't join again until you add them to the allowlist."),
            _ => T("The allowlist is off, so they can join again at any time."),
        };
        ShowAfter();
        _disallow.CheckedChanged += (_, _) => ShowAfter();
        if (allowlistOn != null) grid.Controls.Add(_after);
        grid.Controls.Add(buttons);
        Controls.Add(grid);
        AcceptButton = kick;
        CancelButton = cancel;
        ResumeLayout(performLayout: true);
    }

    public static KickAnswer? Ask(IWin32Window? owner, string player, bool onAllowlist, bool disallow, bool? allowlistOn, bool offerRemoval)
    {
        using var dialog = InstanceMark.OnTopOf(new KickDialog(player, onAllowlist, disallow, allowlistOn, offerRemoval, (owner as Form)?.Icon),
            Prompt.AboutInstance?.Invoke(new TaskDialogPage()), OreIcons.Players);
        return dialog.ShowDialog(owner) == DialogResult.OK ? new KickAnswer(dialog._reason.Text.Trim(), onAllowlist && dialog._disallow.Checked, dialog._remove.Checked) : null;
    }
}
