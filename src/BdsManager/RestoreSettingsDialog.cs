using System.Globalization;

namespace BdsManager;

/// <summary>Lists the saved copies of the settings files, and shows what restoring the selected one would change.</summary>
public sealed class RestoreSettingsDialog : OreForm
{
    private readonly OreListView _copies = new() { MultiSelect = false, Dock = DockStyle.Fill, AccessibleName = T("Saved copies") };
    private readonly OreListView _changes = new() { MultiSelect = true, CheckBoxes = true, Dock = DockStyle.Fill, AccessibleName = T("What restoring it changes") };
    private readonly OreButton _tickAll = new() { Text = T("Tick All"), AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly OreButton _untickAll = new() { Text = T("Untick All"), AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly Label _note = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right };
    private readonly OreButton _restore = new() { Text = T("Restore"), AutoSize = true, Kind = ButtonKind.Primary, Enabled = false, DialogResult = DialogResult.OK };

    private sealed record Copy(SettingsBackup Backup, SettingsRestorePlan Plan);

    /// <summary>The copy to restore.</summary>
    public SettingsBackup? Selected => (_copies.SelectedItems.Count > 0 ? _copies.SelectedItems[0].Tag as Copy : null)?.Backup;

    /// <summary>The changes ticked (their Ids); everything is ticked at first.</summary>
    public IReadOnlySet<string> Wanted => _changes.CheckedItems.Cast<ListViewItem>().Select(i => ((SettingsChange)i.Tag!).Id).ToHashSet();

    public RestoreSettingsDialog(Icon icon, IReadOnlyList<SettingsBackup> backups, Func<SettingsBackup, SettingsRestorePlan> plan, Action openFolder)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Restore Settings");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(920, 680);
        MinimumSize = new Size(700, 480);

        foreach (var title in new[] { T("Saved"), T("What's in it"), T("Saved before"), T("Compared with now") }) _copies.Columns.Add(title, 150);
        foreach (var title in new[] { T("Setting"), T("Now"), T("After restoring") }) _changes.Columns.Add(title, 150);
        foreach (var backup in backups)
        {
            var copy = new Copy(backup, plan(backup));
            var count = copy.Plan.Changes.Count;
            _copies.Items.Add(new ListViewItem(
            [
                When(backup.Saved), Contents(backup, copy.Plan.World), SettingsBackups.Describe(backup.Reason),
                count == 0 ? T("Same as now") : count == 1 ? T("1 difference") : T($"{count} differences"),
            ]) { Tag = copy, ForeColor = count == 0 ? Ore.Muted : Ore.Text });
        }

        var grid = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(14) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(Wrapping(T("BDS Manager saves a copy of your settings before every change. Select one to see what it would bring back. " +
                                     "Worlds have their own backups, on the Backups page."), new Padding(3, 0, 3, 8)));
        grid.Controls.Add(new OreFrame(_copies));
        var above = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 2) };
        above.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        above.Controls.Add(_note, 0, 0);
        above.Controls.Add(_tickAll, 1, 0);
        above.Controls.Add(_untickAll, 2, 0);
        grid.Controls.Add(above);
        grid.Controls.Add(new OreFrame(_changes));
        grid.Controls.Add(Wrapping(T("The loaded world, the ports and the public address stay as they are. Your current settings are saved first, so you can go back."),
            new Padding(3, 8, 3, 8)));

        var open = new OreButton { Text = T("Open Folder"), AutoSize = true, Anchor = AnchorStyles.Left };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        open.Click += (_, _) => openFolder();
        var buttons = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.Controls.Add(open, 0, 0);
        buttons.Controls.Add(_restore, 2, 0);
        buttons.Controls.Add(cancel, 3, 0);
        grid.Controls.Add(buttons);
        Controls.Add(grid);
        CancelButton = cancel;

        _copies.SelectedIndexChanged += (_, _) => ShowChanges();
        _copies.DoubleClick += (_, _) => { if (_restore.Enabled) DialogResult = DialogResult.OK; };
        _changes.ItemChecked += (_, _) => ShowCount();
        _tickAll.Click += (_, _) => TickAll(true);
        _untickAll.Click += (_, _) => TickAll(false);
        ShowChanges();
        ResumeLayout(performLayout: true);
        ActiveControl = _copies;
    }

    private static Label Wrapping(string text, Padding margin) =>
        new() { Text = text, AutoSize = true, ForeColor = Ore.Muted, Margin = margin, Anchor = AnchorStyles.Left | AnchorStyles.Right };

    private static string When(DateTime saved)
    {
        var time = saved.ToString("t", CultureInfo.CurrentCulture);
        return saved.Date == DateTime.Today ? T($"Today {time}") :
            saved.Date == DateTime.Today.AddDays(-1) ? T($"Yesterday {time}") : saved.ToString("g", CultureInfo.CurrentCulture);
    }

    private static string Contents(SettingsBackup backup, string? world)
    {
        if (backup.Files.Count == ProtectedFiles.All.Count) return T("All settings");
        return string.Join(", ", backup.Files.Select(f =>
            f == ServerProperties.FileName && world != null ? $"{ProtectedFiles.NameOf(f)} ({world})" : ProtectedFiles.NameOf(f)));
    }

    private void ShowChanges()
    {
        var copy = _copies.SelectedItems.Count > 0 ? _copies.SelectedItems[0].Tag as Copy : null;
        _changes.BeginUpdate();
        _changes.Items.Clear();
        foreach (var change in copy?.Plan.Changes ?? []) _changes.Items.Add(new ListViewItem([change.What, change.Now, change.After]) { Tag = change, Checked = true });
        _changes.EndUpdate();
        _changes.FitColumns(); // after the rows are in, so it allows for the scroll bar
        ShowCount();
        _note.Text = _copies.Items.Count == 0 ? T("Nothing has been saved yet. Copies appear here once a setting is changed.") :
            copy == null ? T("Select a copy above to see what it changes.") :
            copy.Plan.Changes.Count == 0 ? T("This copy is the same as your settings now, so there is nothing to restore.") :
            T("Tick what you want to restore. The rest stays as it is now.");
    }

    private void TickAll(bool ticked)
    {
        foreach (ListViewItem item in _changes.Items) item.Checked = ticked;
    }

    private void ShowCount()
    {
        var (count, all) = (_changes.CheckedItems.Count, _changes.Items.Count);
        _restore.Enabled = count > 0;
        _restore.Text = count == 0 || count == all ? T("Restore") : T($"Restore {count} of {all}");
        _tickAll.Enabled = count < all;
        _untickAll.Enabled = count > 0;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
        _copies.FitColumns();
        _changes.FitColumns();
    }
}
