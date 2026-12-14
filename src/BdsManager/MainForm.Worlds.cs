using System.Globalization;

namespace BdsManager;

// Worlds tab: every world in the server's worlds folder, loading one, and creating new ones.
public sealed partial class MainForm
{
    private readonly ListView _worldList = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        Dock = DockStyle.Fill,
        MinimumSize = new Size(0, 90),
    };
    private readonly Label _worldListNote = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 4, 3, 3) };
    private readonly Button _loadWorldButton = new() { Text = "Load World", AutoSize = true }; // short texts, so it never grows wide
    private readonly Button _refreshWorldsButton = new() { Text = "Refresh", AutoSize = true };
    private readonly Button _openWorldFolderButton = new() { Text = "Open World Folder", AutoSize = true };
    private readonly Button _editWorldButton = new() { Text = "Edit World…", AutoSize = true };
    private readonly Button _deleteWorldButton = new() { Text = "Delete World…", AutoSize = true };
    private Font? _boldListFont;

    // ───────────────────────────── Layout ─────────────────────────────

    /// <summary>The Worlds tab: the active world on top, and the world list filling the rest of the tab.</summary>
    private TabPage BuildWorldsTab()
    {
        var page = new TabPage("Worlds") { Padding = new Padding(6), UseVisualStyleBackColor = true };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // Refresh, at the right of the active world line
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // active world
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // list
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // note
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // buttons

        var activeLabel = NameLabel("Active world:");
        activeLabel.Anchor = AnchorStyles.Left; // centred beside the Refresh button
        grid.Controls.Add(activeLabel, 0, 0);
        _worldValue.Anchor = AnchorStyles.Left;
        grid.Controls.Add(_worldValue, 1, 0);
        // Refresh sits on the top line (as on the Backups tab), so the button row below never runs out of width.
        _refreshWorldsButton.Anchor = AnchorStyles.Right;
        grid.Controls.Add(_refreshWorldsButton, 2, 0);

        _worldList.Columns.Add("World Name", 160);
        _worldList.Columns.Add("Seed", 150);
        _worldList.Columns.Add("Created", 150);
        _worldList.Columns.Add("Last played", 150);
        _worldList.Columns.Add("Last backup", 200);
        grid.Controls.Add(_worldList, 0, 1);
        grid.SetColumnSpan(_worldList, 3);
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
            buttonOrder[i].Margin = new Padding(3);
            buttons.Controls.Add(buttonOrder[i], i % 3, i / 3);
        }
        grid.Controls.Add(buttons, 0, 3);
        grid.SetColumnSpan(buttons, 3);

        var group = Group("Worlds", grid);
        group.AutoSize = false; // fills the tab
        page.Controls.Add(group);

        _loadWorldButton.Click += async (_, _) => await SwitchWorldAsync();
        _worldList.DoubleClick += async (_, _) => await SwitchWorldAsync();
        _worldList.SelectedIndexChanged += (_, _) => UpdateWorldButtons();
        _newWorldButton.Click += async (_, _) => await CreateNewWorldAsync();
        _refreshWorldsButton.Click += (_, _) => RefreshBackupList(); // also refreshes the world list
        _openWorldFolderButton.Click += (_, _) => OpenSelectedWorldFolder();
        _editWorldButton.Click += async (_, _) => await EditActiveWorldAsync();
        _deleteWorldButton.Click += async (_, _) => await DeleteSelectedWorldAsync();
        _backUpWorldButton.Click += async (_, _) => await BackUpSelectedWorldAsync();
        _worldList.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) await DeleteSelectedWorldAsync();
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
        return page;
    }

    // ───────────────────────────── Right-click menus ─────────────────────────────

    private readonly Button _backUpWorldButton = new() { Text = "Back Up World", AutoSize = true };
    private readonly ContextMenuStrip _worldMenu = new() { ShowItemToolTips = true }; // right-click on a world
    private readonly ContextMenuStrip _worldListMenu = new();  // right-click on the list's empty area
    private readonly ToolStripMenuItem _menuLoadWorld = new("Load World");
    private readonly ToolStripMenuItem _menuOpenFolder = new("Open World Folder");
    private readonly ToolStripMenuItem _menuEditWorld = new("Edit World…");
    private readonly ToolStripMenuItem _menuBackUpWorld = new("Back Up World");
    private readonly ToolStripMenuItem _menuDeleteWorld = new("Delete World…");
    private readonly ToolStripMenuItem _menuRefreshWorlds = new("Refresh");
    private readonly ToolStripMenuItem _menuNewWorld = new("New World…");

    private void BuildWorldMenus()
    {
        _worldMenu.Items.AddRange([_menuLoadWorld, new ToolStripSeparator(), _menuOpenFolder, _menuEditWorld, _menuBackUpWorld, new ToolStripSeparator(), _menuDeleteWorld]);
        _worldListMenu.Items.AddRange([_menuRefreshWorlds, new ToolStripSeparator(), _menuNewWorld]);
        _menuLoadWorld.Click += async (_, _) => await SwitchWorldAsync();
        _menuOpenFolder.Click += (_, _) => OpenSelectedWorldFolder();
        _menuEditWorld.Click += async (_, _) => await EditActiveWorldAsync();
        _menuBackUpWorld.Click += async (_, _) => await BackUpSelectedWorldAsync();
        _menuDeleteWorld.Click += async (_, _) => await DeleteSelectedWorldAsync();
        _menuRefreshWorlds.Click += (_, _) => RefreshBackupList(); // also refreshes the world list
        _menuNewWorld.Click += async (_, _) => await CreateNewWorldAsync();
    }

    /// <summary>The world menu if a world is selected, otherwise the empty-area menu, at a point in the list.</summary>
    private void ShowWorldMenu(Point at)
    {
        if (SelectedWorld is { } world)
        {
            _menuLoadWorld.Enabled = !_busy && world is { Exists: true, Active: false }; // greyed out for the loaded world
            _menuOpenFolder.Enabled = world.Exists;
            // Edit World changes server.properties, which holds the active world's settings.
            _menuEditWorld.Enabled = !_busy && world.Active;
            _menuEditWorld.ToolTipText = world.Active ? null : "Only the active world can be edited. Load this world first.";
            _menuBackUpWorld.Enabled = !_busy && world.Exists;
            _menuDeleteWorld.Enabled = !_busy && world.Exists;
            _worldMenu.Show(_worldList, at);
        }
        else
        {
            _menuRefreshWorlds.Enabled = ServerDirectory != null;
            _menuNewWorld.Enabled = _newWorldButton.Enabled;
            _worldListMenu.Show(_worldList, at);
        }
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
            Info($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first.");
            return;
        }

        Dictionary<string, string> current;
        try { current = ServerProperties.Read(propertiesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"Could not read {ServerProperties.FileName}.\n\n{ex.Message}");
            return;
        }
        if (!current.TryGetValue(ServerProperties.LevelName, out var name) || name.Length == 0)
        {
            Info("There is no active world to edit. Create one with New World… or load one with Load World.");
            return;
        }

        using var dialog = new NewWorldDialog(worldsDir, _appIcon, current,
            _udpPortsBox.Text.Trim(), _localPortsBox.Text.Trim(), editWorld: name);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var values = new Dictionary<string, string>(dialog.Settings);
        if (dialog.SeedEditable) values[ServerProperties.LevelSeed] = dialog.Seed;
        if (!await AddUdpPortsAsync(dialog, current, values)) return;

        string Was(string key) => current.TryGetValue(key, out var v) ? v : "";
        var changes = values.Where(kv => Was(kv.Key) != kv.Value).ToList();
        var portsDiffer = _udpPortsBox.Text.Trim() != dialog.UdpPorts || _localPortsBox.Text.Trim() != dialog.LocalPorts;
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
                Log($"World \"{name}\" edited: " +
                    string.Join(", ", changes.Select(kv => $"{kv.Key}={kv.Value} (was {Was(kv.Key)})")) +
                    $". Previous {ServerProperties.FileName} backed up to {backup}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
                return;
            }
        }
        await SyncPortsFromWorldDialogAsync(dialog, current, values);

        var summary = changes.Count == 0 ? "" :
            "\n\n" + string.Join("\n", changes.Select(kv => $"    {kv.Key}={kv.Value}   (was {Was(kv.Key)})"));
        if (_server.IsRunning)
        {
            if (Ask($"The settings for \"{name}\" are saved to {ServerProperties.FileName}." + summary + "\n\n" +
                    "The server is running, so they apply the next time it restarts. Restart the server now for the changes to take effect?")
                != DialogResult.Yes)
            {
                Log($"Settings for \"{name}\" saved; they apply when the server next restarts.");
                return;
            }
            SetBusy(true);
            try
            {
                if (!await StopServerAsync("Restarting the server to apply the world settings")) return;
            }
            finally
            {
                SetBusy(false);
            }
            StartServer();
        }
        else if (HasExternalServer())
        {
            Info($"The settings for \"{name}\" are saved to {ServerProperties.FileName}." + summary + "\n\n" +
                 "Your server is running outside BDS Manager, so they apply the next time it restarts. Restart it for the changes to take effect.");
        }
        else
        {
            Log($"Settings for \"{name}\" saved; they apply when the server next starts.");
        }
    }

    /// <summary>
    /// Adds server-udp-ports to <paramref name="values"/> from the world form's UDP and local ports (when given).
    /// False if the public IP that setting needs couldn't be found and the user gave up.
    /// </summary>
    private async Task<bool> AddUdpPortsAsync(NewWorldDialog dialog, IReadOnlyDictionary<string, string> current, Dictionary<string, string> values)
    {
        if (dialog.UdpPorts.Length == 0) return true;
        UdpPortRange.TryParse(dialog.UdpPorts, out var udp, out _);
        var local = udp;
        if (dialog.LocalPorts.Length > 0) UdpPortRange.TryParse(dialog.LocalPorts, out local, out _);
        if (await PublicIpForUdpPortsAsync(current) is not { } ip) return false;
        values[ServerProperties.ServerUdpPorts] = UdpPortsSetting.Format(ip, udp, local);
        return true;
    }

    /// <summary>Keeps the Public Access tab (and the firewall rules) in step with what the world form wrote.</summary>
    private async Task SyncPortsFromWorldDialogAsync(NewWorldDialog dialog, IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string> values)
    {
        var oldPort = current.TryGetValue(ServerProperties.ServerPort, out var p) ? p : "";
        var portsChanged = oldPort != values[ServerProperties.ServerPort] ||
                           _udpPortsBox.Text.Trim() != dialog.UdpPorts || _localPortsBox.Text.Trim() != dialog.LocalPorts;
        _udpPortsBox.Text = dialog.UdpPorts;
        _localPortsBox.Text = dialog.LocalPorts;
        if (dialog.UdpPorts.Length > 0)
        {
            _settings.UdpPorts = dialog.UdpPorts;
            _settings.LocalUdpPorts = dialog.LocalPorts.Length > 0 ? dialog.LocalPorts : null;
            SaveSettings();
        }
        _serverPortBox.Text = values[ServerProperties.ServerPort];
        RefreshWorld();
        RefreshInternet();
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

    /// <summary>A world in the list. Exists is false for the active world when the server hasn't created it yet.</summary>
    private sealed record WorldRow(string Name, bool Exists, bool Active);

    private void RefreshWorldList()
    {
        var worlds = WorldsDirectory is { } dir ? LevelDat.ListWorlds(dir) : [];
        var active = ActiveWorldName();
        var keep = SelectedWorld?.Name ?? active;
        _boldListFont ??= new Font(_worldList.Font, FontStyle.Bold);

        var rows = worlds.Select(w => new WorldRow(w, true, string.Equals(w, active, StringComparison.OrdinalIgnoreCase))).ToList();
        if (active != null && !rows.Any(r => r.Active)) rows.Insert(0, new WorldRow(active, false, true));

        _worldList.BeginUpdate();
        _worldList.Items.Clear();
        foreach (var row in rows)
        {
            var item = new ListViewItem(DescribeWorld(row)) { Tag = row };
            if (row.Active)
            {
                item.Font = _boldListFont;
                item.Text += "  (active)";
            }
            if (!row.Exists) item.ForeColor = SystemColors.GrayText;
            _worldList.Items.Add(item);
            if (string.Equals(row.Name, keep, StringComparison.OrdinalIgnoreCase)) item.Selected = true;
        }
        FitColumns(_worldList);
        _worldList.EndUpdate();

        _worldListNote.Text = ServerDirectory == null ? "Choose the server folder first (Browse…)." :
            rows.Count == 0 ? "No worlds yet. Click New World… to create one, or start the server to create the default world." :
            $"{worlds.Count} world(s) in {WorldsDirectory}. Select one and click Load World (or double-click it) to play it, or Open World Folder to see its files.";
        UpdateWorldButtons();
    }

    private string[] DescribeWorld(WorldRow row)
    {
        if (!row.Exists) return [row.Name, SeedInProperties() is { Length: > 0 } seed ? seed : "Random", "Created on next start", "—", "—"];

        var folder = Path.Combine(WorldsDirectory!, row.Name);
        var created = Directory.GetCreationTime(folder);
        var details = LevelDat.TryReadDetails(folder);
        DateTime? lastPlayed = details?.LastPlayed;
        if (lastPlayed == null && File.Exists(Path.Combine(folder, "level.dat")))
            lastPlayed = File.GetLastWriteTime(Path.Combine(folder, "level.dat"));

        var backups = _backups.Where(b => b.World.Equals(row.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var backupText = backups.Count == 0
            ? "No backups"
            : $"{backups[0].Created:g}  ({backups.Count} backup{(backups.Count == 1 ? "" : "s")})";

        return [row.Name, details?.Seed?.ToString(CultureInfo.InvariantCulture) ?? "—", created.ToString("g", CultureInfo.CurrentCulture), lastPlayed?.ToString("g", CultureInfo.CurrentCulture) ?? "Never", backupText];
    }

    /// <summary>level-seed in server.properties: the seed a world not created yet will get. Null or empty means random.</summary>
    private string? SeedInProperties()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return null;
        try { return ServerProperties.Read(path).TryGetValue(ServerProperties.LevelSeed, out var seed) ? seed.Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private WorldRow? SelectedWorld => _worldList.SelectedItems.Count > 0 ? _worldList.SelectedItems[0].Tag as WorldRow : null;

    private void UpdateWorldButtons()
    {
        var selected = SelectedWorld;
        _loadWorldButton.Enabled = !_busy && selected is { Exists: true, Active: false };
        _loadWorldButton.Text = selected is { Active: true } ? "Already Active" : "Load World";
        _refreshWorldsButton.Enabled = ServerDirectory != null;
        _openWorldFolderButton.Enabled = selected is { Exists: true };
        _deleteWorldButton.Enabled = !_busy && selected is { Exists: true };
        _backUpWorldButton.Enabled = !_busy && selected is { Exists: true };
        _editWorldButton.Enabled = !_busy && ActiveWorldName() != null; // the active world, whichever row is selected
    }

    /// <summary>
    /// Deletes the selected world after two confirmations: the first explains what happens (and offers a backup first),
    /// the second double-checks in case the first click was a mistake. The folder goes to the Recycle Bin.
    /// </summary>
    private async Task DeleteSelectedWorldAsync()
    {
        if (_busy || SelectedWorld is not { Exists: true } world || WorldsDirectory is not { } worlds || ServerDirectory is not { } dir) return;
        var folder = Path.Combine(worlds, world.Name);
        var serverRunning = _server.IsRunning || HasExternalServer();
        var mustStop = world.Active && serverRunning;
        var backups = _backups.Count(b => b.World.Equals(world.Name, StringComparison.OrdinalIgnoreCase));

        // First confirmation
        var backUpFirst = new TaskDialogVerificationCheckBox("Back up this world before deleting it") { Checked = true };
        var next = new TaskDialogButton("Delete World…");
        var first = new TaskDialogPage
        {
            Heading = $"Delete the world \"{world.Name}\"?",
            Text = $"Created: {Directory.GetCreationTime(folder):g}\n" +
                   $"Backups: {(backups == 0 ? "none" : backups.ToString(CultureInfo.CurrentCulture))}\n\n" +
                   $"The \"{world.Name}\" folder is moved to the Recycle Bin. Its backups are kept." +
                   (world.Active
                       ? $"\n\nThis is the active world. Unless you load another world, the server creates a new, empty world " +
                         $"called \"{world.Name}\" the next time it starts."
                       : "") +
                   (mustStop ? "\n\nThe server is running this world and will be stopped safely first." : ""),
            Icon = TaskDialogIcon.Warning,
            Verification = backUpFirst,
            Buttons = { next, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        if (Prompt.Show(this, first) != next) return;

        // Second confirmation, in case the first click was an accident
        var delete = new TaskDialogButton("Yes, Delete It");
        var second = new TaskDialogPage
        {
            Heading = $"Are you sure you want to delete \"{world.Name}\"?",
            Text = backUpFirst.Checked
                ? "A backup is made first, then the world folder is moved to the Recycle Bin."
                : "No backup will be made. The world folder is moved to the Recycle Bin, and is gone for good once the Recycle Bin is emptied.",
            Icon = TaskDialogIcon.ShieldWarningYellowBar,
            Buttons = { delete, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        if (Prompt.Show(this, second) != delete) return;

        SetBusy(true);
        try
        {
            if (mustStop)
            {
                if (!await EnsureServerStoppedAsync(dir, "Deleting the active world"))
                {
                    Log($"Delete cancelled: the server is still running \"{world.Name}\".");
                    return;
                }
            }

            if (backUpFirst.Checked && BackupRoot is { } root)
            {
                Log($"Backing up \"{world.Name}\" before deleting it…");
                var backup = await Task.Run(() => WorldBackup.BackupStoppedServer(worlds, world.Name, root, keep: int.MaxValue));
                Log($"Backed up \"{world.Name}\" to {backup.ArchivePath} before deleting it.");
            }

            await Task.Run(() => RecycleBin.Delete(folder, isFolder: true));
            Log($"Deleted the world \"{world.Name}\" (moved to the Recycle Bin).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Log($"Deleting \"{world.Name}\" failed: {ex.Message}");
            Error($"\"{world.Name}\" could not be deleted.\n\n{ex.Message}");
            return;
        }
        finally
        {
            SetBusy(false);
            RefreshBackupList(); // also refreshes the world list
            RefreshWorld();
        }

        if (world.Active)
            Info($"\"{world.Name}\" was the active world. Select another world and click Load World, " +
                 "or start the server to create a new, empty one with the same name.");
    }

    /// <summary>Opens the selected world's folder in File Explorer.</summary>
    private void OpenSelectedWorldFolder()
    {
        if (SelectedWorld is not { Exists: true } world || WorldsDirectory is not { } worlds) return;
        var folder = Path.Combine(worlds, world.Name);
        if (!Directory.Exists(folder))
        {
            Info($"The folder for \"{world.Name}\" no longer exists.");
            RefreshWorldList();
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    /// <summary>Sizes columns to fit their header and contents (column widths don't follow the display scaling).</summary>
    private static void FitColumns(ListView list)
    {
        var padding = list.LogicalToDeviceUnits(14);
        foreach (ColumnHeader column in list.Columns)
        {
            // Measured rather than auto-sized to the header: that stretches the last column to the list's full width.
            var header = TextRenderer.MeasureText(column.Text, list.Font).Width;
            if (list.Items.Count > 0) list.AutoResizeColumn(column.Index, ColumnHeaderAutoResizeStyle.ColumnContent);
            else column.Width = 0;
            column.Width = Math.Max(column.Width, header) + padding;
        }
    }

    private async Task SwitchWorldAsync()
    {
        if (_busy) return;
        if (ServerDirectory is not { } dir || PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first.");
            return;
        }
        if (SelectedWorld is not { Exists: true } selected)
        {
            Info("Select a world in the list first.");
            return;
        }
        var target = selected.Name;
        if (string.Equals(ActiveWorldName(), target, StringComparison.OrdinalIgnoreCase))
        {
            Info($"\"{target}\" is already the active world.");
            return;
        }

        if (_server.IsRunning || HasExternalServer())
        {
            if (Ask($"The server is running. Stop it now so you can switch to \"{target}\"?\n\n" +
                    "The current world is saved as the server stops.") != DialogResult.Yes)
                return;
            SetBusy(true);
            try
            {
                if (!await EnsureServerStoppedAsync(dir, $"Switching to \"{target}\""))
                {
                    Log("World switch cancelled: the server is still running.");
                    return;
                }
            }
            finally
            {
                SetBusy(false);
            }
        }

        var seed = LevelDat.TryReadSeed(Path.Combine(dir, "worlds", target));
        var seedText = seed?.ToString(CultureInfo.InvariantCulture) ?? "";
        try
        {
            var backup = ServerProperties.Update(propertiesPath,
                new Dictionary<string, string> { [ServerProperties.LevelName] = target, [ServerProperties.LevelSeed] = seedText },
                PropertiesBackupDirectory("switch-world"));
            Log($"Switched to world \"{target}\" (seed: {(seed == null ? "unknown, left blank" : seedText)}). " +
                $"Previous {ServerProperties.FileName} backed up to {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
            return;
        }
        RefreshWorld();

        if (Ask($"\"{target}\" is now the active world" + (seed == null ? "." : $" (seed {seedText}).") +
                "\n\nStart the server with this world now?") == DialogResult.Yes)
            StartServer();
    }

    private static string PropertiesBackupDirectory(string reason) =>
        Path.Combine(AppSettings.AppDataDirectory, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + reason);
}
