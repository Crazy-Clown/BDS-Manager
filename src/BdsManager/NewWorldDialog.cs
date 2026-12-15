namespace BdsManager;

/// <summary>
/// Creates a new world: its name and seed, plus the main server.properties settings, each with a short
/// description of what it does and which values it accepts. Fields start with the values currently in
/// server.properties; the UDP ports start with (and are synced back to) the Internet tab.
/// </summary>
public sealed class NewWorldDialog : Form
{
    public const string ServerName = "server-name";
    public const string GameMode = "gamemode";
    public const string ForceGameMode = "force-gamemode";
    public const string Difficulty = "difficulty";
    public const string AllowCheats = "allow-cheats";
    public const string MaxPlayers = "max-players";
    public const string AllowList = "allow-list";
    public const string DefaultPermission = "default-player-permission-level";
    public const string ForceTexturePacks = "texturepack-required";
    public const string ViewDistance = "view-distance";
    public const string TickDistance = "tick-distance";

    private const int DescriptionWidth = 400;

    private readonly string _worldsDirectory;

    // World
    private readonly TextBox _nameBox = new() { Width = 280 };
    private readonly TextBox _seedBox = new() { Width = 280, PlaceholderText = "Leave blank for a random seed" };
    // Server
    private readonly TextBox _serverNameBox = new() { Width = 280 };
    private readonly NumericUpDown _maxPlayers = new() { Minimum = 1, Maximum = 1000, Width = 90 };
    private readonly CheckBox _allowList = new() { Text = "Only players in allowlist.json can join", AutoSize = true };
    private readonly ComboBox _defaultPermission = Choice(PlayerLists.Visitor, PlayerLists.Member, PlayerLists.Operator);
    private readonly CheckBox _forceTexturePacks = new() { Text = "Players must use the world's texture packs", AutoSize = true };
    // Gameplay
    private readonly ComboBox _gameMode = Choice("survival", "creative", "adventure");
    private readonly CheckBox _forceGameMode = new() { Text = "Always use the game mode above", AutoSize = true };
    private readonly ComboBox _difficulty = Choice("peaceful", "easy", "normal", "hard");
    private readonly CheckBox _allowCheats = new() { Text = "Allow cheats (commands)", AutoSize = true };
    private readonly NumericUpDown _viewDistance = new() { Minimum = 5, Maximum = 255, Width = 90 };
    private readonly NumericUpDown _tickDistance = new() { Minimum = 4, Maximum = 12, Width = 90 }; // the range the server accepts
    // Network
    private readonly NumericUpDown _serverPort = new() { Minimum = 1, Maximum = 65535, Width = 90 };
    private readonly TextBox _udpPortsBox = new() { Width = 180, PlaceholderText = "e.g. 19135-19155" };
    private readonly TextBox _localPortsBox = new() { Width = 180, PlaceholderText = "Same as UDP ports" };

    private readonly Label _error = new()
    {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        ForeColor = Theme.Red,
        Margin = new Padding(12, 6, 12, 0),
    };

    public string WorldName => _nameBox.Text;
    public string Seed => _seedBox.Text.Trim();

    /// <summary>The UDP ports as typed (blank: leave server-udp-ports as it is).</summary>
    public string UdpPorts => _udpPortsBox.Text.Trim();
    public string LocalPorts => _localPortsBox.Text.Trim();

    /// <summary>The server.properties values chosen in the dialog (other than the world name, seed and UDP ports).</summary>
    public IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    {
        [ServerName] = _serverNameBox.Text.Trim(),
        [GameMode] = (string)_gameMode.SelectedItem!,
        [ForceGameMode] = Bool(_forceGameMode.Checked),
        [Difficulty] = (string)_difficulty.SelectedItem!,
        [AllowCheats] = Bool(_allowCheats.Checked),
        [MaxPlayers] = ((int)_maxPlayers.Value).ToString(),
        [AllowList] = Bool(_allowList.Checked),
        [DefaultPermission] = (string)_defaultPermission.SelectedItem!,
        [ForceTexturePacks] = Bool(_forceTexturePacks.Checked),
        [ServerProperties.ServerPort] = ((int)_serverPort.Value).ToString(),
        [ViewDistance] = ((int)_viewDistance.Value).ToString(),
        [TickDistance] = ((int)_tickDistance.Value).ToString(),
    };

