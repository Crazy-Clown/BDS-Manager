namespace BdsManager;

/// <summary>A world that was chosen to be deleted.</summary>
/// <param name="Exists">The server has created it; otherwise only its settings are lost.</param>
/// <param name="Backups">How many backups it has.</param>
internal sealed record DoomedWorld(string Name, bool Exists, int Backups);

/// <summary>What there is to delete.</summary>
/// <param name="Active">The one among them that is loaded, or null.</param>
/// <param name="Successors">The worlds that can be loaded in its place, the best one first.</param>
/// <param name="MustStop">The server runs the loaded world, so it has to be stopped.</param>
/// <param name="Online">The players on it.</param>
internal sealed record DeleteWorldFacts(string Instance, Color Colour, IReadOnlyList<DoomedWorld> Worlds, string? Active, IReadOnlyList<string> Successors,
    bool MustStop, IReadOnlyList<string> Online, bool RecycleBin, bool BackupsRecycleBin)
{
    /// <summary>World backups are off: none is made, and the existing ones are kept.</summary>
    public bool BackupsOff { get; init; }

    /// <summary>The instance has a strategy without backups: none is made first. Its existing ones can still be deleted.</summary>
    public bool NoNewBackup { get; init; }
}

/// <param name="BackUp">Back the worlds up first.</param>
/// <param name="Backups">Delete the backups they have too.</param>
/// <param name="Successor">The world to load afterwards, or null.</param>
internal sealed record DeleteWorldPlan(bool BackUp, bool Backups, string? Successor)
{
    /// <summary>What is deleted is deleted for good, not moved to the Recycle Bin.</summary>
    public bool SkipBin { get; init; }
}

/// <summary>The steps of deleting worlds, in their order.</summary>
internal enum DeleteWorldStage { Server, BackUp, Files, Backups, Next }

/// <summary>Deletes one or more worlds in one window, like <see cref="DeleteInstanceWindow"/>: what happens step by step, a tick to confirm it, then how far it is.</summary>
internal sealed class DeleteWorldWindow : WizardWindow<DeleteWorldStage>
{
    private readonly DeleteWorldFacts _facts;
    private readonly OreCheckBox _backUp = Switch(T("Make a backup before deleting"));
    private readonly OreCheckBox _backups = Switch(T("Delete historical backups"));
    private readonly OreComboBox _successor = new() { Width = 560, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Dictionary<DeleteWorldStage, SetupStep> _steps;
    private readonly DeleteStatus _status;
    private readonly OreCheckBox _skipBin = new() { Text = T("Delete for good, without the Recycle Bin"), AutoSize = true, Checked = true, Margin = new Padding(4, 2, 4, 4) };
    private readonly OreCheckBox _sure = new() { Text = T("Confirm Deletion"), AutoSize = true, Margin = new Padding(4, 2, 4, 10) };
    private readonly OreButton _delete = new() { AutoSize = true, Kind = ButtonKind.Destructive };

    /// <summary>Does what was chosen and tells this window how it goes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<DeleteWorldPlan, Task>? Run { private get; init; }

    /// <summary>Tells the user that everything is done, with a heading and what else there is to know. This window closes after it, unless it offers to start the server.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<string, string>? Done { private get; init; }

    /// <summary>The work has ended, done or not. While the window is hidden in the background, BDS Manager takes it from there.</summary>
    public event Action? Ended;

    /// <summary>What <see cref="Done"/> is told when everything was deleted.</summary>
    public (string Heading, string Text) DoneText()
    {
        var (count, name, made) = (_facts.Worlds.Count, _facts.Worlds[0].Name, BackedUp);
        if (count == 1)
            return (T("World Deleted"), made > 0 ? T($"World {name} has been backed up and successfully deleted. The backup is on the Backups page.")
                : T($"World {name} has been successfully deleted."));
        var text = T($"{count} worlds have been successfully deleted.");
        if (made == 1) text += " " + T("A backup was made first. It is on the Backups page.");
        else if (made > 1) text += " " + T($"{made} backups were made first. They are on the Backups page.");
        return (T("Worlds Deleted"), text);
    }

    /// <summary>What it is doing now, when that isn't what its heading says: the backups before deleting. Null: the heading says it.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Doing { get; set; }

    /// <summary>How many backups were made before deleting, for the message at the end.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int BackedUp { get; set; }

    private bool AnyCreated => _facts.Worlds.Any(w => w.Exists);
    private int BackupCount => _facts.Worlds.Sum(w => w.Backups);

    public DeleteWorldWindow(DeleteWorldFacts facts, Icon icon)
    {
        _facts = facts;
        CanRunInBackground = true; // large worlds take a while
        var count = facts.Worlds.Count;
        _delete.Text = count == 1 ? T("Delete World") : T($"Delete {count} Worlds");
        _status = new DeleteStatus(facts.Instance, facts.Colour, T("Pending")) { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 10) };
        _steps = Steps(backups: AnyCreated || BackupCount > 0, next: facts.MustStop, choose: facts.Successors.Count > 1);
        _backUp.Checked = _backUp.Enabled = AnyCreated && !facts.BackupsOff && !facts.NoNewBackup;
        _backups.Checked = _backups.Enabled = BackupCount > 0 && !facts.BackupsOff; // gone with the world, unless it is turned off
        _steps[DeleteWorldStage.BackUp].Body.Controls.AddRange([
            _backUp, Note(AnyCreated ? T("If that fails, the world is not deleted. The backup is listed on the Backups page, where the world can be restored from it.") : T("Not played yet, so there is nothing to back up.")),
            _backups, Note(BackupCount == 0 ? T("There are none.") : string.Join("\n", facts.Worlds.Where(w => w.Backups > 0).Take(20).Select(w => $"{w.Name}: {w.Backups}")))]);
        _successor.Items.AddRange([.. facts.Successors]);
        if (facts.Successors.Count > 0) _successor.SelectedIndex = 0;
        if (facts.MustStop) Add(_steps[DeleteWorldStage.Next], T("World to load"), _successor, T("The server always needs a world. Its own settings come back when it is loaded."));

        // While world backups are off, there is no Backups step at all.
        Build(count == 1 ? T("Delete World") : T("Delete Worlds"), icon, [.. _steps.Values.Distinct().Where(s => !facts.BackupsOff || s != _steps[DeleteWorldStage.BackUp])], _steps, null, [_status, _skipBin, _sure], _delete);
        _backUp.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _backups.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _skipBin.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _successor.SelectedIndexChanged += (_, _) => Check();
        _sure.CheckedChanged += (_, _) => Check();
        _delete.Click += async (_, _) => await AcceptAsync();
        ActiveControl = Cancel;
        ShowChoices();
    }

