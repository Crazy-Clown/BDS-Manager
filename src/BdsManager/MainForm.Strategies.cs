namespace BdsManager;

// Backup strategies on the Backups page: the default one, and which instance uses which.
public sealed partial class MainForm
{
    private readonly OreComboBox _defaultStrategyBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, AccessibleName = T("Default strategy") };
    private readonly OreButton _manageStrategiesButton = new() { Text = T("Manage Strategies…"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly Label _defaultStrategyNote = new() { AutoSize = true, ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(3, 3, 3, 3) };
    private readonly TableLayoutPanel _strategyRows = Grid(5);
    private readonly Dictionary<Instance, StrategyRow> _strategyOf = [];
    private List<BackupStrategy> _strategyChoices = []; // what an instance can have instead of the default one
    private bool _showingStrategies;

    /// <summary>What the Backups page has for one instance.</summary>
    private sealed record StrategyRow(ColourSwatch Swatch, Label Name, OreComboBox Choice, Label Status, OreButton BackUp);

    /// <summary>All strategies; the first is the default. There is always one (see LoadInstances).</summary>
    private List<BackupStrategy> Strategies => _main.BackupStrategies!;

    private BackupStrategy StrategyHere => Here.Instance is { } instance ? BackupStrategies.Of(Strategies, instance) : Strategies[0];

    private Control BuildDefaultStrategyRow()
    {
        _defaultStrategyBox.SelectedIndexChanged += (_, _) =>
        {
            if (_showingStrategies || _defaultStrategyBox.SelectedIndex <= 0) return;
            var strategy = Strategies[_defaultStrategyBox.SelectedIndex];
            BackupStrategies.MakeDefault(Strategies, strategy);
            StrategiesChanged($"\"{strategy.Name}\" is the default backup strategy now.");
        };
        _manageStrategiesButton.Click += (_, _) =>
        {
            using var dialog = TitleStrip.OnTopOf(new BackupStrategiesDialog(Strategies, AllInstances, _appIcon, StrategiesChanged), OreIcons.Backups);
            dialog.ShowDialog(this);
        };
        return Row(NameLabel(T("Default strategy:")), _defaultStrategyBox, _manageStrategiesButton);
    }

    private OreSection BuildStrategiesGroup()
    {
        for (var i = 0; i < 5; i++) _strategyRows.ColumnStyles.Add(new ColumnStyle(i == 3 ? SizeType.Percent : SizeType.AutoSize, i == 3 ? 100 : 0));
        ShowStrategies();
        return Foldable("backup-strategies", Group(T("World Backup Strategies"), _strategyRows), OreIcons.Backups, openAtFirst: true);
    }

    private void StrategiesChanged(string line)
    {
        Log(line);
        SaveSettings();
        // A new time between backups counts from now; the others go on as planned.
        foreach (var run in _runs.Values)
            For(run, () =>
            {
                if (run.Server.IsRunning && run.BackupEvery != BackupEvery()) ApplyBackupSchedule();
            });
        ShowStrategies();
        UpdateWorldButtons(); // Back Up World follows the strategy
        RefreshAbout();
    }

    private void UseStrategy(Instance instance, string? name)
    {
        if (instance.Strategy == name) return;
        instance.Strategy = name;
        var strategy = BackupStrategies.Of(Strategies, instance).Name;
        StrategiesChanged($"\"{instance.Name}\" is backed up with the strategy \"{strategy}\" now.");
    }

    /// <summary>The instance at hand is backed up: world backups are on, and its strategy makes backups.</summary>
    private bool BackingUpHere => _main.BackupsOn && !StrategyHere.Off;

    /// <summary>Why a backup by hand can't be made of an instance's worlds, or null if it can.</summary>
    private string? WhyNoBackups(Instance? instance)
    {
        if (!_main.BackupsOn) return T("World backups are turned off on the Backups page.");
        var strategy = instance == null ? StrategyHere : BackupStrategies.Of(Strategies, instance);
        return strategy.Off ? T("Backup strategy selected has disabled backups.") : null;
    }

    private int? BackupEvery() => !BackingUpHere ? null : StrategyHere is { Automatic: true, Minutes: var minutes } ? minutes : null;

    /// <summary>Starts counting to the next automatic backup of the instance at hand.</summary>
    private void ApplyBackupSchedule()
    {
        Here.BackupEvery = BackupEvery();
        Here.NextBackup = Here.BackupEvery is { } minutes ? DateTime.Now.AddMinutes(minutes) : null;
    }

    /// <summary>The worlds of the instance at hand that aren't loaded, but were played or imported since their newest backup.</summary>
    private List<string> OtherWorldsToBackUp()
    {
        try
        {
            if (WorldsDirectory is not { } worlds || !Directory.Exists(worlds)) return [];
            var loaded = ActiveWorldName();
            return [.. Directory.GetDirectories(worlds).Where(w => LevelDat.IsCreated(w)).Select(w => Path.GetFileName(w)).Where(w => !w.StartsWith('.') && !w.Equals(loaded, StringComparison.OrdinalIgnoreCase) &&
                BackupsHere.Where(b => b.World.Equals(w, StringComparison.OrdinalIgnoreCase)).Select(b => b.Created).DefaultIfEmpty(DateTime.MinValue).Max() < File.GetLastWriteTime(Path.Combine(worlds, w, "level.dat")))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A line for each instance: its strategy, its backups, and Back Up Now.</summary>
    private void ShowStrategies()
    {
        _showingStrategies = true;
        try
        {
            static void Choices(OreComboBox box, IReadOnlyList<string> names, int selected)
            {
                if (!box.Items.Cast<object>().Select(i => (string)i).SequenceEqual(names))
                {
                    box.Items.Clear();
                    box.Items.AddRange([.. names]);
                }
                if (box.SelectedIndex != selected) box.SelectedIndex = selected;
            }
            var names = Strategies.Select(s => s.Name).ToList();
            Choices(_defaultStrategyBox, names, 0);
            _defaultStrategyNote.Text = Strategies[0].Summary();

            if (!_strategyOf.Keys.SequenceEqual(AllInstances)) BuildStrategyRows();
            // The first choice is to follow the default, whichever that is. One whose name says "Default" already isn't listed a second time.
            var plain = BackupStrategies.SaysDefault(names[0]);
            var standard = names[0];
            var first = plain ? standard : T($"Default ({standard})");
            _strategyChoices = [.. Strategies.Skip(plain || names.Count == 1 ? 1 : 0)];
            List<string> choices = [first, .. _strategyChoices.Select(s => s.Name)];
            foreach (var (instance, row) in _strategyOf)
            {
                var run = RunOf(instance);
                row.Swatch.Colour = InstanceColours.Of(instance);
                row.Name.Text = instance.Name;
                row.Choice.AccessibleName = row.BackUp.AccessibleDescription = instance.Name;
                var own = instance.Strategy is { } name && BackupStrategies.Named(Strategies, name) is { } strategy ? _strategyChoices.IndexOf(strategy) + 1 : 0;
                Choices(row.Choice, choices, own);
                row.Status.Text = For(run, BackupStatus);
                row.BackUp.Enabled = !run.Busy && Instances.HasServer(instance.Folder) && !BackupStrategies.Of(Strategies, instance).Off; // No Backups: none by hand either
                row.BackUp.WhyDisabled = WhyNoBackups(instance);
            }
        }
        finally { _showingStrategies = false; }
    }

    /// <summary>"Every 60 minutes … Last backup: …" for the instance at hand.</summary>
    private string BackupStatus()
    {
        var newest = BackupsHere.Select(b => b.Created).DefaultIfEmpty(DateTime.MinValue).Max();
        var last = newest is var at && at > DateTime.MinValue ? T($"Last backup: {at:g}") : T("No backups yet");
        var next = _server.IsRunning && Here.NextBackup is { } then ? "  ·  " + T($"next at {then:t}") : "";
        return StrategyHere.Summary() + "\n" + last + next;
    }

    private void BuildStrategyRows()
    {
        _strategyRows.SuspendLayout();
        foreach (var control in _strategyRows.Controls.Cast<Control>().ToList()) control.Dispose(); // which also takes it out
        _strategyRows.RowStyles.Clear();
        _strategyOf.Clear();
        var line = 0;
        foreach (var instance in AllInstances)
        {
            var row = new StrategyRow(new ColourSwatch { Enabled = false, TabStop = false, Anchor = AnchorStyles.Left, Margin = new Padding(4, 3, 4, 3) },
                new Label { AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 16, 3) },
                new OreComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, Anchor = AnchorStyles.Left },
                new Label { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(12, 3, 3, 3) },
                new OreButton { Text = T("Backup now"), AutoSize = true, Anchor = AnchorStyles.Right });
            row.Choice.SelectedIndexChanged += (_, _) =>
            {
                if (!_showingStrategies) UseStrategy(instance, row.Choice.SelectedIndex <= 0 ? null : _strategyChoices[row.Choice.SelectedIndex - 1].Name);
            };
            row.BackUp.Click += async (_, _) => await ForAsync(RunOf(instance), () => BackUpNowAsync(scheduled: false));
            _strategyOf.Add(instance, row);
            _strategyRows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var column = 0;
            foreach (var control in new Control[] { row.Swatch, row.Name, row.Choice, row.Status, row.BackUp })
            {
                FitToScreen(control);
                _strategyRows.Controls.Add(control, column++, line);
            }
            line++;
        }
        if (line == 0)
        {
            var none = PlainLabel(T("There are no instances yet."));
            _strategyRows.Controls.Add(none, 0, 0);
            _strategyRows.SetColumnSpan(none, 5);
        }
        _strategyRows.ResumeLayout(performLayout: true);
    }
}
