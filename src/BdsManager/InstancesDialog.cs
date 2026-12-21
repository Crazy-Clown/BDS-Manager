using System.Diagnostics;
using System.Globalization;

namespace BdsManager;

/// <summary>What the windows show of an instance.</summary>
/// <param name="Version">Its Bedrock Dedicated Server's version, if known.</param>
internal sealed record InstanceRow(string Name, string Folder, bool Preview, string? Version, DateTime? Created, bool Loaded = false)
{
    public Color Colour { get; init; }
    public int ColourNumber { get; init; } = -1;
    public IReadOnlyList<string> Tags { get; init; } = [];
    public bool Running { get; init; }
    public bool Update { get; init; }              // there is a newer version for it
    public string State { get; init; } = "";
    public Color StateColour { get; init; } = Ore.Text;
    public string Tcp { get; init; } = "";
    public string Udp { get; init; } = "";
    public string World { get; init; } = "";       // the world it runs, or the one it starts with
    public bool CanStart { get; init; }
    public bool CanStop { get; init; }
}

/// <summary>
/// Open Instance: lists the instances to choose one. Manage Instances: shows what each one is, whether its server runs and
/// on which ports, and changes its colour and labels. Both can also use a server that isn't listed, and delete one. The window closes with what to do in
/// <see cref="Action"/>; MainForm does it and shows the window again if there is more to choose.
/// </summary>
internal sealed class InstancesDialog : OreForm
{
    public enum Choice { None, Open, New, Locate, Rename, Duplicate, Delete, Network, Worlds, Import }

