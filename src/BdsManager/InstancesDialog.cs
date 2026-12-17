using System.Diagnostics;
using System.Globalization;

namespace BdsManager;

/// <summary>What the windows show of an instance.</summary>
/// <param name="Version">Its Bedrock Dedicated Server's version, if known.</param>
internal sealed record InstanceRow(string Name, string Folder, bool Preview, string? Version, DateTime? Created, bool Loaded = false);

/// <summary>
/// Open Instance: lists the instances to choose one. Manage Instances: shows what each one is and whether its server is
/// still there. Both can also use a server that isn't listed, and delete one. The window closes with what to do in
/// <see cref="Action"/>; MainForm does it and shows the window again if there is more to choose.
/// </summary>
internal sealed class InstancesDialog : OreForm
{
    public enum Choice { None, Open, New, Add, Locate, Rename, Duplicate, Remove, DeleteFiles }

    private readonly OreListView _list = new() { MultiSelect = false, MinimumSize = new Size(0, 140) };
    private readonly Label _problem = new() { AutoSize = true, ForeColor = Ore.Red, Margin = new Padding(4, 8, 4, 0), UseMnemonic = false };
    private readonly OreButton _open = new() { Text = T("Open Instance"), AutoSize = true, Kind = ButtonKind.Caution };
    private readonly OreButton _new = new() { Text = T("New Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _delete = new() { Text = T("Delete…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _locate = new() { Text = T("Locate…"), AutoSize = true, AccessibleDescription = T("Choose where the folder of this instance is now") };
    private readonly OreButton _rename = new() { Text = T("Rename…"), AutoSize = true, AccessibleDescription = T("Give the selected instance another name") };
    private readonly OreButton _duplicate = new() { Text = T("Duplicate…"), AutoSize = true, AccessibleDescription = T("Make a copy of the selected instance with its worlds and settings") };
    private readonly ContextMenuStrip _menu = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly IDictionary<string, long> _sizes;
    private const int SizeColumn = 4;
    private readonly bool _manage;
    private readonly string _instancesFolder;
    private readonly Func<Form, InstanceRow, Choice> _confirmDelete;
    private readonly IReadOnlyList<InstanceRow> _rows;

    /// <summary>What to do with <see cref="ChosenFolder"/>.</summary>
    public Choice Action { get; private set; }

    /// <summary>The server folder that was chosen. One to open may have no server in it, or not be in the list yet.</summary>
    public string ChosenFolder { get; private set; } = "";

    /// <summary>With <see cref="Choice.Locate"/>: where the server of the missing instance in <see cref="ChosenFolder"/> is now.</summary>
    public string LocatedFolder { get; private set; } = "";

    private InstanceRow? Selected => _list.SelectedItems.Count == 1 ? (InstanceRow)_list.SelectedItems[0].Tag! : null;

    /// <param name="select">The folder of the instance to select first.</param>
    /// <param name="sizes">The sizes of the server folders known from before; they are measured again, which can take a moment.</param>
    /// <param name="confirmDelete">Asks whether to take an instance off the list, or to delete its files too.</param>
    public InstancesDialog(IReadOnlyList<InstanceRow> rows, bool manage, string instancesFolder, Icon icon, string? select, IDictionary<string, long> sizes, Func<Form, InstanceRow, Choice> confirmDelete)
    {
        _sizes = sizes;
        _rows = rows;
        _manage = manage;
        _instancesFolder = instancesFolder;
        _confirmDelete = confirmDelete;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = manage ? T("Manage Instances") : T("Open Instance");
        Icon = icon;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(1240, 480);
        MinimumSize = new Size(1220, 380);

        _list.AccessibleName = T("Instances");
        _list.Columns.Add(T("Instance Name"), 200);
        _list.Columns.Add(manage ? T("Server program") : T("Folder"), 340);
        _list.Columns.Add(T("Release"), 100);
        _list.Columns.Add(T("Server version"), 120);
        _list.Columns.Add(T("Size"), 100);
        if (!manage) _list.Columns.Add(T("Created"), 150);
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
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Delete) DeleteSelected();
            else if (e.KeyData == Keys.F2) RenameSelected();
        };
        BuildMenu();
        _list.ContextMenuStrip = _menu;
        var browse = new OreButton { Text = T("Browse Folder…"), AutoSize = true, AccessibleDescription = T("Choose the folder of a server that isn't in the list") };
        browse.Click += (_, _) => BrowseFolder();
        var exe = new OreButton { Text = T("Choose bedrock_server.exe…"), AutoSize = true, AccessibleDescription = T("Choose the program of a server that isn't in the list") };
        exe.Click += (_, _) => BrowseExe();
        // To manage them: what is done with the selected one first, below it the rest.
        var left = Flow(FlowDirection.LeftToRight, manage ? [_new, browse, exe] : [_open, _new, browse, exe, _locate]);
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
            var selected = Flow(FlowDirection.LeftToRight, _open, _rename, _duplicate, _locate);
            var delete = Flow(FlowDirection.RightToLeft, _delete);
            delete.Anchor = AnchorStyles.Right;
            selected.Margin = delete.Margin = new Padding(0, 0, 0, 8);
            bottom.Controls.Add(selected, 0, 0);
            bottom.Controls.Add(delete, 1, 0);
        }
        bottom.Controls.Add(left, 0, manage ? 1 : 0);
        bottom.Controls.Add(right, 1, manage ? 1 : 0);
        var all = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(14) };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // never wider than the window
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var intro = new Label
        {
            Text = manage
                ? T("These are all the servers BDS Manager knows. Delete asks whether to take an instance off this list only, or to delete its files too.")
                : T("Choose the instance to open. A server that isn't in the list can be opened by its folder or its bedrock_server.exe."),
            AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(4, 0, 4, 8),
        };
        all.Controls.Add(intro);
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
            var item = new ListViewItem([name, _manage ? Path.Combine(row.Folder, ServerInstaller.ServerExe) : row.Folder,
                row.Preview ? T("Preview (beta)") : T("Official"), valid ? row.Version ?? T("Unknown") : T("Missing"), SizeText(row)]) { Tag = row };
            if (!_manage) item.SubItems.Add(row.Created?.ToString("g", CultureInfo.CurrentCulture) ?? "—");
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
            : _manage ? T($"Error: bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected. Select one and use Locate if you know where it is now, or Remove to take it off the list.")
            : T($"bedrock_server.exe is missing from {missing} instance(s), shown in red. Their folder was moved or deleted, or is on a drive that isn't connected. Select one and use Locate if you know where it is now.");
        UpdateButtons();
    }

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
            if (_list.Items.Cast<ListViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, row)) is not { } item) continue;
            var text = size == null ? T("Unknown") : SizeText(row);
            if (item.SubItems[SizeColumn].Text == text) continue;
            item.SubItems[SizeColumn].Text = text;
            _list.FitColumns();
        }
    }

    private void UpdateButtons()
    {
        // Without any instances, New Instance takes the place of Open Instance.
        _open.Visible = _rows.Count > 0;
        _open.Enabled = Selected is { Loaded: false };
        _delete.Enabled = Selected != null;
        var missing = Selected is { } row && !Instances.HasServer(row.Folder);
        _locate.Visible = missing;
        _rename.Enabled = Selected != null;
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
            Description = T($"Choose the folder where \"{name}\" is now"),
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
        if (Selected is not { } row) return;
        if (_confirmDelete(this, row) is var choice and not Choice.None) Finish(choice, row.Folder);
    }

    private void RenameSelected()
    {
        if (_manage && Selected is { } row) Finish(Choice.Rename, row.Folder);
    }

    private void DuplicateSelected()
    {
        if (_duplicate.Enabled && Selected is { } row) Finish(Choice.Duplicate, row.Folder);
    }

    /// <summary>Right-click menu: what can be done with the instance under the mouse, or on the empty area with the list.</summary>
    private void BuildMenu()
    {
        var open = new ToolStripMenuItem(T("Open Instance"), null, (_, _) => OpenSelected()) { Font = new Font(_menu.Font, FontStyle.Bold) };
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
        var change = new ToolStripSeparator();
        var delete = new ToolStripMenuItem(T("Delete…"), null, (_, _) => DeleteSelected());
        var create = new ToolStripMenuItem(T("New Instance…"), null, (_, _) => Finish(Choice.New, ""));
        var browse = new ToolStripMenuItem(T("Browse Folder…"), null, (_, _) => BrowseFolder());
        var exe = new ToolStripMenuItem(T("Choose bedrock_server.exe…"), null, (_, _) => BrowseExe());
        var line = new ToolStripSeparator();
        _menu.Items.AddRange([open, locate, show, copy, change, rename, duplicate, delete, line, create, browse, exe]);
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
            change.Visible = rename.Visible = duplicate.Visible = row != null && _manage;
            duplicate.Enabled = _duplicate.Enabled;
            browse.Visible = exe.Visible = row == null;
            locate.Visible = row != null && !Instances.HasServer(row.Folder);
            if (row == null) return;
            open.Enabled = _open.Enabled;
            show.Enabled = Directory.Exists(row.Folder);
            delete.Text = _delete.Text;
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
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
        // In a folder without a server, BDS Manager offers to install one.
        Finish(_manage ? Choice.Add : Choice.Open, folder ?? chosen);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
        MeasureSizes();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed.Cancel();
        base.OnFormClosed(e);
    }
}