    /// <param name="backups">There is something to choose about backups.</param>
    /// <param name="next">The server was running, so it may be started again, with another world.</param>
    /// <param name="choose">There is more than one world to choose from for that.</param>
    private static Dictionary<DeleteWorldStage, SetupStep> Steps(bool backups, bool next, bool choose)
    {
        var steps = new Dictionary<DeleteWorldStage, SetupStep>
        {
            [DeleteWorldStage.Server] = new(T("Stop the server"), OreIcons.Server, choices: false),
            [DeleteWorldStage.BackUp] = new(T("Backups"), OreIcons.Backups, backups),
            [DeleteWorldStage.Files] = new(T("World files"), OreIcons.Worlds, choices: false),
        };
        steps[DeleteWorldStage.Backups] = steps[DeleteWorldStage.BackUp]; // done last, so that a world that can't be deleted keeps them
        if (next) steps[DeleteWorldStage.Next] = new(T("Next world"), OreIcons.Updater, choose);
        return steps;
    }

    /// <summary>All that is chosen now.</summary>
    public DeleteWorldPlan Plan() => new(AnyCreated && _backUp.Checked, BackupCount > 0 && _backups.Checked, _facts.Active == null ? null : _successor.SelectedItem as string) { SkipBin = _skipBin.Checked };

    /// <summary>The worlds, and their backups, go to the Recycle Bin: there is one, and it isn't passed by.</summary>
    private bool FilesBin => _facts.RecycleBin && !_skipBin.Checked;
    private bool BackupsBin => _facts.BackupsRecycleBin && !_skipBin.Checked;

    public void ShowChoices()
    {
        var (count, name) = (_facts.Worlds.Count, _facts.Worlds[0].Name);
        Heading.Text = count == 1 ? T($"Delete \"{name}\"?") : T($"Delete these {count} worlds?");
        Heading.ForeColor = Ore.Text;
        Intro.Text = T("This is what happens, step by step. Nothing is changed before you click the red button.");
        _status.Visible = _delete.Visible = _sure.Visible = true;
        _sure.Checked = false;
        Check();
        ShowSteps();
    }

    private static string Gone(bool recycleBin) => recycleBin ? T("Moved to the Recycle Bin") : T("Deleted for good");