    /// <summary>The world being edited, or null when creating a new world.</summary>
    public string? EditingWorld { get; }

    /// <summary>
    /// True if the seed can be changed: always for a new world, and for an edited world the server hasn't created yet.
    /// Once a world exists its seed is fixed, so the box only shows it.
    /// </summary>
    public bool SeedEditable { get; }

    /// <param name="current">Starting values: server.properties, overlaid with the settings last used in this form.</param>
    /// <param name="remembered">True if <paramref name="current"/> includes settings remembered from last time.</param>
    /// <param name="editWorld">
    /// The active world, to edit its settings instead of creating a new world: the name can't be changed, and the
    /// seed only while the server hasn't created the world yet.
    /// </param>
    public NewWorldDialog(string worldsDirectory, Icon icon, IReadOnlyDictionary<string, string> current,
        string udpPorts, string localPorts, bool remembered = false, string? editWorld = null)
    {
        _worldsDirectory = worldsDirectory;
        EditingWorld = editWorld;
        var editing = editWorld != null;
        var editFolder = editing ? Path.Combine(worldsDirectory, editWorld!) : null;
        SeedEditable = !editing || !LevelDat.IsCreated(editFolder!);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = editing ? $"Edit World - {editWorld}" : "New World";
        Icon = icon;
        Font = SystemFonts.MessageBoxFont ?? Font;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(660, 720);
        MinimumSize = new Size(560, 420);

        // Values currently in server.properties, with Bedrock's defaults for anything missing.
        _serverNameBox.Text = Get(current, ServerName, "Dedicated Server");
        Select(_gameMode, Get(current, GameMode, "survival"));
        _forceGameMode.Checked = IsTrue(Get(current, ForceGameMode, "false"));
        Select(_difficulty, Get(current, Difficulty, "easy"));
        _allowCheats.Checked = IsTrue(Get(current, AllowCheats, "false"));
        _maxPlayers.Value = Clamp(Get(current, MaxPlayers, "10"), _maxPlayers, 10);
        _allowList.Checked = IsTrue(Get(current, AllowList, "false"));
        Select(_defaultPermission, PlayerLists.Member); // the server's default, kept if the file has anything else
        Select(_defaultPermission, Get(current, DefaultPermission, PlayerLists.Member));
        _forceTexturePacks.Checked = IsTrue(Get(current, ForceTexturePacks, "false"));
        _serverPort.Value = Clamp(Get(current, ServerProperties.ServerPort, "19132"), _serverPort, 19132);
        _viewDistance.Value = Clamp(Get(current, ViewDistance, "32"), _viewDistance, 32);
        _tickDistance.Value = Clamp(Get(current, TickDistance, "4"), _tickDistance, 4);
        _udpPortsBox.Text = udpPorts;
        _localPortsBox.Text = localPorts;
        if (editing)
        {
            _nameBox.Text = editWorld;
            _nameBox.ReadOnly = true;
            if (SeedEditable)
                _seedBox.Text = Get(current, ServerProperties.LevelSeed, "");
            else
            {
                _seedBox.ReadOnly = true;
                _seedBox.PlaceholderText = "";
                _seedBox.Text = LevelDat.TryReadSeed(editFolder!)?.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                ?? Get(current, ServerProperties.LevelSeed, "");
            }
        }

        var sections = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 10, 10, 0),
        };
        sections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        if (remembered)
            sections.Controls.Add(new Label
            {
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                MaximumSize = new Size(600, 0),
                Margin = new Padding(3, 0, 3, 8),
                Text = "The Server, Gameplay and Network settings start with the values you used for your last new world. " +
                       "UDP ports always match the Public Access tab.",
            });

        var world = Section(sections, "World");
        AddSetting(world, "World name", _nameBox, editing
            ? "level-name. The world you are editing; it can't be renamed here. To play a different world, use New World or Load World."
            : "level-name. The folder the new world is saved in, inside \"worlds\". Must be a name that isn't used yet.");
        AddSetting(world, "Seed", _seedBox, SeedEditable
            ? "level-seed. Decides how the terrain is generated. A number or any text; leave blank for a random seed."
            : "level-seed. The seed this world was created with. The terrain has already been generated, so it can't be changed.");

        var server = Section(sections, "Server");
        AddSetting(server, "Server name", _serverNameBox,
            "server-name. The name players see in their server list. Any text without a semicolon (;).");
        AddSetting(server, "Max players", _maxPlayers,
            "max-players. The most players that can be online at once. Any whole number of 1 or more; default 10. " +
            "More players need more memory and bandwidth.");
        AddSetting(server, "Allow list", _allowList,
            "allow-list. On: only players listed in allowlist.json can join. Off: anyone can join. On or off.");
        AddSetting(server, "Default Player Permission", _defaultPermission,
            "default-player-permission-level. What players can do unless they have their own permission on the Permissions tab: " +
            "Visitor (look around only), Member (play normally; default) or Operator (full control, including commands).");
        AddSetting(server, "Force texture packs", _forceTexturePacks,
            "texturepack-required. On: players must accept the world's texture (resource) packs to join. " +
            "Off: players can choose not to use them. On or off; default off.");

        var gameplay = Section(sections, "Gameplay");
        AddSetting(gameplay, "Game mode", _gameMode,
            "gamemode. The game mode new players start in: Survival (gather and survive), Creative (unlimited " +
            "blocks, flying, no damage) or Adventure (players can't place or break blocks freely).");
        AddSetting(gameplay, "Force game mode", _forceGameMode,
            "force-gamemode. On: players always get the game mode above, even if it was changed after the world " +
            "was created. Off: the game mode saved when the world was created is kept.");
        AddSetting(gameplay, "Difficulty", _difficulty,
            "difficulty. Peaceful (no hostile mobs), Easy, Normal or Hard.");
        AddSetting(gameplay, "Cheats", _allowCheats,
            "allow-cheats. On: players with permission can use commands such as /gamemode, /give and /time. " +
            "Turning cheats on disables achievements in this world. On or off.");
        AddSetting(gameplay, "View distance", _viewDistance,
            "view-distance. How far players can see, in chunks (16 blocks each). 5 or more; default 32. " +
            "Higher values use more memory and bandwidth.");
        AddSetting(gameplay, "Tick distance", _tickDistance,
            "tick-distance. How many chunks around each player stay active, so mobs move, crops grow and redstone runs. " +
            "4 to 12; default 4. Higher values make the server work harder.");

        var network = Section(sections, "Network");
        AddSetting(network, "Server port (TCP)", _serverPort,
            "server-port. The port the server listens on. 1 to 65535; default 19132. " +
            "Changing it also updates the Windows Firewall rule.");
        AddSetting(network, "UDP ports", _udpPortsBox,
            "The public UDP port range players connect through, such as 19135-19155, or a single port. " +
            "The same setting as on the Public Access tab, which is updated to match. Leave blank to keep server-udp-ports as it is.");
        AddSetting(network, "Local ports", _localPortsBox,
            "Optional. Only if your router maps to different ports on this PC; it must have the same number of ports " +
            "as the UDP ports. Leave blank to use the same range.");

        var scroller = new LiveScrollPanel { Dock = DockStyle.Fill };
        scroller.Controls.Add(sections);

        var ok = new Button { Text = editing ? "Save Changes" : "Create World", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => TryAccept();
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8),
        };
        buttons.Controls.AddRange([cancel, ok]);

        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        footer.Controls.Add(_error);
        footer.Controls.Add(buttons);

        Controls.Add(scroller);
        Controls.Add(footer);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = editing ? (SeedEditable ? _seedBox : _serverNameBox) : _nameBox;
        ResumeLayout(performLayout: true);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }
    private void TryAccept()
    {
        var (problem, field) = FindProblem();
        if (problem != null)
        {
            _error.Text = problem;
            field?.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
    }

    private (string? Problem, Control? Field) FindProblem()
    {
        if (EditingWorld == null)
        {
            if (WorldNames.Validate(WorldName) is { } nameProblem) return (nameProblem, _nameBox);
            // A folder holding only the pack lists of a new world that hasn't been started yet can be reused.
            if (LevelDat.IsCreated(Path.Combine(_worldsDirectory, WorldName)))
                return ($"A world named \"{WorldName}\" already exists. Choose a different name to create a new world.", _nameBox);
        }
        if (SeedEditable && WorldNames.ValidateSeed(Seed) is { } seedProblem) return (seedProblem, _seedBox);

        var serverName = _serverNameBox.Text.Trim();
        if (serverName.Length == 0) return ("Enter a server name.", _serverNameBox);
        if (serverName.Contains(';')) return ("The server name can't contain a semicolon (;).", _serverNameBox);

        if (UdpPorts.Length == 0)
            return LocalPorts.Length > 0 ? ("Enter the UDP ports as well as the local ports, or clear both.", _udpPortsBox) : (null, null);
        if (!UdpPortRange.TryParse(UdpPorts, out var udp, out var udpError)) return ("UDP ports: " + udpError, _udpPortsBox);
        if (LocalPorts.Length == 0) return (null, null);
        if (!UdpPortRange.TryParse(LocalPorts, out var local, out var localError)) return ("Local ports: " + localError, _localPortsBox);
        if (local.End - local.Start != udp.End - udp.Start)
            return ($"The local ports must be the same number of ports as the UDP ports ({udp.End - udp.Start + 1}).", _localPortsBox);
        return (null, null);
    }

    // ───────────────────────────── Layout helpers ─────────────────────────────

    private static TableLayoutPanel Section(TableLayoutPanel parent, string title)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var group = new ThemedGroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 6, 10, 6),
            Margin = new Padding(3, 3, 3, 8),
        };
        group.Controls.Add(grid);
        parent.Controls.Add(group);
        return grid;
    }

    /// <summary>One setting: its name on the left; the control with a grey description underneath on the right.</summary>
    private static void AddSetting(TableLayoutPanel grid, string label, Control input, string description)
    {
        var row = grid.RowCount++;
        grid.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Font = new Font(grid.Font, FontStyle.Bold),
            Margin = new Padding(3, 7, 10, 3),
        }, 0, row);

        var stack = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 3, 0, 6),
        };
        input.Margin = new Padding(3, 3, 3, 2);
        stack.Controls.Add(input);
        stack.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            MaximumSize = new Size(DescriptionWidth, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 0, 3, 0),
        });
        grid.Controls.Add(stack, 1, row);
    }

    private static ComboBox Choice(params string[] values)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
        combo.Items.AddRange(values);
        combo.Format += (_, e) => e.Value = e.ListItem is string s && s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : e.Value;
        combo.SelectedIndex = 0;
        return combo;
    }

    private static void Select(ComboBox combo, string value)
    {
        var index = combo.Items.Cast<string>().ToList().FindIndex(i => i.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (index >= 0) combo.SelectedIndex = index;
    }

    private static string Get(IReadOnlyDictionary<string, string> values, string key, string fallback) =>
        values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

    private static bool IsTrue(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static string Bool(bool value) => value ? "true" : "false";

    private static decimal Clamp(string text, NumericUpDown range, int fallback) =>
        Math.Clamp(int.TryParse(text, out var n) ? n : fallback, range.Minimum, range.Maximum);
}
