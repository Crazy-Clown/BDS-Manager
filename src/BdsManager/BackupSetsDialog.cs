using System.Globalization;

namespace BdsManager;

/// <summary>
/// Lists saved backups to import or export, one row for each full backup with the incremental backups built on it, and
/// asks which ones. Everything that can be copied is ticked at first, unless the caller says which.
/// </summary>
internal sealed class BackupSetsDialog : OreForm
{
    private readonly OreListView _list = new() { MultiSelect = false, CheckBoxes = true, MinimumSize = new Size(0, 120) };
    private readonly Label _count = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Ore.Muted };
    private readonly OreCheckBox _combine = new() { Text = T("Add them to the backups of the world with the same name"), AutoSize = true, Margin = new Padding(4, 8, 3, 2) };
    private readonly OreButton _ok = new() { AutoSize = true, Kind = ButtonKind.Primary, DialogResult = DialogResult.OK };
    private readonly Func<bool, IReadOnlyList<BackupTransferPlan>> _plan;
    private readonly bool _import;
    private bool _filling;

    /// <summary>The sets ticked.</summary>
    public IReadOnlyList<BackupTransferPlan> Chosen => _list.CheckedItems.Cast<ListViewItem>().Select(i => (BackupTransferPlan)i.Tag!).ToList();

    /// <param name="plan">Where each set goes, with or without combining worlds of the same name.</param>
    /// <param name="ticked">Which sets are ticked at first; null for all of them.</param>
    public BackupSetsDialog(Icon icon, bool import, Func<bool, IReadOnlyList<BackupTransferPlan>> plan, Func<BackupSet, bool>? ticked = null)
    {
        _import = import;
        _plan = plan;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = import ? T("Import Backups") : T("Export Backups");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(import ? 960 : 860, 500);
        MinimumSize = new Size(760, 400);

        _list.AccessibleName = T("Backups");
        foreach (var title in new[] { T("World"), T("Backups"), T("Dates") }) _list.Columns.Add(title, 150);
        _list.Columns.Add(T("Size"), 80, HorizontalAlignment.Right);
        if (import) _list.Columns.Add(T("Goes under"), 150);
        _list.Columns.Add(T("Details"), 150);

        var plans = plan(false);
        Fill(plans, ticked);
        _list.ItemCheck += (_, e) => { if (!_filling && !CanCopy(e.Index)) e.NewValue = CheckState.Unchecked; };
        _list.ItemChecked += (_, _) => { if (!_filling) ShowCount(); };
        _combine.Visible = import && plans.Any(p => p.World != p.Set.World);
        _combine.CheckedChanged += (_, _) =>
        {
            var wanted = Chosen.Select(p => p.Set).ToHashSet();
            var before = _list.Items.Cast<ListViewItem>().Select(i => (BackupTransferPlan)i.Tag!).Where(p => p.Complete).Select(p => p.Set).ToHashSet();
            Fill(_plan(_combine.Checked), s => wanted.Contains(s) || before.Contains(s));
        };

        var tickAll = new OreButton { Text = T("Tick All"), AutoSize = true };
        var untickAll = new OreButton { Text = T("Untick All"), AutoSize = true };
        tickAll.Click += (_, _) => TickAll(true);
        untickAll.Click += (_, _) => TickAll(false);
        _ok.Text = import ? T("Import") : T("Export…");
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var bottom = new TableLayoutPanel { ColumnCount = 5, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(tickAll, 0, 0);
        bottom.Controls.Add(untickAll, 1, 0);
        bottom.Controls.Add(_count, 2, 0);
        bottom.Controls.Add(_ok, 3, 0);
        bottom.Controls.Add(cancel, 4, 0);

        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // never wider than the window
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(new Label
        {
            Text = T("Each row is a full backup with the incremental backups built on it; they belong together.") + " " +
                   (import ? T("They are copied here and the originals stay as they are. Imported backups are kept until you delete them.")
                       : T("They are copied to the folder you choose next and the originals stay as they are. On the other PC, use Import… on the Backups page with that folder.")),
            AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        }, 0, 0);
        all.Controls.Add(new OreFrame(_list), 0, 1);
        all.Controls.Add(_combine, 0, 2);
        all.Controls.Add(bottom, 0, 3);
        Controls.Add(all);
        AcceptButton = _ok;
        CancelButton = cancel;
        ActiveControl = _list;
        ResumeLayout(performLayout: true);
    }

    private void Fill(IReadOnlyList<BackupTransferPlan> plans, Func<BackupSet, bool>? ticked)
    {
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var plan in plans)
        {
            var set = plan.Set;
            var item = new ListViewItem([set.World, Contents(set), Dates(set), set.Size > 0 ? BackupProgressForm.FormatBytes(set.Size) : "—"]) { Tag = plan };
            if (_import) item.SubItems.Add(set.Backups.Count > 0 ? plan.World : "—");
            item.SubItems.Add(Details(plan));
            _list.Items.Add(item);
            item.Checked = CanCopy(item.Index) && (ticked == null || ticked(set));
            if (!CanCopy(item.Index)) item.ForeColor = Ore.Muted;
        }
        _list.FitColumns();
        _list.EndUpdate();
        _filling = false;
        ShowCount();
    }

    private bool CanCopy(int index) => _list.Items[index].Tag is BackupTransferPlan { Complete: false };

    private static string Contents(BackupSet set)
    {
        var count = set.Incrementals;
        return set.Backups switch
        {
            [] => "—",
            [{ Type: BackupType.Legacy }] => T("Full (older format)"),
            [{ Type: BackupType.Folder }] => T("Folder (older format)"),
            _ => count switch { 0 => T("Full"), 1 => T("Full + 1 incremental"), _ => T($"Full + {count} incremental") },
        };
    }

    private static string Dates(BackupSet set)
    {
        var from = set.From.ToString("d", CultureInfo.CurrentCulture);
        return set.From.Date == set.To.Date ? set.From.ToString("g", CultureInfo.CurrentCulture) : $"{from} – {set.To.ToString("d", CultureInfo.CurrentCulture)}";
    }

    private static string Details(BackupTransferPlan plan)
    {
        var parts = new List<string>();
        var set = plan.Set;
        var (present, broken) = (plan.Present, set.Broken);
        if (set.Backups.Count == 0) parts.Add(T("Can't be restored: incomplete"));
        else
        {
            if (plan.Complete) parts.Add(T("Already here"));
            else if (plan.Present > 0) parts.Add(T($"{present} already here"));
            if (set.Broken > 0) parts.Add(set.Broken == 1 ? T("1 left out: it can't be restored") : T($"{broken} left out: they can't be restored"));
            if (set.Backups[0].Note == WorldBackup.BeforeRestoreNote) parts.Add(T("Saved automatically before a restore"));
            parts.AddRange(set.Backups.Select(b => b.UserNote).OfType<string>().Distinct());
        }
        return string.Join(" · ", parts);
    }

    private void TickAll(bool ticked)
    {
        _filling = true;
        foreach (ListViewItem item in _list.Items) item.Checked = ticked && CanCopy(item.Index);
        _filling = false;
        ShowCount();
    }

    private void ShowCount()
    {
        var chosen = Chosen;
        var size = BackupProgressForm.FormatBytes(chosen.Sum(p => p.Set.Size));
        var (count, sets) = (chosen.Sum(p => p.Set.Backups.Count), chosen.Count);
        _count.Text = chosen.Count == 0 ? T("Nothing is ticked.")
            : sets == 1 ? T($"{count} backup(s) in 1 row, {size}") : T($"{count} backup(s) in {sets} rows, {size}");
        _ok.Enabled = chosen.Count > 0;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
