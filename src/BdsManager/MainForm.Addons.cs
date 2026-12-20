using System.Globalization;

namespace BdsManager;

// Add-ons page: importing resource and behavior packs (.mcaddon, .mcpack or .zip) into the active world, and setting the
// order they load in.
public sealed partial class MainForm
{
    private readonly OreTextBox _addonFileBox = new() { ReadOnly = true, TabStop = false };
    private readonly OreButton _addonBrowseButton = new() { Text = T("Browse…"), AutoSize = true };
    private readonly OreButton _addonImportButton = new() { Text = T("Import"), AutoSize = true, Enabled = false, Kind = ButtonKind.Primary };
    private readonly Label _addonPreview = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 6, 3, 3) };
    private readonly Label _addonWorldLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 3, 3, 3) };
    private readonly PackListUi _resourcePackUi = new(PackKind.Resource);
    private readonly PackListUi _behaviorPackUi = new(PackKind.Behavior);
    private List<AddonFile> _addonFiles = []; // the chosen files, and what each holds

    private sealed record AddonFile(string Path, List<ArchivePack> Packs);

    /// <summary>A world's resource or behavior packs: the list (top loads first, ticked = enabled) and its buttons.</summary>
    private sealed class PackListUi
    {
        public PackKind Kind { get; }
        public OreListView List { get; } = new()
        {
            MultiSelect = true, // Ctrl+click and Shift+click select several, to remove or disable them together
            CheckBoxes = true, // ticked: enabled
            Dock = DockStyle.Fill,
            MinimumSize = new Size(0, 70),
        };
        public OreButton Up { get; } = new() { Text = T("Move Up"), AutoSize = true, Dock = DockStyle.Fill };
        public OreButton Down { get; } = new() { Text = T("Move Down"), AutoSize = true, Dock = DockStyle.Fill };
        public OreButton Toggle { get; } = new() { Text = T("Disable"), AutoSize = true, Dock = DockStyle.Fill };
        public OreButton Remove { get; } = new() { Text = T("Remove…"), AutoSize = true, Dock = DockStyle.Fill, Kind = ButtonKind.Destructive };
        public OreButton OpenFolder { get; } = new() { Text = T("Open Pack Folder"), AutoSize = true, Dock = DockStyle.Fill };
        public TableLayoutPanel Buttons { get; }
        public OreSection Group { get; }

        /// <summary>True while the list is being filled, when ticking items isn't the user switching packs.</summary>
        public bool Filling { get; set; }

        public PackListUi(PackKind kind)
        {
            Kind = kind;
            List.Columns.Add("#", 30);
            List.Columns.Add(T("Name"), 220);
            List.Columns.Add(T("Version"), 70);
            if (kind == PackKind.Resource) List.Columns.Add(T("Subpack"), 100);
            List.Columns.Add(T("Folder"), 120);

            // Two by two, so the buttons take no more height than the list needs, and the wide one below them.
            Buttons = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 3,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(6, 0, 0, 0),
            };
            Buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Buttons.Controls.Add(Up, 0, 0);
            Buttons.Controls.Add(Toggle, 1, 0);
            Buttons.Controls.Add(Down, 0, 1);
            Buttons.Controls.Add(Remove, 1, 1);
            Buttons.Controls.Add(OpenFolder, 0, 2);
            Buttons.SetColumnSpan(OpenFolder, 2);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.Controls.Add(new OreFrame(List), 0, 0);
            grid.Controls.Add(Buttons, 1, 0);
            Group = new OreSection
            {
                Text = kind == PackKind.Resource ? T("Resource packs: the top one loads first") : T("Behavior packs: the top one loads first"),
                Dock = DockStyle.Fill,
                Picture = kind == PackKind.Resource ? OreIcons.Addons : OreIcons.KeepRunning,
            };
            Group.Controls.Add(grid);
        }

        public WorldPack? Selected => List.SelectedItems.Count > 0 ? List.SelectedItems[0].Tag as WorldPack : null;
        public int SelectedIndex => List.SelectedIndices.Count > 0 ? List.SelectedIndices[0] : -1;
        public List<WorldPack> AllSelected => List.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<WorldPack>().ToList();

        /// <summary>Packs whose tick was clicked: with several selected, Windows ticks them all, one after the other.</summary>
        public List<WorldPack> Ticked { get; } = [];
    }

    // ───────────────────────────── Layout ─────────────────────────────

    /// <summary>The Add-ons page: import at the top, then the resource packs and behavior packs of the active world.</summary>
    private OrePage BuildAddonsTab()
    {
        var page = new OrePage(T("Add-ons"), OreIcons.Addons);
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        var import = BuildAddonImportGroup();
        stack.Controls.Add(import, 0, 0);
        stack.Controls.Add(_resourcePackUi.Group, 0, 1);
        stack.Controls.Add(_behaviorPackUi.Group, 0, 2);
        page.Controls.Add(stack);

        // In a short window the page scrolls rather than squeezing the lists below their minimum height (as on Backups).
        void KeepRoomForLists()
        {
            var wanted = page.Padding.Vertical + import.Height + import.Margin.Vertical + page.LogicalToDeviceUnits(4);
            foreach (var ui in new[] { _resourcePackUi, _behaviorPackUi })
            {
                var caption = ui.Group.Height - ui.Group.DisplayRectangle.Height;
                wanted += ui.Group.Margin.Vertical + caption + Math.Max(ui.List.Parent!.MinimumSize.Height, ui.Buttons.Height) + page.LogicalToDeviceUnits(6);
            }
            if (page.AutoScrollMinSize.Height != wanted) page.AutoScrollMinSize = new Size(0, wanted);
        }
        import.SizeChanged += (_, _) => KeepRoomForLists();
        page.HandleCreated += (_, _) => KeepRoomForLists();
        // The world's files can have changed since the lists were filled.
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab == page) RefreshAddons(); };
        page.DpiChangedAfterParent += (_, _) => KeepRoomForLists();

        foreach (var ui in new[] { _resourcePackUi, _behaviorPackUi })
        {
            var list = ui;
            list.List.SelectedIndexChanged += (_, _) => UpdatePackButtons(list);
            list.Up.Click += (_, _) => MovePack(list, -1);
            list.Down.Click += (_, _) => MovePack(list, +1);
            list.Remove.Click += async (_, _) => await RemovePackAsync(list);
            list.OpenFolder.Click += (_, _) => OpenPackFolder(list);
            list.Toggle.Click += (_, _) => { if (list.AllSelected is { Count: > 0 } p) SetPacksEnabled(list, p, !p.Any(x => x.Enabled)); };
            // Ticking or unticking a pack enables or disables it. The tick itself follows from the file once it's
            // written (the list is filled again), so it is never left showing a state that wasn't saved.
            list.List.ItemCheck += (_, e) =>
            {
                if (list.Filling) return;
                var pack = list.List.Items[e.Index].Tag as WorldPack;
                if (pack != null && (e.NewValue == CheckState.Checked) == pack.Enabled) return; // the list showing what is saved
                e.NewValue = e.CurrentValue;
                // Ctrl+click and Shift+click select: Windows would switch the ticks of the packs as well.
                if (pack == null || (e.CurrentValue == CheckState.Checked) != pack.Enabled || (ModifierKeys & (Keys.Control | Keys.Shift)) != 0) return;
                list.Ticked.Add(pack);
                if (list.Ticked.Count > 1) return; // the first one sees to them all
                BeginInvoke(() =>
                {
                    var ticked = list.Ticked.ToList();
                    list.Ticked.Clear();
                    SetPacksEnabled(list, ticked, !ticked[0].Enabled);
                });
            };
            list.List.KeyDown += async (_, e) =>
            {
                if (e.KeyCode == Keys.Delete) await RemovePackAsync(list);
                else if (e.KeyCode == Keys.A && e.Control)
                {
                    e.SuppressKeyPress = true;
                    foreach (ListViewItem item in list.List.Items) item.Selected = true;
                }
                else if (e.Alt && e.KeyCode == Keys.Up) { e.Handled = true; MovePack(list, -1); }
                else if (e.Alt && e.KeyCode == Keys.Down) { e.Handled = true; MovePack(list, +1); }
                else if ((e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10)) && list.List.SelectedItems.Count > 0)
                {
                    e.Handled = e.SuppressKeyPress = true;
                    ShowPackMenu(list, list.List.SelectedItems[0].Bounds.Location + new Size(30, 10));
                }
            };
            list.List.MouseUp += (_, e) =>
            {
                // Right-clicking a pack selects it and opens its menu (but doesn't tick or untick it).
                if (e.Button != MouseButtons.Right || list.List.HitTest(e.Location).Item is not { } item) return;
                item.Selected = true;
                ShowPackMenu(list, e.Location);
            };
        }
        return page;
    }

    private OreSection BuildAddonImportGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var fileLabel = NameLabel(T("Add-on file:"));
        fileLabel.Anchor = AnchorStyles.Left;
        grid.Controls.Add(fileLabel, 0, 0);
        _addonFileBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        grid.Controls.Add(_addonFileBox, 1, 0);
        grid.Controls.Add(_addonBrowseButton, 2, 0);
        grid.Controls.Add(_addonImportButton, 3, 0);
        grid.Controls.Add(_addonPreview, 0, 1);
        grid.SetColumnSpan(_addonPreview, 4);
        _addonWorldLabel.ForeColor = Ore.Muted;
        grid.Controls.Add(_addonWorldLabel, 0, 2);
        grid.SetColumnSpan(_addonWorldLabel, 4);

        _addonPreview.Text = T("Choose a .mcaddon, .mcpack or .zip file, then click Import.");
        // Long lines wrap at the group's width instead of being cut off.
        void FitLabels()
        {
            var width = Math.Max(100, grid.ClientSize.Width - grid.Padding.Horizontal - _addonPreview.Margin.Horizontal);
            foreach (var label in new[] { _addonPreview, _addonWorldLabel })
                if (label.MaximumSize.Width != width) label.MaximumSize = new Size(width, 0);
        }
        grid.SizeChanged += (_, _) => FitLabels();
        grid.HandleCreated += (_, _) => FitLabels();
        _addonBrowseButton.Click += (_, _) => BrowseForAddon();
        _addonImportButton.Click += async (_, _) => await ImportAddonAsync();
        return WithPicture(Group(T("Import a resource or behavior pack into the active world"), grid), OreIcons.Updater);
    }

    // ───────────────────────────── State ─────────────────────────────

    /// <summary>The active world's folder, if the world exists yet.</summary>
    private string? ActiveWorldFolder() =>
        WorldsDirectory is { } worlds && ActiveWorldName() is { } name && Directory.Exists(Path.Combine(worlds, name))
            ? Path.Combine(worlds, name)
            : null;

    /// <summary>
    /// Says which world the page is about: the loaded one, and whether the server is running it now. Also called when the
    /// server starts or stops.
    /// </summary>
    private void ShowAddonWorld()
    {
        if (Elsewhere) return;
        var world = ActiveWorldFolder();
        var name = ActiveWorldName();
        var text =
            ServerDirectory == null ? T("Create or open an instance first (on the Server page).") :
                        name == null ? T($"There is no active world: set one on the Worlds page.") :
                        world == null ? T($"The active world \"{name}\" doesn't exist yet. Start the server once to create it, then import add-ons.") :
                        !LevelDat.IsCreated(world) ? T($"Packs go into the new world \"{name}\" and the server's pack folders. The server creates the world with them when it next starts.") :
                        name.Equals(RunningWorldName(), StringComparison.OrdinalIgnoreCase) ? T($"Running now: \"{name}\". Packs go into this world and the server's pack folders. Changes take effect the next time the server starts.") :
            T($"Loads at the next start: \"{name}\". Packs go into this world and the server's pack folders.");
        if (_addonWorldLabel.Text != text) _addonWorldLabel.Text = text;
    }

    private void RefreshAddons()
    {
        if (Elsewhere) return;
        var world = ActiveWorldFolder();
        ShowAddonWorld();

        foreach (var ui in new[] { _resourcePackUi, _behaviorPackUi }) FillPackList(ui, world);
        _addonImportButton.Enabled = !_busy && world != null && _addonFiles.Count > 0;
        _addonBrowseButton.Enabled = !_busy;
    }

    private void FillPackList(PackListUi ui, string? world, int? select = null)
    {
        var keep = select ?? ui.SelectedIndex;
        var keepIds = select != null ? [] : ui.AllSelected.Select(p => p.PackId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ui.Filling = true;
        ui.List.BeginUpdate();
        ui.List.Items.Clear();
        string? problem = null;
        if (world != null && ServerDirectory is { } dir)
        {
            try
            {
                var n = 0;
                foreach (var pack in AddonPacks.ListPacks(world, dir, ui.Kind))
                {
                    var cells = new List<string>
                    {
                        (++n).ToString(CultureInfo.CurrentCulture),
                        pack.Enabled ? pack.DisplayName : T($"{pack.DisplayName}  (disabled)"),
                        pack.VersionText,
                    };
                    if (ui.Kind == PackKind.Resource) cells.Add(SubpackText(pack));
                    cells.Add(pack.Folder is { } folder ? Path.GetFileName(folder) : pack.Marketplace ? T("(Marketplace)") : T("(not found)"));
                    var item = new ListViewItem(cells.ToArray()) { Tag = pack, Checked = pack.Enabled };
                    if (pack.Manifest == null || !pack.Enabled) item.ForeColor = Ore.Muted;
                    ui.List.Items.Add(item);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problem = ex.Message;
            }
        }
        if (ui.List.Items.Count > 0)
        {
            var index = Math.Clamp(keep, 0, ui.List.Items.Count - 1);
            foreach (ListViewItem item in ui.List.Items) // the same packs again, or what is in their place now
                if (item.Tag is WorldPack pack && keepIds.Contains(pack.PackId)) item.Selected = true;
            if (keep >= 0 && ui.List.SelectedItems.Count == 0) ui.List.Items[index].Selected = true;
        }
        ui.List.FitColumns();
        ui.List.EndUpdate();
        ui.Filling = false;
        var title = ui.Kind == PackKind.Resource ? T("Resource packs: the top one loads first") : T("Behavior packs: the top one loads first");
        ui.Group.Text = problem != null ? $"{title}: {problem}" : ui.List.Items.Count == 0 ? T($"{title}: none") : title;
        UpdatePackButtons(ui);
    }

    private static string SubpackText(WorldPack pack)
    {
        if (pack.Subpack is not { } folder) return pack.Manifest?.Subpacks.Count > 0 ? T("(none)") : "";
        var name = pack.Manifest?.Subpacks.FirstOrDefault(s => s.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))?.Name;
        return name == null || name == folder ? folder : $"{name} ({folder})";
    }

    private void UpdatePackButtons(PackListUi ui)
    {
        var index = ui.SelectedIndex;
        var one = ui.List.SelectedIndices.Count == 1; // moving and opening a folder are for one pack
        ui.Up.Enabled = !_busy && one && index > 0;
        ui.Down.Enabled = !_busy && one && index < ui.List.Items.Count - 1;
        ui.Remove.Enabled = !_busy && index >= 0;
        ui.Toggle.Enabled = !_busy && index >= 0;
        ui.OpenFolder.Enabled = one && ui.Selected is { Folder: not null }; // a pack in the list whose files are gone has none
        ui.Toggle.Text = index >= 0 && ui.AllSelected.All(p => !p.Enabled) ? T("Enable") : T("Disable");
    }

    /// <summary>
    /// Enables or disables packs, and the packs linked to them (an add-on's behavior and resource packs go together).
    /// A disabled pack stays in its list, commented out, and keeps its folders.
    /// </summary>
    private void SetPacksEnabled(PackListUi ui, IReadOnlyList<WorldPack> packs, bool enabled)
    {
        if (_busy || packs.Count == 0 || ActiveWorldFolder() is not { } world || ActiveWorldName() is not { } worldName || ServerDirectory is not { } dir) return;
        var chosen = packs.Select(p => p.PackId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool IsChosen(AddonPacks.LinkedPack c) => c.Kind == ui.Kind && chosen.Contains(c.Pack.PackId);
        var name = packs.Count == 1 ? packs[0].DisplayName : T($"{packs.Count} packs");
        try
        {
            var changed = new List<AddonPacks.LinkedPack>();
            foreach (var pack in packs) changed.AddRange(AddonPacks.SetEnabled(world, dir, ui.Kind, pack.PackId, enabled));
            var verb = enabled ? "Enabled" : "Disabled"; // for the log, which is in English
            foreach (var c in changed)
                Log($"{verb} {KindName(c.Kind).ToLowerInvariant()} \"{c.Pack.DisplayName}\" {c.Pack.VersionText} in \"{worldName}\" " +
                    $"({AddonPacks.ListFileName(c.Kind)}){(IsChosen(c) ? "" : packs.Count == 1 ? ", because it's linked to it" : ", because it's linked to one of them")}.{RestartNote}");
            RefreshAddons(); // keeps the selection
            ui.List.Focus();
            var others = changed.Where(c => !IsChosen(c)).ToList();
            if (others.Count > 0)
                Info((packs.Count > 1 ? (enabled ? T($"Enabled {packs.Count} packs and what is linked to them:") : T($"Disabled {packs.Count} packs and what is linked to them:"))
                        : enabled ? T($"Enabled \"{name}\" and what is linked to it:") : T($"Disabled \"{name}\" and what is linked to it:")) +
                     "\n" +
                     string.Join("\n", others.Select(c => $"• {KindName(c.Kind)}: \"{c.Pack.DisplayName}\" {c.Pack.VersionText}")) +
                     (ServerIsRunning ? T("\n\nThe server is running: the change takes effect the next time it starts.") : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error((enabled ? T($"\"{name}\" could not be enabled.") : T($"\"{name}\" could not be disabled.")) + $"\n\n{ex.Message}");
            RefreshAddons();
        }
    }

    /// <summary>Shows the selected pack's files in Explorer.</summary>
    private void OpenPackFolder(PackListUi ui)
    {
        if (ui.Selected is not { Folder: { } folder }) return;
        if (!Directory.Exists(folder))
        {
            RefreshAddons(); // deleted or renamed meanwhile: the list shows what is there now
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
    }

    private bool ServerIsRunning => _server.IsRunning || HasExternalServer();

    private string RestartNote => ServerIsRunning ? " The server is running: the change takes effect the next time it starts." : "";

    // ───────────────────────────── Import ─────────────────────────────

    private void BrowseForAddon()
    {
        using var dialog = new OpenFileDialog
        {
            Title = T("Choose resource or behavior packs"),
            Filter = T("Minecraft add-ons (*.mcaddon;*.mcpack;*.zip)|*.mcaddon;*.mcpack;*.zip|All files (*.*)|*.*"),
            Multiselect = true, // several add-ons are imported in one go
            CheckFileExists = true,
        };
        if (_addonFiles.FirstOrDefault()?.Path is { } current && File.Exists(current))
            dialog.InitialDirectory = Path.GetDirectoryName(current);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ChooseAddonFiles(dialog.FileNames);
    }

    private static string PackText(ArchivePack p) =>
        $"{p.Manifest.KindText} \"{p.Manifest.Name}\" {p.Manifest.VersionText}" +
        (p.Manifest.Subpacks.Count > 0 ? T($" ({p.Manifest.Subpacks.Count} subpacks)") : "");

    /// <summary>Reads what the files hold and shows it, so it can be checked before importing.</summary>
    private void ChooseAddonFiles(IReadOnlyList<string> paths)
    {
        _addonFiles = [];
        var lines = new List<string>();
        var problems = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                var packs = AddonPacks.Inspect(path);
                _addonFiles.Add(new AddonFile(path, packs));
                var contains = string.Join("; ", packs.Select(PackText));
                lines.Add(paths.Count == 1 ? T("Contains: ") + contains : $"{Path.GetFileName(path)}: {contains}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add(paths.Count == 1 ? T($"This file can't be imported: {ex.Message}") : T($"{Path.GetFileName(path)} can't be imported: {ex.Message}"));
            }
        }
        _addonFileBox.Text = paths.Count == 1 ? paths[0] : T($"{paths.Count} files: {string.Join(", ", paths.Select(Path.GetFileName))}");
        _addonPreview.ForeColor = problems.Count == 0 ? Ore.Text : lines.Count == 0 ? Ore.Red : Ore.Orange;
        _addonPreview.Text = string.Join("\n", lines.Concat(problems));
        RefreshAddons();
    }

    /// <summary>The name of what is imported, for titles and the log: the file, or how many files.</summary>
    private static string FilesText(IReadOnlyList<AddonFile> files) =>
        files.Count == 1 ? Path.GetFileName(files[0].Path) : T($"{files.Count} add-on files");

    private async Task ImportAddonAsync()
    {
        if (_busy || _addonFiles is not { Count: > 0 } files || ServerDirectory is not { } dir) return;
        if (files.FirstOrDefault(f => !File.Exists(f.Path)) is { } gone)
        {
            Info(T($"{Path.GetFileName(gone.Path)} is no longer there. Choose the files again with Browse…."));
            return;
        }
        if (ActiveWorldFolder() is not { } world || ActiveWorldName() is not { } worldName)
        {
            Info(T("The active world doesn't exist yet. Start the server once to create it, then import the add-on."));
            return;
        }
        var what = FilesText(files);

        // Every pack of every file. A pack that is in more than one file (the same UUID) is imported once, at its highest version.
        var all = files.SelectMany(f => f.Packs.Select(p => (File: f.Path, Pack: p))).ToList();
        var once = all.GroupBy(i => i.Pack.Manifest.Uuid, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Aggregate((a, b) => AddonPacks.CompareVersions(b.Pack.Manifest.Version, a.Pack.Manifest.Version) > 0 ? b : a))
            .ToList();
        var doubles = all.Except(once).ToList();
        var packs = once.Select(i => i.Pack).ToList();

        // What each pack needs: a pack the world already has at this version (or newer) is skipped.
        var plans = new Dictionary<ArchivePack, ImportPlan>(ReferenceEqualityComparer.Instance);
        try
        {
            foreach (var pack in packs) plans[pack] = AddonPacks.PlanImport(world, pack.Manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error(T($"The world's pack lists could not be read.\n\n{ex.Message}"));
            return;
        }
        var toImport = packs.Where(p => plans[p].Action != ImportAction.Skip).ToList();
        var skipped = packs.Where(p => plans[p].Action == ImportAction.Skip).ToList();

        // Confirm what will happen.
        var lines = new List<string>();
        foreach (var pack in packs)
        {
            var m = pack.Manifest;
            var plan = plans[pack];
            var installedText = plan.InstalledVersion is { } iv ? string.Join('.', iv) : "";
            var line = $"• {m.KindText}: \"{m.Name}\" {m.VersionText}" +
                       plan.Action switch
            {
                ImportAction.Update => T($"  (updates the installed {installedText})"),
                ImportAction.Skip when AddonPacks.CompareVersions(m.Version, plan.InstalledVersion!) == 0 => T("  (already installed: skipped)"),
                ImportAction.Skip => T($"  (skipped: the world has the newer {installedText})"),
                _ => plan.InstalledVersion != null ? T($"  (replaces the copy of {installedText} that isn't in the load list)") : "",
            };
            if (plan.Action != ImportAction.Skip && m.MinEngineVersion is { } engine && Version.TryParse(engine, out var needs) &&
                Version.TryParse(_settings.InstalledVersion, out var have) && have < needs)
                line += T($"\n   Needs Minecraft {engine} or newer; this server is {InstalledText}.");
            lines.Add(line);
        }
        foreach (var (_, pack) in doubles)
        {
            var kept = once.First(o => o.Pack.Manifest.Uuid.Equals(pack.Manifest.Uuid, StringComparison.OrdinalIgnoreCase));
            lines.Add($"• {pack.Manifest.KindText}: \"{pack.Manifest.Name}\" {pack.Manifest.VersionText}" + T($"  (in more than one file: imported once, from {Path.GetFileName(kept.File)})"));
        }
        if (toImport.Count > 0)
        {
            var import = new TaskDialogButton(T("Import"));
            var confirm = new TaskDialogPage
            {
                Heading = T($"Import into \"{worldName}\"?"),
                Text = string.Join("\n", lines) +
                       (ServerIsRunning ? T("\n\nThe server is running: the packs load the next time it starts.") : ""),
                Icon = TaskDialogIcon.Information,
                Buttons = { import, TaskDialogButton.Cancel },
                DefaultButton = import,
                AllowCancel = true,
            };
            if (Prompt.Show(this, confirm) != import) return;
        }
        else if (!skipped.Any(p => p.Manifest.Subpacks.Count > 1))
        {
            Info(T($"Everything in {what} is already in \"{worldName}\", so nothing was imported.\n\n") + string.Join("\n", lines));
            Log($"{what}: already in \"{worldName}\"; nothing imported.");
            return;
        }

        // Subpacks: ask which one to load for packs being imported, and offer to change it for packs already there.
        var picks = new List<PackImport>();
        foreach (var pack in toImport)
        {
            string? subpack = null;
            if (pack.Manifest.Subpacks.Count > 0)
            {
                var (ok, chosen) = AskSubpack(pack.Manifest, plans[pack].CurrentSubpack, changing: false);
                if (!ok) return; // cancelled
                subpack = chosen;
            }
            picks.Add(new PackImport(pack, subpack));
        }
        var subpackChanges = new List<(PackManifest Manifest, string? Old, string New)>();
        foreach (var pack in skipped.Where(p => p.Manifest.Subpacks.Count > 1))
        {
            var current = plans[pack].CurrentSubpack;
            var (ok, chosen) = AskSubpack(pack.Manifest, current, changing: true);
            if (ok && chosen != null && !string.Equals(chosen, current, StringComparison.OrdinalIgnoreCase))
                subpackChanges.Add((pack.Manifest, current, chosen));
        }
        if (subpackChanges.Count > 0 && !ApplySubpackChanges(world, worldName, subpackChanges)) return;

        if (picks.Count == 0)
        {
            RefreshAddons();
            Info(T($"Everything in {what} is already in \"{worldName}\", so nothing was imported.") +
                 (subpackChanges.Count > 0
                     ? T("\n\nSubpack changed:\n") +
                       string.Join("\n", subpackChanges.Select(c => $"• \"{c.Manifest.Name}\": {SubpackName(c.Manifest, c.New)}")) +
                       (ServerIsRunning ? T("\n\nThe server is running: restart it to use the new subpack.") : "")
                     : ""));
            return;
        }

        // The packs to import, file by file: each file is imported on its own, one after the other.
        var byFile = once.Where(o => picks.Any(p => ReferenceEquals(p.Pack, o.Pack)))
            .GroupBy(o => o.File)
            .Select(g => (File: g.Key, Picks: g.Select(o => picks.First(p => ReferenceEquals(p.Pack, o.Pack))).ToList()))
            .ToList();

        SetBusy(true, "Import add-on");
        Log($"Importing {what}…");
        var imported = new List<ImportedPack>();
        var doneFiles = new List<string>();
        Exception? failure = null;
        string? failedFile = null;
        var cancelled = false;
        using var cancel = new CancellationTokenSource();
        var window = ShowAddonProgress(T($"Importing {what}"), T("Reading the add-on…"),
            T($"Into the world \"{worldName}\" and the server's pack folders. This can take a minute for a large add-on. " +
              $"Cancel stops it and removes what was copied so far."),
            cancel.Cancel, canRunInBackground: true);
        window.RanInBackground += () =>
        {
            Log($"Importing {what} goes on in the background. Click the notice at the top of the window to see it again.");
            FollowImport(window, T($"Importing {what}"));
        };
        try
        {
            // Progress over all files together, in bytes, so the bar runs once from start to end.
            var sizes = await Task.Run(() => byFile.Select(f => AddonPacks.ImportSize(f.File, f.Picks)).ToList());
            var total = Math.Max(1, sizes.Sum());
            long before = 0;
            for (var i = 0; i < byFile.Count; i++)
            {
                var (file, filePicks) = byFile[i];
                failedFile = file;
                var progress = new OffsetProgress(window, before, total);
                imported.AddRange(await Task.Run(() => AddonPacks.Import(file, filePicks, world, dir, DiscardFolder, progress, cancel.Token)));
                doneFiles.Add(file);
                before += sizes[i];
            }
            failedFile = null;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            failure = ex;
        }
        finally
        {
            FollowImport(null, what);
            window.Finish();
            window.Dispose();
            SetBusy(false);
        }

        foreach (var p in imported)
        {
            var kindFolder = AddonPacks.FolderName(p.Manifest.Kind);
            Log($"Imported {p.Manifest.KindText.ToLowerInvariant()} \"{p.Manifest.Name}\" {p.Manifest.VersionText}" +
                (p.Subpack != null ? $" (subpack {p.Subpack})" : "") +
                (p.Replaced ? $", replacing {(p.OldVersion is { } v ? string.Join('.', v) : "the old copy")}" : "") +
                $" into \"{worldName}\": {Path.Combine(world, kindFolder, p.FolderName)}, listed in {AddonPacks.ListFileName(p.Manifest.Kind)}, " +
                $"copied to {Path.Combine(dir, kindFolder)}.");
        }
        // What was imported before a cancel or a failure in a later file stays imported.
        var already = imported.Count > 0
            ? T("\n\nThese files were imported before that, and stay in the world:\n") + string.Join("\n", doneFiles.Select(f => "• " + Path.GetFileName(f)))
            : "";
        if (cancelled)
        {
            var current = failedFile != null ? Path.GetFileName(failedFile) : what;
            Log($"Importing {current} cancelled. The partly copied files were removed from \"{worldName}\" and the server's pack folders." +
                (doneFiles.Count > 0 ? $" Imported before that: {string.Join(", ", doneFiles.Select(Path.GetFileName))}." : " Nothing was changed."));
            ResetAddonChoice(imported.Count > 0);
            Info((imported.Count == 0
                    ? T($"The import of {current} was cancelled.\n\n" +
                        $"The files copied so far were removed from the world folder and the server's folder, so nothing has changed.")
                    : T($"The import of {current} was cancelled. Its files copied so far were removed from the world folder and the server's folder.")) +
                 (subpackChanges.Count > 0 ? T(" The subpack you changed for a pack that was already in the world is kept.") : "") + already);
            return;
        }
        if (failure == null && cancel.IsCancellationRequested)
            Log("Cancel was clicked as the import was finishing, so it was completed.");
        if (failure != null)
        {
            var current = failedFile != null ? Path.GetFileName(failedFile) : what;
            Log($"Importing {current} failed: {failure.Message}");
            ResetAddonChoice(imported.Count > 0);
            Error(T($"{current} could not be imported.\n\n{failure.Message}") + already);
            return;
        }

        ResetAddonChoice(true);
        Info(T($"Imported into \"{worldName}\":\n") +
             string.Join("\n", imported.Select(p => $"• {p.Manifest.KindText}: \"{p.Manifest.Name}\" {p.Manifest.VersionText}" +
                                                    (p.Replaced ? T(" (updated)") : ""))) +
             (skipped.Count > 0
                 ? T("\n\nAlready in the world, so skipped:\n") +
                   string.Join("\n", skipped.Select(p => $"• {p.Manifest.KindText}: \"{p.Manifest.Name}\"" +
                                                                                                     (subpackChanges.FirstOrDefault(c => c.Manifest.Uuid == p.Manifest.Uuid) is { New: { } sp } ? T($" (subpack changed to {SubpackName(p.Manifest, sp)})") : "")))
                 : "") +
             T("\n\nNew packs are added at the bottom of their list. Use Move Up and Move Down to change the load order.") +
             (ServerIsRunning ? T("\n\nThe server is running: restart it to load the packs.") : ""));
    }

    /// <summary>After an import: the files are chosen again from scratch if anything was imported, and the lists show the new packs.</summary>
    private void ResetAddonChoice(bool clear)
    {
        if (clear)
        {
            _addonFiles = [];
            _addonFileBox.Text = "";
            _addonPreview.ForeColor = Ore.Text;
            _addonPreview.Text = T("Choose a .mcaddon, .mcpack or .zip file, then click Import.");
        }
        RefreshAddons();
    }

    /// <summary>The progress of one file, as part of all the files: what came before it is added.</summary>
    private sealed class OffsetProgress(IProgress<BackupProgress> target, long before, long total) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => target.Report(new BackupProgress(value.Step, before + value.Done, total, value.File));
    }

    // ───────────────────────────── An import in the background ─────────────────────────────

    private readonly BackupNotice _importNotice = new() { AccessibleDescription = T("Show the progress window again") };
    private readonly System.Windows.Forms.Timer _importTimer = new() { Interval = 150 };
    private BackupProgressForm? _importWindow;
    private string _importWhat = ""; // the notice's text, such as "Importing \"World\""

    /// <summary>
    /// While an import or export runs in the background its notice is at the top of the window, where the one of the backups is,
    /// with its progress. Clicking it shows its window again. Null: it has ended. <paramref name="what"/> is the text of the notice.
    /// </summary>
    private void FollowImport(BackupProgressForm? window, string what)
    {
        if (_importNotice.Tag == null)
        {
            _importNotice.Tag = true;
            _importNotice.Click += (_, _) =>
            {
                if (_importWindow is not { IsDisposed: false } shown) return;
                _importTimer.Stop();
                _importNotice.ShowWork(null, "", 0);
                shown.Show(this);
                shown.Activate();
            };
            _importTimer.Tick += (_, _) => ShowImportNotice();
            Disposed += (_, _) => _importTimer.Dispose();
        }
        _importWindow = window;
        _importWhat = what;
        if (window == null)
        {
            _importTimer.Stop();
            _importNotice.ShowWork(null, "", 0);
            return;
        }
        ShowImportNotice();
        _importTimer.Start();
    }

    private void ShowImportNotice()
    {
        if (_importWindow is not { IsDisposed: false } window || window.Visible) return;
        var percent = window.Shown is { Total: > 0 } progress ? progress.Percent : 0;
        _importNotice.ShowWork(HereColour, _importWhat, percent);
    }

    /// <summary>
    /// Asks which subpack of a resource pack to load. When importing, the current one (or the last) is chosen to start
    /// with and Cancel stops the import. When <paramref name="changing"/> a pack that's already in the world, the
    /// choice is between changing it and keeping the current one. Ok is false if the dialog was cancelled or kept.
    /// </summary>
    private (bool Ok, string? Folder) AskSubpack(PackManifest manifest, string? current, bool changing)
    {
        var choices = manifest.Subpacks.Select(s => new TaskDialogRadioButton(s.Name == s.Folder ? s.Name : $"{s.Name}  ({s.Folder})") { Tag = s }).ToList();
        var start = choices.FindIndex(c => ((Subpack)c.Tag!).Folder.Equals(current ?? "", StringComparison.OrdinalIgnoreCase));
        choices[start >= 0 ? start : choices.Count - 1].Checked = true;
        var ok = new TaskDialogButton(changing ? T("Change Subpack") : T("Use This Subpack"));
        var keep = changing ? new TaskDialogButton(T("Keep Current")) : TaskDialogButton.Cancel;
        var page = new TaskDialogPage
        {
            Heading = changing ? T($"Change the subpack of \"{manifest.Name}\"?") : T($"Which subpack of \"{manifest.Name}\"?"),
            Text = changing
                ? T($"This resource pack is already in the world, using {(current != null ? SubpackName(manifest, current) : T("no subpack"))}. " +
                    $"Choose another subpack for the server to send to players, or keep the current one.")
                : T("This resource pack comes in several versions (subpacks). Choose the one the server sends to players. " +
                    "To change it later, right-click the pack on the Add-ons page and choose Change Subpack."),
            Icon = TaskDialogIcon.Information,
            Buttons = { ok, keep },
            DefaultButton = ok,
            AllowCancel = true,
        };
        foreach (var c in choices) page.RadioButtons.Add(c);
        if (Prompt.Show(this, page) != ok) return (false, null);
        return (true, (choices.FirstOrDefault(c => c.Checked)?.Tag as Subpack)?.Folder);
    }

    /// <summary>A subpack's name from the manifest, with its folder if they differ.</summary>
    private static string SubpackName(PackManifest manifest, string folder) =>
        manifest.Subpacks.FirstOrDefault(s => s.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)) is { } s && s.Name != s.Folder
            ? $"\"{s.Name}\" ({s.Folder})"
            : $"\"{folder}\"";

    /// <summary>Writes subpack changes to the world's pack lists and logs them. False (after an error) if one failed.</summary>
    private bool ApplySubpackChanges(string world, string worldName, IEnumerable<(PackManifest Manifest, string? Old, string New)> changes)
    {
        foreach (var (manifest, old, chosen) in changes)
        {
            try
            {
                AddonPacks.SetSubpack(world, manifest.Kind, manifest.Uuid, chosen);
                Log($"Subpack of \"{manifest.Name}\" in \"{worldName}\" changed from {(old != null ? SubpackName(manifest, old) : "none")} " +
                    $"to {SubpackName(manifest, chosen)} ({AddonPacks.ListFileName(manifest.Kind)}).{RestartNote}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Error(T($"The subpack of \"{manifest.Name}\" could not be changed.\n\n{ex.Message}"));
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Change Subpack… on a pack's right-click menu: asks for the pack's subpack, then offers the same for any linked
    /// pack (the other half of the add-on) that has subpacks too.
    /// </summary>
    private void ChangeSubpack(PackListUi ui)
    {
        if (_busy || ui.Selected is not { Manifest: { } manifest } pack || manifest.Subpacks.Count < 2 ||
            ActiveWorldFolder() is not { } world || ActiveWorldName() is not { } worldName) return;

        var changes = new List<(PackManifest Manifest, string? Old, string New)>();
        var (ok, chosen) = AskSubpack(manifest, pack.Subpack, changing: true);
        if (ok && chosen != null && !string.Equals(chosen, pack.Subpack, StringComparison.OrdinalIgnoreCase))
            changes.Add((manifest, pack.Subpack, chosen));

        // Linked packs with their own subpacks: offer to change them as well.
        List<AddonPacks.LinkedPack> linked;
        try { linked = AddonPacks.FindLinkedPacks(world, ServerDirectory, ui.Kind, pack.PackId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { linked = []; }
        foreach (var link in linked.Where(l => l.Pack.Manifest is { Subpacks.Count: > 1 }))
        {
            var (linkOk, linkChosen) = AskSubpack(link.Pack.Manifest!, link.Pack.Subpack, changing: true);
            if (linkOk && linkChosen != null && !string.Equals(linkChosen, link.Pack.Subpack, StringComparison.OrdinalIgnoreCase))
                changes.Add((link.Pack.Manifest!, link.Pack.Subpack, linkChosen));
        }

        if (changes.Count == 0) return;
        var index = ui.SelectedIndex;
        ApplySubpackChanges(world, worldName, changes);
        RefreshAddons();
        if (index >= 0 && index < ui.List.Items.Count) ui.List.Items[index].Selected = true;
        if (ServerIsRunning) Info(T("The subpack is changed. The server is running: restart it to use the new subpack."));
    }

    /// <summary>The right-click menu of a pack list: Change Subpack… (for packs that have subpacks), then the buttons' actions.</summary>
    private void ShowPackMenu(PackListUi ui, Point at)
    {
        var pack = ui.List.SelectedItems.Count == 1 ? ui.Selected : null; // subpacks are chosen for one pack at a time
        var menu = new ContextMenuStrip();
        if (pack?.Manifest is { Subpacks.Count: > 1 })
        {
            menu.Items.Add(new ToolStripMenuItem(T("Change Subpack…"), null, (_, _) => ChangeSubpack(ui)) { Enabled = !_busy });
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(new ToolStripMenuItem(T("Move Up"), null, (_, _) => ui.Up.PerformClick()) { Enabled = ui.Up.Enabled });
        menu.Items.Add(new ToolStripMenuItem(T("Move Down"), null, (_, _) => ui.Down.PerformClick()) { Enabled = ui.Down.Enabled });
        menu.Items.Add(new ToolStripMenuItem(ui.Toggle.Text, null, (_, _) => ui.Toggle.PerformClick()) { Enabled = ui.Toggle.Enabled });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(T("Open Pack Folder"), null, (_, _) => ui.OpenFolder.PerformClick()) { Enabled = ui.OpenFolder.Enabled });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(T("Remove…"), null, (_, _) => ui.Remove.PerformClick()) { Enabled = ui.Remove.Enabled });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(ui.List, at);
    }

    /// <summary>Old copies of packs go to the Recycle Bin.</summary>
    private static void DiscardFolder(string path) => RecycleBin.Delete(path, isFolder: true);

    // ───────────────────────────── Order and removal ─────────────────────────────

    private void MovePack(PackListUi ui, int delta)
    {
        if (_busy || ActiveWorldFolder() is not { } world || ui.List.SelectedItems.Count != 1 || ui.SelectedIndex is var index && index < 0) return;
        try
        {
            var to = AddonPacks.Move(world, ui.Kind, index, delta);
            if (to == index) return;
            var pack = ui.Selected;
            Log($"Moved \"{pack?.DisplayName}\" {(delta < 0 ? "up" : "down")} to number {to + 1} in {AddonPacks.ListFileName(ui.Kind)}.{RestartNote}");
            FillPackList(ui, world, select: to);
            ui.List.Focus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error(T($"The load order could not be changed.\n\n{ex.Message}"));
            FillPackList(ui, world);
        }
    }

    private async Task RemovePackAsync(PackListUi ui)
    {
        if (_busy || ActiveWorldFolder() is not { } world || ActiveWorldName() is not { } worldName || ServerDirectory is not { } dir ||
            ui.AllSelected.DistinctBy(p => p.PackId, StringComparer.OrdinalIgnoreCase).ToList() is not { Count: > 0 } packs)
            return;
        var pack = packs[0];
        var several = packs.Count > 1;
        List<(WorldPack Pack, AddonPacks.RemovalPlan Plan)> chosen;
        List<(AddonPacks.LinkedPack Linked, AddonPacks.RemovalPlan Plan)> linked;
        try
        {
            chosen = packs.Select(p => (p, AddonPacks.PlanRemoval(world, dir, ui.Kind, p.PackId))).ToList();
            linked = packs.SelectMany(p => AddonPacks.FindLinkedPacks(world, dir, ui.Kind, p.PackId))
                .DistinctBy(l => (l.Kind, l.Pack.PackId.ToLowerInvariant()))
                .Where(l => l.Kind != ui.Kind || !packs.Any(p => p.PackId.Equals(l.Pack.PackId, StringComparison.OrdinalIgnoreCase)))
                .Select(l => (l, AddonPacks.PlanRemoval(world, dir, l.Kind, l.Pack.PackId)))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error(T($"\"{pack.DisplayName}\" could not be checked.\n\n{ex.Message}"));
            return;
        }

        var plan = chosen[0].Plan;
        var removed = $"{KindName(ui.Kind)} \"{pack.DisplayName}\" {pack.VersionText}";
        // Short paths: the dialog cuts long ones off in the middle.
        var shown = new List<string>();
        if (plan.WorldCopy != null) shown.Add(T($"• In the world: {Path.GetRelativePath(world, plan.WorldCopy)}"));
        if (plan.ServerCopy != null) shown.Add(T($"• In the server folder: {Path.GetRelativePath(dir, plan.ServerCopy)}"));
        var text = shown.Count == 0
            ? T($"{removed} is taken out of {AddonPacks.ListFileName(ui.Kind)}.")
            : T($"{removed} is taken out of {AddonPacks.ListFileName(ui.Kind)}, and its folders are moved to the Recycle Bin:" + $"\n") + string.Join("\n", shown);

        if (several)
        {
            const int most = 12;
            var lines = packs.Select(p => $"• \"{p.DisplayName}\" {p.VersionText}").ToList();
            if (lines.Count > most) lines = [.. lines.Take(most - 1), T($"and {packs.Count - most + 1} more")];
            text = T($"These packs are taken out of {AddonPacks.ListFileName(ui.Kind)}, and their folders are moved to the Recycle Bin:") + "\n" + string.Join("\n", lines);
        }

        TaskDialogVerificationCheckBox? alsoLinked = null;
        if (linked.Count > 0)
        {
            var one = linked.Count == 1;
            text += (several ? "\n\n" + T("These packs are linked to them in the add-ons' manifests, and one won't work properly without the other:") + "\n"
                        : one
                        ? T("\n\nThis pack is linked to it in the add-on's manifests (one needs the other), and won't work properly without it:\n")
                        : T("\n\nThese packs are linked to it in the add-on's manifests (one needs the other), and won't work properly without it:\n")) +
                    string.Join("\n", linked.Select(l => $"• {KindName(l.Linked.Kind)}: \"{l.Linked.Pack.DisplayName}\" {l.Linked.Pack.VersionText}")) +
                    (one
                        ? T("\n\nWith the box below ticked, it is removed too, and its folders are moved to the Recycle Bin as well.")
                        : T("\n\nWith the box below ticked, they are removed too, and their folders are moved to the Recycle Bin as well."));
            alsoLinked = new TaskDialogVerificationCheckBox(one ? T("Also remove the linked pack") : T($"Also remove the {linked.Count} linked packs"))
            {
                Checked = true,
            };
        }

        var kept = chosen.Select(c => (Name: $"\"{c.Pack.DisplayName}\"", c.Plan))
            .Concat(linked.Select(l => (Name: $"\"{l.Linked.Pack.DisplayName}\"", l.Plan)))
            .Where(p => p.Plan.OtherWorldsUsingIt.Count > 0)
            .Select(p => T($"The server's copy of {p.Name} is kept, because other worlds use it: " +
                           $"{string.Join(", ", p.Plan.OtherWorldsUsingIt.Select(w => $"\"{w}\""))}."))
            .ToList();
        if (kept.Count > 0) text += "\n\n" + string.Join("\n", kept);
        if (ServerIsRunning) text += T("\n\nThe server is running: the change takes effect the next time it starts.");

        var remove = new TaskDialogButton(T("Remove"));
        var page = new TaskDialogPage
        {
            Heading = several ? T($"Remove {packs.Count} packs from \"{worldName}\"?") : T($"Remove \"{pack.DisplayName}\" from \"{worldName}\"?"),
            Text = text,
            Icon = TaskDialogIcon.Warning,
            Verification = alsoLinked,
            Buttons = { remove, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page) != remove) return;

        var removals = new List<(PackKind Kind, WorldPack Pack, AddonPacks.RemovalPlan Plan)>(chosen.Select(c => (ui.Kind, c.Pack, c.Plan)));
        if (alsoLinked?.Checked == true) removals.AddRange(linked.Select(l => (l.Linked.Kind, l.Linked.Pack, l.Plan)));

        SetBusy(true, "Remove add-on");
        Log(removals.Count == 1 ? $"Removing \"{pack.DisplayName}\"…" : $"Removing {removals.Count} packs…");
        var window = ShowAddonProgress(removals.Count == 1 ? T($"Removing \"{pack.DisplayName}\"") : T($"Removing {removals.Count} packs"),
            T("Getting ready…"), T("The pack folders are moved to the Recycle Bin."));
        var done = 0;
        Exception? failure = null;
        try
        {
            await Task.Run(() =>
            {
                // Progress in bytes of the folders being moved to the Recycle Bin.
                var folders = removals.SelectMany(r => new[] { r.Plan.WorldCopy, r.Plan.ServerCopy }).OfType<string>().ToList();
                var total = Math.Max(1, folders.Sum(FolderSize));
                long moved = 0;
                foreach (var (kind, p, removal) in removals)
                {
                    var step = T($"Removing \"{p.DisplayName}\"");
                    window.Report(new BackupProgress(step, moved, total, null));
                    AddonPacks.Remove(world, kind, removal, folder =>
                    {
                        var size = FolderSize(folder);
                        window.Report(new BackupProgress(step, moved, total, Path.GetRelativePath(dir, folder)));
                        DiscardFolder(folder);
                        moved += size;
                        window.Report(new BackupProgress(step, moved, total, Path.GetRelativePath(dir, folder)));
                    });
                    done++;
                    var removed = new[] { removal.WorldCopy, removal.ServerCopy }.OfType<string>().ToList();
                    Log($"Removed {KindName(kind).ToLowerInvariant()} \"{p.DisplayName}\" {p.VersionText} from \"{worldName}\"" +
                        (removed.Count > 0 ? $" (moved to the Recycle Bin: {string.Join(", ", removed)})" : "") + $".{RestartNote}");
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            failure = ex;
        }
        finally
        {
            window.Finish();
            window.Dispose();
            SetBusy(false);
        }
        if (failure != null)
        {
            var failed = removals[Math.Min(done, removals.Count - 1)].Pack.DisplayName;
            Log($"Removing \"{failed}\" failed: {failure.Message}");
            Error((done > 0 ? T($"{done} of {removals.Count} packs were removed, then removing stopped.\n\n") : "") + T($"\"{failed}\" could not be removed.\n\n{failure.Message}"));
        }
    }

    /// <summary>The progress window for importing or removing packs, mirrored in the status bar. Close it with Finish.</summary>
    /// <param name="cancel">Called by the window's Cancel button; without it the window has no Cancel button.</param>
    private BackupProgressForm ShowAddonProgress(string title, string firstStep, string note, Action? cancel = null, bool canRunInBackground = false)
    {
        var window = new BackupProgressForm(title, firstStep, note, _appIcon, cancel, instance: HereMark, picture: OreIcons.Worlds, canRunInBackground: canRunInBackground);
        window.Show(this);
        return window;
    }

    private static long FolderSize(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string KindName(PackKind kind) => kind == PackKind.Resource ? T("Resource pack") : T("Behavior pack");
}