    /// <summary>Shows on each step what it does, or that it leaves things as they are.</summary>
    private void Check()
    {
        void Tell(DeleteWorldStage stage, SetupState state, string summary) => _steps[stage].Show(state, summary);
        var online = PlayerLists.NameList(_facts.Online, 3);
        if (!_facts.MustStop) Tell(DeleteWorldStage.Server, SetupState.Skipped, T("Not necessary"));
        else if (_facts.Online.Count > 0) Tell(DeleteWorldStage.Server, SetupState.Warning, T($"It is stopped safely first. This disconnects: {online}"));
        else Tell(DeleteWorldStage.Server, SetupState.Ready, T("It is running, and is stopped safely first."));

        string GoneLater(bool recycleBin) => recycleBin ? T("moved to the Recycle Bin") : T("deleted for good");
        var backups = BackupCount;
        var made = _facts.BackupsOff ? T("World backups are off: no backup is made, and the existing ones are kept")
            : _facts.NoNewBackup ? T("Its backup strategy makes no backups, so no new backup is made") : !AnyCreated ? T("Not played yet, so there is nothing to back up.") : _backUp.Checked ? T("A new backup is made first") : T("No new backup is made");
        if (backups > 0 && !_facts.BackupsOff) made += Dot + T("Historical backups:") + " " + (_backups.Checked ? GoneLater(BackupsBin) : T("kept")) + $" ({backups})";
        Tell(DeleteWorldStage.BackUp, AnyCreated && _backUp.Checked || _backups.Checked ? SetupState.Ready : SetupState.Skipped, made);

        var names = PlayerLists.NameList([.. _facts.Worlds.Select(w => w.Name)], 3);
        Tell(DeleteWorldStage.Files, SetupState.Ready, (AnyCreated ? Gone(FilesBin) : T("Not played yet, so only the settings are lost")) + Dot + names);

        var next = Plan().Successor;
        var active = _facts.Active;
        var noOther = T("No other world is left in this instance.");
        if (_facts.MustStop && next != null) Tell(DeleteWorldStage.Next, SetupState.Ready, T($"\"{next}\" is loaded instead"));
        else if (_facts.MustStop) Tell(DeleteWorldStage.Next, SetupState.Warning, noOther);

        var rows = new List<(string Name, string Text, Color Colour)>();
        void Row(string name, string text, bool lost) => rows.Add((name, text, lost ? Ore.Orange : Ore.Text));
        Row(T("Worlds:"), PlayerLists.NameList([.. _facts.Worlds.Select(w => w.Name)], 8) + Dot + (AnyCreated ? GoneLater(FilesBin) : T("deleted for good")), true);
        if (_facts.Online.Count > 0) Row(T("Players:"), PlayerLists.NameList(_facts.Online, 8) + Dot + T("disconnected"), true);
        if (AnyCreated && !_facts.BackupsOff && !_facts.NoNewBackup) Row(T("New backup:"), _backUp.Checked ? T("made first") : T("none"), !_backUp.Checked);
        if (backups > 0 && !_facts.BackupsOff) Row(T("Historical backups:"), _backups.Checked ? GoneLater(BackupsBin) : T("kept"), _backups.Checked);
        if (next != null) Row(T("Next world:"), next, false);
        else if (active != null && !_facts.MustStop) Row(T("Next world:"), noOther, true); // there is no step that says it
        _status.Show(rows);
        // The choice to pass the Recycle Bin by, where something would go to it.
        _skipBin.Visible = AnyCreated && _facts.RecycleBin || Plan().Backups && _facts is { BackupsOff: false, BackupsRecycleBin: true };
        _delete.Enabled = _sure.Checked;
    }

    private async Task AcceptAsync()
    {
        if (Working || !_delete.Enabled || Run == null) return;
        var plan = Plan();
        var (count, name) = (_facts.Worlds.Count, _facts.Worlds[0].Name);
        _status.Visible = _skipBin.Visible = _sure.Visible = _delete.Visible = false;
        var stages = new List<DeleteWorldStage>();
        if (_facts.MustStop) stages.Add(DeleteWorldStage.Server);
        if (plan.BackUp) stages.Add(DeleteWorldStage.BackUp);
        stages.Add(DeleteWorldStage.Files);
        if (plan.Backups) stages.Add(DeleteWorldStage.Backups);
        if (_facts.MustStop && plan.Successor != null) stages.Add(DeleteWorldStage.Next);
        ShowProgress(stages, count == 1 ? T($"Deleting \"{name}\"") : T($"Deleting {count} worlds"), T("This can take a moment if the server has large worlds."));
        await Run(plan);
        if (Working) Fail(T("Not everything was deleted"), T("Something went wrong. The Console page has the details."));
        Ended?.Invoke();
        if (!Visible || IsDisposed) return; // in the background: BDS Manager tells the user
        if (!Succeeded || Done == null) return;
        var (heading, text) = DoneText();
        Done(heading, text);
        if (!StartButton.Visible) Close();
    }
}
