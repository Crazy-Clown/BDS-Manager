namespace BdsManager;

/// <summary>What the window needs to know about the instance the world is created in.</summary>
/// <param name="Taken">Names in the world list that have no files yet, so can't be used either.</param>
/// <param name="Values">What the settings start with: server.properties, overlaid with the gameplay settings of the last new world.</param>
/// <param name="Remembered"><paramref name="Values"/> includes settings of the last new world.</param>
/// <param name="Running">Its server runs now, also if BDS Manager didn't start it.</param>
/// <param name="OwnPlayers">Each world has its own allowlist and permissions.</param>
/// <param name="Listed">Who is on the allowlist now.</param>
/// <param name="Permitted">How many players have a permission now.</param>
/// <param name="Clash">Says which other server that runs now uses the same ports, or null.</param>
internal sealed record NewWorldFacts(string Instance, Color Colour, string WorldsDirectory, IReadOnlyCollection<string> Taken, IReadOnlyDictionary<string, string> Values, bool Remembered,
    bool Running, bool OwnPlayers, IReadOnlyList<string> Listed, int Permitted,
    string? Clash)
{
    /// <summary>The world it is a copy of, or null for a new world.</summary>
    public WorldCopySource? Copy { get; init; }
}

/// <summary>The world that Copy World copies.</summary>
/// <param name="Folder">Its folder, which is copied.</param>
/// <param name="Seed">Its seed: the copy has the same terrain, so it can't be changed.</param>
/// <param name="InUse">The server has it open now, so it is stopped before copying, for a clean copy.</param>
internal sealed record WorldCopySource(string Name, string Folder, string Seed, bool InUse);

/// <summary>What happens with the world after it is in the list.</summary>
internal enum NewWorldUse { ListOnly, Start }

