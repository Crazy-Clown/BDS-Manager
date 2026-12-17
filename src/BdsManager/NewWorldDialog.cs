namespace BdsManager;

/// <summary>
/// Creates a new world: its name and seed, plus the main server.properties settings, each with a short
/// description of what it does and which values it accepts. Fields start with the values currently in
/// server.properties; the UDP ports start with (and are synced back to) the Network Settings page.
/// </summary>
public sealed class NewWorldDialog : OreForm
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

    private const int DescriptionWidth = 600;

    private readonly string _worldsDirectory;
    private readonly IReadOnlyCollection<string> _taken;

    // World
    private readonly OreTextBox _nameBox = new() { Width = 520 };
    private readonly OreTextBox _seedBox = new() { Width = 520, PlaceholderText = T("Leave blank for a random seed") };
    // Server
    private readonly OreTextBox _serverNameBox = new() { Width = 520 };
    private readonly OreNumberBox _maxPlayers = new() { Minimum = 1, Maximum = 1000, Width = 150 };
    private readonly OreCheckBox _allowList = new() { Text = T("Only players in allowlist.json can join"), AutoSize = true, Switch = true };
    private readonly OreChoice _defaultPermission = new(PlayerLists.Visitor, PlayerLists.Member, PlayerLists.Operator);
    private readonly OreCheckBox _forceTexturePacks = new() { Text = T("Players must use the world's texture packs"), AutoSize = true, Switch = true };
    // Gameplay
    private readonly OreChoice _gameMode = new("survival", "creative", "adventure");
    private readonly OreCheckBox _forceGameMode = new() { Text = T("Always use the game mode above"), AutoSize = true, Switch = true };
    private readonly OreChoice _difficulty = new("peaceful", "easy", "normal", "hard");
    private readonly OreCheckBox _allowCheats = new() { Text = T("Allow cheats and commands"), AutoSize = true, Switch = true };
    private readonly OreNumberBox _viewDistance = new() { Minimum = 5, Maximum = 255, Width = 150 };
    private readonly OreNumberBox _tickDistance = new() { Minimum = 4, Maximum = 12, Width = 150 }; // the range the server accepts
    // Network
    private readonly OreNumberBox _serverPort = new() { Minimum = 1, Maximum = 65535, Width = 150 };
    private readonly OreTextBox _udpPortsBox = new() { Width = 300, PlaceholderText = "e.g. 19135-19155" };
    private readonly OreTextBox _localPortsBox = new() { Width = 300, PlaceholderText = T("Same as UDP ports") };

    private readonly Label _error = new()
    {
        AutoSize = true,
        MaximumSize = new Size(680, 0),
        ForeColor = Ore.Red,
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
        [GameMode] = _gameMode.SelectedItem,
        [ForceGameMode] = Bool(_forceGameMode.Checked),
        [Difficulty] = _difficulty.SelectedItem,
        [AllowCheats] = Bool(_allowCheats.Checked),
        [MaxPlayers] = ((int)_maxPlayers.Value).ToString(),
        [AllowList] = Bool(_allowList.Checked),
        [DefaultPermission] = _defaultPermission.SelectedItem,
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

    /// <param name="current">Starting values: server.properties, for a new world overlaid with the gameplay settings last used in this form.</param>
    /// <param name="remembered">True if <paramref name="current"/> includes settings remembered from last time.</param>
    /// <param name="editWorld">
    /// The active world, to edit its settings instead of creating a new world: the name can't be changed, and the
    /// seed only while the server hasn't created the world yet.
    /// </param>
    /// <param name="taken">Names in the world list that have no files yet, so can't be used either.</param>
    public NewWorldDialog(string worldsDirectory, Icon icon, IReadOnlyDictionary<string, string> current,
        string udpPorts, string localPorts, bool remembered = false, string? editWorld = null, IReadOnlyCollection<string>? taken = null)
    {
        _taken = taken ?? [];
        _worldsDirectory = worldsDirectory;
        EditingWorld = editWorld;
        var editing = editWorld != null;
        var editFolder = editing ? Path.Combine(worldsDirectory, editWorld!) : null;
        SeedEditable = !editing || !LevelDat.IsCreated(editFolder!);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = editing ? T($"Edit World - {editWorld}") : T("New World");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(730, 780);
        MinimumSize = new Size(730, 460);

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
            Padding = new Padding(14, 14, 14, 4),
        };
        sections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        if (remembered)
            sections.Controls.Add(new Label
            {
                AutoSize = true,
                ForeColor = Ore.Muted,
                MaximumSize = new Size(660, 0),
                Margin = new Padding(3, 0, 3, 10),
                Text = T("The Gameplay settings start with the values you used for your last new world."),
            });

        var world = Section(sections, T("World"));
        AddSetting(world, T("World name"), _nameBox, editing
            ? T("level-name. The world you are editing; it can't be renamed here. To play a different world, use New World or Load World.")
            : T("level-name. The folder the new world is saved in, inside \"worlds\". Must be a name that isn't used yet."));
        AddSetting(world, T("Seed"), _seedBox, SeedEditable
            ? T("level-seed. Decides how the terrain is generated. A number or any text; leave blank for a random seed.")
            : T("level-seed. The seed this world was created with. The terrain has already been generated, so it can't be changed."));

        var gameplay = Section(sections, T("Gameplay"), T("This world only. These settings come back whenever you load it."));
        AddSetting(gameplay, T("Game mode"), _gameMode,
            T("gamemode. The game mode new players start in: Survival (gather and survive), Creative (unlimited " +
              "blocks, flying, no damage) or Adventure (players can't place or break blocks freely)."));
        AddSetting(gameplay, T("Force game mode"), _forceGameMode,
            T("force-gamemode. On: players always get the game mode above, even if it was changed after the world " +
              "was created. Off: the game mode saved when the world was created is kept."));
        AddSetting(gameplay, T("Difficulty"), _difficulty,
            T("difficulty. Peaceful (no hostile mobs), Easy, Normal or Hard."));
        AddSetting(gameplay, T("Cheats"), _allowCheats,
            T("allow-cheats. On: players with permission can use commands such as /gamemode, /give and /time. " +
              "Turning cheats on disables achievements in this world. On or off."));
        AddSetting(gameplay, T("Default Player Permission"), _defaultPermission,
            T("default-player-permission-level. What players can do unless they have their own permission on the Permissions page: " +
              "Visitor (look around only), Member (play normally; default) or Operator (full control, including commands)."));
        AddSetting(gameplay, T("Force texture packs"), _forceTexturePacks,
            T("texturepack-required. On: players must accept the world's texture (resource) packs to join. " +
              "Off: players can choose not to use them. On or off; default off."));
        AddSetting(gameplay, T("View distance"), _viewDistance,
            T("view-distance. How far players can see, in chunks (16 blocks each). 5 or more; default 32. " +
              "Higher values use more memory and bandwidth."));
        AddSetting(gameplay, T("Tick distance"), _tickDistance,
            T("tick-distance. How many chunks around each player stay active, so mobs move, crops grow and redstone runs. " +
              "4 to 12; default 4. Higher values make the server work harder."));

        var server = Section(sections, T("Server"), T("Shared by all your worlds."));
        AddSetting(server, T("Server name"), _serverNameBox,
            T("server-name. The name players see in their server list. Any text without a semicolon (;)."));
        AddSetting(server, T("Max players"), _maxPlayers,
            T("max-players. The most players that can be online at once. Any whole number of 1 or more; default 10. " +
              "More players need more memory and bandwidth."));
        AddSetting(server, T("Allow list"), _allowList,
            T("allow-list. On: only players listed in allowlist.json can join. Off: anyone can join. On or off."));

        var network = Section(sections, T("Network"), T("Shared by all your worlds."));
        AddSetting(network, T("Server port, TCP"), _serverPort,
            T("server-port. The port the server listens on. 1 to 65535; default 19132. " +
              "Changing it also updates the Windows Firewall rule."));
        AddSetting(network, T("UDP ports"), _udpPortsBox,
            T("The public UDP port range players connect through, such as 19135-19155, or a single port. " +
              "The same setting as on the Network Settings page, which is updated to match. Leave blank to keep server-udp-ports as it is."));
        AddSetting(network, T("Local ports"), _localPortsBox,
            T("Optional. Only if your router maps to different ports on this PC; it must have the same number of ports " +
              "as the UDP ports. Leave blank to use the same range."));

        var scroller = new LiveScrollPanel { Dock = DockStyle.Fill };
        Shown += (_, _) => scroller.AutoScrollPosition = Point.Empty; // open at the top, wherever the cursor is
        scroller.Controls.Add(sections);

        var ok = new OreButton { Text = editing ? T("Save Changes") : T("Create World"), AutoSize = true, Kind = ButtonKind.Primary };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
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
        ActiveControl = editing ? (SeedEditable ? _seedBox : _gameMode) : _nameBox;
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
            if (LevelDat.IsCreated(Path.Combine(_worldsDirectory, WorldName)) || _taken.Contains(WorldName, StringComparer.OrdinalIgnoreCase))
                return (T($"A world named \"{WorldName}\" already exists. Choose a different name to create a new world."), _nameBox);
        }
        if (SeedEditable && WorldNames.ValidateSeed(Seed) is { } seedProblem) return (seedProblem, _seedBox);

        var serverName = _serverNameBox.Text.Trim();
        if (serverName.Length == 0) return (T("Enter a server name."), _serverNameBox);
        if (serverName.Contains(';')) return (T("The server name can't contain a semicolon (;)."), _serverNameBox);

        if (UdpPorts.Length == 0)
            return LocalPorts.Length > 0 ? (T("Enter the UDP ports as well as the local ports, or clear both."), _udpPortsBox) : (null, null);
        if (!UdpPortRange.TryParse(UdpPorts, out var udp, out var udpError)) return (T($"UDP ports: " + $"{udpError}"), _udpPortsBox);
        if (LocalPorts.Length == 0) return (null, null);
        if (!UdpPortRange.TryParse(LocalPorts, out var local, out var localError)) return (T($"Local ports: " + $"{localError}"), _localPortsBox);
        if (local.End - local.Start != udp.End - udp.Start)
            return (T($"The local ports must be the same number of ports as the UDP ports ({udp.End - udp.Start + 1})."), _localPortsBox);
        return (null, null);
    }

    // ───────────────────────────── Layout helpers ─────────────────────────────

    private static TableLayoutPanel Section(TableLayoutPanel parent, string title, string? note = null)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var group = new OreSection
        {
            Text = title,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        if (note != null)
            grid.Controls.Add(new Label { Text = note, AutoSize = true, MaximumSize = new Size(DescriptionWidth, 0), Margin = new Padding(3, 0, 3, 6) });
        group.Controls.Add(grid);
        parent.Controls.Add(group);
        return grid;
    }

    /// <summary>One setting, as in Minecraft's own settings: its name, the control, and a description underneath.</summary>
    private static void AddSetting(TableLayoutPanel grid, string label, Control input, string description)
    {
        input.AccessibleName = label;
        input.Margin = new Padding(3, 2, 3, 4);
        if (input is TextBox or OreChoice) input.Anchor = AnchorStyles.Left | AnchorStyles.Right; // as wide as the section
        else if (!input.AutoSize) input.MinimumSize = input.Size;
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 6, 3, 2) });
        grid.Controls.Add(input);
        grid.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            MaximumSize = new Size(DescriptionWidth, 0),
            ForeColor = Ore.Muted,
            Margin = new Padding(3, 0, 3, 12),
        });
    }

    private static void Select(OreChoice choice, string value)
    {
        var index = choice.Items.ToList().FindIndex(i => i.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (index >= 0) choice.SelectedIndex = index;
    }

    private static string Get(IReadOnlyDictionary<string, string> values, string key, string fallback) =>
        values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

    private static bool IsTrue(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static string Bool(bool value) => value ? "true" : "false";

    private static decimal Clamp(string text, OreNumberBox range, int fallback) =>
        Math.Clamp(int.TryParse(text, out var n) ? n : fallback, range.Minimum, range.Maximum);
}
