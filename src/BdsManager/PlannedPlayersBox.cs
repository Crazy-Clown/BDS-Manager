namespace BdsManager;

/// <summary>
/// Where players are added to the allowlist of something that is still to be created: in the New Instance and New World
/// windows. Both use this one box, with its list and its import from a file, so a change here shows in both.
/// </summary>
internal sealed class PlannedPlayersBox : TableLayoutPanel
{
    private readonly OreTextBox _gamertag = new() { Width = 260, MaxLength = 32, PlaceholderText = T("Gamertag"), AccessibleName = T("Gamertag") };
    private readonly OreComboBox _permission = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("Permission") };
    private readonly OreButton _add = new() { Text = T("Add"), OtherTexts = [T("Modify")], AutoSize = true };
    private readonly OreButton _remove = new() { Text = T("Remove"), AutoSize = true, Enabled = false };
    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 130), AccessibleName = T("Players") };
    private readonly Label _problem = Note("", Ore.Red);
    private readonly List<PlannedPlayer> _players = [];
    // The import from a file
    private readonly OreCheckBox _importSwitch = new() { Text = T("Import player permissions from a file"), AutoSize = true, Switch = true };
    private readonly OreButton _importButton = new() { Text = T("Import"), AutoSize = true, Enabled = false };
    private readonly Label _importNote = Note("", Ore.Muted);
    /// <summary>The gamertags that came from a file, so they can be taken out again.</summary>
    private readonly HashSet<string> _importedPlayers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The switch for the import with its button, and what it says below: the window puts it under its allowlist switch.</summary>
    public TableLayoutPanel ImportPanel { get; } = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };

    /// <summary>The name of the world that is being created, for the import window.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string> World { private get; init; } = () => "";

    /// <summary>Whether the window's allowlist switch is on.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool> AllowList { private get; init; } = () => false;

    /// <summary>Sets the window's allowlist switch to what the import had.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<bool> SetAllowList { private get; init; } = _ => { };

    /// <summary>The import was switched on or off, or players came from a file: what the box says may take more or less room.</summary>
    public event Action? ImportChanged;

    /// <summary>A player was added or removed.</summary>
    public event Action? Changed;

    private readonly Func<string>? _defaultPermission;

    /// <param name="defaultPermission">
    /// Given by the New Instance window, whose players can come from a file: the list then has the columns of the import window,
    /// and this is the level a player without a permission of their own gets.
    /// </param>
    public PlannedPlayersBox(Func<string>? defaultPermission = null)
    {
        _defaultPermission = defaultPermission;
        ColumnCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _permission.Items.AddRange([.. PlayerLists.PermissionLevels.Select(Lang.Value)]);
        _permission.SelectedIndex = 1;
        foreach (var column in defaultPermission == null
            ? new[] { T("Player"), T("Permission"), T("Allowlist") }
            : [T("Player"), T("Status"), "XUID", T("Permission"), T("Allowlist")])
            _list.Columns.Add(column);
        var line = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var control in new Control[] { _gamertag, _permission, _add, _remove }) control.Anchor = AnchorStyles.Left;
        line.Controls.AddRange([_gamertag, _permission, _add]);
        if (defaultPermission != null) line.Controls.Add(_remove); // beside the button that adds and modifies
        Controls.AddRange([line, Note(T("They go on the allowlist. A permission of their own is set when they join for the first time."), Ore.Muted), _problem, new OreFrame(_list) { Height = defaultPermission == null ? 134 : 188 }]);
        if (defaultPermission == null) Controls.Add(_remove);
        _problem.Visible = false;
        _add.Click += (_, _) => { if (Modifying) ModifySelected(); else AddTyped(); };
        _remove.Click += (_, _) => RemoveSelected();
        _list.SelectedIndexChanged += (_, _) =>
        {
            _remove.Enabled = _list.SelectedItems.Count > 0;
            // The drop-down shows what the selected player has, ready to be changed.
            if (_defaultPermission != null && _list.SelectedItems.Count > 0 && (_players[_list.SelectedItems[0].Index].Permission ?? _defaultPermission?.Invoke()) is { } level
                && PlayerLists.PermissionLevels.ToList().IndexOf(level) is >= 0 and var index) _permission.SelectedIndex = index;
            ShowButton();
        };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _gamertag.TextChanged += (_, _) => { _problem.Visible = false; ShowButton(); };

        // The import: a switch, with its button beside it.
        var import = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        _importSwitch.Anchor = _importButton.Anchor = AnchorStyles.Left;
        _importButton.Margin = new Padding(12, 0, 3, 0);
        _importButton.AccessibleName = T("Import Player Permissions");
        import.Controls.AddRange([_importSwitch, _importButton]);
        _importNote.Text = ImportHint;
        ImportPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ImportPanel.Controls.AddRange([import, _importNote]);
        _importSwitch.CheckedChanged += (_, _) =>
        {
            _importButton.Enabled = _importSwitch.Checked;
            if (!_importSwitch.Checked)
            {
                // Off again: without what a file brought.
                Remove(_importedPlayers);
                _importedPlayers.Clear();
                (_importNote.Text, _importNote.ForeColor) = (ImportHint, Ore.Muted);
            }
            ImportChanged?.Invoke();
        };
        _importButton.Click += (_, _) => ImportFromFile();
        // The cursor in the gamertag box: a player is to be added, so nobody is selected and the button says Add again.
        _gamertag.Enter += (_, _) => { if (_defaultPermission != null) _list.SelectedItems.Clear(); };
    }

    private static Label Note(string text, Color colour) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = colour, UseMnemonic = false, Margin = new Padding(3, 2, 3, 4) };

    public IReadOnlyList<PlannedPlayer> Players => _players;

    /// <summary>The gamertags that are on the allowlist already.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<IEnumerable<string>> Already { private get; init; } = () => [];

    /// <summary>The cursor is in the gamertag box, so Enter adds the player.</summary>
    public bool Typing => _gamertag.Focused;

    /// <summary>Adds what is typed, if anything is. False if something is wrong with it.</summary>
    public bool AddPending() => _gamertag.Text.Trim().Length == 0 || AddTyped();

    /// <summary>
    /// In the New Instance window only: a player is selected in the list and no gamertag is typed, so the button changes
    /// that player's permission instead of adding one.
    /// </summary>
    private bool Modifying => _defaultPermission != null && _list.SelectedItems.Count > 0 && _gamertag.Text.Trim().Length == 0;

    private void ShowButton()
    {
        var text = Modifying ? T("Modify") : T("Add");
        if (_add.Text != text) _add.Text = text;
    }

    /// <summary>Gives the selected player the permission in the drop-down.</summary>
    private void ModifySelected()
    {
        var index = _list.SelectedItems[0].Index;
        _players[index] = _players[index] with { Permission = PlayerLists.PermissionLevels[_permission.SelectedIndex] };
        FillList();
        _list.Items[index].Selected = true;
        Changed?.Invoke();
    }

    public bool AddTyped()
    {
        var name = _gamertag.Text.Trim();
        var problem = PlayerLists.ValidateGamertag(name, Already().Concat(_players.Select(p => p.Name)).Select(n => new AllowlistEntry(n, null, false)));
        if (problem == null)
        {
            _players.Add(new PlannedPlayer(name, PlayerLists.PermissionLevels[_permission.SelectedIndex]));
            _gamertag.Clear();
            ShowPlayers();
        }
        _problem.Text = problem ?? "";
        _problem.Visible = problem != null;
        _gamertag.Focus();
        return problem == null;
    }

    private static string ImportHint => T("Reads players, their permissions and the allowlist from a file that Export… saved on the Permissions page, or from a server's permissions.json or allowlist.json. They are added to the list below, where you can still change them.");

    /// <summary>
    /// Opens the import window, which has the players list of the Permissions page and asks for the file at once. When
    /// the changes are applied there, the window closes and its players are the ones in the list here.
    /// </summary>
    private void ImportFromFile()
    {
        using var host = new PlannedPlayersHost(World().Trim(), _defaultPermission?.Invoke() ?? PlayerLists.Member, AllowList(), _players);
        using (var window = new PlayersImportWindow(host, FindForm()?.Icon))
        {
            window.ShowDialog(FindForm());
            if (!window.WasApplied) return;
        }
        try
        {
            var (players, nameless) = host.Result();
            TakeImport(players, nameless, host.AllowList);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_importNote.Text, _importNote.ForeColor) = (T($"The players couldn't be imported: {ex.Message}"), Ore.Red);
            ImportChanged?.Invoke();
        }
    }

    /// <summary>Makes the list of players what the import window had when its changes were applied.</summary>
    internal void TakeImport(IReadOnlyList<PlannedPlayer> players, int nameless, bool allowList)
    {
        var before = _players.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _importedPlayers.IntersectWith(players.Select(p => p.Name));
        _importedPlayers.UnionWith(players.Select(p => p.Name).Where(n => !before.Contains(n)));
        SetAllowList(allowList);
        var count = players.Count;
        _importNote.Text = T($"The players of the import are in the list below: {count}") + (nameless > 0 ? "\n" + T($"Players without a gamertag can't be added before they have joined: {nameless}") : "");
        _importNote.ForeColor = Ore.Green;
        Import(players, overwrite: true);
        ImportChanged?.Invoke();
    }

    /// <summary>
    /// Puts players from a file into the list. One who is in it already is as the file says.
    /// </summary>
    /// <param name="overwrite">Those who aren't in the file are taken out.</param>
    public void Import(IReadOnlyList<PlannedPlayer> players, bool overwrite)
    {
        bool Same(PlannedPlayer a, PlannedPlayer b) => a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase);
        if (overwrite) _players.Clear();
        foreach (var player in players)
        {
            var index = _players.FindIndex(p => Same(p, player));
            if (index >= 0) _players[index] = player;
            else _players.Add(player);
        }
        _problem.Visible = false;
        ShowPlayers();
    }

    /// <summary>Takes out the players with these gamertags.</summary>
    public void Remove(IReadOnlyCollection<string> names)
    {
        if (_players.RemoveAll(p => names.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) > 0) ShowPlayers();
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        _players.RemoveAt(_list.SelectedItems[0].Index);
        ShowPlayers();
    }

    private void ShowPlayers()
    {
        FillList();
        Changed?.Invoke();
    }

    /// <summary>The list again, after the default permission changed.</summary>
    public void ShowAgain()
    {
        var selected = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Index : -1;
        FillList();
        if (selected >= 0 && selected < _list.Items.Count) _list.Items[selected].Selected = true;
    }

    private void FillList()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var player in _players)
        {
            var allowlist = player.Allowlisted ? T("Yes") : T("No");
            if (_defaultPermission == null)
                _list.Items.Add(new ListViewItem([player.Name, player.Permission is { } level ? Lang.Value(level) : T("Default"), allowlist]));
            else
            {
                var byDefault = Lang.Value(_defaultPermission());
                // A new server: nobody is online, and nobody has been.
                _list.Items.Add(new ListViewItem([player.Name, T("Offline"), player.Xuid ?? T("(set when they first join)"),
                    player.Permission is { } own ? Lang.Value(own) : T($"Default ({byDefault})"), allowlist]));
            }
        }
        _list.EndUpdate();
        _remove.Enabled = false;
        ShowButton();
        _list.FitColumns();
    }

    /// <summary>Once the list has its width.</summary>
    public void FitColumns() => _list.FitColumns();
}