/// <summary>Everything that was chosen for a new world.</summary>
/// <param name="Settings">For server.properties, without its name and its seed.</param>
/// <param name="StartEmpty">Its own allowlist and permissions start without the players of the current world.</param>
internal sealed record NewWorldPlan(string Name, string Seed, IReadOnlyDictionary<string, string> Settings,
    IReadOnlyList<PlannedPlayer> Players, bool StartEmpty, NewWorldUse Use)
{
    public List<AllowlistEntry> Allowlist() => [.. Players.Where(p => p.Allowlisted).Select(p => new AllowlistEntry(p.Name, p.Xuid, false))];

    /// <summary>Permissions other than the default one. They are set as soon as the player joins.</summary>
    public Dictionary<string, string?> Permissions()
    {
        var normal = Settings.GetValueOrDefault(NewWorldDialog.DefaultPermission, PlayerLists.Member);
        return Players.Where(p => p.Permission != null && p.Permission != normal).ToDictionary(p => p.Name, p => (string?)p.Permission, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>What is done to create a world, in its order.</summary>
internal enum NewWorldStage { List, Players, Stop, Load, Start }

/// <summary>
/// Creates a new world in one window, which asks at once what would otherwise take a window each: its settings, who may
/// join, and whether it is loaded, created and started. Then it shows how far it is.
/// </summary>
internal sealed class NewWorldWindow : WizardWindow<NewWorldStage>
{
    private readonly NewWorldFacts _facts;
    // World
    private readonly OreTextBox _name = new() { Width = 520, MaxLength = 100 };
    private readonly OreTextBox _seed = new() { Width = 520, MaxLength = 100, PlaceholderText = T("Leave blank for a random seed") };
    private readonly OreChoice _gameMode = new("survival", "creative", "adventure");
    private readonly OreChoice _difficulty = new("peaceful", "easy", "normal", "hard");
    private readonly OreCheckBox _forceGameMode = Switch(T("Always use the game mode above"));
    private readonly OreCheckBox _cheats = Switch(T("Allow cheats and commands"));
    private readonly OreCheckBox _forcePacks = Switch(T("Players must accept the world's texture packs"));
    private readonly OreNumberBox _viewDistance = new() { Minimum = 5, Maximum = 255, Width = 150 };
    private readonly OreNumberBox _tickDistance = new() { Minimum = 4, Maximum = 12, Width = 150 };
    // Players
    private readonly OreCheckBox _allowList = Switch(T("Only players on the allowlist can join"));
    private readonly OreChoice _permission = new(PlayerLists.Visitor, PlayerLists.Member, PlayerLists.Operator);
    private readonly OreRadioButton _copyPlayers, _noPlayers = Option(T("Start with an empty allowlist and no permissions"));
    private readonly PlannedPlayersBox _players;
    private readonly Label _listed = Note("");
    private readonly TableLayoutPanel _adding = Stack();
    // Load and start
    private readonly OreRadioButton _start, _listOnly = Option(T("Add the world to the list, start it later"));

    private readonly SetupStep _stopStep = new(T("Stop the server"), OreIcons.Server, choices: false); // only to copy a world the server has open
    private readonly SetupStep _worldStep = new(T("World"), OreIcons.Worlds, choices: true), _playersStep = new(T("Players"), OreIcons.Players, choices: true),
        _useStep = new(T("Load and start"), OreIcons.KeepRunning, choices: true);
    private readonly OreButton _create = new() { Text = T("Create World"), OtherTexts = [T("Continue")], AutoSize = true, Kind = ButtonKind.Primary };
    private bool _building = true;

    /// <summary>Copy World: the same window, filled in from the world that is copied.</summary>
    private WorldCopySource? Copy => _facts.Copy;
    private bool StopFirst => _facts.Copy is { InUse: true };
    private string GoText => Copy != null ? T("Copy World") : T("Create World");

    /// <summary>Does what was chosen and tells this window how it goes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<NewWorldPlan, Task>? Run { private get; init; }

    public NewWorldWindow(NewWorldFacts facts, Icon icon)
    {
        _facts = facts;
        var (count, permitted) = (facts.Listed.Count, facts.Permitted);
        _copyPlayers = Option(T($"Copy the current players ({count} on the allowlist, {permitted} with a permission)"));
        _start = Option(T("Load it and start server"));
        _players = new PlannedPlayersBox(() => _permission.SelectedItem)
        {
            Already = () => OnTheList, World = () => _name.Text, AllowList = () => _allowList.Checked, SetAllowList = on => _allowList.Checked = on,
        };
        BuildWorld();
        BuildPlayers();
        BuildUse();

        _create.Text = GoText;
        var where = new DeleteStatus(facts.Instance, facts.Colour, facts.Copy != null ? T("The copy is made in this instance") : T("The world is created in this instance")) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10) };
        where.Show([(T("Folder:"), facts.WorldsDirectory, Ore.Muted)]);
        Build(facts.Copy != null ? T("Copy World") : T("New World"), icon, StopFirst ? [_stopStep, _worldStep, _playersStep, _useStep] : [_worldStep, _playersStep, _useStep], new Dictionary<NewWorldStage, SetupStep>
        {
            [NewWorldStage.List] = _worldStep,
            [NewWorldStage.Players] = _playersStep,
            [NewWorldStage.Stop] = StopFirst ? _stopStep : _useStep,
            [NewWorldStage.Load] = _useStep,
            [NewWorldStage.Start] = _useStep,
        }, where, [], _create);
        PreviousButton.Click += (_, _) => Previous();
        _create.Click += async (_, _) =>
        {
            if (OpenStep is { } step && !Working) Continue(step);
            else await AcceptAsync();
        };
        ActiveControl = _create;
        ShowChoices();
    }

    // ───────────────────────────── Building the steps ─────────────────────────────

    private string Value(string key, string otherwise) => _facts.Values.TryGetValue(key, out var value) && value.Trim().Length > 0 ? value.Trim() : otherwise;
    private bool On(string key) => Value(key, "").Equals("true", StringComparison.OrdinalIgnoreCase);

    private void Number(OreNumberBox box, string key, int otherwise) =>
        box.Value = Math.Clamp(int.TryParse(Value(key, ""), out var number) ? number : otherwise, box.Minimum, box.Maximum);

    private void Choose(OreChoice choice, string key, string otherwise)
    {
        var items = choice.Items.ToList();
        var index = items.FindIndex(i => i.Equals(Value(key, otherwise), StringComparison.OrdinalIgnoreCase));
        choice.SelectedIndex = index >= 0 ? index : items.IndexOf(otherwise);
        foreach (var option in choice.Controls.OfType<RadioButton>()) option.CheckedChanged += (_, _) => Check();
    }

    private void BuildWorld()
    {
        _name.Text = Copy is { } copy ? WorldCopies.FreeName(copy.Name, n => NameProblem(n) != null) : WorldImport.FreeName(T("New World"), n => NameProblem(n) != null);
        if (Copy != null)
        {
            _seed.Text = Copy.Seed;
            _seed.ReadOnly = true; // the copy has the terrain of the original
        }
        _forceGameMode.Checked = On(NewWorldDialog.ForceGameMode);
        _cheats.Checked = On(NewWorldDialog.AllowCheats);
        _forcePacks.Checked = On(NewWorldDialog.ForceTexturePacks);
        Choose(_gameMode, NewWorldDialog.GameMode, "survival");
        Choose(_difficulty, NewWorldDialog.Difficulty, "easy");
        Number(_viewDistance, NewWorldDialog.ViewDistance, 32);
        Number(_tickDistance, NewWorldDialog.TickDistance, 4);
        if (Copy != null) _worldStep.Body.Controls.Add(Note(T($"Filled in from \"{Copy.Name}\". The copy has the same terrain and seed, so the seed can't be changed.")));
        else if (_facts.Remembered) _worldStep.Body.Controls.Add(Note(T("The game settings start with the values of your last new world.")));
        Add(_worldStep, T("World name"), _name);
        Add(_worldStep, T("Seed"), _seed, Copy != null ? null : T("Decides how the terrain is generated: a number or any text."));
        Add(_worldStep, T("Game mode"), _gameMode);
        _worldStep.Body.Controls.Add(_forceGameMode);
        Add(_worldStep, T("Difficulty"), _difficulty);
        Add(_worldStep, T("Cheats"), _cheats, T("Players with permission can use commands such as /gamemode, /give and /time. This turns achievements off in this world."));
        Add(_worldStep, T("Force texture packs"), _forcePacks);
        Add(_worldStep, T("View distance"), _viewDistance, T("How far players can see, in chunks of 16 blocks. More needs more memory and bandwidth."));
        Add(_worldStep, T("Tick distance"), _tickDistance, T("How many chunks around each player stay active. More makes the server work harder."));
        _name.TextChanged += (_, _) => Check();
        _seed.TextChanged += (_, _) => Check();
    }

    private void BuildPlayers()
    {
        _allowList.Checked = On(NewWorldDialog.AllowList);
        Choose(_permission, NewWorldDialog.DefaultPermission, PlayerLists.Member);
        foreach (var option in _permission.Controls.OfType<RadioButton>()) option.CheckedChanged += (_, _) => _players.ShowAgain();
        Add(_playersStep, T("Allow list"), _allowList, _facts.OwnPlayers ? T("Only for this world: each world has its own allowlist and permissions.") : T("All worlds of this instance share the allowlist."));
        // The import, as in the New Instance window: a switch, with its button beside it.
        _playersStep.Body.Controls.Add(_players.ImportPanel);
        _players.ImportChanged += () =>
        {
            Check();
            FitHeight();
        };
        Add(_playersStep, T("Default Player Permission"), _permission, T("What players can do unless they have a permission of their own."));
        _copyPlayers.Checked = true;
        if (_facts.OwnPlayers && _facts.Listed.Count + _facts.Permitted > 0)
        {
            Add(_playersStep, T("Players to start with"), _copyPlayers);
            _playersStep.Body.Controls.Add(_noPlayers);
        }
        // Always there, as in the New Instance window, so the players of an import can be seen and changed.
        _adding.Controls.Add(new Label { Text = T("Add players"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 8, 3, 2), UseMnemonic = false });
        _adding.Controls.Add(_listed);
        _adding.Controls.Add(_players);
        _playersStep.Body.Controls.Add(_adding);
        _players.Changed += Check;
        _noPlayers.CheckedChanged += (_, _) => Check();
        _allowList.CheckedChanged += (_, _) =>
        {
            Check();
            FitHeight();
        };
    }

    /// <summary>Makes the list of players what the import window had when its changes were applied.</summary>
    internal void TakeImport(IReadOnlyList<PlannedPlayer> players, int nameless, bool allowList) => _players.TakeImport(players, nameless, allowList);

    private void BuildUse()
    {
        var body = _useStep.Body.Controls;
        (Copy != null || _facts.Running || _facts.Clash != null ? _listOnly : _start).Checked = true; // a copy, and a server that runs, go on as they are unless the user wants otherwise
        body.AddRange([_start, _listOnly, Note(T("Nothing changes for the server until you load the world on the Worlds page. The server creates its files the first time it starts with it."))]);
        if (_facts.Clash != null) body.Add(Note(_facts.Clash, Ore.Orange));
        foreach (var option in new[] { _start, _listOnly }) option.CheckedChanged += (_, _) => Check();
    }

    // ───────────────────────────── The choices ─────────────────────────────

    private NewWorldUse Use => _start.Checked ? NewWorldUse.Start : NewWorldUse.ListOnly;
    private bool StartEmpty => _facts.OwnPlayers && _noPlayers.Checked;

    /// <summary>Who is on the allowlist from the start, without the players added here.</summary>
    private IReadOnlyList<string> OnTheList => StartEmpty ? [] : _facts.Listed;

    /// <summary>All that is chosen now. Only to be used while nothing is wrong with it.</summary>
    public NewWorldPlan Plan()
    {
        static string Bool(bool on) => on ? "true" : "false";
        return new NewWorldPlan(_name.Text.Trim(), _seed.Text.Trim(), new Dictionary<string, string>
        {
            [NewWorldDialog.GameMode] = _gameMode.SelectedItem,
            [NewWorldDialog.ForceGameMode] = Bool(_forceGameMode.Checked),
            [NewWorldDialog.Difficulty] = _difficulty.SelectedItem,
            [NewWorldDialog.AllowCheats] = Bool(_cheats.Checked),
            [NewWorldDialog.AllowList] = Bool(_allowList.Checked),
            [NewWorldDialog.DefaultPermission] = _permission.SelectedItem,
            [NewWorldDialog.ForceTexturePacks] = Bool(_forcePacks.Checked),
            [NewWorldDialog.ViewDistance] = $"{(int)_viewDistance.Value}",
            [NewWorldDialog.TickDistance] = $"{(int)_tickDistance.Value}",
        }, [.. _players.Players], StartEmpty, Use);
    }

    private string? NameProblem(string name)
    {
        if (WorldNames.Validate(name) is { } problem) return problem;
        // A folder with only the pack lists of a new world that hasn't been started yet can be used again, but not to copy a world into.
        var folder = Path.Combine(_facts.WorldsDirectory, name);
        if (Copy != null && (Directory.Exists(folder) || File.Exists(folder)))
            return T($"A world named \"{name}\" already exists. Choose a different name for the copy.");
        return LevelDat.IsCreated(Path.Combine(_facts.WorldsDirectory, name)) || _facts.Taken.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? T($"A world named \"{name}\" already exists. Choose a different name to create a new world.") : null;
    }

    /// <summary>Shows on each step what is chosen, or what is wrong with it.</summary>
    private void Check()
    {
        if (_building) return;
        static void Tell(SetupStep step, string? problem, string summary, string? warning = null) =>
            step.Show(problem != null ? SetupState.Problem : warning != null ? SetupState.Warning : SetupState.Ready, problem ?? warning ?? summary);

        Tell(_worldStep, NameProblem(_name.Text.Trim()) ?? WorldNames.ValidateSeed(_seed.Text.Trim()), string.Join(Dot, _name.Text.Trim(), Lang.Value(_gameMode.SelectedItem),
            Lang.Value(_difficulty.SelectedItem), _seed.Text.Trim() is { Length: > 0 } seed ? T("Seed") + $" {seed}" : T("Random seed")));

        var listed = PlayerLists.NameList(OnTheList, 8);
        _listed.Text = OnTheList.Count == 0 ? T("Nobody is on the allowlist yet.") : T($"On the allowlist already: {listed}");
        var names = OnTheList.Concat(_players.Players.Where(p => p.Allowlisted).Select(p => p.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var summary = (_allowList.Checked ? T("Only players on the allowlist can join") : T("Everyone can join")) + Dot + T("Default") + ": " + Lang.Value(_permission.SelectedItem);
        if (names.Count > 0 && (_allowList.Checked || _players.Players.Count > 0)) summary += Dot + PlayerLists.NameList(names, 3);
        Tell(_playersStep, null, summary, _allowList.Checked && names.Count == 0 ? T("The allowlist is on but empty, so nobody can join yet. Add players to it.") : null);

        if (StopFirst)
            _stopStep.Show(SetupState.Warning, T($"\"{Copy!.Name}\" is open on the server, so the server is stopped before copying, for a clean copy. Players online are disconnected. The server stays stopped afterwards: start it again yourself."));
        if (StopFirst && Use == NewWorldUse.ListOnly) _useStep.Show(SetupState.Ready, T("The copy is added to the list. The server stays stopped: start it again yourself after the copy."));
        else if (StopFirst) _useStep.Show(SetupState.Ready, T("The copy is loaded and the server is started with it."));
        else if (Use == NewWorldUse.ListOnly) _useStep.Show(SetupState.Ready, _listOnly.Text);
        else if (_facts.Running) _useStep.Show(SetupState.Warning, T("The world will be prepared and started. A server is currently running and players will be disconnected."));
        else _useStep.Show(_facts.Clash != null ? SetupState.Warning : SetupState.Ready, _facts.Clash ?? T("The world will be prepared and started."));

        ShowButton();
    }

    /// <summary>While a step is being edited the button is Continue: back to the list of all steps. Create World is there.</summary>
    private void ShowButton()
    {
        var text = OpenStep != null ? T("Continue") : GoText;
        if (_create.Text != text) _create.Text = text;
        _create.Enabled = OpenStep != null || _worldStep.State != SetupState.Problem;
        // Back: not at the first step, nor with all the steps folded in.
        PreviousButton.Visible = _choosing && !Working && OpenStep is { } open && Array.IndexOf(Editable, open) > 0;
        ShowSubheading();
    }

    protected override void StepsToggled() => ShowButton();

    /// <summary>As high as the New Instance window, whatever is open: a long step, such as Players with its list, is scrolled.</summary>
    protected override int? FixedClientHeight => NewInstanceWindow.ClientHeight;

    /// <summary>Opens the next step. After the last one, it closes, so all the steps are in view again, with Create World.</summary>
    private void Continue(SetupStep step)
    {
        if (step == _playersStep && !_players.AddPending()) return; // a gamertag is typed, and something is wrong with it
        var steps = Editable;
        var next = Array.IndexOf(steps, step) + 1;
        if (!_backToOverview && next > 0 && next < steps.Length)
        {
            Toggle(steps[next]);
            return;
        }
        _backToOverview = false;
        Toggle(step);
        ActiveControl = _create;
    }

    /// <summary>The steps with choices, in their order: Continue and Back go through them.</summary>
    private SetupStep[] Editable => [_worldStep, _playersStep, _useStep];

    /// <summary>Back: opens the step before the one that is open.</summary>
    private void Previous()
    {
        if (OpenStep is not { } step || Array.IndexOf(Editable, step) is var at && at <= 0) return;
        _backToOverview = false;
        Toggle(Editable[at - 1]);
    }

    /// <summary>Create World opened a step to fix something in it: Continue goes back to all the steps, not on to the next one.</summary>
    private bool _backToOverview;

    /// <summary>The choices are shown, not how the world is made: the line on top is the subheading.</summary>
    private bool _choosing;

    /// <summary>A small subheading over the steps; in green once all of them are folded in and the world can be made.</summary>
    private void ShowSubheading()
    {
        if (!_choosing) return;
        var ready = OpenStep == null && _create.Enabled;
        var line = ready ? (Copy != null ? T("Ready to copy…") : T("Ready to create…")) : Copy != null ? T("Configure the Copy…") : T("Configure Your World…");
        if (Intro.Text != line) Intro.Text = line;
        (Intro.Font, Intro.ForeColor) = (Ore.Label, ready ? Ore.Green : Ore.Muted);
    }

    /// <summary>It opens at the World step, for editing, scrolled to the very top so the instance above it is in view.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (OpenStep == null && !Working) Toggle(_worldStep, top: true);
    }

    /// <summary>The list of steps, with everything as it was chosen.</summary>
    public void ShowChoices()
    {
        _building = false;
        Heading.Visible = false; // the strip on top says it
        _choosing = true;
        (_create.Visible, StartButton.Visible) = (true, false);
        Check();
        ShowSteps();
    }

    protected override void Opened(SetupStep step)
    {
        _backToOverview = false; // a step was chosen
        if (step == _playersStep) _players.FitColumns(); // it has its width now
        if (step == _worldStep) _name.SelectAll();
    }

    /// <summary>Enter adds the gamertag that is being typed.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Enter || !_players.Typing) return base.ProcessDialogKey(keyData);
        _players.AddTyped();
        return true;
    }

    /// <summary>The steps it takes to do this.</summary>
    private IEnumerable<NewWorldStage> StagesOf(NewWorldPlan plan)
    {
        if (StopFirst) yield return NewWorldStage.Stop; // before copying
        yield return NewWorldStage.List;
        yield return NewWorldStage.Players;
        if (!StopFirst && plan.Use != NewWorldUse.ListOnly && _facts.Running) yield return NewWorldStage.Stop;
        yield return NewWorldStage.Load; // or only to have it in the list
        if (plan.Use == NewWorldUse.Start) yield return NewWorldStage.Start;
    }

    private async Task AcceptAsync()
    {
        if (Working || Run == null) return;
        if (!_players.AddPending()) // typed, but not added yet
        {
            if (!_playersStep.Open) Toggle(_playersStep);
            _backToOverview = true;
            return;
        }
        Check();
        if (!_create.Enabled) return;
        var plan = Plan();
        _choosing = false;
        PreviousButton.Visible = false;
        _create.Visible = false;
        Heading.Visible = true;
        var name = plan.Name;
        if (Copy != null) ShowProgress(StagesOf(plan), T($"Copying \"{Copy.Name}\" to \"{name}\""), T("This can take a while for a large world."));
        else ShowProgress(StagesOf(plan), T($"Creating \"{name}\""), plan.Use == NewWorldUse.ListOnly ? "" : T("This can take a minute, because the server has to run to create the world."));
        await Run(plan);
        if (Working) Fail(T($"\"{name}\" is not ready"), T("Something went wrong. The Console page has the details."));
    }
}
