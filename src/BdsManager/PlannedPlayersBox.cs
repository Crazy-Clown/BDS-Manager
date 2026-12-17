namespace BdsManager;

/// <summary>Where players are added to the allowlist of something that is still to be created: in the New Instance and New World windows.</summary>
internal sealed class PlannedPlayersBox : TableLayoutPanel
{
    private readonly OreTextBox _gamertag = new() { Width = 260, MaxLength = 32, PlaceholderText = T("Gamertag"), AccessibleName = T("Gamertag") };
    private readonly OreComboBox _permission = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("Permission") };
    private readonly OreButton _add = new() { Text = T("Add"), AutoSize = true };
    private readonly OreButton _remove = new() { Text = T("Remove"), AutoSize = true, Enabled = false };
    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 130), AccessibleName = T("Players") };
    private readonly Label _problem = Note("", Ore.Red);
    private readonly List<PlannedPlayer> _players = [];

    /// <summary>A player was added or removed.</summary>
    public event Action? Changed;

    public PlannedPlayersBox()
    {
        ColumnCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _permission.Items.AddRange([.. PlayerLists.PermissionLevels.Select(Lang.Value)]);
        _permission.SelectedIndex = 1;
        _list.Columns.Add(T("Player"));
        _list.Columns.Add(T("Permission"));
        var line = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var control in new Control[] { _gamertag, _permission, _add }) control.Anchor = AnchorStyles.Left;
        line.Controls.AddRange([_gamertag, _permission, _add]);
        Controls.AddRange([line, Note(T("They go on the allowlist. A permission of their own is set when they join for the first time."), Ore.Muted), _problem, new OreFrame(_list) { Height = 134 }, _remove]);
        _problem.Visible = false;
        _add.Click += (_, _) => AddTyped();
        _remove.Click += (_, _) => RemoveSelected();
        _list.SelectedIndexChanged += (_, _) => _remove.Enabled = _list.SelectedItems.Count > 0;
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _gamertag.TextChanged += (_, _) => _problem.Visible = false;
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

    private void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        _players.RemoveAt(_list.SelectedItems[0].Index);
        ShowPlayers();
    }

    private void ShowPlayers()
    {
        _list.Items.Clear();
        foreach (var player in _players) _list.Items.Add(new ListViewItem([player.Name, Lang.Value(player.Permission)]));
        _remove.Enabled = false;
        _list.FitColumns();
        Changed?.Invoke();
    }

    /// <summary>Once the list has its width.</summary>
    public void FitColumns() => _list.FitColumns();
}
