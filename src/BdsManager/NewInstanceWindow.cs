namespace BdsManager;

/// <summary>What the window needs to know about this PC and the other instances.</summary>
/// <param name="Interfaces">The network interfaces to choose from, the default one first; empty if there is no choice.</param>
/// <param name="Others">The ports of the other instances.</param>
/// <param name="Free">Ports nobody uses yet.</param>
/// <param name="TcpInUse">Says whether a program on this PC listens on a TCP port.</param>
/// <param name="Firewall">Whether BDS Manager uses the Windows Firewall. If not, it can be turned on here. Null if another firewall decides: then there is no step for it.</param>
/// <param name="FirewallNote">Why BDS Manager makes no firewall rules now, or null if it does.</param>
/// <param name="Source">Looks up, in the background, which official (false) or Preview (true) server there is; null if that isn't known.</param>
/// <param name="Strategies">The backup strategies, the default one first.</param>
internal sealed record NewInstanceSurroundings(IReadOnlyCollection<Instance> All, string InstancesFolder, IReadOnlyList<InterfaceChoice> Interfaces,
    IReadOnlyList<(string Name, InstancePorts Ports)> Others, InstancePorts Free, Func<int, bool> TcpInUse, bool? Firewall, string? FirewallNote,
    Func<bool, Task<ServerSource?>> Source, IReadOnlyList<BackupStrategy> Strategies)
{
    /// <summary>World backups are off: the strategy can't be chosen now, and the instance gets the default one for later.</summary>
    public bool BackupsOff { get; init; }

    /// <summary>The names of the worlds of all instances, so the new one gets a name none of them has.</summary>
    public IReadOnlyCollection<string> Worlds { get; init; } = [];
}

/// <summary>The server a new instance gets.</summary>
/// <param name="Stored">Its package is on this PC already, so nothing has to be downloaded.</param>
/// <param name="Checked">minecraft.net said it is the latest; otherwise it couldn't be asked.</param>
internal sealed record ServerSource(string Version, bool Stored, bool Checked);

/// <summary>The steps of setting up, in their order.</summary>
internal enum SetupStage { Download, Install, Network, Firewall, Players, World, Backups }

/// <summary>
/// Creates a new instance in one window. First it is a checklist: every step is filled in, and Edit unfolds its choices.
/// After Create Instance the same window shows how far it is, then that the instance is ready, with a button to start it.
/// </summary>
internal sealed class NewInstanceWindow : OreForm
{
    /// <summary>What to do once the window is closed after the set-up.</summary>
    public enum After { Close, Start, Back, Network }

    private const int TextWidth = 620, PortsWidth = 300;

