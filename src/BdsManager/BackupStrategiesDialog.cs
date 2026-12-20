namespace BdsManager;

/// <summary>Manage Backup Strategies: the list of them, to add, change and delete some, and to choose the default one. Every change counts at once.</summary>
internal sealed class BackupStrategiesDialog : OreForm
{
    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 140) };
    private readonly OreButton _add = new() { Text = T("New Strategy…"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _edit = new() { Text = T("Edit…"), AutoSize = true };
    private readonly OreButton _default = new() { Text = T("Set as Default"), AutoSize = true, AccessibleDescription = T("Instances without a strategy of their own use the default one") };
    private readonly OreButton _delete = new() { Text = T("Delete…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly List<BackupStrategy> _strategies;
    private readonly IReadOnlyCollection<Instance> _instances;
    private readonly Action<string> _changed;

    private BackupStrategy? Selected => _list.SelectedItems.Count == 1 ? (BackupStrategy)_list.SelectedItems[0].Tag! : null;

    /// <param name="changed">Saves the changes; with a line for the log.</param>
    public BackupStrategiesDialog(List<BackupStrategy> strategies, IReadOnlyCollection<Instance> instances, Icon icon, Action<string> changed)
    {
        (_strategies, _instances, _changed) = (strategies, instances, changed);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Backup Strategies");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(900, 420);
        MinimumSize = new Size(760, 340);

        _list.AccessibleName = T("Backup Strategies");
        foreach (var title in new[] { T("Name"), T("Automatic backups"), T("Keeps"), T("Type"), T("Used by") }) _list.Columns.Add(title, 150);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => EditSelected();
        _list.KeyDown += (_, e) => { if (e.KeyData == Keys.Delete) DeleteSelected(); };
        _add.Click += (_, _) => Add();
        _edit.Click += (_, _) => EditSelected();
        _delete.Click += (_, _) => DeleteSelected();
        _default.Click += (_, _) =>
        {
            if (Selected is not { } strategy || strategy == _strategies[0]) return;
            BackupStrategies.MakeDefault(_strategies, strategy);
            Changed($"\"{strategy.Name}\" is the default backup strategy now.", strategy);
        };

        var intro = new Label
        {
            Text = T("A strategy says when worlds are backed up, how, and how many backups are kept. Choose which instance uses which one on the Backups page. Instances without one of their own use the default."),
            AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        };
        var close = new OreButton { Text = T("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
        left.Controls.AddRange([_add, _edit, _default, _delete]);
        close.Anchor = AnchorStyles.Right;
        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 10, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(left, 0, 0);
        bottom.Controls.Add(close, 1, 0);

        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(intro);
        all.Controls.Add(new OreFrame(_list));
        all.Controls.Add(bottom);
        all.SizeChanged += (_, _) => intro.MaximumSize = new Size(all.ClientSize.Width - all.Padding.Horizontal - 8, 0);
        Controls.Add(all);
        CancelButton = close;
        Fill(_strategies[0]);
        ActiveControl = _list;
        ResumeLayout(performLayout: true);
    }

    private void Fill(BackupStrategy? select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var strategy in _strategies)
        {
            var (name, every, keep) = (strategy.Name, BackupInterval.Of(strategy).ToString(), strategy.Keep);
            var users = string.Join(", ", _instances.Where(i => BackupStrategies.Of(_strategies, i) == strategy).Select(i => i.Name));
            var item = new ListViewItem([strategy == _strategies[0] ? T($"{name} (default)") : name, strategy.Off ? T("No backups") : strategy.Automatic ? T($"Every {every}") : T("Off"),
                strategy.Off ? "—" : T($"The newest {keep} of each world"), strategy.Off ? "—" : strategy.Incremental ? T("Incremental") : T("Full"), users.Length == 0 ? "—" : users]) { Tag = strategy };
            _list.Items.Add(item);
            if (strategy == select) item.Selected = item.Focused = true;
        }
        _list.FitColumns();
        _list.EndUpdate();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _edit.Enabled = Selected is { } chosen && !BackupStrategies.IsBuiltIn(chosen);
        _edit.AccessibleDescription = Selected is { } builtIn && BackupStrategies.IsBuiltIn(builtIn) ? T("This strategy comes with BDS Manager and can't be changed") : null;
        _default.Enabled = Selected is { } strategy && strategy != _strategies[0];
        _delete.Enabled = Selected != null && _strategies.Count > 1;
    }

    private void Changed(string line, BackupStrategy? select)
    {
        _changed(line);
        Fill(select);
    }

    private void Add()
    {
        using var dialog = TitleStrip.OnTopOf(new BackupStrategyDialog(_strategies, null, Icon!), OreIcons.Backups);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _strategies.Add(dialog.Strategy);
        Changed($"Added the backup strategy \"{dialog.Strategy.Name}\".", dialog.Strategy);
    }

    private void EditSelected()
    {
        if (Selected is not { } strategy || BackupStrategies.IsBuiltIn(strategy)) return;
        using var dialog = TitleStrip.OnTopOf(new BackupStrategyDialog(_strategies, strategy, Icon!), OreIcons.Backups,
            about: [.. _instances.Where(i => BackupStrategies.Of(_strategies, i) == strategy).Select(i => (i.Name, InstanceColours.Of(i)))]);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        BackupStrategies.Change(strategy, dialog.Strategy, _instances);
        Changed($"Changed the backup strategy \"{strategy.Name}\".", strategy);
    }

    private void DeleteSelected()
    {
        if (Selected is not { } strategy || _strategies.Count < 2) return;
        var name = strategy.Name;
        var instead = _strategies.First(s => s != strategy && (s == _strategies[0] || strategy == _strategies[0]));
        var next = instead.Name;
        var users = string.Join(", ", _instances.Where(i => BackupStrategies.Of(_strategies, i) == strategy).Select(i => $"\"{i.Name}\""));
        var delete = new TaskDialogButton(T("Delete"));
        if (Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"Delete the backup strategy \"{name}\"?"),
            Text = (users.Length == 0 ? T("No instance uses it.") : T($"These instances use \"{next}\" instead: {users}") +
                    // Worth saying outright: with a default that makes no backups, deleting a strategy ends the backups of its instances.
                    (instead.Off && !strategy.Off ? "\n\n" + T("That strategy makes no backups, so these instances will no longer be backed up.") : "")) +
                   "\n\n" + T("The backups that were made are kept."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { delete, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        }) != delete) return;
        if (BackupStrategies.Remove(_strategies, strategy, _instances)) Changed($"Deleted the backup strategy \"{name}\".", _strategies[0]);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}

/// <summary>The number box and minutes / hours / days drop-down for how often a strategy backs up.</summary>
internal static class IntervalBoxes
{
    /// <summary>Its items are in the order of <see cref="DurationUnit"/>.</summary>
    public static OreComboBox UnitBox()
    {
        var box = new OreComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, AccessibleName = T("Unit of the backup interval") };
        box.Items.AddRange([.. Enum.GetValues<DurationUnit>().Select(DurationSetting.UnitName)]);
        box.SelectedIndex = 0;
        return box;
    }

    public static DurationUnit Unit(OreComboBox unit) => unit.SelectedIndex is >= 0 and var i && Enum.IsDefined((DurationUnit)i) ? (DurationUnit)i : DurationUnit.Minutes;

    /// <summary>Shows the interval of a strategy, and from then on keeps the number within what the chosen unit allows: 5 minutes to 30 days.</summary>
    public static void Show(OreNumberBox value, OreComboBox unit, BackupStrategy strategy)
    {
        var interval = BackupInterval.Of(strategy);
        unit.SelectedIndex = (int)interval.Unit;
        Limit(value, interval.Unit);
        value.Value = Math.Clamp(interval.Value, BackupInterval.Minimum(interval.Unit), BackupInterval.Maximum(interval.Unit));
        unit.SelectedIndexChanged += (_, _) => Limit(value, Unit(unit));
    }

    private static void Limit(OreNumberBox value, DurationUnit unit)
    {
        (value.Minimum, value.Maximum) = (BackupInterval.Minimum(unit), BackupInterval.Maximum(unit)); // may bring the number into range
        value.Increment = unit == DurationUnit.Minutes ? 5 : 1;
    }

    /// <summary>"Total snapshots to retain in Backup chain", in the lettering of the switches above it.</summary>
    public static Label Retain() => new() { Text = T("Total snapshots to retain in Backup chain"), AutoSize = true, Font = Ore.Label, UseMnemonic = false, Margin = new Padding(4, 3, 8, 3) };

    /// <summary>What was entered, in minutes.</summary>
    public static int Minutes(OreNumberBox value, OreComboBox unit) => (int)value.Value * BackupInterval.Factor(Unit(unit));
}

/// <summary>New or Edit Backup Strategy: its name and what it does.</summary>
internal sealed class BackupStrategyDialog : OreForm
{
    private readonly OreTextBox _name = new() { Width = 320, MaxLength = BackupStrategies.MaxNameLength, AccessibleName = T("Name") };
    private readonly OreCheckBox _off = new() { Text = T("Disable Backups"), AutoSize = true, Switch = true };
    private readonly OreCheckBox _automatic = new() { Text = T("Automatic Backup every"), AutoSize = true, Switch = true };
    private readonly OreNumberBox _minutes = new() { Minimum = BackupStrategy.MinMinutes, Maximum = BackupStrategy.MaxMinutes, Increment = 5, Width = 120, AccessibleName = T("Automatic Backup every") };
    private readonly OreComboBox _unit = IntervalBoxes.UnitBox();
    private readonly OreNumberBox _keep = new() { Minimum = 1, Maximum = BackupStrategy.MaxKeep, Width = 120 };
    private readonly OreRadioButton _incremental = new() { Text = T("Full, then incremental per schedule"), AutoSize = true };
    private readonly OreRadioButton _full = new() { Text = T("Full backups only"), AutoSize = true };
    private readonly Label _problem = new() { AutoSize = true, ForeColor = Ore.Red, UseMnemonic = false, Margin = new Padding(4, 2, 4, 2), MaximumSize = new Size(560, 0) };
    private readonly TableLayoutPanel _grid;

    /// <summary>What was entered, once the window closed with OK.</summary>
    public BackupStrategy Strategy { get; private set; } = new();

    public BackupStrategyDialog(IReadOnlyList<BackupStrategy> all, BackupStrategy? edit, Icon icon)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = edit == null ? T("New Backup Strategy") : T("Edit Backup Strategy");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(780, 320);

        var start = edit ?? new BackupStrategy { Automatic = true };
        _name.Text = start.Name;
        _off.Checked = start.Off;
        _automatic.Checked = start.Automatic;
        IntervalBoxes.Show(_minutes, _unit, start);
        _keep.Value = start.Keep;
        (start.Incremental ? _incremental : _full).Checked = true;

        static FlowLayoutPanel Line(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 3, 0, 3) };
            foreach (var control in controls) control.Anchor = AnchorStyles.Left;
            row.Controls.AddRange(controls);
            return row;
        }
        static Label Say(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(4, 3, 8, 3) };

        var save = new OreButton { Text = edit == null ? T("Add") : T("Save"), AutoSize = true, Kind = ButtonKind.Primary };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) =>
        {
            var name = _name.Text.Trim();
            if (BackupStrategies.NameProblem(all, name, edit) is { } problem)
            {
                _problem.Text = problem;
                FitHeight();
                _name.Focus();
                return;
            }
            Strategy = new BackupStrategy { Name = name, Off = _off.Checked, Automatic = _automatic.Checked && !_off.Checked, Minutes = IntervalBoxes.Minutes(_minutes, _unit), Unit = IntervalBoxes.Unit(_unit), Keep = (int)_keep.Value, Incremental = _incremental.Checked };
            DialogResult = DialogResult.OK;
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange([cancel, save]);

        _grid = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 12) };
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var note = new Label
        {
            Text = T("A world's first backup is always a full one. Incremental backups are smaller and quicker, and BDS Manager puts them together with the full one when a world is restored."),
            AutoSize = true, ForeColor = Ore.Muted, MaximumSize = new Size(740, 0), Margin = new Padding(4, 6, 4, 4),
        };
        Control[] settings = [Line(_automatic, _minutes, _unit, Say(T("while the server is running"))), Line(IntervalBoxes.Retain(), _keep), Line(_incremental, _full), note];
        Control[] rows = [Line(Say(T("Name:")), _name), _problem, Line(_off), .. settings, buttons];
        foreach (var row in rows)
        {
            _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _grid.Controls.Add(row);
        }
        Controls.Add(_grid);
        void ShowOff()
        {
            // Without backups, the rest says nothing.
            foreach (var row in settings) row.Visible = !_off.Checked;
        }
        _off.CheckedChanged += (_, _) => { ShowOff(); FitHeight(); };
        ShowOff();
        AcceptButton = save;
        CancelButton = cancel;
        ActiveControl = _name;
        ResumeLayout(performLayout: true);
    }

    private void FitHeight() => ClientSize = new Size(ClientSize.Width, _grid.Top + _grid.GetPreferredSize(new Size(ClientSize.Width, 0)).Height);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitHeight();
        WindowPlacement.Center(this);
    }
}
