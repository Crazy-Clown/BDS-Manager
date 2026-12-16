using System.Globalization;

namespace BdsManager;

/// <summary>Lists the worlds Minecraft has on this PC, to choose one to import.</summary>
internal sealed class LocalWorldsDialog : OreForm
{
    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 120) };

    private readonly Func<Task<IReadOnlyList<LocalWorld>?>>? _findOthers;
    private readonly OreButton _others = new() { Text = T("Other Windows Users…"), AutoSize = true, Shield = true };
    private bool _searching;

    /// <summary>The world chosen.</summary>
    public LocalWorld? Chosen => _list.SelectedItems.Count == 1 ? (LocalWorld)_list.SelectedItems[0].Tag! : null;

    /// <param name="findOthers">Looks for the worlds of other Windows users, asking for permission first (null if refused or failed). Without it, there is no button for it.</param>
    public LocalWorldsDialog(IReadOnlyList<LocalWorld> worlds, Icon icon, Func<Task<IReadOnlyList<LocalWorld>?>>? findOthers = null)
    {
        _findOthers = findOthers;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Import Local World");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(720, 460);
        MinimumSize = new Size(700, 360);

        _list.AccessibleName = T("Minecraft worlds on this PC");
        _list.Columns.Add(T("World Name"), 220);
        _list.Columns.Add(T("Last played"), 150);
        _list.Columns.Add(T("Game mode"), 100);
        _list.Columns.Add(T("Size"), 90);
        Add(worlds);
        _list.FitColumns();

        var import = new OreButton { Text = T("Import World…"), AutoSize = true, Kind = ButtonKind.Primary, DialogResult = DialogResult.OK };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        _list.SelectedIndexChanged += (_, _) => import.Enabled = Chosen != null;
        _list.DoubleClick += (_, _) => { if (Chosen != null) DialogResult = DialogResult.OK; };
        if (_list.Items.Count > 0) _list.Items[0].Selected = _list.Items[0].Focused = true;
        import.Enabled = _list.Items.Count > 0;

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, import]);
        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _others.Visible = findOthers != null;
        _others.AccessibleDescription = T("Shows the Minecraft worlds of the other Windows users of this PC. Windows asks for administrator permission.");
        _others.Click += async (_, _) => await ShowOthersAsync();
        bottom.Controls.Add(_others, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);
        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // never wider than the window
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(new Label
        {
            Text = (worlds.Count > 0 ? T("These are your Minecraft worlds on this PC.") : T("You have no Minecraft worlds on this PC.")) + " " +
                   T("The one you choose is copied to the server; the original stays as it is. Close the world in Minecraft first."),
            AutoSize = true, MaximumSize = new Size(670, 0), ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        });
        all.Controls.Add(new OreFrame(_list));
        all.Controls.Add(bottom);
        Controls.Add(all);
        AcceptButton = import;
        CancelButton = cancel;
        ActiveControl = _list;
        ResumeLayout(performLayout: true);
    }

    private void Add(IReadOnlyList<LocalWorld> worlds)
    {
        var withOwner = _list.Columns.Count > 4;
        foreach (var world in worlds)
        {
            var item = new ListViewItem([
                world.Preview ? T($"{world.Name} (Minecraft Preview)") : world.Name,
                world.LastPlayed?.ToString("g", CultureInfo.CurrentCulture) ?? "—",
                world.GameMode is { } mode ? WorldSettings.ValueOf(mode) : "—",
                BackupProgressForm.FormatBytes(world.Size),
            ]) { Tag = world };
            if (withOwner) item.SubItems.Add(world.Owner ?? "");
            _list.Items.Add(item);
        }
    }

    private async Task ShowOthersAsync()
    {
        if (_searching || _findOthers == null) return;
        _searching = true;
        _others.Enabled = false;
        UseWaitCursor = true;
        IReadOnlyList<LocalWorld>? found = null;
        try { found = await _findOthers(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed) Prompt.Message(this, T($"The worlds of other Windows users could not be read.\n\n{ex.Message}"), TaskDialogIcon.Error);
        }
        _searching = false;
        if (IsDisposed) return;
        UseWaitCursor = false;
        _others.Enabled = found == null; // once is enough; after a refusal it can be tried again
        if (found == null) return;
        if (found.Count == 0)
        {
            Prompt.Message(this, T("The other Windows users of this PC have no Minecraft worlds."), TaskDialogIcon.Information);
            return;
        }
        _list.BeginUpdate();
        _list.Columns.Add(T("Windows user"), 120);
        foreach (ListViewItem item in _list.Items) item.SubItems.Add(T("You"));
        Add(found);
        _list.FitColumns();
        if (_list.SelectedItems.Count == 0) _list.Items[0].Selected = _list.Items[0].Focused = true;
        _list.EndUpdate();
        _list.Focus();
    }

    /// <summary>Not while the search is starting: there would be nobody left to end it.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_searching && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