    private readonly NewInstanceSurroundings _here;
    private readonly Label _heading = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Font = Ore.Title, Margin = new Padding(2, 0, 2, 6), Visible = false };
    private readonly Label _intro = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Margin = new Padding(2, 0, 2, 10) };
    private readonly LiveScrollPanel _scroller = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _choices = Stack(), _progress = Stack();

    // Instance
    private readonly OreTextBox _name = new() { MaxLength = 80 };
    private readonly OreRadioButton _release = new() { Text = T("Official release (recommended)"), AutoSize = true, Checked = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly OreRadioButton _preview = new() { Text = T("Preview (beta): only for players with Minecraft Preview"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly FlowLayoutPanel _colours = Line();
    private int _colour;
    private readonly Label _path = Note(""), _sourceNote = Note("");
    private readonly Dictionary<bool, ServerSource?> _sources = [];
    private string _place;
    // World
    private readonly OreTextBox _world = new() { MaxLength = 100 };
    private readonly OreTextBox _seed = new() { MaxLength = 100, PlaceholderText = T("Leave blank for a random seed") };
    private readonly OreTextBox _serverName = new() { MaxLength = 100 };
    private readonly OreChoice _gameMode = new("survival", "creative", "adventure");
    private readonly OreChoice _difficulty = new("peaceful", "easy", "normal", "hard") { SelectedIndex = 1 };
    private readonly OreCheckBox _forceGameMode = Switch(T("Always use the game mode above"));
    private readonly OreCheckBox _cheats = Switch(T("Allow cheats and commands"));
    private readonly OreCheckBox _forcePacks = Switch(T("Players must accept the world's texture packs"));
    private readonly OreNumberBox _maxPlayers = new() { Minimum = 1, Maximum = 1000, Value = 10, Width = 150 };
    private readonly OreNumberBox _viewDistance = new() { Minimum = 5, Maximum = 255, Value = 32, Width = 150 };
    private readonly OreNumberBox _tickDistance = new() { Minimum = 4, Maximum = 12, Value = 4, Width = 150 };
    private bool _ownServerName, _following;
    // Players
    private readonly OreCheckBox _allowList = Switch(T("Only players on the allowlist can join"));
    private readonly OreChoice _permission = new(PlayerLists.Visitor, PlayerLists.Member, PlayerLists.Operator) { SelectedIndex = 1 };
    private readonly PlannedPlayersBox _players;
    /// <summary>Shown when Create Instance was clicked with the allowlist on and nobody on it.</summary>
    private readonly Label _emptyAllowList = new()
    {
        Text = T("Nobody can join while the allowlist is on and empty. Add at least one player below, or turn the allowlist off, then click Create Instance again."),
        AutoSize = true, MaximumSize = new Size(640, 0), UseMnemonic = false, ForeColor = Ore.Orange, Font = Ore.Label, Margin = new Padding(3, 2, 3, 6), Visible = false,
    };
    // Network
    private readonly OreNumberBox _tcp = new() { Minimum = 1, Maximum = 65535, Width = 150 };
    private readonly OreTextBox _udp = new() { Width = PortsWidth };
    private readonly OreTextBox _local = new() { Width = PortsWidth, PlaceholderText = T("Same as UDP ports") };
    private readonly OreComboBox _interface = new() { Width = 560, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _effect = Note(""), _clash = Note("", Ore.Orange);
    // Firewall
    private readonly OreCheckBox _firewall = Switch(T("Let players through the Windows Firewall"));
    // Backups
    private readonly OreComboBox _strategy = new() { Width = 560, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _strategyNote = Note("");
    private readonly TableLayoutPanel _ownBackups = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly OreCheckBox _automatic = new() { Text = T("Automatic Backup every"), AutoSize = true, Switch = true, Checked = true };
    private readonly OreNumberBox _minutes = new() { Minimum = BackupStrategy.MinMinutes, Maximum = BackupStrategy.MaxMinutes, Width = 130, AccessibleName = T("Automatic Backup every") };
    private readonly OreComboBox _unit = IntervalBoxes.UnitBox();
    private readonly OreNumberBox _keep = new() { Minimum = 1, Maximum = BackupStrategy.MaxKeep, Width = 130, AccessibleName = T("Total snapshots to retain in Backup chain") };
    private readonly OreRadioButton _incremental = new() { Text = T("Full, then incremental per schedule"), AutoSize = true }, _full = new() { Text = T("Full backups only"), AutoSize = true };
    private readonly OreTextBox _ownName = new() { Width = 360, MaxLength = BackupStrategies.MaxNameLength, AccessibleName = T("Strategy name") };
    private readonly OreCheckBox _ownDefault = Switch(T("Make it the default strategy"));

    private readonly SetupStep _instanceStep = new(T("Instance"), OreIcons.Instances, choices: true), _worldStep = new(T("World"), OreIcons.Worlds, choices: true),
        _playersStep = new(T("Players"), OreIcons.Players, choices: true), _networkStep = new(T("Network"), OreIcons.Router, choices: true),
        _firewallStep = new(T("Windows Firewall"), OreIcons.Permissions, choices: true), _backupsStep = new(T("Backups"), OreIcons.Backups, choices: true);
    private readonly SetupStep[] _steps;

    // After Create Instance
    private readonly Dictionary<SetupStage, SetupStep> _stages = new()
    {
        [SetupStage.Download] = new(T("Get the server"), OreIcons.Updater, choices: false),
        [SetupStage.Install] = new(T("Install the server"), OreIcons.Instances, choices: false),
        [SetupStage.Network] = new(T("Network"), OreIcons.Router, choices: false),
        [SetupStage.Firewall] = new(T("Windows Firewall"), OreIcons.Permissions, choices: false),
        [SetupStage.Players] = new(T("Players and Permissions"), OreIcons.Players, choices: false),
        [SetupStage.World] = new(T("Create the world"), OreIcons.Worlds, choices: false),
        [SetupStage.Backups] = new(T("Backups"), OreIcons.Backups, choices: false),
    };
    private readonly SetupProgress _bar = new() { Dock = DockStyle.Fill, Margin = new Padding(2, 6, 2, 10) };
    private readonly Label _notes = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(2, 4, 2, 4), Visible = false };
    private readonly List<SetupStage> _order = []; // the steps there are
    private readonly List<string> _noted = [];
    private TaskCompletionSource<After> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private After _after;
    private SetupStage? _stage;
    private bool _placed, _finished, _checking;
    /// <summary>Create Instance opened a step to fix something in it: Continue goes back to all the steps, not on to the next one.</summary>
    private bool _backToOverview;

    private readonly OreButton _create = new() { Text = T("Create Instance"), OtherTexts = [T("Continue")], AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _cancel = new() { Text = T("Cancel"), AutoSize = true };
    private readonly OreButton _start = new() { Text = T("Start Server"), AutoSize = true, Kind = ButtonKind.Primary, Visible = false };
    private readonly OreButton _network = new() { Text = T("Go to Network Settings"), AutoSize = true, Visible = false };
    private readonly OreButton _back = new() { Text = T("Back to the Choices"), AutoSize = true, Visible = false };
    /// <summary>Left of Continue, while a step after the first one is open: opens the step before it.</summary>
    private readonly OreButton _previous = new() { Text = T("Back"), AutoSize = true, Visible = false, AccessibleDescription = T("Open the step before this one") };

    /// <summary>It is being set up, so the window only hides when it is closed.</summary>
    public bool Working { get; private set; }

    /// <summary>How high the inside of the window is, at 96 dpi. The New World window is this high at most.</summary>
    internal const int ClientHeight = 660;

    public NewInstanceWindow(NewInstanceSurroundings here, Icon icon)
    {
        _here = here;
        _players = new PlannedPlayersBox(() => _permission.SelectedItem) { World = () => _world.Text, AllowList = () => _allowList.Checked, SetAllowList = on => _allowList.Checked = on };
        _place = here.InstancesFolder;
        var firewall = here.Firewall != null;
        _steps = [_instanceStep, _worldStep, _playersStep, _networkStep, .. firewall ? [_firewallStep] : Array.Empty<SetupStep>(), .. here.BackupsOff ? Array.Empty<SetupStep>() : [_backupsStep]];
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("New Instance");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(760, ClientHeight);
        MinimumSize = new Size(700, 420);

        BuildInstance();
        BuildWorld();
        BuildPlayers();
        BuildNetwork();
        if (firewall) BuildFirewall();
        BuildBackups();
        foreach (var step in _steps)
        {
            step.Toggled += s => { _backToOverview = false; Toggle(s); };
            _choices.Controls.Add(step);
        }
        _progress.Controls.Add(_bar);
        foreach (var (stage, step) in _stages)
        {
            if (!firewall && stage == SetupStage.Firewall || here.BackupsOff && stage == SetupStage.Backups) continue; // nothing about backups while they are off
            _order.Add(stage);
            _progress.Controls.Add(step);
        }
        _progress.Controls.Add(_notes);

        var page = Stack();
        page.Dock = DockStyle.Top;
        page.Padding = new Padding(16, 14, 16, 4);
        page.Controls.AddRange([_heading, _intro, _choices, _progress]);
        _scroller.Controls.Add(page);

        _cancel.Anchor = AnchorStyles.Right;
        var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        left.Controls.AddRange([_previous, _create, _start, _network, _back]);
        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 8, 12, 10) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(left, 0, 0);
        footer.Controls.Add(_cancel, 1, 0);
        Controls.Add(_scroller);
        Controls.Add(footer);

        _create.Click += (_, _) => { if (OpenStep is { } step) Continue(step); else Accept(); };
        _cancel.Click += (_, _) => Close();
        _start.Click += (_, _) => CloseWith(After.Start);
        _network.Click += (_, _) => CloseWith(After.Network);
        _back.Click += (_, _) => CloseWith(After.Back);
        _previous.Click += (_, _) => Previous();
        _world.Text = WorldNames.Suggest(here.Worlds); // "World 1", or the next number no world has
        _name.Text = Instances.SuggestName(here.All, here.InstancesFolder);
        ShowChoices();
        ResumeLayout(performLayout: true);
    }

    // ───────────────────────────── Building the steps ─────────────────────────────

    private static TableLayoutPanel Stack()
    {
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return stack;
    }

    private static OreCheckBox Switch(string text) => new() { Text = text, AutoSize = true, Switch = true };

    private static Label Note(string text, Color? colour = null) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), ForeColor = colour ?? Ore.Muted, UseMnemonic = false, Margin = new Padding(3, 2, 3, 4) };

    private static FlowLayoutPanel Line(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var control in controls) control.Anchor = AnchorStyles.Left;
        row.Controls.AddRange(controls);
        return row;
    }

    private static Label Say(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(4, 3, 8, 3), UseMnemonic = false };

    /// <summary>A choice: its name, the control and what it does.</summary>
    private static void Add(SetupStep step, string label, Control input, string? note = null)
    {
        if (input is not (CheckBox or RadioButton)) input.AccessibleName = label; // those say what they are for themselves
        if (input is OreChoice or OreComboBox or OreTextBox { Width: not PortsWidth }) input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        step.Body.Controls.Add(new Label { Text = label, AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 8, 3, 2), UseMnemonic = false });
        step.Body.Controls.Add(input);
        if (note != null) step.Body.Controls.Add(Note(note));
    }

    private void BuildInstance()
    {
        var other = new OreButton { Text = T("Other Place…"), AutoSize = true };
        other.Click += (_, _) => ChoosePlace();
        Add(_instanceStep, T("Instance name"), _name);
        _colour = InstanceColours.Next(_here.All);
        foreach (var i in InstanceColours.Shown)
        {
            var colour = i;
            var swatch = new ColourSwatch { Colour = InstanceColours.All[i], Chosen = i == _colour, AccessibleName = InstanceColours.NameOf(i), Size = new Size(28, 28), Margin = new Padding(2) };
            swatch.Click += (_, _) => ChooseColour(colour);
            _colours.Controls.Add(swatch);
        }
        Add(_instanceStep, T("Colour"), _colours, T("Marks this instance everywhere in BDS Manager. The first instance is white; each one after it gets the next colour in the list that is still free."));
        Add(_instanceStep, T("Version"), _release);
        _instanceStep.Body.Controls.Add(_preview);
        _instanceStep.Body.Controls.Add(_sourceNote);
        Add(_instanceStep, T("Installed in this folder"), _path);
        _instanceStep.Body.Controls.Add(other);
        _name.TextChanged += (_, _) => Check();
        _preview.CheckedChanged += (_, _) => { Check(); LookUpSource(); };
    }

    private void ChooseColour(int colour)
    {
        _colour = colour;
        foreach (var swatch in _colours.Controls.OfType<ColourSwatch>())
        {
            swatch.Chosen = swatch.Colour == InstanceColours.All[colour];
            swatch.Invalidate();
        }
        Check();
    }

    private void BuildWorld()
    {
        Add(_worldStep, T("World name"), _world);
        Add(_worldStep, T("Seed"), _seed, T("Decides how the terrain is generated: a number or any text."));
        Add(_worldStep, T("Game mode"), _gameMode);
        _worldStep.Body.Controls.Add(_forceGameMode);
        Add(_worldStep, T("Difficulty"), _difficulty);
        Add(_worldStep, T("Cheats"), _cheats, T("Players with permission can use commands such as /gamemode, /give and /time. This turns achievements off in this world."));
        Add(_worldStep, T("Server name"), _serverName, T("What players see in their server list."));
        Add(_worldStep, T("Max players"), _maxPlayers);
        Add(_worldStep, T("Force texture packs"), _forcePacks);
        Add(_worldStep, T("View distance"), _viewDistance, T("How far players can see, in chunks of 16 blocks. More needs more memory and bandwidth."));
        Add(_worldStep, T("Tick distance"), _tickDistance, T("How many chunks around each player stay active. More makes the server work harder."));
        _world.TextChanged += (_, _) => Check();
        _serverName.TextChanged += (_, _) => { _ownServerName |= !_following; Check(); };
        _seed.TextChanged += (_, _) => Check();
        _maxPlayers.ValueChanged += (_, _) => Check();
        foreach (var option in _gameMode.Controls.OfType<RadioButton>().Concat(_difficulty.Controls.OfType<RadioButton>())) option.CheckedChanged += (_, _) => { _players.ShowAgain(); Check(); };
    }

    private void BuildPlayers()
    {
        Add(_playersStep, T("Allow list"), _allowList);
        _playersStep.Body.Controls.Add(_emptyAllowList);
        _playersStep.Body.Controls.Add(_players.ImportPanel); // the import: a switch, with its button beside it
        Add(_playersStep, T("Default Player Permission"), _permission, T("What players can do unless they have a permission of their own."));
        _playersStep.Body.Controls.Add(new Label { Text = T("Add players"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 8, 3, 2), UseMnemonic = false });
        _playersStep.Body.Controls.Add(_players);
        _players.Changed += Check;
        _allowList.CheckedChanged += (_, _) => Check();
        foreach (var option in _permission.Controls.OfType<RadioButton>()) option.CheckedChanged += (_, _) => Check();
    }

    /// <summary>Makes the list of players what the import window had when its changes were applied.</summary>
    internal void TakeImport(IReadOnlyList<PlannedPlayer> players, int nameless, bool allowList) => _players.TakeImport(players, nameless, allowList);

    private void BuildNetwork()
    {
        if (_here.Interfaces.Count > 0)
        {
            Add(_networkStep, T("Network interface"), _interface);
            _networkStep.Body.Controls.Add(_effect);
            _interface.Items.AddRange([.. _here.Interfaces.Select(i => i.Name)]);
            _interface.SelectedIndex = 0;
            _interface.SelectedIndexChanged += (_, _) => Check();
        }
        _tcp.Value = _here.Free.Tcp;
        _udp.Text = _here.Free.Udp?.ToString() ?? "";
        Add(_networkStep, T("Server port, TCP"), _tcp);
        Add(_networkStep, T("UDP ports"), _udp, T("Players connect through these: a range such as 19135-19155, or a single port."));
        Add(_networkStep, T("Local ports"), _local, T("Only if your router sends the UDP ports to other ports on this PC."));
        _networkStep.Body.Controls.Add(_clash);
        _networkStep.Body.Controls.Add(Note(T("BDS Manager filled in free ports. For players from the internet, your router needs a rule for them: the Network Settings page helps with that.")));
        if (_here is { Firewall: null, FirewallNote: { } firewall }) _networkStep.Body.Controls.Add(Note(firewall)); // there is no step for it then
        _tcp.ValueChanged += (_, _) => Check();
        _udp.TextChanged += (_, _) => Check();
        _local.TextChanged += (_, _) => Check();
    }

    private void BuildFirewall()
    {
        _firewall.Checked = _here.Firewall == true;
        _firewall.Margin = new Padding(3, 8, 3, 4);
        _firewallStep.Body.Controls.Add(_firewall);
        if (_here is { Firewall: false, FirewallNote: { } now })
        {
            _firewallStep.Body.Controls.Add(Note(now));
            _firewallStep.Body.Controls.Add(Note(T("Turned on here, BDS Manager uses the Windows Firewall from now on, for all instances.")));
        }
        _firewallStep.Body.Controls.Add(Note(T("BDS Manager adds rules for the ports of this instance, only for its own server program. Rules of other instances stay as they are.")));
        if (!FirewallRules.IsAdministrator())
            _firewallStep.Body.Controls.Add(Note(T("During the set-up, Windows asks whether Windows PowerShell may make changes. That is BDS Manager setting the Windows Firewall rules, so players can connect to the new server.")));
        _firewall.CheckedChanged += (_, _) => Check();
    }

    private void BuildBackups()
    {
        for (var i = 0; i < _here.Strategies.Count; i++)
        {
            var name = _here.Strategies[i].Name;
            _strategy.Items.Add(i == 0 && !BackupStrategies.SaysDefault(name) ? T($"{name} (default)") : name);
        }
        _strategy.Items.Add(T("Custom (create new)"));
        var start = BackupStrategies.First();
        IntervalBoxes.Show(_minutes, _unit, start);
        _keep.Value = start.Keep;
        (start.Incremental ? _incremental : _full).Checked = true;
        _ownBackups.Controls.Add(Line(Say(T("Strategy name:")), _ownName));
        _ownBackups.Controls.Add(Note(T("It is saved as a backup strategy with this name, which other instances can use too. Without a name, it gets the name of the instance.")));
        _ownBackups.Controls.Add(_ownDefault);
        _ownBackups.Controls.Add(Note(T("The default strategy is for new instances, and for every instance without one of its own, with all their worlds. You can change it on the Backups page.")));
        _ownBackups.Controls.Add(Line(_automatic, _minutes, _unit, Say(T("while the server is running"))));
        _ownBackups.Controls.Add(Line(IntervalBoxes.Retain(), _keep));
        _ownBackups.Controls.Add(Line(_incremental, _full));
        Add(_backupsStep, T("Backup strategy"), _strategy);
        _backupsStep.Body.Controls.Add(_strategyNote);
        _backupsStep.Body.Controls.Add(_ownBackups);
        _strategy.SelectedIndex = BackupStrategies.ForNewInstance(_here.Strategies); // no backups until the user chooses them
        _strategy.Enabled = _ownBackups.Enabled = !_here.BackupsOff;
        _strategy.SelectedIndexChanged += (_, _) =>
        {
            Check();
            if (OwnBackups && IsHandleCreated) BeginInvoke(() => _scroller.ScrollControlIntoView(_ownBackups)); // the step is the last one
        };
        _automatic.CheckedChanged += (_, _) => Check();
        _incremental.CheckedChanged += (_, _) => Check();
        _minutes.ValueChanged += (_, _) => Check();
        _unit.SelectedIndexChanged += (_, _) => Check();
        _keep.ValueChanged += (_, _) => Check();
        _ownName.TextChanged += (_, _) => Check();
        _ownDefault.CheckedChanged += (_, _) => Check();
    }

    // ───────────────────────────── The choices ─────────────────────────────

    private string InstanceName => _name.Text.Trim();
    private bool OwnBackups => _strategy.SelectedIndex == _here.Strategies.Count;

    /// <summary>All that is chosen now. Only to be used while nothing is wrong with it.</summary>
    public InstancePlan Plan()
    {
        static string Bool(bool on) => on ? "true" : "false";
        UdpPortRange.TryParse(_udp.Text, out var udp, out _);
        if (!UdpPortRange.TryParse(_local.Text, out var local, out _)) local = udp;
        var settings = new Dictionary<string, string>
        {
            [NewWorldDialog.ServerName] = _serverName.Text.Trim(),
            [NewWorldDialog.GameMode] = _gameMode.SelectedItem,
            [NewWorldDialog.ForceGameMode] = Bool(_forceGameMode.Checked),
            [NewWorldDialog.Difficulty] = _difficulty.SelectedItem,
            [NewWorldDialog.AllowCheats] = Bool(_cheats.Checked),
            [NewWorldDialog.MaxPlayers] = $"{(int)_maxPlayers.Value}",
            [NewWorldDialog.AllowList] = Bool(_allowList.Checked),
            [NewWorldDialog.DefaultPermission] = _permission.SelectedItem,
            [NewWorldDialog.ForceTexturePacks] = Bool(_forcePacks.Checked),
            [NewWorldDialog.ViewDistance] = $"{(int)_viewDistance.Value}",
            [NewWorldDialog.TickDistance] = $"{(int)_tickDistance.Value}",
        };
        return new InstancePlan(InstanceName, Path.Combine(_place, InstanceName), _preview.Checked, _world.Text.Trim(), _seed.Text.Trim(), settings, [.. _players.Players],
            _interface.SelectedIndex < 0 ? null : _here.Interfaces[_interface.SelectedIndex].Adapter,
            new InstancePorts((int)_tcp.Value, null, udp, local, false), _here.Firewall != null && _firewall.Checked,
            _strategy.SelectedIndex > 0 && !OwnBackups ? _here.Strategies[_strategy.SelectedIndex].Name : null, OwnBackups ? OwnStrategy() : null, _colour, OwnBackups && _ownDefault.Checked);
    }

    /// <summary>The name typed for the own strategy; empty for the name of the instance.</summary>
    private string OwnName => _ownName.Text.Trim();

    private BackupStrategy OwnStrategy()
    {
        const int most = BackupStrategies.MaxNameLength - 5; // room for a number
        var name = InstanceName.Length > most ? InstanceName[..most].Trim() : InstanceName;
        return new BackupStrategy
        {
            Name = OwnName.Length > 0 ? OwnName : WorldImport.FreeName(name, n => BackupStrategies.Named(_here.Strategies, n) != null),
            Automatic = _automatic.Checked, Minutes = IntervalBoxes.Minutes(_minutes, _unit), Unit = IntervalBoxes.Unit(_unit), Keep = (int)_keep.Value, Incremental = _incremental.Checked,
        };
    }

    /// <summary>Finds out, without keeping the user waiting, which version there is and whether it is on this PC already.</summary>
    private async void LookUpSource()
    {
        var preview = _preview.Checked;
        if (_sources.ContainsKey(preview)) return;
        try
        {
            var source = await _here.Source(preview);
            if (IsDisposed) return;
            _sources[preview] = source;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // creating the instance says what is wrong
        Check();
    }

    private static string SourceText(ServerSource source)
    {
        var version = source.Version;
        return !source.Stored ? T($"Version {version} is downloaded from minecraft.net and kept for other new instances.")
            : source.Checked ? T($"The latest version, {version}, is on this PC already, so nothing has to be downloaded.")
            : T($"Couldn't ask minecraft.net for the latest version, so version {version} from this PC is used.");
    }

    private string? InstanceProblem()
    {
        try { return Instances.Problem(_here.All, _place, InstanceName, _here.InstancesFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return ex.Message; }
    }

    private string? WorldProblem() =>
        WorldNames.Validate(_world.Text.Trim()) ?? WorldNames.ValidateSeed(_seed.Text.Trim()) ??
        (_serverName.Text.Trim().Length == 0 ? T("Enter a server name.") : _serverName.Text.Contains(';') ? T("The server name can't contain a semicolon (;).") : null);

    private string? NetworkProblem()
    {
        if (!UdpPortRange.TryParse(_udp.Text, out var udp, out var problem)) return T($"UDP ports: " + $"{problem}");
        if (_local.Text.Trim().Length == 0) return null;
        if (!UdpPortRange.TryParse(_local.Text, out var local, out problem)) return T($"Local ports: " + $"{problem}");
        return local.End - local.Start == udp.End - udp.Start ? null : T($"The local ports must be the same number of ports as the UDP ports ({udp.End - udp.Start + 1}).");
    }

    /// <summary>Who else uses the ports. That is allowed, but not at the same time.</summary>
    private string? PortsClash()
    {
        var ports = Plan().Ports;
        foreach (var (name, others) in _here.Others)
            if (ports.ClashesWith(others) is { Count: > 0 } clashes)
            {
                var same = string.Join(", ", clashes);
                return T($"\"{name}\" uses {same} too, so the two can't run at the same time.");
            }
        return _here.TcpInUse(ports.Tcp) ? T($"Another program on this PC uses TCP {ports.Tcp}.") : null;
    }

    /// <summary>Shows on each step what is chosen, or what is wrong with it.</summary>
    private void Check()
    {
        if (_checking) return;
        _checking = true;
        try { ShowSteps(); }
        finally { _checking = false; }
    }

    private void ShowSteps()
    {
        const string dot = "  ·  ";
        static void Tell(SetupStep step, string? problem, string summary, string? warning = null) =>
            step.Show(problem != null ? SetupState.Problem : warning != null ? SetupState.Warning : SetupState.Ready, problem ?? warning ?? summary);

        var named = WorldNames.Validate(InstanceName) == null;
        if (named)
        {
            _following = true;
            if (!_ownServerName) _serverName.Text = InstanceName.Replace(";", "");
            _following = false;
        }
        Controls.OfType<TitleStrip>().FirstOrDefault()?.ShowInstances([(InstanceName, InstanceColours.All[_colour])]);
        _path.Text = named ? Path.Combine(_place, InstanceName) : _place;
        var source = _sources.GetValueOrDefault(_preview.Checked);
        _sourceNote.Text = source != null ? SourceText(source) : _sources.ContainsKey(_preview.Checked) ? T("Couldn't ask minecraft.net for the latest version. It is tried again when you create the instance.") : T("Checking minecraft.net for the latest version…");
        Tell(_instanceStep, InstanceProblem(), InstanceName + dot + (_preview.Checked ? T("Preview (beta)") : T("Official release")) +
            (source == null ? "" : $" {source.Version}" + (source.Stored ? dot + T("no download needed") : "")) + dot + _path.Text);

        var most = (int)_maxPlayers.Value;
        Tell(_worldStep, WorldProblem(), string.Join(dot, _world.Text.Trim(), Lang.Value(_gameMode.SelectedItem), Lang.Value(_difficulty.SelectedItem),
            _seed.Text.Trim() is { Length: > 0 } seed ? T("Seed") + $" {seed}" : T("Random seed"), T($"Up to {most} players")));

        var summary = (_allowList.Checked ? T("Only players on the allowlist can join") : T("Everyone can join")) + dot + T("Default") + ": " + Lang.Value(_permission.SelectedItem);
        if (_players.Players.Count > 0) summary += dot + PlayerLists.NameList([.. _players.Players.Select(p => p.Name)], 3);
        _emptyAllowList.Visible &= EmptyAllowList; // gone once a player is added or the allowlist is off
        Tell(_playersStep, null, summary, EmptyAllowList ? T("The allowlist is on but empty, so nobody can join yet. Add players to it.") : null);

        var network = NetworkProblem();
        var clash = network == null ? PortsClash() : null;
        _clash.Text = clash ?? "";
        _clash.Visible = clash != null;
        var via = "";
        if (_interface.SelectedIndex >= 0)
        {
            var chosen = _here.Interfaces[_interface.SelectedIndex];
            (_effect.Text, _effect.ForeColor) = (chosen.Effect, chosen.Colour);
            via = dot + chosen.Name;
        }
        var tcp = (int)_tcp.Value;
        Tell(_networkStep, network, $"TCP {tcp}{dot}UDP {_udp.Text.Trim()}{via}", clash);

        var ports = $"TCP {tcp}, UDP {(_local.Text.Trim() is { Length: > 0 } own ? own : _udp.Text.Trim())}";
        if (_firewall.Checked) _firewallStep.Show(SetupState.Ready, T($"Adds rules for {ports}"));
        else _firewallStep.Show(SetupState.Skipped, T("No rules, so players may not be able to connect"));

        var strategy = OwnBackups ? OwnStrategy() : _here.Strategies[Math.Max(0, _strategy.SelectedIndex)];
        _ownBackups.Visible = OwnBackups;
        _minutes.Enabled = _unit.Enabled = _automatic.Checked;
        _strategyNote.Text = strategy.Summary();
        _strategyNote.Visible = !OwnBackups;
        if (OwnBackups && OwnName.Length == 0) _ownName.PlaceholderText = _ownDefault.Checked ? T("Required for a default strategy") : strategy.Name; // the name it gets
        var taken = !OwnBackups ? null
            : OwnName.Length > 0 ? BackupStrategies.NameProblem(_here.Strategies, OwnName)
            : _ownDefault.Checked ? T("Enter a name for the strategy: a default strategy needs a name of its own.") : null;
        var name = strategy.Name;
        var label = !OwnBackups ? name : _ownDefault.Checked ? T($"New default strategy \"{name}\"") : T($"New strategy \"{name}\"");
        if (_here.BackupsOff) _backupsStep.Show(SetupState.Skipped, T("World backups are off: no backup is made, and the existing ones are kept"));
        else if (taken != null) _backupsStep.Show(SetupState.Problem, taken);
        else _backupsStep.Show(strategy.Off ? SetupState.Skipped : SetupState.Ready, label + dot + strategy.Summary());

        // While a step is being edited the button is Continue: back to the list of all steps. Create Instance is there.
        var text = OpenStep != null ? T("Continue") : T("Create Instance");
        if (_create.Text != text) _create.Text = text;
        _create.Enabled = OpenStep != null || _steps.All(s => s.State != SetupState.Problem);
        // Back: not at the first step, nor with all the steps folded in.
        _previous.Visible = !Working && !_finished && OpenStep is { } open && Array.IndexOf(_steps, open) > 0;
        if (Working || _finished) return; // the line on top says how the set-up goes
        // A small subheading over the steps; in green once all of them are folded in and Create Instance can be clicked.
        var ready = OpenStep == null && _create.Enabled;
        var line = ready ? T("Ready to create…") : T("Configure Your Instance…");
        if (_intro.Text != line) _intro.Text = line;
        (_intro.Font, _intro.ForeColor) = (Ore.Label, ready ? Ore.Green : Ore.Muted);
    }

    /// <summary>The step that is being edited.</summary>
    private SetupStep? OpenStep => _steps.FirstOrDefault(s => s.Open);

    /// <summary>Back: opens the step before the one that is open.</summary>
    private void Previous()
    {
        if (OpenStep is not { } step || Array.IndexOf(_steps, step) is var at && at <= 0) return;
        _backToOverview = false;
        Toggle(_steps[at - 1]);
    }

    /// <summary>Opens the next step. After the last one, it closes, so all the steps are in view again, with Create Instance.</summary>
    private void Continue(SetupStep step)
    {
        if (step == _playersStep && !_players.AddPending()) return; // a gamertag is typed, and something is wrong with it
        var next = Array.IndexOf(_steps, step) + 1;
        if (!_backToOverview && next > 0 && next < _steps.Length)
        {
            Toggle(_steps[next]);
            return;
        }
        _backToOverview = false;
        Toggle(step);
        _scroller.AutoScrollPosition = Point.Empty;
        ActiveControl = _create;
    }

    private void Toggle(SetupStep step)
    {
        var open = !step.Open;
        SuspendLayout();
        foreach (var other in _steps) other.Open = other == step && open;
        ResumeLayout(performLayout: true);
        Check();
        if (!open) return;
        if (step == _playersStep) _players.FitColumns(); // it has its width now
        step.Body.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
        _scroller.AutoScrollPosition = Point.Empty; // what follows is from the top
        if (step == _steps[0]) return; // the first one is in view from the top, with the subheading over it
        _scroller.AutoScrollPosition = new Point(0, _scroller.PointToClient(step.PointToScreen(Point.Empty)).Y - LogicalToDeviceUnits(8));
    }

    private void ChoosePlace()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Choose an empty folder for the new instance, or where to create its folder"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(_place) ? _place : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dialog.SelectedPath;
        try
        {
            // An empty folder, such as one just made in the dialog, is taken to be the server's own.
            if (Path.GetDirectoryName(chosen) is { } parent && !Instances.Same(chosen, _here.InstancesFolder) && !Directory.EnumerateFileSystemEntries(chosen).Any())
                (_place, _name.Text) = (parent, Path.GetFileName(chosen));
            else _place = chosen;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _place = chosen; } // the step says what is wrong
        Check();
    }

    /// <summary>Enter adds the gamertag that is being typed. It is no shortcut for Create Instance, so a download never starts by accident.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Enter && _players.Typing) _players.AddTyped();
        else if (keyData == Keys.Escape) { if (!Working) Close(); }
        else return base.ProcessDialogKey(keyData);
        return true;
    }

    /// <summary>The allowlist is on and nobody is on it, so nobody could join.</summary>
    private bool EmptyAllowList => _allowList.Checked && !_players.Players.Any(p => p.Allowlisted);

    private void Accept()
    {
        if (!_players.AddPending()) // typed, but not added yet
        {
            if (!_playersStep.Open) Toggle(_playersStep);
            _backToOverview = true;
            return;
        }
        if (EmptyAllowList)
        {
            _emptyAllowList.Visible = true;
            _backToOverview = true;
            if (!_playersStep.Open) Toggle(_playersStep);
            else _players.Focus();
            return;
        }
        Check();
        if (_create.Enabled) DialogResult = DialogResult.OK;
    }

    // ───────────────────────────── Setting up ─────────────────────────────

    /// <summary>Back to the checklist, with everything as it was chosen.</summary>
    public void ShowChoices()
    {
        (Working, _finished, _stage) = (false, false, null);
        DialogResult = DialogResult.None;
        _heading.Visible = false;
        (_choices.Visible, _progress.Visible) = (true, false);
        (_create.Visible, _start.Visible, _back.Visible, _network.Visible) = (true, false, false, false);
        _cancel.Text = T("Cancel");
        Check();
    }

    /// <summary>The instance is being created: the window shows how far it is. It can't be closed until the set-up has ended.</summary>
    public void ShowProgress()
    {
        (Working, _finished, _stage, _after) = (true, false, null, After.Close);
        DialogResult = DialogResult.None;
        _closed = new TaskCompletionSource<After>(TaskCreationOptions.RunContinuationsAsynchronously);
        _noted.Clear();
        _notes.Visible = false;
        var name = InstanceName;
        _heading.Text = T($"Setting up \"{name}\"");
        _heading.ForeColor = Ore.Text;
        _heading.Visible = true;
        _intro.Text = T("Please wait: this window can be closed once the set-up is done.");
        (_intro.Font, _intro.ForeColor) = (Ore.Body, Ore.Text);
        foreach (var stage in _stages.Values) stage.Show(SetupState.Waiting, "");
        (_choices.Visible, _progress.Visible) = (false, true);
        (_create.Visible, _start.Visible, _back.Visible, _network.Visible) = (false, false, false, false);
        _previous.Visible = false;
        _bar.Start(_order.Count);
        _cancel.Text = T("Close");
        _cancel.Enabled = false; // until the set-up has ended
        _scroller.AutoScrollPosition = Point.Empty;
        FitHeight();
    }

    public void Begin(SetupStage stage, string text = "")
    {
        if (Visible) FitHeight(); // it may have been hidden when the set-up began
        _stage = stage;
        _stages[stage].Show(SetupState.Working, text);
        if (_order.IndexOf(stage) is >= 0 and var i) _bar.Begin(i, _stages[stage].Title);
    }

    /// <summary>What goes on in the step that is being done.</summary>
    public void Status(string text, bool marquee, int? percent)
    {
        if (!Working || _stage is not { } stage) return;
        _stages[stage].Show(SetupState.Working, text);
        if (!marquee && percent is { } part) _bar.Part(part);
    }

    public void End(SetupStage stage, string text, SetupState state = SetupState.Done)
    {
        _stages[stage].Show(state, text);
        if (state != SetupState.Failed && _order.IndexOf(stage) is >= 0 and var i) _bar.End(i);
        if (_stage == stage) _stage = null;
    }

    /// <summary>Something the user should know at the end; it doesn't stop the set-up.</summary>
    public void Warn(SetupStage stage, string text, string note)
    {
        End(stage, text, SetupState.Warning);
        _noted.Add(note);
    }

    /// <summary>All steps are done.</summary>
    public void Succeed(string text)
    {
        var name = InstanceName;
        _heading.Text = T($"\"{name}\" is ready");
        _heading.ForeColor = Ore.Green;
        _bar.Finish(succeeded: true);
        _start.Visible = true;
        _network.Visible = _stages[SetupStage.Firewall].State == SetupState.Warning; // the rules are set there
        Finish(text);
        _start.Focus();
    }

    /// <param name="canGoBack">Nothing is left of it, so it can be tried again with other choices.</param>
    public void Fail(string text, bool canGoBack)
    {
        if (_stage is { } stage) End(stage, T("Failed"), SetupState.Failed);
        foreach (var step in _stages.Values.Where(s => s.State == SetupState.Waiting)) step.Show(SetupState.Skipped, "");
        var name = InstanceName;
        _heading.Text = T($"\"{name}\" could not be set up");
        _heading.ForeColor = Ore.Red;
        _bar.Finish(succeeded: false);
        _back.Visible = canGoBack;
        Finish(text);
    }

    private void Finish(string text)
    {
        (Working, _finished) = (false, true);
        _cancel.Enabled = true;
        _intro.Text = text;
        _notes.Text = string.Join("\n\n", _noted);
        _notes.Visible = _noted.Count > 0;
        if (!Visible) Show();
        Activate();
        FitHeight();
    }

    /// <summary>Makes the window taller, as far as the screen allows, so that all the steps of the set-up show without scrolling.</summary>
    private void FitHeight()
    {
        if (!IsHandleCreated || _scroller.Controls.Count == 0) return;
        _scroller.PerformLayout();
        var page = _scroller.Controls[0];
        var need = page.GetPreferredSize(new Size(_scroller.ClientSize.Width, 0)).Height - _scroller.ClientSize.Height;
        if (need <= 0) return;
        var area = Screen.FromControl(this).WorkingArea;
        var height = Math.Min(Height + need, area.Height);
        SetBounds(Left, Math.Max(area.Top, Math.Min(Top, area.Bottom - height)), Width, height);
    }

    /// <summary>Waits until the user closes the window after the set-up.</summary>
    public Task<After> ClosedAsync() => _closed.Task;

    private void CloseWith(After after)
    {
        _after = after;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (Working && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // not before the set-up has ended
            base.OnFormClosing(e);
            return;
        }
        if (_finished && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // Back shows it again; otherwise MainForm disposes of it
            Hide();
            if (_finished) _closed.TrySetResult(_after);
        }
        base.OnFormClosing(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && (Working || _finished)) BeginInvoke(FitHeight); // after its layout
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_placed) return;
        _placed = true;
        Height = Math.Min(Height, Screen.FromControl(this).WorkingArea.Height);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
        ActiveControl = _create;
        Check(); // the strip on top is there now
        LookUpSource();
        // It opens at the first step, for editing; Continue goes from step to step, and after the last one to all of them with Create Instance.
        if (OpenStep == null && !Working) Toggle(_steps[0]);
    }
}