    private readonly OreListView _list = new() { MultiSelect = false, ShortenLast = true, MinimumSize = new Size(0, 140), ColourOf = item => ((InstanceRow)item.Tag!).Colour };
    private readonly OreComboBox _search;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1500 };
    private readonly OreButton _labels = new() { Text = T("Labels…"), AutoSize = true, AccessibleDescription = T("Change the labels of the selected instance") };
    private readonly OreButton _worlds = new() { Text = T("Worlds"), AutoSize = true, AccessibleDescription = T("Show the worlds of the selected instance") };
    private readonly OreButton _network = new() { Text = T("Network Settings"), AutoSize = true, AccessibleDescription = T("Show the ports and network settings of the selected instance") };
    private readonly Label _problem = new() { AutoSize = true, ForeColor = Ore.Red, Margin = new Padding(4, 8, 4, 0), UseMnemonic = false };
    private readonly OreButton _open = new() { Text = T("Open Instance"), AutoSize = true, Kind = ButtonKind.Caution };
    private readonly OreButton _new = new() { Text = T("New Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _delete = new() { Text = T("Delete…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _locate = new() { Text = T("Locate…"), AutoSize = true, AccessibleDescription = T("Choose where the folder of this instance is now") };
    private readonly OreButton _rename = new() { Text = T("Rename…"), AutoSize = true, AccessibleDescription = T("Give the selected instance another name") };
    private readonly OreButton _duplicate = new() { Text = T("Duplicate…"), AutoSize = true, AccessibleDescription = T("Make a copy of the selected instance with its worlds and settings") };
    private readonly ContextMenuStrip _menu = new();
    private readonly SortButtons _sort = new() { Anchor = AnchorStyles.Left, Margin = new Padding(4, 0, 3, 0) };
    private readonly ToolTip _sortTip = Ore.NewToolTip();
    private readonly CancellationTokenSource _closed = new();
    private readonly IDictionary<string, long> _sizes;
    private int _sizeColumn;
    private readonly bool _manage;
    private readonly string _instancesFolder;
    private IReadOnlyList<InstanceRow> _rows;

    /// <summary>How the instances are now: asked again and again while the window is open.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<IReadOnlyList<InstanceRow>>? Refreshed { private get; init; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<InstanceRow, int>? SetColour { private get; init; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<InstanceRow, List<string>>? SetTags { private get; init; }
    /// <summary>Starts or stops the server of an instance, while the window stays open.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<InstanceRow>? StartServer { private get; init; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<InstanceRow>? StopServer { private get; init; }
    /// <summary>Moves an instance up (-1) or down (1) in the list, which is the order everywhere.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<InstanceRow, int>? MoveRow { private get; init; }
    /// <summary>Refresh Instances: takes the instances whose server is missing off the list, and finds new ones in the Instances folder.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action? RefreshInstances { private get; init; }

    /// <summary>What to do with <see cref="ChosenFolder"/>.</summary>
    public Choice Action { get; private set; }

    /// <summary>The server folder that was chosen. One to open may have no server in it, or not be in the list yet.</summary>
    public string ChosenFolder { get; private set; } = "";

    /// <summary>With <see cref="Choice.Locate"/>: where the server of the missing instance in <see cref="ChosenFolder"/> is now.</summary>
    public string LocatedFolder { get; private set; } = "";

    private InstanceRow? Selected => _list.SelectedItems.Count == 1 ? (InstanceRow)_list.SelectedItems[0].Tag! : null;

    /// <param name="select">The folder of the instance to select first.</param>
    /// <param name="sizes">The sizes of the server folders known from before; they are measured again, which can take a moment.</param>
    public InstancesDialog(IReadOnlyList<InstanceRow> rows, bool manage, string instancesFolder, Icon icon, string? select, IDictionary<string, long> sizes)
    {
        _sizes = sizes;
        _rows = rows;
        _manage = manage;
        _instancesFolder = instancesFolder;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = manage ? T("Manage Instances") : T("Open Instance");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(1260, 520);
        MinimumSize = new Size(900, 420);

        _search = new OreComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown, Width = 340, AccessibleName = T("Search by name or label"),
            Complete = typed => InstanceTags.Complete(typed, _rows.Select(r => (r.Name, r.Tags))),
        };
        foreach (var word in rows.Select(r => r.Name).Concat(rows.SelectMany(r => r.Tags)).Distinct(StringComparer.CurrentCultureIgnoreCase)) _search.Items.Add(word);
        _search.TextChanged += (_, _) => Fill(Selected?.Folder);
        _search.Completed += full => _search.Text = full;
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down && !_search.DroppedDown && _list.Items.Count > 0)
            {
                e.Handled = true;
                _list.Focus();
            }
            if (e.KeyCode != Keys.Escape || _search.Text.Length == 0) return;
            e.Handled = e.SuppressKeyPress = true;
            _search.Text = "";
        };

        _list.AccessibleName = T("Instances");
        _list.Columns.Add(T("Instance Name"), 200);
        _list.Columns.Add(T("Labels"), 120);
        _list.Columns.Add(T("Status"), 100);
        _list.Columns.Add(T("World"), 150);
        if (manage)
        {
            _list.Columns.Add(T("TCP port"), 80);
            _list.Columns.Add(T("UDP ports"), 110);
        }
        _list.Columns.Add(T("Release"), 100);
        _list.Columns.Add(T("Server version"), 160);
        _sizeColumn = _list.Columns.Add(T("Size"), 100).Index;
        if (!manage) _list.Columns.Add(T("Created"), 150);
        _list.Columns.Add(manage ? T("Process Location") : T("Folder"), 340);
        _list.ColourClicked += (item, at) =>
        {
            if (item.Tag is InstanceRow row) ColourPalette.Open(_list, row.ColourNumber, colour => { SetColour?.Invoke(row, colour); Reload(); }, at);
        };
        _refresh.Tick += (_, _) => Reload();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) =>
        {
            if (_locate.Visible) LocateSelected();
            else OpenSelected();
        };
        _new.Click += (_, _) => Finish(Choice.New, "");
        _locate.Click += (_, _) => LocateSelected();

        _open.Click += (_, _) => OpenSelected();
        _delete.Click += (_, _) => DeleteSelected();
        _rename.Click += (_, _) => RenameSelected();
        _duplicate.Click += (_, _) => DuplicateSelected();
        _labels.Click += (_, _) => LabelSelected();
        _network.Click += (_, _) => { if (Selected is { } row) Finish(Choice.Network, row.Folder); };
        _worlds.Click += (_, _) => { if (Selected is { } row) Finish(Choice.Worlds, row.Folder); };
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Delete) DeleteSelected();
            else if (e.KeyData == Keys.F2) RenameSelected();
        };
        BuildMenu();
        _list.ContextMenuStrip = _menu;
        // Only Manage Instances is on the Server page; Open Instance is for when there is no server to show.
        // In Manage Instances, Import Instance takes in a server from the disk: linked where it is, or copied into the instances folder.
        var find = new OreButton { Text = T("Import Instance…"), AutoSize = true, Kind = ButtonKind.Caution, AccessibleDescription = T("Choose the program of a server to link to BDS Manager or copy into it") };
        find.Click += (_, _) => Finish(Choice.Import, "");
        var refresh = new OreButton { Text = T("Refresh Instances"), AutoSize = true, AccessibleDescription = T("Take the instances whose server is missing off the list, and find new ones") };
        refresh.Click += (_, _) => RefreshList();
        var browse = new OreButton { Text = T("Browse Folder…"), AutoSize = true, AccessibleDescription = T("Choose the folder of a server that isn't in the list") };
        browse.Click += (_, _) => BrowseFolder();
        var exe = new OreButton { Text = T("Choose bedrock_server.exe…"), AutoSize = true, AccessibleDescription = T("Choose the program of a server that isn't in the list") };
        exe.Click += (_, _) => BrowseExe();
        // To manage them: what is done with the selected one first, below it the rest.
        var left = Flow(FlowDirection.LeftToRight, manage ? [_new, find, refresh] : [_open, _new, browse, exe, _locate]);
        FlowLayoutPanel right;
        if (manage)
        {
            var close = new OreButton { Text = T("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
            right = Flow(FlowDirection.RightToLeft, close);
            AcceptButton = CancelButton = close;
        }
        else
        {
            var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
            right = Flow(FlowDirection.RightToLeft, cancel, _delete);
            AcceptButton = _rows.Count == 0 ? _new : _open;
            CancelButton = cancel;
        }
        right.Anchor = AnchorStyles.Right;

        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = manage ? 2 : 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 10, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        if (manage)
        {
            var selected = Flow(FlowDirection.LeftToRight, _rename, _labels, _network, _worlds, _duplicate, _locate);
            var delete = Flow(FlowDirection.RightToLeft, _delete);
            delete.Anchor = AnchorStyles.Right;
            selected.Margin = delete.Margin = new Padding(0, 0, 0, 8);
            bottom.Controls.Add(selected, 0, 0);
            bottom.Controls.Add(delete, 1, 0);
        }
        bottom.Controls.Add(left, 0, manage ? 1 : 0);
        bottom.Controls.Add(right, 1, manage ? 1 : 0);
        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // never wider than the window
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var intro = new Label
        {
            Text = manage
                ? T("These are all the servers BDS Manager knows. Click the square before a name to choose another colour. Delete shows what is deleted first, and can also take an instance off this list only.")
                : T("Choose the instance to open. A server that isn't in the list can be opened by its folder or its bedrock_server.exe."),
            AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        };
        all.Controls.Add(intro);
        var searchLabel = new Label { Text = T("Search:"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 3, 6, 3) };
        var orderLabel = new Label { Text = T("Order:"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(16, 3, 2, 3) };
        _sort.AccessibleName = T("Move the selected instance up or down");
        _sortTip.SetToolTip(_sort, _sort.AccessibleName);
        _sort.Up += () => MoveSelected(-1);
        _sort.Down += () => MoveSelected(1);
        var searchRow = Flow(FlowDirection.LeftToRight, searchLabel, _search, orderLabel, _sort, _found);
        searchRow.Margin = new Padding(0, 0, 0, 6);
        all.Controls.Add(searchRow);
        all.Controls.Add(new OreFrame(_list));
        all.Controls.Add(_problem);
        all.Controls.Add(bottom);
        all.SizeChanged += (_, _) => intro.MaximumSize = _problem.MaximumSize = new Size(all.ClientSize.Width - all.Padding.Horizontal - 8, 0);
        Controls.Add(all);
        Fill(select ?? _rows.FirstOrDefault(r => !r.Loaded)?.Folder);
        ActiveControl = _list;
        ResumeLayout(performLayout: true);
    }

    private static FlowLayoutPanel Flow(FlowDirection direction, params Control[] controls)
    {
        var flow = new FlowLayoutPanel { FlowDirection = direction, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
        flow.Controls.AddRange(controls);
        return flow;
    }

    private readonly Label _found = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Ore.Muted, Margin = new Padding(8, 3, 3, 3) };

    private List<InstanceRow> Matching => [.. _rows.Where(r => InstanceTags.Matches(_search.Text, r.Name, r.Tags, r.Folder))];

    /// <summary>What the columns say about an instance.</summary>
    private string[] Cells(InstanceRow row)
    {
        var valid = Instances.HasServer(row.Folder);
        var name = row.Loaded ? T($"{row.Name} (open now)") : row.Name;
        List<string> cells = [name, InstanceTags.Join(row.Tags), !valid ? T("Missing") : !_manage ? row.Running ? T("Running") : T("Offline") : row.State, row.World];
        if (_manage) cells.AddRange([row.Tcp, row.Udp]);
        cells.AddRange([row.Preview ? T("Preview (beta)") : T("Official"), VersionText(row, valid), SizeText(row)]);
        if (!_manage) cells.Add(row.Created?.ToString("g", CultureInfo.CurrentCulture) ?? "—");
        cells.Add(_manage ? Path.Combine(row.Folder, ServerInstaller.ServerExe) : row.Folder);
        return [.. cells];
    }

    /// <summary>The instances as they are now: servers may have been started or stopped, or something changed here.</summary>
    private void Reload()
    {
        if (Refreshed == null || IsDisposed) return;
        var rows = Refreshed();
        if (!rows.Select(r => r.Folder).SequenceEqual(_rows.Select(r => r.Folder), StringComparer.OrdinalIgnoreCase)) return; // the list itself changes only after the window closed
        _rows = rows;
        var shown = Matching;
        if (shown.Count != _list.Items.Count)
        {
            Fill(Selected?.Folder);
            return;
        }
        var changed = false;
        for (var i = 0; i < shown.Count; i++)
        {
            var (item, cells) = (_list.Items[i], Cells(shown[i]));
            if (item.Tag is InstanceRow old && old.Colour != shown[i].Colour) _list.Invalidate(item.Bounds);
            item.Tag = shown[i];
            for (var c = 0; c < cells.Length; c++)
            {
                if (item.SubItems[c].Text == cells[c]) continue;
                item.SubItems[c].Text = cells[c];
                changed = true;
            }
            Colour(item);
        }
        if (changed) _list.FitColumns();
        UpdateButtons();
    }

    /// <summary>Refresh Instances: the missing ones go, new ones come, and the list is shown again as it is now.</summary>
    private void RefreshList()
    {
        if (RefreshInstances == null || Refreshed == null || IsDisposed) return;
        var selected = Selected?.Folder;
        RefreshInstances();
        _rows = Refreshed();
        Fill(selected);
    }

    private void Colour(ListViewItem item)
    {
        var row = (InstanceRow)item.Tag!;
        var colour = !Instances.HasServer(row.Folder) ? Ore.Red : Ore.Text;
        item.UseItemStyleForSubItems = false;
        foreach (ListViewItem.ListViewSubItem cell in item.SubItems)
            if (cell.ForeColor != colour) cell.ForeColor = colour;
        if (colour == Ore.Red) return;
        item.SubItems[1].ForeColor = Ore.Muted;
        item.SubItems[2].ForeColor = row.Running || _manage ? row.Running && !_manage ? Ore.Green : row.StateColour : Ore.Muted;
        item.SubItems[3].ForeColor = row.Running ? Ore.Text : Ore.Muted; // only the world a server runs stands out
    }

    private void Fill(string? select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        var missing = _rows.Count(r => !Instances.HasServer(r.Folder));
        var shown = Matching;
        foreach (var row in shown)
        {
            var item = new ListViewItem(Cells(row)) { Tag = row };
            Colour(item);
            _list.Items.Add(item);
            if (select != null && Instances.Same(row.Folder, select)) item.Selected = item.Focused = true;
        }
        if (_list.Items.Count > 0 && _list.SelectedItems.Count == 0) _list.Items[0].Selected = _list.Items[0].Focused = true;
        _list.FitColumns();
        _list.EndUpdate();
        _found.Text = _search.Text.Length == 0 ? "" : T($"{shown.Count} of {_rows.Count} instances");
        _problem.Visible = missing > 0 || _rows.Count == 0;
        _problem.ForeColor = missing > 0 ? Ore.Red : Ore.Muted;
        _problem.Text = _rows.Count == 0 ? T("There are no instances yet.")
            : _manage ? T($"Error: bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected. Select one and use Locate if you know where it is now, or Refresh Instances to take all of them off the list.")
            : T($"bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected. Select one and use Locate if you know where it is now.");
        UpdateButtons();
    }

    private static string VersionText(InstanceRow row, bool valid) =>
        !valid ? T("Missing") : row.Version is not { } version ? T("Unknown") : row.Update ? T($"{version} (update)") : version;

    private string SizeText(InstanceRow row) => !Directory.Exists(row.Folder) ? "—" : _sizes.TryGetValue(row.Folder, out var size) ? SystemSummary.FormatBytes(size) : "…";

    /// <summary>Measures the folders one after the other in the background, as a server with large worlds can take a while.</summary>
    private async void MeasureSizes()
    {
        foreach (var row in _rows)
        {
            if (!Directory.Exists(row.Folder)) continue;
            long? size = null;
            try { size = await Task.Run(() => SystemSummary.FolderSize(row.Folder, _closed.Token), _closed.Token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
            if (_closed.IsCancellationRequested || IsDisposed) return;
            if (size is { } bytes) _sizes[row.Folder] = bytes;
            if (_list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag is InstanceRow shown && Instances.Same(shown.Folder, row.Folder)) is not { } item) continue;
            var text = size == null ? T("Unknown") : SizeText(row);
            if (item.SubItems[_sizeColumn].Text == text) continue;
            item.SubItems[_sizeColumn].Text = text;
            _list.FitColumns();
        }
    }

    /// <summary>Moves the selected instance a place up or down. The list keeps that order, here and everywhere else.</summary>
    private void MoveSelected(int by)
    {
        if (Selected is not { } row || MoveRow == null || Refreshed == null) return;
        MoveRow(row, by);
        _rows = Refreshed();
        Fill(row.Folder);
    }

    private void UpdateButtons()
    {
        // The arrows move the selected instance in the whole list, so not while a search shows only some of it.
        var place = Selected is { } chosen && _search.Text.Length == 0 ? _rows.ToList().FindIndex(r => Instances.Same(r.Folder, chosen.Folder)) : -1;
        (_sort.CanUp, _sort.CanDown) = (place > 0, place >= 0 && place < _rows.Count - 1);
        // Without any instances, New Instance takes the place of Open Instance.
        _open.Visible = _rows.Count > 0;
        _open.Enabled = Selected is { Loaded: false };
        _delete.Enabled = Selected != null;
        var missing = Selected is { } row && !Instances.HasServer(row.Folder);
        _locate.Visible = missing;
        _rename.Enabled = _labels.Enabled = Selected != null;
        _network.Enabled = _worlds.Enabled = Selected != null && !missing;
        _duplicate.Enabled = Selected != null && !missing;
        _delete.Text = missing ? T("Remove") : T("Delete…"); // nothing to delete if it's missing
    }

    private void OpenSelected()
    {
        if (Selected is not { Loaded: false } row) return;
        Finish(Choice.Open, row.Folder);
    }

    private void Finish(Choice action, string folder)
    {
        (Action, ChosenFolder) = (action, folder);
        DialogResult = DialogResult.OK;
    }

    private void LocateSelected()
    {
        if (Selected is not { } row) return;
        var name = row.Name;
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Locate Instance"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = Directory.Exists(_instancesFolder) ? _instancesFolder : Path.GetDirectoryName(row.Folder) is { } parent && Directory.Exists(parent) ? parent : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (Instances.Locate(dialog.SelectedPath) is not { } folder)
        {
            Prompt.Message(this, T($"There is no {ServerInstaller.ServerExe} in:\n{dialog.SelectedPath}"), TaskDialogIcon.Error);
            return;
        }
        LocatedFolder = folder;
        Finish(Choice.Locate, row.Folder);
    }

    private void DeleteSelected()
    {
        if (Selected is { } row) Finish(Choice.Delete, row.Folder);
    }

    private void RenameSelected()
    {
        if (_manage && Selected is { } row) Finish(Choice.Rename, row.Folder);
    }

    /// <summary>Asks for the labels of the selected instance. They are typed with commas between them.</summary>
    private void LabelSelected()
    {
        if (Selected is not { } row) return;
        var name = row.Name;
        var used = _rows.SelectMany(r => r.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var input = new PromptInput(T("Labels, with commas between them:"), 200) { Text = InstanceTags.Join(row.Tags) };
        var save = new TaskDialogButton(T("Save"));
        if (Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"Labels of \"{name}\""),
            Text = T("Labels help you to find and recognize an instance, for example: survival, family, test.") + (used.Count == 0 ? "" : "\n\n" + T("In use already:") + " " + string.Join(", ", used)),
            Icon = TaskDialogIcon.Information,
            Buttons = { save, TaskDialogButton.Cancel },
            DefaultButton = save,
            AllowCancel = true,
        }, input) != save) return;
        SetTags?.Invoke(row, InstanceTags.Parse(input.Text));
        Reload();
    }

    private void DuplicateSelected()
    {
        if (_duplicate.Enabled && Selected is { } row) Finish(Choice.Duplicate, row.Folder);
    }

    /// <summary>Right-click menu: what can be done with the instance under the mouse, or on the empty area how to get another one.</summary>
    private void BuildMenu()
    {
        var open = new ToolStripMenuItem(_manage ? T("Open") : T("Open Instance"), null, (_, _) => OpenSelected()) { Font = new Font(_menu.Font, FontStyle.Bold) };
        var start = new ToolStripMenuItem(T("Start Server"), null, (_, _) => { if (Selected is { } row) StartServer?.Invoke(row); });
        var stop = new ToolStripMenuItem(T("Stop Server"), null, (_, _) => { if (Selected is { } row) StopServer?.Invoke(row); });
        var running = new ToolStripSeparator();
        var locate = new ToolStripMenuItem(T("Locate…"), null, (_, _) => LocateSelected());
        var show = new ToolStripMenuItem(T("Open Folder"), null, (_, _) =>
        {
            if (Selected is { } row && Directory.Exists(row.Folder))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{row.Folder}\"") { UseShellExecute = true })?.Dispose();
        });
        var copy = new ToolStripMenuItem(T("Copy Path"), null, (_, _) =>
        {
            if (Selected is not { } row) return;
            try { Clipboard.SetText(_manage ? Path.Combine(row.Folder, ServerInstaller.ServerExe) : row.Folder); }
            catch (System.Runtime.InteropServices.ExternalException) { } // another program is using the clipboard
        });
        var rename = new ToolStripMenuItem(T("Rename…"), null, (_, _) => RenameSelected()) { ShortcutKeyDisplayString = "F2" };
        var duplicate = new ToolStripMenuItem(T("Duplicate…"), null, (_, _) => DuplicateSelected());
        var labels = new ToolStripMenuItem(T("Labels…"), null, (_, _) => LabelSelected());
        var network = new ToolStripMenuItem(T("Network Settings"), null, (_, _) => { if (Selected is { } row) Finish(Choice.Network, row.Folder); });
        var worlds = new ToolStripMenuItem(T("Worlds"), null, (_, _) => { if (Selected is { } row) Finish(Choice.Worlds, row.Folder); });
        var change = new ToolStripSeparator();
        var delete = new ToolStripMenuItem(T("Delete…"), null, (_, _) => DeleteSelected());
        var create = new ToolStripMenuItem(T("New Instance…"), null, (_, _) => Finish(Choice.New, ""));
        var find = new ToolStripMenuItem(_manage ? T("Import Instance…") : T("Open Instance…"), null, (_, _) => { if (_manage) Finish(Choice.Import, ""); else BrowseExe(); }); // one that isn't in the list
        var line = new ToolStripSeparator();
        _menu.Items.AddRange([open, start, stop, running, locate, show, copy, change, rename, labels, network, worlds, duplicate, delete, line, create, find]);
        var clicked = false; // otherwise it was opened with the menu key, for the selected instance
        _list.MouseDown += (_, e) => clicked = e.Button == MouseButtons.Right;
        _menu.Opening += (_, _) =>
        {
            var at = _list.PointToClient(Cursor.Position);
            var item = clicked ? _list.GetItemAt(at.X, at.Y) : null;
            if (item != null) item.Selected = item.Focused = true;
            var row = item != null || !clicked ? Selected : null;
            clicked = false;
            open.Visible = show.Visible = copy.Visible = line.Visible = delete.Visible = row != null;
            change.Visible = rename.Visible = labels.Visible = network.Visible = worlds.Visible = duplicate.Visible = row != null && _manage;
            network.Enabled = worlds.Enabled = _network.Enabled;
            duplicate.Enabled = _duplicate.Enabled;
            find.Visible = row == null;
            start.Visible = stop.Visible = running.Visible = row != null && _manage && StartServer != null;
            if (row != null)
            {
                start.Enabled = row.CanStart;
                stop.Enabled = row.CanStop;
            }
            locate.Visible = row != null && !Instances.HasServer(row.Folder);
            if (row == null) return;
            open.Enabled = _open.Enabled;
            show.Enabled = Directory.Exists(row.Folder);
            delete.Text = _delete.Text;
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
            _refresh.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Open Instance"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = Directory.Exists(_instancesFolder) ? _instancesFolder : "",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) Use(dialog.SelectedPath);
    }

    private void BrowseExe()
    {
        using var dialog = new OpenFileDialog
        {
            Title = T("Open Instance"),
            Filter = T("Bedrock Dedicated Server|bedrock_server.exe"),
            InitialDirectory = Directory.Exists(_instancesFolder) ? _instancesFolder : "",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) Use(Path.GetDirectoryName(dialog.FileName)!);
    }

    private void Use(string chosen)
    {
        var folder = Instances.Locate(chosen);
        if (_manage && folder == null)
        {
            Prompt.Message(this, T($"There is no {ServerInstaller.ServerExe} in:\n{chosen}"), TaskDialogIcon.Error);
            return;
        }
        // In a folder without a server, BDS Manager offers to install one.
        Finish(Choice.Open, folder ?? chosen);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Never wider than the main window it opens over: the folder column gives way, and shows the whole folder as a tip.
        if ((Owner ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault()) is { Visible: true, WindowState: FormWindowState.Normal } main && Width > main.Width)
            Width = Math.Max(MinimumSize.Width, main.Width);
        WindowPlacement.Center(this);
        MeasureSizes();
        if (Refreshed != null) _refresh.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed.Cancel();
        base.OnFormClosed(e);
    }
}
