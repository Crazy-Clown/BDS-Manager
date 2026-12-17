namespace BdsManager;

/// <summary>The instance that is duplicated.</summary>
/// <param name="Size">Measures what is copied; called in the background.</param>
internal sealed record CopySource(string Name, bool Running, Func<CancellationToken, long> Size);

/// <summary>A row of the list with network interfaces.</summary>
/// <param name="Adapter">Null for the default interface: players can join through every adapter.</param>
/// <param name="Effect">What choosing it does.</param>
internal sealed record InterfaceChoice(NetworkAdapter? Adapter, string Name, string Effect, Color Colour);

/// <summary>Asks for the name, version, network interface and place of a new instance, or for the name and place of a copy of one.</summary>
internal sealed class NewInstanceDialog : OreForm
{
    private readonly IReadOnlyCollection<Instance> _all;
    private readonly string _instancesFolder;
    private readonly OreTextBox _name = new() { MaxLength = 80, Width = 560, AccessibleName = T("Instance name") };
    private readonly OreRadioButton _release = new() { Text = T("Official release (recommended)"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly OreRadioButton _preview = new() { Text = T("Preview (beta): only for players with Minecraft Preview"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly Label _path = new() { AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false, Margin = new Padding(3, 2, 3, 6) };
    private readonly Label _problem = new() { AutoSize = true, MaximumSize = new Size(600, 0), UseMnemonic = false, ForeColor = Ore.Red, Margin = new Padding(6, 6, 3, 0) };
    private readonly OreButton _create = new() { Text = T("Create Instance"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly Label _size = new() { AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(3, 6, 3, 2) };
    private readonly OreComboBox _interface = new() { Width = 560, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("Network interface") };
    private readonly Label _effect = new() { AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false, Margin = new Padding(3, 6, 3, 2) };
    private readonly IReadOnlyList<InterfaceChoice> _interfaces;
    private readonly CancellationTokenSource _closed = new();
    private readonly CopySource? _copy;
    private string _place;
    private long? _bytes;

    public string InstanceName => _name.Text.Trim();
    public string Folder => Path.Combine(_place, InstanceName);
    public bool Preview => _preview.Checked;

    /// <summary>The network interface for the new instance; null for the default one.</summary>
    public NetworkAdapter? Adapter => _interface.SelectedIndex < 0 ? null : _interfaces[_interface.SelectedIndex].Adapter;

    /// <summary>True if the user would rather open a server there is already.</summary>
    public bool OpenExisting { get; private set; }

    /// <param name="current">The name of the instance that is open, if any.</param>
    /// <param name="forWorld">A world of Minecraft Preview that is to be imported into the new instance: then it has to be a Preview server.</param>
    /// <param name="copy">The instance to duplicate, instead of installing a new server.</param>
    /// <param name="interfaces">The network interfaces to choose from, the default one first. A copy keeps the one of its original.</param>
    public NewInstanceDialog(IReadOnlyCollection<Instance> all, string instancesFolder, Icon icon, string? current, string? forWorld = null, CopySource? copy = null,
        IReadOnlyList<InterfaceChoice>? interfaces = null)
    {
        _interfaces = interfaces ?? [];
        _copy = copy;
        _all = all;
        _place = _instancesFolder = instancesFolder;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = copy == null ? T("New Instance") : T("Duplicate Instance");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _name.Text = copy == null ? Instances.SuggestName(all, instancesFolder) : Instances.SuggestCopyName(all, copy.Name, instancesFolder);
        _preview.Checked = forWorld != null;
        _release.Checked = forWorld == null;
        _release.Enabled = forWorld == null;

        var change = new OreButton { Text = T("Other Place…"), AutoSize = true };
        change.Click += (_, _) => ChoosePlace();
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        if (forWorld != null)
            stack.Controls.Add(Note(T($"\"{forWorld}\" needs a Preview server. BDS Manager creates one as a new instance, opens it and then shows the import again."), new Padding(6, 0, 3, 10)));
        stack.Controls.Add(Section(T("Instance name"), _name));
        if (copy == null) stack.Controls.Add(Section(T("Version"), _release, _preview));
        if (_interfaces.Count > 0)
        {
            _interface.Items.AddRange([.. _interfaces.Select(i => i.Name)]);
            _interface.SelectedIndexChanged += (_, _) =>
            {
                if (_interface.SelectedIndex >= 0) (_effect.Text, _effect.ForeColor) = (_interfaces[_interface.SelectedIndex].Effect, _interfaces[_interface.SelectedIndex].Colour);
            };
            _interface.SelectedIndex = 0;
            stack.Controls.Add(Section(T("Network interface"), _interface, _effect));
        }
        stack.Controls.Add(copy == null ? Section(T("Installed in this folder"), _path, change) : Section(T("Copied to this folder"), _path, change, _size));
        if (copy is { Name: var original })
        {
            _create.Text = T("Duplicate Instance");
            stack.Controls.Add(Note(T($"\"{original}\" is copied with its server files, worlds, add-ons and settings. Its backups and player history are not copied, and neither is a Discord webhook of its own.") +
                (copy.Running ? " " + T($"\"{original}\" is running: it is stopped safely first and started again afterwards.") : ""), new Padding(6, 6, 3, 0)));
        }
        else stack.Controls.Add(Note(T("BDS Manager downloads the latest version from minecraft.net, sets it up and opens it. Its worlds, settings, permissions and backups are separate from those of your other instances.") +
            (current == null ? "" : " " + T($"\"{current}\" stays as it is, and its server keeps running.")), new Padding(6, 6, 3, 0)));
        if (copy == null) stack.Controls.Add(Note(T("During the set-up, Windows asks whether Windows PowerShell may make changes. That is BDS Manager setting the Windows Firewall rules, so players can connect to the new server."), new Padding(6, 8, 3, 0)));
        stack.Controls.Add(_problem);

        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var existing = new OreButton { Text = T("Open Existing…"), AutoSize = true, Visible = forWorld == null && copy == null, AccessibleDescription = T("Open a server you already have instead") };
        existing.Click += (_, _) =>
        {
            OpenExisting = true;
            DialogResult = DialogResult.OK;
        };
        _create.Click += (_, _) =>
        {
            ShowProblem();
            if (_create.Enabled) DialogResult = DialogResult.OK;
        };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, _create]);
        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 14, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(existing, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);
        stack.Controls.Add(bottom);
        Controls.Add(stack);
        _name.TextChanged += (_, _) => ShowProblem();
        ShowProblem();
        AcceptButton = _create;
        CancelButton = cancel;
        ActiveControl = _name;
        ResumeLayout(performLayout: true);
    }

    private static OreSection Section(string title, params Control[] controls)
    {
        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        foreach (var control in controls) grid.Controls.Add(control);
        var section = new OreSection { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        section.Controls.Add(grid);
        return section;
    }

    private static Label Note(string text, Padding margin) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(600, 0), ForeColor = Ore.Muted, Margin = margin, UseMnemonic = false };

    private void ShowProblem()
    {
        string? problem;
        try { problem = Instances.Problem(_all, _place, InstanceName, _instancesFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { problem = ex.Message; }
        _path.Text = WorldNames.Validate(InstanceName) != null ? _place : Folder;
        _problem.Text = problem ?? "";
        _problem.Visible = problem != null;
        _create.Enabled = problem == null;
        if (_copy != null) ShowSize();
    }

    /// <summary>How much is copied, and how much room there is for it.</summary>
    private void ShowSize()
    {
        if (_bytes is not { } bytes)
        {
            _size.Text = T("Measuring its size…");
            return;
        }
        var size = SystemSummary.FormatBytes(bytes);
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_place))!);
            if (drive.IsReady)
            {
                var (free, letter) = (SystemSummary.FormatBytes(drive.AvailableFreeSpace), drive.Name.TrimEnd('\\'));
                _size.Text = T($"{size} to copy, {free} free on {letter}");
                _size.ForeColor = drive.AvailableFreeSpace < bytes ? Ore.Red : Ore.Muted;
                return;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { } // a network folder
        _size.Text = T($"{size} to copy");
        _size.ForeColor = Ore.Muted;
    }

    private async void MeasureCopy(CopySource copy)
    {
        try
        {
            var bytes = await Task.Run(() => copy.Size(_closed.Token), _closed.Token);
            if (IsDisposed) return;
            _bytes = bytes;
            ShowSize();
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed && !_closed.IsCancellationRequested) _size.Text = ""; // copying it says what is wrong
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed.Cancel();
        base.OnFormClosed(e);
    }

    private void ChoosePlace()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Choose an empty folder for the new instance, or where to create its folder"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(_place) ? _place : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dialog.SelectedPath;
        try
        {
            // An empty folder, such as one just made in the dialog, is taken to be the server's own.
            if (Path.GetDirectoryName(chosen) is { } parent && !Instances.Same(chosen, _instancesFolder) && !Directory.EnumerateFileSystemEntries(chosen).Any())
                (_place, _name.Text) = (parent, Path.GetFileName(chosen));
            else _place = chosen;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Prompt.Message(this, ex.Message, TaskDialogIcon.Error); }
        ShowProblem();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
        if (_copy != null) MeasureCopy(_copy);
    }
}
