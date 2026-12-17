using System.Globalization;

namespace BdsManager;

// Worlds page: every world in the server's worlds folder, loading one, and creating new ones.
public sealed partial class MainForm
{
    private readonly OreListView _worldList = new()
    {
        MultiSelect = true, // Ctrl+click and Shift+click, to delete several
        Dock = DockStyle.Fill,
        MinimumSize = new Size(0, 90),
    };
    private readonly Label _worldListNote = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(3, 4, 3, 3) };
    private readonly OreButton _loadWorldButton = new() { Text = T("Load World"), AutoSize = true, Kind = ButtonKind.Primary }; // short texts, so it never grows wide
    private readonly OreButton _importWorldButton = new() { Text = T("Import World…"), AutoSize = true };
    private readonly OreButton _importLocalButton = new() { Text = T("Import Local World…"), AutoSize = true };
    private readonly OreButton _exportWorldButton = new() { Text = T("Export World…"), AutoSize = true };
    private readonly OreButton _openWorldFolderButton = new() { Text = T("Open World Folder"), AutoSize = true };
    private readonly OreButton _editWorldButton = new() { Text = T("Edit World…"), AutoSize = true };
    private readonly OreButton _deleteWorldButton = new() { Text = T("Delete World…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private Font? _boldListFont;

    // ───────────────────────────── Layout ─────────────────────────────

    /// <summary>The Worlds page: the active world on top, and the world list filling the rest of the page.</summary>
    private OrePage BuildWorldsTab()
    {
        var page = new OrePage(T("Worlds"), OreIcons.Worlds);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // Import and Export World, at the right of the active world line
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // active world
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // list
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // note
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // buttons

        var activeLabel = NameLabel(T("Active world:"));
        activeLabel.Anchor = AnchorStyles.Left; // centred beside the buttons
        grid.Controls.Add(activeLabel, 0, 0);
        _worldValue.Anchor = AnchorStyles.Left;
        grid.Controls.Add(_worldValue, 1, 0);
        // Import and Export World sit on the top line, so the button rows below never run out of width.
        var files = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        files.Controls.AddRange([_importLocalButton, _importWorldButton, _exportWorldButton]);
        grid.Controls.Add(files, 2, 0);

        _worldList.Columns.Add(T("World Name"), 160);
        _worldList.Columns.Add(T("Status"), 100);
        _worldList.Columns.Add(T("Seed"), 150);
        _worldList.Columns.Add(T("Created"), 150);
        _worldList.Columns.Add(T("Last played"), 150);
        _worldList.Columns.Add(T("Last backup"), 200);
        var listFrame = new OreFrame(_worldList);
        grid.Controls.Add(listFrame, 0, 1);
        grid.SetColumnSpan(listFrame, 3);
        grid.Controls.Add(_worldListNote, 0, 2);
        grid.SetColumnSpan(_worldListNote, 3);

        // Two rows of equal-width buttons: playing worlds on top, managing the selected world underneath.
        var buttons = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 3,
            RowCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 2, 0, 0),
        };
        for (var c = 0; c < 3; c++) buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        for (var r = 0; r < 2; r++) buttons.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // both rows the same height
        Control[] buttonOrder =
        [
            _loadWorldButton, _newWorldButton, _editWorldButton,
            _backUpWorldButton, _openWorldFolderButton, _deleteWorldButton,
        ];
        for (var i = 0; i < buttonOrder.Length; i++)
        {
            buttonOrder[i].Anchor = AnchorStyles.Left | AnchorStyles.Right; // full column width, natural height
            buttons.Controls.Add(buttonOrder[i], i % 3, i / 3);
        }
        grid.Controls.Add(buttons, 0, 3);
        grid.SetColumnSpan(buttons, 3);

        var group = WithPicture(Group(T("Worlds"), grid), OreIcons.Worlds);
        group.AutoSize = false; // fills the page
        page.Controls.Add(group);

        _loadWorldButton.Click += async (_, _) => await SwitchWorldAsync();
        _worldList.DoubleClick += async (_, _) => await SwitchWorldAsync();
        _worldList.SelectedIndexChanged += (_, _) => UpdateWorldButtons();
        _newWorldButton.Click += async (_, _) => await CreateNewWorldAsync();
        _importLocalButton.Click += async (_, _) => await ImportLocalWorldAsync();
        _importWorldButton.Click += async (_, _) => await ImportWorldAsync();
        _exportWorldButton.Click += async (_, _) => await ExportWorldAsync();
        _openWorldFolderButton.Click += (_, _) => OpenSelectedWorldFolder();
        _editWorldButton.Click += async (_, _) => await EditActiveWorldAsync();
        _deleteWorldButton.Click += async (_, _) => await DeleteSelectedWorldsAsync();
        _backUpWorldButton.Click += async (_, _) => await BackUpSelectedWorldAsync();
        _worldList.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) await DeleteSelectedWorldsAsync();
            else if (e is { Control: true, KeyCode: Keys.A })
            {
                e.SuppressKeyPress = true;
                foreach (ListViewItem item in _worldList.Items) item.Selected = true;
            }
            else if (e.KeyCode == Keys.Apps || (e.KeyCode == Keys.F10 && e.Shift)) // the keyboard's context menu key
            {
                e.Handled = e.SuppressKeyPress = true;
                var at = _worldList.SelectedItems.Count > 0 ? _worldList.SelectedItems[0].Bounds.Location + new Size(20, 10) : new Point(20, 20);
                ShowWorldMenu(at);
            }
        };
        _worldList.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            // A right-click on a world selects it; on the empty area it clears the selection.
            var hit = _worldList.HitTest(e.Location).Item;
            if (hit != null) hit.Selected = true;
            else _worldList.SelectedItems.Clear();
            ShowWorldMenu(e.Location);
        };
        BuildWorldMenus();
        // Right-clicking anywhere else on the page opens the same menu as the empty area of the list.
        foreach (var control in new Control[] { page, group, grid, activeLabel, _worldValue, files, _worldListNote, buttons })
            control.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowWorldListMenu(control, e.Location); };
        KeepWorldsFresh(page);
        return page;
    }

    // ───────────────────────────── Right-click menus ─────────────────────────────

    private readonly OreButton _backUpWorldButton = new() { Text = T("Back Up World"), AutoSize = true };
    private readonly ContextMenuStrip _worldMenu = new() { ShowItemToolTips = true }; // right-click on a world
    private readonly ContextMenuStrip _worldListMenu = new();  // right-click on the list's empty area
    private readonly ToolStripMenuItem _menuStartWorld = new(T("Start World"));
    private readonly ToolStripMenuItem _menuStopWorld = new(T("Stop World"));
    private readonly ToolStripMenuItem _menuLoadWorld = new(T("Load World"));
    private readonly ToolStripMenuItem _menuOpenFolder = new(T("Open World Folder"));
    private readonly ToolStripMenuItem _menuEditWorld = new(T("Edit World…"));
    private readonly ToolStripMenuItem _menuBackUpWorld = new(T("Back Up World"));
    private readonly ToolStripMenuItem _menuDeleteWorld = new(T("Delete World…"));
    private readonly ToolStripMenuItem _menuImportWorld = new(T("Import World…"));
    private readonly ToolStripMenuItem _menuImportLocal = new(T("Import Local World…"));
    private readonly ToolStripMenuItem _menuImportLocalHere = new(T("Import Local World…"));
    private readonly ToolStripMenuItem _menuImportHere = new(T("Import World…")); // the same, in the menu of a world
    private readonly ToolStripMenuItem _menuExportWorld = new(T("Export World…"));
    private readonly ToolStripMenuItem _menuNewWorld = new(T("New World…"));

    private void BuildWorldMenus()
    {
        _worldMenu.Items.AddRange([_menuStartWorld, _menuStopWorld, _menuLoadWorld, _menuOpenFolder, new ToolStripSeparator(), _menuEditWorld, _menuBackUpWorld, new ToolStripSeparator(),
            _menuImportHere, _menuImportLocalHere, _menuExportWorld, new ToolStripSeparator(), _menuDeleteWorld]);
        _worldListMenu.Items.AddRange([_menuNewWorld, _menuImportLocal, _menuImportWorld]);
        _menuStartWorld.Click += async (_, _) => await StartSelectedWorldAsync();
        _menuStopWorld.Click += async (_, _) => await StopServerAsync();
        _menuLoadWorld.Click += async (_, _) => await SwitchWorldAsync();
        _menuOpenFolder.Click += (_, _) => OpenSelectedWorldFolder();
        _menuEditWorld.Click += async (_, _) => await EditActiveWorldAsync();
        _menuBackUpWorld.Click += async (_, _) => await BackUpSelectedWorldAsync();
        _menuDeleteWorld.Click += async (_, _) => await DeleteSelectedWorldsAsync();
        _menuExportWorld.Click += async (_, _) => await ExportWorldAsync();
        _menuImportLocal.Click += async (_, _) => await ImportLocalWorldAsync();
        _menuImportLocalHere.Click += async (_, _) => await ImportLocalWorldAsync();
        _menuImportHere.Click += async (_, _) => await ImportWorldAsync();
        _menuImportWorld.Click += async (_, _) => await ImportWorldAsync();
        _menuNewWorld.Click += async (_, _) => await CreateNewWorldAsync();
    }

    /// <summary>The world menu if a world is selected, otherwise the empty-area menu, at a point in the list.</summary>
    private void ShowWorldMenu(Point at)
    {
        if (SelectedWorlds is { Count: > 0 } selected)
        {
            var world = SelectedWorld; // everything but deleting is for one world at a time
            var runs = world != null && world.Name.Equals(RunningWorldName(), StringComparison.OrdinalIgnoreCase);
            _menuStartWorld.Enabled = !_busy && !_startChecking && !runs && world is ({ Active: true } or { CanLoad: true });
            _menuStopWorld.Enabled = !_busy && runs;
            _menuLoadWorld.Enabled = !_busy && world is { CanLoad: true }; // greyed out for the loaded world
            _menuOpenFolder.Enabled = world != null;
            // Edit World changes server.properties, which holds the active world's settings.
            _menuEditWorld.Enabled = !_busy && world is { Active: true };
            _menuEditWorld.ToolTipText = world is null or { Active: true } ? null : T("Only the active world can be edited. Load this world first.");
            _menuBackUpWorld.Enabled = !_busy && world is { Exists: true };
            _menuExportWorld.Enabled = _exportWorldButton.Enabled;
            _menuImportHere.Enabled = _menuImportLocalHere.Enabled = _importWorldButton.Enabled;
            _menuDeleteWorld.Enabled = !_busy;
            _menuDeleteWorld.Text = DeleteText(selected);
            _worldMenu.Show(_worldList, at);
        }
        else
        {
            ShowWorldListMenu(_worldList, at);
        }
    }

    private void ShowWorldListMenu(Control control, Point at)
    {
        _menuImportWorld.Enabled = _menuImportLocal.Enabled = _importWorldButton.Enabled;
        _menuNewWorld.Enabled = _newWorldButton.Enabled;
        _worldListMenu.Show(control, at);
    }

    /// <summary>The world the server BDS Manager runs has open, or null if it isn't running.</summary>
    private string? RunningWorldName() => _server.IsRunning ? _loadedWorld ?? ActiveWorldName() : null;

    /// <summary>Starts the server with the selected world, loading it first if it isn't the active one.</summary>
    private async Task StartSelectedWorldAsync()
    {
        if (_busy || _startChecking || SelectedWorld is not { } world) return;
        if (world.Active && !_server.IsRunning) StartServer();
        else if (world.Active || world.CanLoad) await LoadWorldAsync(world.Name, start: true);
    }

    /// <summary>Backs up the selected world: live for the active world while the server runs, otherwise from its files.</summary>
    private async Task BackUpSelectedWorldAsync()
    {
        if (_busy || SelectedWorld is not { Exists: true } world) return;
        await BackUpNowAsync(scheduled: false, worldName: world.Name);
    }
    private static Label PlainLabel(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 6) };

    // ───────────────────────────── Edit World ─────────────────────────────

    /// <summary>
    /// Edits the active world's settings in the New World form. The changes are written to server.properties as soon
    /// as the form is OK'd, whether the server is running or not; a running server only reads them when it restarts,
    /// so that is offered next.
    /// </summary>
    private async Task EditActiveWorldAsync()
    {
        if (_busy || WorldsDirectory is not { } worldsDir) return;
        if (PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return;
        }

        Dictionary<string, string> current;
        try { current = ServerProperties.Read(propertiesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not read {ServerProperties.FileName}.\n\n{ex.Message}"));
            return;
        }
        if (!current.TryGetValue(ServerProperties.LevelName, out var name) || name.Length == 0)
        {
            Info(T("There is no active world to edit. Create one with New World… or load one with Load World."));
            return;
        }

        using var dialog = InstanceMark.OnTopOf(new NewWorldDialog(worldsDir, _appIcon, current,
            _network.Udp, _network.Local, editWorld: name), HereMark, OreIcons.Worlds);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var values = new Dictionary<string, string>(dialog.Settings);
        if (dialog.SeedEditable) values[ServerProperties.LevelSeed] = dialog.Seed;
        AddUdpPorts(dialog, current, values);

        string Was(string key) => current.TryGetValue(key, out var v) ? v : "";
        var changes = values.Where(kv => Was(kv.Key) != kv.Value).ToList();
        var portsDiffer = _network.Udp != dialog.UdpPorts || _network.Local != dialog.LocalPorts;
        if (changes.Count == 0 && !portsDiffer)
        {
            Log($"No settings changed for \"{name}\".");
            return;
        }

        if (changes.Count > 0)
        {
            try
            {
                var backup = ServerProperties.Update(propertiesPath, values, PropertiesBackupDirectory("edit-world"));
                RememberWorldSettings();
                Log($"World \"{name}\" edited: " +
                    string.Join(", ", changes.Select(kv => $"{kv.Key}={kv.Value} (was {Was(kv.Key)})")) +
                    $". Previous {ServerProperties.FileName} backed up to {backup}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
                return;
            }
        }
        await SyncPortsAsync(dialog.UdpPorts, dialog.LocalPorts, current, values);

        var summary = changes.Count == 0 ? "" :
            "\n\n" + string.Join("\n", changes.Select(kv => T($"    {kv.Key}={kv.Value}   (was {Was(kv.Key)})")));
        if (_server.IsRunning)
        {
            if (Ask(T($"The settings for \"{name}\" are saved to {ServerProperties.FileName}.") +
                    summary +
                    T("\n\n" +
                                                                                                           "The server is running, so they apply the next time it restarts. Restart the server now for the changes to take effect?"))
                != DialogResult.Yes)
            {
                Log($"Settings for \"{name}\" saved; they apply when the server next restarts.");
                return;
            }
            SetBusy(true);
            try
            {
                if (!await StopServerAsync(T("Restarting the server to apply the world settings"))) return;
            }
            finally
            {
                SetBusy(false);
            }
            StartServer();
        }
        else if (HasExternalServer())
        {
            Info(T($"The settings for \"{name}\" are saved to {ServerProperties.FileName}.") +
                 summary +
                 T("\n\n" +
                                                                                                        "Your server is running outside BDS Manager, so they apply the next time it restarts. Restart it for the changes to take effect."));
        }
        else
        {
            Log($"Settings for \"{name}\" saved; they apply when the server next starts.");
        }
    }

    /// <summary>
    /// Adds server-udp-ports to <paramref name="values"/> from the world form's UDP and local ports, when given and
    /// different: ports that haven't changed leave the line exactly as it is written.
    /// </summary>
    private static void AddUdpPorts(NewWorldDialog dialog, IReadOnlyDictionary<string, string> current, Dictionary<string, string> values)
    {
        if (dialog.UdpPorts.Length == 0) return;
        UdpPortRange.TryParse(dialog.UdpPorts, out var udp, out _);
        var local = udp;
        if (dialog.LocalPorts.Length > 0) UdpPortRange.TryParse(dialog.LocalPorts, out local, out _);
        if (UdpPortsSetting.HasPorts(current, udp, local)) return;
        foreach (var (key, value) in UdpPortsSetting.PortChanges(current, udp, local)) values[key] = value;
    }

    /// <summary>Keeps the Network Settings page (and the firewall rules) in step with what the world form wrote.</summary>
    private async Task SyncPortsAsync(string udpPorts, string localPorts, IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string> values)
    {
        var oldPort = current.TryGetValue(ServerProperties.ServerPort, out var p) ? p : "";
        var newPort = values.TryGetValue(ServerProperties.ServerPort, out var n) ? n : oldPort;
        var portsChanged = oldPort != newPort ||
                           _network.Udp != udpPorts || _network.Local != localPorts;
        if (udpPorts.Length > 0)
        {
            _settings.UdpPorts = udpPorts;
            _settings.LocalUdpPorts = localPorts.Length > 0 ? localPorts : null;
            SaveSettings();
        }
        RefreshWorld();
        RefreshInternet(reset: true);
        if (portsChanged) await UpdateFirewallAsync();
    }

    // ───────────────────────────── World switcher ─────────────────────────────

    private string? WorldsDirectory => ServerDirectory is { } dir ? Path.Combine(dir, "worlds") : null;

    private string? ActiveWorldName()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return null;
        try
        {
            return ServerProperties.Read(path).TryGetValue(ServerProperties.LevelName, out var name) && name.Length > 0 ? name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A world in the list. Exists: the server has created it. If not, it's a new world waiting to be loaded (New), or the
    /// active world that is created when the server next starts.
    /// </summary>
    private sealed record WorldRow(string Name, bool Exists, bool Active, NewWorld? New = null)
    {
        public bool CanLoad => !Active && (Exists || New != null);
    }

    /// <param name="select">The world to select; otherwise the same ones stay selected.</param>
    private void RefreshWorldList(string? select = null)
    {
        if (Elsewhere) return;
        _worldsSeen = WorldsStamp();
        if (NewWorlds.RemoveCreated(_settings.NewWorlds)) SaveSettings();
        var worlds = WorldsDirectory is { } dir ? LevelDat.ListWorlds(dir) : [];
        var active = ActiveWorldName();
        var keep = select != null ? [select] : SelectedWorlds.Select(w => w.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (keep.Count == 0 && active != null) keep.Add(active);
        _boldListFont ??= new Font(_worldList.Font, FontStyle.Bold);

        var rows = worlds.Select(w => new WorldRow(w, true, string.Equals(w, active, StringComparison.OrdinalIgnoreCase))).ToList();
        if (WorldsDirectory is { } parent)
        {
            foreach (var name in NewWorlds.Names(_settings.NewWorlds, parent))
                rows.Add(new WorldRow(name, false, name.Equals(active, StringComparison.OrdinalIgnoreCase), NewWorlds.Find(_settings.NewWorlds, Path.Combine(parent, name))));
            rows = [.. rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        // The active world without files yet. Not when nothing of it is left: it was deleted, or the server never made one.
        if (active != null && !rows.Any(r => r.Active) && WorldsDirectory is { } at && Directory.Exists(Path.Combine(at, active)))
            rows.Insert(0, new WorldRow(active, false, true));

        var top = _worldList.TopItem?.Index ?? 0; // the list stays where it was scrolled to
        var focused = (_worldList.FocusedItem?.Tag as WorldRow)?.Name;
        _worldList.BeginUpdate();
        _worldList.Items.Clear();
        foreach (var row in rows)
        {
            var item = new ListViewItem(DescribeWorld(row)) { Tag = row };
            if (row.Active) item.Font = _boldListFont;
            if (!row.Exists) item.ForeColor = Ore.Muted;
            _worldList.Items.Add(item);
            if (row.Name.Equals(select ?? focused, StringComparison.OrdinalIgnoreCase)) item.Focused = true;
            if (!keep.Contains(row.Name)) continue;
            item.Selected = true;
            if (select != null) item.EnsureVisible();
        }
        ShowWorldStatus();
        _worldList.FitColumns();
        _worldList.EndUpdate();
        if (select == null && top > 0 && _worldList.Items.Count > 0) _worldList.TopItem = _worldList.Items[Math.Min(top, _worldList.Items.Count - 1)];

        _worldListNote.Text = ServerDirectory == null ? T("Create or open an instance first (on the Server page).") :
                        rows.Count == 0 ? T("No worlds yet. Click New World… to create one, or start the server to create the default world.") :
            T($"{rows.Count} world(s) in {WorldsDirectory}. Select one and click Load World (or double-click it) to play it, or Open World Folder to see its files.") + T(" Ctrl+click or Shift+click to select several.");
        UpdateWorldButtons();
    }

    /// <summary>
    /// Fills the Status column: Running (the world the server has open), Loaded (the one in server.properties, played the
    /// next time the server starts), Not loaded yet (a new world), or nothing. Also called when the server starts or stops.
    /// </summary>
    private void ShowWorldStatus()
    {
        if (Elsewhere) return;
        var running = RunningWorldName();
        var changed = false;
        foreach (ListViewItem item in _worldList.Items)
        {
            var world = (WorldRow)item.Tag!;
            var runs = world.Name.Equals(running, StringComparison.OrdinalIgnoreCase);
            var text = runs ? T("Running") : world.Active ? T("Loaded") : world.New != null ? T("Not loaded yet") : "";
            var cell = item.SubItems[1];
            item.UseItemStyleForSubItems = false; // only this cell has its own colour
            foreach (ListViewItem.ListViewSubItem other in item.SubItems) other.ForeColor = item.ForeColor;
            cell.ForeColor = runs ? Ore.Green : item.ForeColor;
            if (cell.Text == text) continue;
            cell.Text = text;
            changed = true;
        }
        if (changed) _worldList.FitColumns();
        _worldList.Invalidate();
    }

    private string[] DescribeWorld(WorldRow row)
    {
        if (row is { New: { } waiting, Active: false })
            return [row.Name, "", waiting.Seed.Length > 0 ? waiting.Seed : T("Random"), "—", "—", "—"];
        if (!row.Exists) return [row.Name, "", SeedInProperties() is { Length: > 0 } seed ? seed : T("Random"), T("Created on next start"), "—", "—"];

        var folder = Path.Combine(WorldsDirectory!, row.Name);
        var created = Directory.GetCreationTime(folder);
        var details = LevelDat.TryReadDetails(folder);
        DateTime? lastPlayed = details?.LastPlayed;
        if (lastPlayed == null && File.Exists(Path.Combine(folder, "level.dat")))
            lastPlayed = File.GetLastWriteTime(Path.Combine(folder, "level.dat"));

        var backups = BackupsHere.Where(b => b.World.Equals(row.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var backupText = backups.Count == 0
            ? T("No backups")
            : backups.Count == 1 ? T($"{backups[0].Created:g}  (1 backup)") : T($"{backups[0].Created:g}  ({backups.Count} backups)");

        return [row.Name, "", details?.Seed?.ToString(CultureInfo.InvariantCulture) ?? "—", created.ToString("g", CultureInfo.CurrentCulture), lastPlayed?.ToString("g", CultureInfo.CurrentCulture) ?? T("Never"), backupText];
    }

    /// <summary>level-seed in server.properties: the seed a world not created yet will get. Null or empty means random.</summary>
    private string? SeedInProperties()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return null;
        try { return ServerProperties.Read(path).TryGetValue(ServerProperties.LevelSeed, out var seed) ? seed.Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private List<WorldRow> SelectedWorlds => [.. _worldList.SelectedItems.Cast<ListViewItem>().Select(i => (WorldRow)i.Tag!)];

    /// <summary>The selected world when exactly one is selected.</summary>
    private WorldRow? SelectedWorld => SelectedWorlds is [var only] ? only : null;

    private static string DeleteText(List<WorldRow> selected) =>
        selected.Count is > 1 and var count ? T($"Delete {count} Worlds…") : T("Delete World…");

    private void UpdateWorldButtons()
    {
        var selected = SelectedWorld;
        _loadWorldButton.Enabled = !_busy && selected is { CanLoad: true };
        _loadWorldButton.Text = selected is { Active: true } ? T("Already Active") : T("Load World");
        _importWorldButton.Enabled = _importLocalButton.Enabled = !_busy && ServerDirectory != null;
        _openWorldFolderButton.Enabled = selected != null;
        _deleteWorldButton.Enabled = !_busy && SelectedWorlds.Count > 0;
        _deleteWorldButton.Text = DeleteText(SelectedWorlds);
        _backUpWorldButton.Enabled = !_busy && selected is { Exists: true };
        _exportWorldButton.Enabled = !_busy && selected is { Exists: true };
        _editWorldButton.Enabled = !_busy && _worldList.Items.Cast<ListViewItem>().Any(i => ((WorldRow)i.Tag!).Active); // whichever row is selected
    }

    /// <summary>
    /// Deletes the selected worlds after two confirmations: the first explains what happens (and offers a backup first),
    /// the second double-checks in case the first click was a mistake. The folders go to the Recycle Bin.
    /// New worlds the server hasn't created yet hold nothing to lose, so one question is enough for those.
    /// </summary>
    private async Task DeleteSelectedWorldsAsync()
    {
        if (_busy || WorldsDirectory is not { } worlds || ServerDirectory is not { } dir) return;
        var chosen = SelectedWorlds;
        if (chosen.Count == 0) return;
        var existing = chosen.Where(w => w.Exists).ToList();
        var single = chosen is [var only] ? only : null;
        var active = chosen.Find(w => w.Active);
        // The server always needs a world: when the active one goes, the last played of the others takes its place.
        var successor = active == null ? null : _worldList.Items.Cast<ListViewItem>().Select(i => (WorldRow)i.Tag!).Where(w => !chosen.Contains(w))
            .OrderByDescending(w => w.Exists).ThenByDescending(w => LevelDat.TryReadDetails(Path.Combine(worlds, w.Name))?.LastPlayed ?? DateTime.MinValue).FirstOrDefault()?.Name;
        var activeText = active == null ? ""
            : successor != null ? T($"\n\n\"{active.Name}\" is the active world. \"{successor}\" is loaded in its place.")
            : T($"\n\n\"{active.Name}\" is the active world, and there is no other one to load. Unless you create one, the server makes a new, empty world " +
                $"with that name the next time it starts.");
        var mustStop = active != null && (_server.IsRunning || HasExternalServer());
        int Backups(WorldRow w) => BackupsHere.Count(b => b.World.Equals(w.Name, StringComparison.OrdinalIgnoreCase));
        string BackupText(WorldRow w) => Backups(w) is > 0 and var n ? n.ToString(CultureInfo.CurrentCulture) : T("none");

        var backUp = false;
        if (existing.Count == 0)
        {
            if (!Prompt.YesNo(this, single != null
                    ? T($"Delete the new world \"{single.Name}\"?\n\nIt hasn't been played yet, so only its settings are lost.") + activeText
                    : T($"Delete these {chosen.Count} new worlds?\n\n{PlayerLists.NameList([.. chosen.Select(w => w.Name)])}\n\nThey haven't been played yet, so only their settings are lost.") + activeText,
                    yesIsDefault: false)) return;
        }
        else
        {
            // First confirmation
            var backUpFirst = new TaskDialogVerificationCheckBox(single != null
                ? T("Back up this world before deleting it") : T("Back up these worlds before deleting them")) { Checked = true };
            var next = new TaskDialogButton(single != null ? T("Delete World…") : T($"Delete {chosen.Count} Worlds…"));
            const int most = 10;
            var lines = chosen.Select(w => w.Exists ? T($"{w.Name}   (backups: {BackupText(w)})") : T($"{w.Name}   (not played yet)")).ToList();
            if (lines.Count > most) lines = [.. lines.Take(most - 1), T($"and {lines.Count - most + 1} more")];
            var first = new TaskDialogPage
            {
                Heading = single != null ? T($"Delete the world \"{single.Name}\"?") : T($"Delete these {chosen.Count} worlds?"),
                Text = (single != null
                           ? T($"Created: {Directory.GetCreationTime(Path.Combine(worlds, single.Name)):g}\n" +
                               $"Backups: {BackupText(single)}\n\n" +
                               $"The \"{single.Name}\" folder is moved to the Recycle Bin. Its backups are kept.")
                           : string.Join("\n", lines) + T("\n\nTheir folders are moved to the Recycle Bin. Their backups are kept.")) +
                       activeText +
                       (!mustStop ? "" : single != null
                           ? T("\n\nThe server is running this world and will be stopped safely first.")
                           : T($"\n\nThe server is running \"{active!.Name}\" and will be stopped safely first.")),
                Icon = TaskDialogIcon.Warning,
                Verification = backUpFirst,
                Buttons = { next, TaskDialogButton.Cancel },
                DefaultButton = TaskDialogButton.Cancel,
            };
            if (Prompt.Show(this, first) != next) return;
            backUp = backUpFirst.Checked;

            // Second confirmation, in case the first click was an accident
            var delete = new TaskDialogButton(single != null ? T("Yes, Delete It") : T("Yes, Delete Them"));
            var second = new TaskDialogPage
            {
                Heading = single != null
                    ? T($"Are you sure you want to delete \"{single.Name}\"?")
                    : T($"Are you sure you want to delete these {chosen.Count} worlds?"),
                Text = (single != null, backUp) switch
                {
                    (true, true) => T("A backup is made first, then the world folder is moved to the Recycle Bin."),
                    (true, false) => T("No backup will be made. The world folder is moved to the Recycle Bin, and is gone for good once the Recycle Bin is emptied."),
                    (false, true) => T("Each world is backed up first, then its folder is moved to the Recycle Bin. A world that can't be backed up isn't deleted."),
                    (false, false) => T("No backups will be made. The world folders are moved to the Recycle Bin, and are gone for good once the Recycle Bin is emptied."),
                },
                Icon = TaskDialogIcon.ShieldWarningYellowBar,
                Buttons = { delete, TaskDialogButton.Cancel },
                DefaultButton = TaskDialogButton.Cancel,
            };
            if (Prompt.Show(this, second) != delete) return;
        }

        var problems = new List<string>();
        var activeDeleted = false;
        SetBusy(true);
        try
        {
            if (mustStop && !await EnsureServerStoppedAsync(dir, T("Deleting the active world")))
            {
                Log($"Delete cancelled: the server is still running \"{active!.Name}\".");
                return;
            }

            foreach (var world in chosen)
            {
                var folder = Path.Combine(worlds, world.Name);
                try
                {
                    if (backUp && world.Exists && BackupRoot is { } root)
                    {
                        Log($"Backing up \"{world.Name}\" before deleting it…");
                        var backup = await Task.Run(() => WorldBackup.BackupStoppedServer(worlds, world.Name, root, keep: int.MaxValue));
                        Log($"Backed up \"{world.Name}\" to {backup.ArchivePath} before deleting it.");
                    }
                    if (world.Exists || Directory.Exists(folder)) await Task.Run(() => RecycleBin.Delete(folder, isFolder: true));
                    if (NewWorlds.Remove(_settings.NewWorlds, folder) | ImportedWorlds.Remove(_settings.ImportedWorlds, folder)) SaveSettings();
                    activeDeleted |= world.Active;
                    Log($"Deleted the world \"{world.Name}\"" + (world.Exists ? " (moved to the Recycle Bin)." : ", which the server hadn't created yet."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
                {
                    Log($"Deleting \"{world.Name}\" failed: {ex.Message}");
                    problems.Add(T($"\"{world.Name}\" could not be deleted.\n\n{ex.Message}"));
                }
            }
        }
        finally
        {
            SetBusy(false);
            RefreshBackupList(); // also refreshes the world list
            RefreshWorld();
        }

        if (problems.Count > 0) Error(string.Join("\n\n", problems));
        if (!activeDeleted) return;
        if (successor != null && await LoadWorldAsync(successor, quiet: true))
            _worldListNote.Text = T($"\"{active!.Name}\" is deleted. \"{successor}\" is the active world now.");
    }

    /// <summary>Opens the selected world's folder in File Explorer.</summary>
    private void OpenSelectedWorldFolder()
    {
        if (SelectedWorld is not { } world || WorldsDirectory is not { } worlds) return;
        var folder = Path.Combine(worlds, world.Name);
        if (!Directory.Exists(folder))
        {
            Info(T($"The folder for \"{world.Name}\" no longer exists."));
            RefreshWorldList();
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private async Task SwitchWorldAsync()
    {
        if (_busy) return;
        if (SelectedWorld is { CanLoad: true } selected) await LoadWorldAsync(selected.Name);
        else if (SelectedWorld is { Active: true } active) Info(T($"\"{active.Name}\" is already the active world."));
        else Info(T("Select a world in the list first."));
    }

    /// <summary>
    /// Makes a world the active one in server.properties, with its own settings. For a new world this is when what was
    /// chosen in the New World form is written. True if the world is active now.
    /// </summary>
    /// <param name="quiet">Don't ask to start the server with it.</param>
    /// <param name="start">Start the server with it straight away, without asking.</param>
    /// <param name="addPacks">Go to the Add-ons page instead of asking to start the server: packs are added first.</param>
    private async Task<bool> LoadWorldAsync(string target, bool quiet = false, bool start = false, bool addPacks = false)
    {
        if (ServerDirectory is not { } dir || PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return false;
        }

        if ((_settings.PlayersPerWorld || _playersPanel?.ImportWaiting == true) && !ConfirmPlayerChanges()) return false; // they are for the world being left
        var startEmpty = false;
        if (_settings.PlayersPerWorld && !target.Equals(ActiveWorldName(), StringComparison.OrdinalIgnoreCase) &&
            WorldPlayers.Find(_settings.WorldPlayers, Path.Combine(dir, "worlds", target)) == null)
        {
            if (AskCopyPlayers(dir, target, quiet) is not { } copy) return false;
            startEmpty = !copy;
        }

        if (_server.IsRunning || HasExternalServer())
        {
            if (Ask(T($"The server is running. Stop it now so you can switch to \"{target}\"?\n\n" +
                      $"The current world is saved as the server stops.")) != DialogResult.Yes)
                return false;
            SetBusy(true);
            try
            {
                if (!await EnsureServerStoppedAsync(dir, T($"Switching to \"{target}\"")))
                {
                    Log("World switch cancelled: the server is still running.");
                    return false;
                }
            }
            finally
            {
                SetBusy(false);
            }
        }

        var folder = Path.Combine(dir, "worlds", target);
        var isNew = !LevelDat.IsCreated(folder);
        var fresh = isNew ? NewWorlds.Find(_settings.NewWorlds, folder) : null;
        var seedText = isNew ? fresh?.Seed ?? "" : LevelDat.TryReadSeed(folder)?.ToString(CultureInfo.InvariantCulture) ?? "";
        // Each world has its own gameplay settings: note the ones of the world being left, and bring back the target's.
        var leaving = ActiveWorldName();
        if (leaving != null && !leaving.Equals(target, StringComparison.OrdinalIgnoreCase))
        {
            RememberWorldSettings();
            // Left before the server created it: its seed may have been changed with Edit World.
            if (NewWorlds.Find(_settings.NewWorlds, Path.Combine(dir, "worlds", leaving)) is { } unborn) unborn.Seed = SeedInProperties() ?? "";
        }
        var own = WorldSettings.Recall(_settings.WorldSettings, folder);
        var perWorld = _settings.PlayersPerWorld && !target.Equals(leaving, StringComparison.OrdinalIgnoreCase);
        var ownPlayers = !perWorld ? null : startEmpty ? new WorldPlayers() : WorldPlayers.Find(_settings.WorldPlayers, folder);
        var backupDirectory = PropertiesBackupDirectory("switch-world");
        Action? putListsBack = null;
        if (perWorld)
        {
            // Before server.properties, so a world is never loaded with the lists of another one.
            try
            {
                KeepWorldPlayers(dir, leaving);
                putListsBack = ownPlayers?.Write(dir, backupDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log($"World switch cancelled: {ex.Message}");
                Error(T($"The allowlist and permissions could not be switched, so \"{target}\" is not loaded.\n\n{ex.Message}"));
                return false;
            }
        }
        string settingsText;
        Dictionary<string, string> before, values;
        try
        {
            before = ServerProperties.Read(propertiesPath);
            var wanted = new Dictionary<string, string>(own ?? new Dictionary<string, string>());
            if (ownPlayers?.AllowListOn is { } on) wanted[NewWorldDialog.AllowList] = on;
            foreach (var (key, value) in fresh?.Shared ?? []) wanted[key] = value;
            var changes = wanted
                .Where(kv => !(before.TryGetValue(kv.Key, out var now) && now.Trim().Equals(kv.Value, StringComparison.OrdinalIgnoreCase))).ToList();
            values = new Dictionary<string, string>(changes) { [ServerProperties.LevelName] = target, [ServerProperties.LevelSeed] = seedText };
            var backup = ServerProperties.Update(propertiesPath, values, backupDirectory);
            if (startEmpty) Log($"\"{target}\" starts with an empty allowlist and no permissions.");
            if (ownPlayers != null)
            {
                UseWaitingPermissions(dir, ownPlayers.Waiting);
                if (!startEmpty) Log($"The allowlist ({ownPlayers.Allowlist.Count} players) and permissions ({ownPlayers.Permissions.Count} players) of \"{target}\" are in use.");
            }
            else if (perWorld) Log($"\"{target}\" has no allowlist and permissions of its own yet, so it starts with a copy of the current ones.");
            RememberWorldSettings();
            if (changes.Count > 0) Log($"Settings of \"{target}\" put in {ServerProperties.FileName}: {string.Join(", ", changes.Select(kv => $"{kv.Key}={kv.Value}"))}");
            settingsText = own == null
                ? T("\n\nThis world has no settings of its own yet, so it starts with the ones in use now. Use Edit World… to change them.")
                : changes.Count == 0 ? ""
                : (isNew || ImportedWorlds.Contains(_settings.ImportedWorlds, folder) ? T("\n\nThese settings changed for it:\n") : T("\n\nIts own settings are back:\n")) +
                  string.Join("\n", changes.Select(kv => "    " + WorldSettings.Describe(kv.Key, kv.Value)));
            if (startEmpty)
                settingsText += T("\n\nIts allowlist and permissions are empty.") +
                    (((IPlayerListHost)this).AllowListEnabled() == true ? T(" The allowlist is on, so nobody can join until you add players on the Permissions page.") : "");
            else if (ownPlayers != null)
                settingsText += T($"\n\nIts own allowlist ({ownPlayers.Allowlist.Count} player(s)) and permissions are back.");
            else if (perWorld)
                settingsText += T("\n\nIt starts with a copy of the current allowlist and permissions. Changes from now on are only for this world.");
            Log($"Switched to world \"{target}\" (seed: {(seedText.Length > 0 ? seedText : isNew ? "random" : "unknown, left blank")}). " +
                $"Previous {ServerProperties.FileName} backed up to {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { putListsBack?.Invoke(); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                Log($"The previous allowlist and permissions couldn't be put back: {again.Message} Copies are in {backupDirectory}");
            }
            Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
            return false;
        }

        if (fresh != null)
        {
            // Now in server.properties. Only the seed is kept, in case another world is loaded before the server creates this one.
            var portsChanged = fresh.UdpPorts != null || fresh.Shared.ContainsKey(ServerProperties.ServerPort);
            var (udp, local) = (fresh.UdpPorts ?? _network.Udp, fresh.LocalPorts ?? _network.Local);
            fresh.Shared = [];
            fresh.UdpPorts = fresh.LocalPorts = null;
            SaveSettings();
            if (portsChanged) await SyncPortsAsync(udp, local, before, values);
        }
        RefreshWorld();
        if (quiet) return true;
        if (start)
        {
            StartServer();
            return true;
        }

        var loaded = T($"\"{target}\" is now the active world") +
                (seedText.Length == 0 ? "." : T($" (seed {seedText}).")) +
                (isNew ? T(" The server creates it the next time it starts.") : "") +
                settingsText;
        if (addPacks)
        {
            _tabs.SelectedTab = _addonsTab;
            RefreshAddons();
            Info(loaded + "\n\n" + T("Import its missing packs here with Browse… and Import, then start the server. The ones marked \"(not found)\" in the lists are still missing."));
            return true;
        }
        if (Ask(loaded +
                T("\n\nStart the server with this world now?")) == DialogResult.Yes)
            StartServer();
        return true;
    }

    private string PropertiesBackupDirectory(string reason) =>
        Path.Combine(SettingsBackupsDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + reason);
}
