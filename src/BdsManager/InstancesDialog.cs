using System.Globalization;

namespace BdsManager;

/// <summary>What the windows show of an instance.</summary>
/// <param name="Version">Its Bedrock Dedicated Server's version, if known.</param>
internal sealed record InstanceRow(string Name, string Folder, bool Preview, string? Version, DateTime? Created, bool Loaded = false);

/// <summary>
/// Open Instance: lists the instances to choose one. Manage Instances: shows what each one is and whether its server is
/// still there, and takes instances off the list. Both can also use a server that isn't listed.
/// </summary>
internal sealed class InstancesDialog : OreForm
{
    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 140) };
    private readonly Label _problem = new() { AutoSize = true, ForeColor = Ore.Red, Margin = new Padding(4, 8, 4, 0), UseMnemonic = false };
    private readonly OreButton _open = new() { Text = T("Open Instance"), AutoSize = true };
    private readonly OreButton _remove = new() { Text = T("Remove"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _cancel = new() { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly bool _manage;
    private readonly string _instancesFolder;
    private readonly Func<string, InstanceRow> _describe;
    private readonly List<InstanceRow> _rows;
    private readonly List<InstanceRow> _removed = [];
    private readonly List<string> _added = [];

    /// <summary>The server folder of the instance to open. It may have no server in it, or not be in the list yet. Null if none was chosen.</summary>
    public string? ChosenFolder { get; private set; }

    /// <summary>Folders of the instances taken off the list.</summary>
    public IReadOnlyList<string> Removed => [.. _removed.Select(r => r.Folder)];

    /// <summary>Folders of servers added to the list.</summary>
    public IReadOnlyList<string> Added => _added;

    private InstanceRow? Selected => _list.SelectedItems.Count == 1 ? (InstanceRow)_list.SelectedItems[0].Tag! : null;

    /// <param name="describe">What to show for a folder that isn't in the list.</param>
    public InstancesDialog(IReadOnlyList<InstanceRow> rows, bool manage, string instancesFolder, Icon icon, Func<string, InstanceRow> describe)
    {
        _rows = [.. rows];
        _manage = manage;
        _instancesFolder = instancesFolder;
        _describe = describe;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = manage ? T("Manage Instances") : T("Open Instance");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(1000, 480);
        MinimumSize = new Size(980, 380);

        _list.AccessibleName = T("Instances");
        _list.Columns.Add(T("Instance Name"), 200);
        if (manage)
        {
            _list.Columns.Add(T("Server program"), 340);
            _list.Columns.Add(T("Release"), 100);
            _list.Columns.Add(T("Server version"), 120);
        }
        else
        {
            _list.Columns.Add(T("Folder"), 400);
            _list.Columns.Add(T("Created"), 150);
        }
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => OpenSelected();

        _open.Click += (_, _) => OpenSelected();
        _remove.Click += (_, _) => RemoveSelected();
        _remove.Visible = manage;
        var browse = new OreButton { Text = T("Browse Folder…"), AutoSize = true, AccessibleDescription = T("Choose the folder of a server that isn't in the list") };
        browse.Click += (_, _) => BrowseFolder();
        var exe = new OreButton { Text = T("Choose bedrock_server.exe…"), AutoSize = true, AccessibleDescription = T("Choose the program of a server that isn't in the list") };
        exe.Click += (_, _) => BrowseExe();
        var left = Flow(FlowDirection.LeftToRight, browse, exe, _remove);
        FlowLayoutPanel right;
        if (manage)
        {
            var close = new OreButton { Text = T("Close"), AutoSize = true, Kind = ButtonKind.Primary, DialogResult = DialogResult.OK };
            right = Flow(FlowDirection.RightToLeft, _cancel, close, _open);
            AcceptButton = close;
        }
        else
        {
            _open.Kind = ButtonKind.Primary;
            right = Flow(FlowDirection.RightToLeft, _cancel, _open);
            AcceptButton = _open;
        }
        right.Anchor = AnchorStyles.Right;
        CancelButton = _cancel;

        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 10, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(left, 0, 0);
        bottom.Controls.Add(right, 1, 0);
        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // never wider than the window
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var intro = new Label
        {
            Text = manage
                ? T("These are all the servers BDS Manager knows. Remove only takes an instance off this list when you click Close: no files are deleted.")
                : T("Choose the instance to open. A server that isn't in the list can be opened by its folder or its bedrock_server.exe."),
            AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        };
        all.Controls.Add(intro);
        all.Controls.Add(new OreFrame(_list));
        all.Controls.Add(_problem);
        all.Controls.Add(bottom);
        all.SizeChanged += (_, _) => intro.MaximumSize = _problem.MaximumSize = new Size(all.ClientSize.Width - all.Padding.Horizontal - 8, 0);
        Controls.Add(all);
        Fill(_rows.FirstOrDefault(r => !r.Loaded)?.Folder);
        ActiveControl = _list;
        ResumeLayout(performLayout: true);
    }

    private static FlowLayoutPanel Flow(FlowDirection direction, params Control[] controls)
    {
        var flow = new FlowLayoutPanel { FlowDirection = direction, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
        flow.Controls.AddRange(controls);
        return flow;
    }

    private void Fill(string? select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        var missing = 0;
        foreach (var row in _rows)
        {
            var valid = Instances.HasServer(row.Folder);
            if (!valid) missing++;
            var name = row.Loaded ? T($"{row.Name} (open now)") : row.Name;
            var item = new ListViewItem(_manage
                ? [name, Path.Combine(row.Folder, ServerInstaller.ServerExe), row.Preview ? T("Preview (beta)") : T("Official"), valid ? row.Version ?? T("Unknown") : T("Missing")]
                : [name, row.Folder, row.Created?.ToString("g", CultureInfo.CurrentCulture) ?? "—"]) { Tag = row };
            if (!valid) item.ForeColor = Ore.Red;
            _list.Items.Add(item);
            if (select != null && Instances.Same(row.Folder, select)) item.Selected = item.Focused = true;
        }
        if (_list.Items.Count > 0 && _list.SelectedItems.Count == 0) _list.Items[0].Selected = _list.Items[0].Focused = true;
        _list.FitColumns();
        _list.EndUpdate();
        _problem.Visible = missing > 0 || _rows.Count == 0;
        _problem.ForeColor = missing > 0 ? Ore.Red : Ore.Muted;
        _problem.Text = _rows.Count == 0 ? T("There are no instances yet.")
            : _manage ? T($"Error: bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected. Remove takes the selected one off the list.")
            : T($"bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected.");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _open.Enabled = Selected is { Loaded: false };
        // The open instance stays listed while it works. One in the Instances folder would be found again straight away.
        _remove.Enabled = Selected is { } row && (!Instances.HasServer(row.Folder) || !row.Loaded && !Instances.Inside(row.Folder, _instancesFolder));
        _cancel.Visible = !_manage || _removed.Count + _added.Count > 0;
    }

    private void OpenSelected()
    {
        if (Selected is not { Loaded: false } row) return;
        ChosenFolder = row.Folder;
        DialogResult = DialogResult.OK;
    }

    private void RemoveSelected()
    {
        if (Selected is not { } row || !_remove.Enabled) return;
        var at = _rows.IndexOf(row);
        _rows.Remove(row);
        if (_added.RemoveAll(f => Instances.Same(f, row.Folder)) == 0) _removed.Add(row);
        Fill(_rows.Count == 0 ? null : _rows[Math.Min(at, _rows.Count - 1)].Folder);
        _list.Focus();
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Choose the folder that contains bedrock_server.exe"),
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
            Title = T("Choose the bedrock_server.exe of the server"),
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
        folder ??= chosen; // BDS Manager offers to install a server there
        if (!_manage)
        {
            ChosenFolder = folder;
            DialogResult = DialogResult.OK;
            return;
        }
        if (!_rows.Any(r => Instances.Same(r.Folder, folder)))
        {
            var back = _removed.Find(r => Instances.Same(r.Folder, folder));
            if (back != null) _removed.Remove(back);
            else _added.Add(folder);
            _rows.Add(back ?? _describe(folder));
        }
        Fill(folder);
        _list.Focus();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
