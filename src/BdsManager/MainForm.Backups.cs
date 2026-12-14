using System.Diagnostics;

namespace BdsManager;

// Backups tab: backup settings, the list of saved backups, and restoring one.
public sealed partial class MainForm
{
    private static readonly TimeSpan BackupPrepareTimeout = TimeSpan.FromMinutes(2);
    private const string AllWorlds = "All worlds";

    private readonly TextBox _backupFolderBox = new() { ReadOnly = true, Dock = DockStyle.Fill, TabStop = false };
    private readonly Button _changeBackupFolderButton = new() { Text = "Change…", AutoSize = true };
    private readonly Button _openBackupFolderButton = new() { Text = "Open", AutoSize = true };
    private readonly Button _backupNowButton = new() { Text = "Back Up Now", AutoSize = true };
    private readonly Label _lastBackupLabel = ValueLabel();
    private readonly CheckBox _autoBackupBox = new() { Text = "Back up automatically every", AutoSize = true };
    private readonly NumericUpDown _autoBackupMinutes = new() { Minimum = 5, Maximum = 1440, Increment = 5, Width = 70 };
    private readonly NumericUpDown _keepBackups = new() { Minimum = 1, Maximum = 999, Width = 70 };
    private readonly RadioButton _incrementalRadio = new() { Text = "Incremental: one full backup, then only the files that changed", AutoSize = true };
    private readonly RadioButton _fullRadio = new() { Text = "Full backup every time", AutoSize = true };
    private readonly System.Windows.Forms.Timer _backupTimer = new();

    private readonly ComboBox _backupWorldFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Button _refreshBackupsButton = new() { Text = "Refresh", AutoSize = true };
    private readonly ListView _backupList = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = true, // Ctrl+click and Shift+click select several backups, to delete them together
        HideSelection = false,
        GridLines = false,
        Dock = DockStyle.Fill,
        MinimumSize = new Size(0, 90),
    };
    private readonly Label _backupListEmpty = new()
    {
        AutoSize = false,
        AutoEllipsis = true, // shows the whole text as a tooltip when it doesn't fit
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(8, 3, 3, 3),
    };
    private readonly Button _restoreBackupButton = new() { Text = "Restore World…", AutoSize = true };
    private readonly Button _showBackupButton = new() { Text = "Show in Folder", AutoSize = true };
    private readonly Button _deleteBackupButton = new() { Text = "Delete Backup…", AutoSize = true };
    private IReadOnlyList<WorldBackupInfo> _backups = [];
    private GroupBox? _backupListGroup;
    private Control? _backupFilterRow;
    private Control? _backupBottomRow;

    // ───────────────────────────── Layout ─────────────────────────────

    private GroupBox BuildBackupGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // the folder row fits the group's width

        var folderRow = Grid(4);
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var saveTo = NameLabel("Save backups in:");
        saveTo.Anchor = AnchorStyles.Left;
        folderRow.Controls.Add(saveTo, 0, 0);
        _backupFolderBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        folderRow.Controls.Add(_backupFolderBox, 1, 0);
        folderRow.Controls.Add(_changeBackupFolderButton, 2, 0);
        folderRow.Controls.Add(_openBackupFolderButton, 3, 0);
        grid.Controls.Add(folderRow);

        grid.Controls.Add(Row(_backupNowButton, _lastBackupLabel));
        grid.Controls.Add(Row(_autoBackupBox, _autoBackupMinutes, PlainLabel("minutes while the server is running")));
        grid.Controls.Add(Row(PlainLabel("Keep the newest"), _keepBackups, PlainLabel("backups of each world")));
        grid.Controls.Add(Row(PlainLabel("Backup type:"), _incrementalRadio, _fullRadio));
        grid.Controls.Add(new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            MaximumSize = new Size(680, 0),
            Margin = new Padding(3, 6, 3, 3),
            Text = "A world's first backup is a full ZIP, the locked master; incremental backups then store only the files that " +
                   "changed. Backups include the server's settings files, and are taken live while BDS Manager runs the server.",
        });

        _autoBackupMinutes.Value = Math.Clamp(_settings.AutoBackupMinutes, 5, 1440);
        _keepBackups.Value = Math.Clamp(_settings.BackupsToKeep, 1, 999);
        _autoBackupBox.Checked = _settings.AutoBackupEnabled;
        _incrementalRadio.Checked = _settings.IncrementalBackups;
        _fullRadio.Checked = !_settings.IncrementalBackups;
        _incrementalRadio.CheckedChanged += (_, _) =>
        {
            if (_settings.IncrementalBackups == _incrementalRadio.Checked) return;
            _settings.IncrementalBackups = _incrementalRadio.Checked;
            SaveSettings();
        };

        _changeBackupFolderButton.Click += (_, _) => ChooseBackupFolder();
        _openBackupFolderButton.Click += (_, _) => OpenBackupFolder();
        _backupNowButton.Click += async (_, _) => await BackUpNowAsync(scheduled: false);
        _autoBackupBox.CheckedChanged += (_, _) => SaveBackupSchedule();
        _autoBackupMinutes.ValueChanged += (_, _) => SaveBackupSchedule();
        _keepBackups.ValueChanged += (_, _) =>
        {
            _settings.BackupsToKeep = (int)_keepBackups.Value;
            SaveSettings();
        };
        _backupTimer.Tick += async (_, _) => await BackUpNowAsync(scheduled: true);
        return Group("Backup settings", grid);
    }

    /// <summary>The Backups tab: settings at the top, and the backup list filling the rest of the tab.</summary>
    private TabPage BuildBackupsTab()
    {
        var page = new TabPage("Backups") { Padding = new Padding(6), UseVisualStyleBackColor = true, AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var settings = BuildBackupGroup();
        stack.Controls.Add(settings, 0, 0);
        stack.Controls.Add(BuildBackupListGroup(), 0, 1);
        page.Controls.Add(stack);

        // The saved backups keep room for the list at its minimum height and the rows above and below it: in a short
        // window the tab scrolls instead of letting the list overlap its buttons. The room is added up from the real
        // heights (they depend on the font and the monitor's scaling). Docked controls fill AutoScrollMinSize when it
        // is taller than the tab.
        void KeepRoomForList()
        {
            if (_backupListGroup is not { } listGroup || _backupFilterRow is not { } top || _backupBottomRow is not { } bottom) return;
            var caption = listGroup.Height - listGroup.DisplayRectangle.Height; // the group's title and padding
            var wanted = page.Padding.Vertical +
                         settings.Height + settings.Margin.Vertical +
                         listGroup.Margin.Vertical + caption +
                         top.Height + top.Margin.Vertical +
                         _backupList.MinimumSize.Height + _backupList.Margin.Vertical +
                         bottom.Height + bottom.Margin.Vertical +
                         page.LogicalToDeviceUnits(4);
            if (page.AutoScrollMinSize.Height != wanted) page.AutoScrollMinSize = new Size(0, wanted);
        }
        settings.SizeChanged += (_, _) => KeepRoomForList();
        _backupBottomRow!.SizeChanged += (_, _) => KeepRoomForList();
        page.HandleCreated += (_, _) => KeepRoomForList();
        page.DpiChangedAfterParent += (_, _) => KeepRoomForList();
        return page;
    }

    private GroupBox BuildBackupListGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // filter, Restore World and Refresh
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // list
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Delete, Show in Folder and the count

        // Restore World sits beside Refresh at the top, where it stays in view however tall the window is.
        var show = PlainLabel("Show:");
        _backupWorldFilter.Margin = new Padding(3, 4, 3, 3);
        _restoreBackupButton.Margin = new Padding(12, 3, 3, 3);
        var top = Row(show, _backupWorldFilter, _restoreBackupButton, _refreshBackupsButton);
        grid.Controls.Add(top);
        _backupFilterRow = top;

        _backupList.Columns.Add("World", 150);
        _backupList.Columns.Add("Backed up", 200);
        _backupList.Columns.Add("Type", 150);
        _backupList.Columns.Add("Size", 80, HorizontalAlignment.Right);
        _backupList.Columns.Add("Note", 230);
        _backupList.ContextMenuStrip = BuildBackupMenu();
        grid.Controls.Add(_backupList);

        // One line under the list: the count never pushes the buttons out of view (it ends in "…" when narrow).
        var bottom = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.Controls.Add(_deleteBackupButton, 0, 0);
        bottom.Controls.Add(_showBackupButton, 1, 0);
        bottom.Controls.Add(_backupListEmpty, 2, 0);
        grid.Controls.Add(bottom);
        _backupBottomRow = bottom;

        _backupWorldFilter.SelectedIndexChanged += (_, _) => FillBackupList();
        _refreshBackupsButton.Click += (_, _) => RefreshBackupList();
        _backupList.SelectedIndexChanged += (_, _) => UpdateBackupButtons();
        _backupList.DoubleClick += async (_, _) => await RestoreSelectedBackupAsync();
        _restoreBackupButton.Click += async (_, _) => await RestoreSelectedBackupAsync();
        _showBackupButton.Click += (_, _) => ShowSelectedBackup();
        _backupList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) DeleteSelectedBackups();
            if (e.KeyCode == Keys.A && e.Control)
            {
                e.SuppressKeyPress = true;
                foreach (ListViewItem item in _backupList.Items) item.Selected = true; // Ctrl+A selects them all
            }
        };
        _deleteBackupButton.Click += (_, _) => DeleteSelectedBackups();
        var group = Group("Saved backups", grid);
        group.AutoSize = false; // fills the rest of the tab
        _backupListGroup = group;
        return group;
    }

    // ───────────────────────────── Settings ─────────────────────────────

    /// <summary>The folder that holds "world_backups": the chosen folder, or BDS Manager's Data folder by default.</summary>
    private string BackupLocation => _settings.BackupLocation ?? AppSettings.AppDataDirectory;

    /// <summary>"&lt;chosen folder or Data folder&gt;\world_backups".</summary>
    private string? BackupRoot => Path.Combine(BackupLocation, WorldBackup.FolderName);

    private void RefreshBackupUi()
    {
        _backupFolderBox.Text = BackupRoot;
        _lastBackupLabel.Text = _settings.LastBackup is { } last ? $"Last backup: {last:g}" : "No backups yet";
        _backupNowButton.Enabled = _changeBackupFolderButton.Enabled = !_busy && ServerDirectory != null;
        _openBackupFolderButton.Enabled = BackupRoot != null;
        _refreshBackupsButton.Enabled = BackupRoot != null;
        UpdateBackupButtons();
    }

    private void ChooseBackupFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = $"Choose where to keep backups. A \"{WorldBackup.FolderName}\" folder is created inside it.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = BackupLocation,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var chosen = dialog.SelectedPath;
        // Picking the "world_backups" folder itself shouldn't nest another one inside it.
        var picked = Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen));
        if (picked.Equals(WorldBackup.FolderName, StringComparison.OrdinalIgnoreCase) ||
            picked.Equals(WorldBackup.LegacyFolderName, StringComparison.OrdinalIgnoreCase))
            chosen = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(chosen)) ?? chosen;

        _settings.BackupLocation = chosen;
        SaveSettings();
        Log($"Backups will be saved in {BackupRoot}");
        MigrateBackupFolder();
        RefreshBackupUi();
        RefreshBackupList();
    }

    /// <summary>
    /// Keeps backups where they already are (before 2.1 the default was the server folder), then moves backups
    /// from the old "world backups" folder name to "world_backups".
    /// </summary>
    private void MigrateBackupFolder()
    {
        KeepExistingServerFolderBackups();
        var location = BackupLocation;
        if (!Directory.Exists(location)) return;
        try
        {
            if (WorldBackup.MigrateLegacyFolder(location) is { } message) Log(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Couldn't rename \"{WorldBackup.LegacyFolderName}\" to \"{WorldBackup.FolderName}\" in {location}: {ex.Message} " +
                "(close any window showing that folder, then restart BDS Manager).");
        }
    }

    /// <summary>
    /// If no backup folder was ever chosen and the server folder already holds backups (the default before 2.1),
    /// remembers the server folder as the chosen one so those backups stay listed and new ones join them.
    /// </summary>
    private void KeepExistingServerFolderBackups()
    {
        if (_settings.BackupLocation != null || ServerDirectory is not { } dir) return;
        if (!HasFiles(Path.Combine(dir, WorldBackup.FolderName)) && !HasFiles(Path.Combine(dir, WorldBackup.LegacyFolderName))) return;

        _settings.BackupLocation = dir;
        SaveSettings();
        Log($"Found existing backups in the server folder, so backups stay in {Path.Combine(dir, WorldBackup.FolderName)}. " +
            "Use Change… on the Backups tab to keep them somewhere else.");

        static bool HasFiles(string folder)
        {
            try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
    }

    private void OpenBackupFolder()
    {
        if (BackupRoot is not { } root) return;
        Directory.CreateDirectory(root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
    }

    private void SaveBackupSchedule()
    {
        _settings.AutoBackupEnabled = _autoBackupBox.Checked;
        _settings.AutoBackupMinutes = (int)_autoBackupMinutes.Value;
        SaveSettings();
        ApplyBackupSchedule();
    }

    private void ApplyBackupSchedule()
    {
        _backupTimer.Stop();
        if (!_settings.AutoBackupEnabled) return;
        _backupTimer.Interval = (int)TimeSpan.FromMinutes(_settings.AutoBackupMinutes).TotalMilliseconds;
        _backupTimer.Start();
    }

    // ───────────────────────────── Backing up ─────────────────────────────

    /// <param name="worldName">
    /// The world to back up (Back Up World on the Worlds tab); null for the active world. A world that isn't active
    /// isn't in use by the server, so its files are copied directly, even while the server runs.
    /// </param>
    private async Task BackUpNowAsync(bool scheduled, string? worldName = null)
    {
        // Scheduled backups only run while BDS Manager is running the server; otherwise the world isn't changing.
        if (scheduled && !_server.IsRunning) return;
        if (_busy)
        {
            if (scheduled) Log("Scheduled backup skipped: another task is in progress.");
            else Info("Please wait for the current task to finish.");
            return;
        }
        if (ServerDirectory is null || BackupRoot is not { } root || WorldsDirectory is not { } worldsDir)
        {
            Info("Choose the server folder first (Browse…).");
            return;
        }
        var active = ActiveWorldName();
        var isActive = worldName == null || string.Equals(worldName, active, StringComparison.OrdinalIgnoreCase);
        if ((worldName ?? active) is not { } world || !LevelDat.IsCreated(Path.Combine(worldsDir, world)))
        {
            if (!scheduled)
                Info(worldName == null
                    ? "The active world hasn't been created yet. Start the server once, then back it up."
                    : $"\"{worldName}\" hasn't been created yet. Start the server with it once, then back it up.");
            return;
        }

        var running = isActive && _server.IsRunning; // only the active world is in use by the server
        if (isActive && !running && HasExternalServer())
        {
            Info("Your server is running outside BDS Manager, so BDS Manager can't read the server's replies to its " +
                 "backup commands.\n\nTo back up live, stop the server and start it from BDS Manager (Start Server). " +
                 "Or stop the server and back it up while it's stopped.");
            return;
        }

        // Full or incremental: scheduled backups follow the setting; Back Up Now offers the choice once a full backup exists.
        var incremental = _settings.IncrementalBackups;
        var hasFull = HasFullBackup(root, world);
        if (!scheduled && hasFull)
        {
            var incrementalChoice = new TaskDialogRadioButton("Incremental: save only the files that changed since the last backup")
                { Checked = incremental };
            var fullChoice = new TaskDialogRadioButton("Full: save the whole world as a new locked master backup") { Checked = !incremental };
            var backUp = new TaskDialogButton("Back Up");
            var page = new TaskDialogPage
            {
                Heading = $"Back up \"{world}\"",
                Text = "A full backup of this world already exists. An incremental backup is quicker and smaller, and can " +
                       "still be restored on its own: BDS Manager rebuilds it from the full backup and checks every file.\n\n" +
                       "The server's settings files are saved with every backup.",
                Icon = TaskDialogIcon.Information,
                RadioButtons = { incrementalChoice, fullChoice },
                Buttons = { backUp, TaskDialogButton.Cancel },
                DefaultButton = backUp,
                AllowCancel = true,
            };
            if (Prompt.Show(this, page) != backUp) return;
            incremental = incrementalChoice.Checked;
        }

        var job = new BackupJob
        {
            WorldsDirectory = worldsDir, WorldName = world, BackupsRoot = root, Keep = (int)_keepBackups.Value,
            Incremental = incremental, ConfigDirectory = ServerDirectory,
        };
        using var cancel = new CancellationTokenSource();
        BackupProgressForm? window = null;
        IProgress<BackupProgress> progress;
        if (scheduled)
        {
            progress = new Progress<BackupProgress>(_ => { }); // scheduled backups report in the activity log when done
        }
        else
        {
            var note = !hasFull ? "This is the world's first backup, so it is a full backup: the locked master that later incremental backups build on."
                : incremental ? "Incremental backup: only the files that changed since the last backup are saved."
                : "Full backup: the whole world is saved as a new locked master.";
            if (running) note += " Saving is paused only while the world files are copied; players stay online.";
            window = new BackupProgressForm(world, note, _appIcon, cancel.Cancel, mirror: null);
            window.Show(this);
            progress = window;
        }

        SetBusy(true);
        Log(running ? $"Backing up \"{world}\" live…" : $"Backing up \"{world}\"…");
        try
        {
            BackupResult result;
            if (running)
            {
                // BDS Manager owns the server's console, so it pauses saving; the backup process copies the files, and
                // saving resumes as soon as it reports that they are copied.
                Task<BackupResult>? work = null;
                var copied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var hold = await WorldBackup.RunWithSaveHoldAsync(_server, BackupPrepareTimeout, async files =>
                {
                    job.Files = files.ToList();
                    job.CopyFirst = true;
                    work = BackupWorker.RunAsync(job, progress, () => copied.TrySetResult(), cancel.Token);
                    await Task.WhenAny(copied.Task, work);
                    if (work.IsCompleted) await work; // stopped before the files were copied: report why
                }, cancel.Token);
                result = await work! with { HoldTime = hold };
            }
            else
            {
                result = await BackupWorker.RunAsync(job, progress, null, cancel.Token);
            }

            if (isActive)
            {
                _settings.LastBackup = DateTime.Now;
                SaveSettings();
            }
            var what = result.Type == BackupType.Full
                ? "Full backup (locked master)"
                : $"Incremental backup ({result.ChangedFiles} changed file(s), {FormatSize(result.ChangedBytes)})";
            Log($"{(scheduled ? "Scheduled: " : "")}{what} of \"{world}\" saved to {result.ArchivePath}: " +
                $"world {result.FileCount} files, {FormatSize(result.BytesBackedUp)}; ZIP {FormatSize(result.ArchiveSize)}" +
                (running ? $"; saving was paused for {result.HoldTime.TotalSeconds:N1} s." : ".") +
                (result.FullBackupReason is { } reason ? $" A full backup was made because {reason}." : ""));
        }
        catch (OperationCanceledException)
        {
            Log($"Backup of \"{world}\" cancelled. Nothing was saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or InvalidOperationException or TimeoutException)
        {
            Log($"Backup failed: {ex.Message}");
            if (scheduled)
                _tray.ShowBalloonTip(5000, "World backup failed", ex.Message, ToolTipIcon.Warning);
            else
                Error("The backup did not complete.\n\n" + ex.Message);
        }
        finally
        {
            window?.Finish();
            window?.Dispose();
            SetBusy(false);
            RefreshBackupList();
        }
    }

    /// <summary>True if the world has a full or incremental backup (so an incremental one can be added).</summary>
    private static bool HasFullBackup(string backupsRoot, string world)
    {
        try
        {
            return WorldBackup.ListBackups(Path.Combine(backupsRoot, world), world)
                .Any(b => b.Type is BackupType.Full or BackupType.Incremental);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string TypeText(WorldBackupInfo backup) => backup.Type switch
    {
        BackupType.Full => "Full (locked master)",
        BackupType.Incremental => "Incremental",
        BackupType.Legacy => "Full (older format)",
        _ => "Folder (older format)",
    };

    // ───────────────────────────── Backup list ─────────────────────────────

    private void RefreshBackupList()
    {
        try
        {
            _backups = BackupRoot is { } root ? WorldBackup.ListAllBackups(root) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _backups = [];
            Log($"Couldn't read the backups folder: {ex.Message}");
        }

        var selected = _backupWorldFilter.SelectedItem as string;
        _backupWorldFilter.BeginUpdate();
        _backupWorldFilter.Items.Clear();
        _backupWorldFilter.Items.Add(AllWorlds);
        foreach (var world in _backups.Select(b => b.World).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Order(StringComparer.CurrentCultureIgnoreCase))
            _backupWorldFilter.Items.Add(world);
        _backupWorldFilter.EndUpdate();
        var index = selected == null ? 0 : _backupWorldFilter.Items.IndexOf(selected);
        _backupWorldFilter.SelectedIndex = index >= 0 ? index : 0; // fills the list
        if (_backupWorldFilter.Items.Count == 1) FillBackupList();
        RefreshWorldList(); // its "Last backup" column
    }

    private void FillBackupList()
    {
        var keepPaths = SelectedBackups.Select(b => b.Path).ToHashSet(StringComparer.OrdinalIgnoreCase); // keep the selection
        var filter = _backupWorldFilter.SelectedItem as string;
        var shown = _backups.Where(b => filter is null or AllWorlds || b.World.Equals(filter, StringComparison.OrdinalIgnoreCase));

        _backupList.BeginUpdate();
        _backupList.Items.Clear();
        foreach (var backup in shown)
        {
            var note = backup.Note == WorldBackup.BeforeRestoreNote ? "Saved automatically before a restore" : "";
            var item = new ListViewItem([backup.World, backup.Created.ToString("yyyy-MM-dd  h:mm:ss tt"), TypeText(backup),
                FormatSize(backup.Size), note])
            {
                Tag = backup,
            };
            _backupList.Items.Add(item);
            if (keepPaths.Contains(backup.Path)) item.Selected = true;
        }
        FitColumns(_backupList);
        _backupList.EndUpdate();

        _backupListEmpty.Text = _backups.Count == 0
            ? "No backups yet. Use Back Up Now, or turn on automatic backups."
            : $"{_backupList.Items.Count} backup(s) shown. Double-click one to restore it; Ctrl+click or Shift+click to select several.";
        UpdateBackupButtons();
    }

    /// <summary>Right-click menu on the backup list: the same actions as the buttons.</summary>
    private ContextMenuStrip BuildBackupMenu()
    {
        var menu = new ContextMenuStrip();
        var restore = new ToolStripMenuItem("Restore World…", null, async (_, _) => await RestoreSelectedBackupAsync())
        {
            Font = new Font(menu.Font, FontStyle.Bold),
        };
        var show = new ToolStripMenuItem("Show in Folder", null, (_, _) => ShowSelectedBackup());
        var delete = new ToolStripMenuItem("Delete Backup…", null, (_, _) => DeleteSelectedBackups());
        menu.Items.AddRange([restore, show, new ToolStripSeparator(), delete]);
        menu.Opening += (_, e) =>
        {
            // Right-clicking a row that isn't selected selects just that row, so the menu acts on the row under the
            // mouse; right-clicking inside a multiple selection keeps it.
            var at = _backupList.PointToClient(Cursor.Position);
            if (_backupList.GetItemAt(at.X, at.Y) is { Selected: false } item)
            {
                _backupList.SelectedItems.Clear();
                item.Selected = true;
                item.Focused = true;
            }
            restore.Enabled = _restoreBackupButton.Enabled;
            show.Enabled = _showBackupButton.Enabled;
            delete.Enabled = _deleteBackupButton.Enabled;
            delete.Text = _deleteBackupButton.Text;
            if (SelectedBackups.Count == 0) e.Cancel = true;
        };
        return menu;
    }

    /// <summary>Every selected backup, in list order (newest first).</summary>
    private List<WorldBackupInfo> SelectedBackups =>
        _backupList.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<WorldBackupInfo>().ToList();

    /// <summary>The selected backup when exactly one is selected (restore and Show in Folder act on one).</summary>
    private WorldBackupInfo? SelectedBackup => SelectedBackups is [var only] ? only : null;

    private void UpdateBackupButtons()
    {
        var count = _backupList.SelectedItems.Count;
        _restoreBackupButton.Enabled = count == 1 && !_busy && ServerDirectory != null;
        _showBackupButton.Enabled = count == 1;
        _deleteBackupButton.Enabled = count > 0 && !_busy;
        _deleteBackupButton.Text = count > 1 ? $"Delete {count} Backups…" : "Delete Backup…";
        _backupWorldFilter.Enabled = !_busy;
    }

    private void ShowSelectedBackup()
    {
        if (SelectedBackup is not { } backup) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{backup.Path}\"") { UseShellExecute = true });
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):N2} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):N1} MB",
        >= 1L << 10 => $"{bytes / 1024.0:N0} KB",
        _ => $"{bytes} bytes",
    };

    // ───────────────────────────── Restoring ─────────────────────────────

    private async Task RestoreSelectedBackupAsync()
    {
        if (_busy || SelectedBackup is not { } backup) return;
        if (ServerDirectory is not { } dir || WorldsDirectory is not { } worldsDir || BackupRoot is not { } root) return;
        if (!(backup.IsZip ? File.Exists(backup.Path) : Directory.Exists(backup.Path)))
        {
            Error("That backup no longer exists.");
            RefreshBackupList();
            return;
        }

        // An incremental backup needs the full backup and earlier incremental ones it is built on.
        var missing = WorldBackup.MissingArchives(backup);
        if (missing.Count > 0)
        {
            Error("This backup can't be restored because backups it is built on are missing:\n\n" +
                  string.Join("\n", missing.Select(m => "    " + m)) + "\n\nNothing was changed.");
            return;
        }
        var (chainBase, chainCount) = WorldBackup.ChainOf(backup);

        IReadOnlyList<string> configFiles;
        try { configFiles = WorldBackup.ConfigFilesIn(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error($"That backup can't be read.\n\n{ex.Message}");
            return;
        }

        // Step 1: if the backup has the server's settings files, ask whether to bring them back too.
        var replaceConfig = false;
        if (configFiles.Count > 0)
        {
            var keep = new TaskDialogRadioButton("Keep the settings files that are in the server folder now") { Checked = true };
            var replace = new TaskDialogRadioButton("Replace them with the ones saved in this backup");
            var next = new TaskDialogButton("Continue…");
            var choice = new TaskDialogPage
            {
                Heading = "Restore the server's settings files too?",
                Text = $"This backup also saved the server's settings files as they were on {backup.Created:g}:\n\n" +
                       string.Join("\n", configFiles.Select(f => "    " + f)) + "\n\n" +
                       "Replacing them brings back that day's server settings, allowlist and permissions. " +
                       "Your current files are backed up first.",
                Icon = TaskDialogIcon.Information,
                RadioButtons = { keep, replace },
                Buttons = { next, TaskDialogButton.Cancel },
                DefaultButton = next,
            };
            if (Prompt.Show(this, choice) != next) return;
            replaceConfig = replace.Checked;
        }

        var isActive = string.Equals(ActiveWorldName(), backup.World, StringComparison.OrdinalIgnoreCase);
        var serverRunning = _server.IsRunning || HasExternalServer();
        var mustStop = serverRunning && (isActive || replaceConfig);
        var worldExists = Directory.Exists(Path.Combine(worldsDir, backup.World));
        var restoredLevel = replaceConfig ? LevelNameIn(backup) : null;

        // Step 2: confirm exactly what will happen before anything changes.
        var details =
            $"World: {backup.World}\n" +
            $"Backup from: {backup.Created:dddd, MMMM d, yyyy 'at' h:mm:ss tt}\n" +
            $"Type: {TypeText(backup)}\n" +
            $"Size: {FormatSize(backup.Size)}\n\n" +
            (chainBase != null
                ? $"This incremental backup is rebuilt from the full backup {chainBase} plus {chainCount} incremental backup(s), " +
                  "and every file is checked against its saved hash before your world is touched.\n\n"
                : "") +
            (worldExists
                ? $"The \"{backup.World}\" folder in worlds will be replaced with this backup. Anything that happened in " +
                  "the world after this backup was taken will be undone.\n\n" +
                  "The world as it is now is saved first as a \"before restore\" backup, so you can go back to it."
                : $"\"{backup.World}\" will be recreated in the worlds folder from this backup.") +
            (configFiles.Count == 0 ? "" :
                replaceConfig
                    ? $"\n\nSettings files: replaced with the ones from the backup ({string.Join(", ", configFiles)}). " +
                      "Your current ones are backed up first." +
                      (restoredLevel != null && !restoredLevel.Equals(ActiveWorldName(), StringComparison.OrdinalIgnoreCase)
                          ? $" The restored server.properties makes \"{restoredLevel}\" the active world." : "")
                    : "\n\nSettings files: the ones in the server folder now are kept.") +
            (mustStop ? "\n\nThe server is running and has to be stopped first. You'll be asked before it is stopped." : "");

        var restoreButton = new TaskDialogButton("Restore");
        var page = new TaskDialogPage
        {
            Heading = $"Restore \"{backup.World}\" from this backup?",
            Text = details,
            Icon = TaskDialogIcon.Warning,
            Buttons = { restoreButton, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        if (Prompt.Show(this, page) != restoreButton) return;

        // Step 3: the server has to stop first. Ask before stopping it (a server started outside BDS Manager gets its
        // own question in EnsureServerStoppedAsync).
        if (mustStop && _server.IsRunning)
        {
            var stopButton = new TaskDialogButton("Stop Server and Restore");
            var stopPage = new TaskDialogPage
            {
                Heading = "Stop the server to restore?",
                Text = (isActive
                           ? $"The server is running \"{backup.World}\", so it has to stop before the world can be replaced."
                           : "The server's settings files are being replaced, so the server has to stop first.") +
                       "\n\nIt is stopped safely: the world is saved, then the server closes. Players on the server are " +
                       "disconnected.\n\nWhen the restore has finished you'll be asked whether to start it again.",
                Icon = TaskDialogIcon.Warning,
                Buttons = { stopButton, TaskDialogButton.Cancel },
                DefaultButton = TaskDialogButton.Cancel,
            };
            if (Prompt.Show(this, stopPage) != stopButton)
            {
                Log("Restore cancelled: the server was left running.");
                return;
            }
        }

        SetBusy(true);
        var stopped = false;
        RestoreResult result;
        try
        {
            if (mustStop)
            {
                if (!await EnsureServerStoppedAsync(dir, "Restoring the backup"))
                {
                    Log("Restore cancelled: the server is still running.");
                    return;
                }
                stopped = true;
            }

            Log($"Restoring \"{backup.World}\"…");
            var configBackup = PropertiesBackupDirectory("restore-settings");
            result = await Task.Run(() => WorldBackup.Restore(backup, worldsDir, root, replaceConfig, configBackup));

            Log($"Restored \"{backup.World}\" from the backup of {backup.Created:g}." +
                (result.SafetyBackup is { } safety ? $" The world as it was is saved in {safety}." : "") +
                (result.ConfigFilesRestored.Count > 0
                    ? $" Settings files restored: {string.Join(", ", result.ConfigFilesRestored)} (previous ones in {configBackup})."
                    : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"Restore failed: {ex.Message}");
            SetBusy(false);
            RefreshAll();
            // The server was stopped for nothing: offer it back, since the world is as it was.
            if (stopped)
            {
                if (Ask("The restore did not complete. The world folder was left as it was.\n\n" + ex.Message +
                        "\n\nStart the server again now?", MessageBoxIcon.Warning) == DialogResult.Yes)
                    StartServer();
            }
            else
            {
                Error("The restore did not complete. The world folder was left as it was.\n\n" + ex.Message);
            }
            return;
        }
        finally
        {
            if (_busy)
            {
                SetBusy(false);
                RefreshAll(); // the settings files may have changed: ports, allowlist, active world
            }
        }

        // Step 4: done. Offer to start the server when it runs the restored world (or its restored settings).
        var activeNow = string.Equals(ActiveWorldName(), backup.World, StringComparison.OrdinalIgnoreCase);
        var restoredText = $"\"{backup.World}\" has been restored" +
                           (result.ConfigFilesRestored.Count > 0 ? ", with its settings files" : "") + ".";
        var canStart = !_server.IsRunning && !HasExternalServer() && File.Exists(Path.Combine(dir, ServerInstaller.ServerExe));
        if (canStart && (stopped || activeNow || result.ConfigFilesRestored.Count > 0))
        {
            if (Ask(restoredText + (stopped ? "\n\nStart the server again now?" : "\n\nStart the server now?")) == DialogResult.Yes)
                StartServer();
        }
        else
        {
            Info(restoredText +
                 (activeNow ? "" : "\n\nIt isn't the active world. To play it, select it on the Worlds tab and click Load World."));
        }
    }

    /// <summary>level-name in a backup's saved server.properties, or null.</summary>
    private static string? LevelNameIn(WorldBackupInfo backup)
    {
        try
        {
            if (WorldBackup.ReadConfigFile(backup, ServerProperties.FileName) is not { } text) return null;
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith(ServerProperties.LevelName + "=", StringComparison.Ordinal))
                    return trimmed[(ServerProperties.LevelName.Length + 1)..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return null;
    }

    // ───────────────────────────── Deleting ─────────────────────────────

    /// <summary>Deletes the selected backups (Ctrl+click and Shift+click select several) after one confirmation.</summary>
    private void DeleteSelectedBackups()
    {
        var selected = SelectedBackups;
        if (_busy || selected.Count == 0) return;

        DeletionPlan plan;
        try { plan = WorldBackup.PlanDeletion(selected); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"The backups couldn't be read, so nothing was deleted.\n\n{ex.Message}");
            return;
        }
        var all = plan.All;

        static string Line(WorldBackupInfo b) => $"    {b.World}, {b.Created:g}, {TypeText(b)}, {FormatSize(b.Size)}";
        static string List(IReadOnlyList<WorldBackupInfo> items, int max = 8) =>
            string.Join("\n", items.Take(max).Select(Line)) + (items.Count > max ? $"\n    …and {items.Count - max} more" : "");

        var text = new System.Text.StringBuilder();
        if (selected.Count == 1)
        {
            var only = selected[0];
            text.Append($"World: {only.World}\nBackup from: {only.Created:dddd, MMMM d, yyyy 'at' h:mm:ss tt}\n" +
                        $"Type: {TypeText(only)}\nSize: {FormatSize(only.Size)}\n\n");
        }
        else
        {
            text.Append($"Selected ({selected.Count}):\n{List(selected)}\n\n");
        }

        // Deleting a full backup purges its incremental backups: say so plainly, for each one.
        foreach (var (full, incrementals) in plan.FullChains)
        {
            text.Append($"The full backup from {full.Created:g} (\"{full.World}\") is the locked master of its backup chain. " +
                        $"Its {incrementals.Count} incremental backup(s) are rebuilt from it and can't be restored without it, " +
                        $"so they will also be deleted:\n{List(incrementals)}\n\n");
        }
        var otherDependents = plan.AlsoDeleted
            .Where(d => !plan.FullChains.Any(c => c.Incrementals.Any(i => i.Path.Equals(d.Path, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        if (otherDependents.Count > 0)
            text.Append($"Later incremental backups built on the selected ones can't be restored without them, so they will also be deleted:\n" +
                        $"{List(otherDependents)}\n\n");

        text.Append((all.Count == 1 ? "The backup is" : $"All {all.Count} backups ({FormatSize(all.Sum(b => b.Size))}) are") +
                    " moved to the Recycle Bin, so you can still get them back from there. The worlds themselves aren't touched.");

        var delete = new TaskDialogButton(all.Count == 1 ? "Delete Backup" : $"Delete {all.Count} Backups");
        var page = new TaskDialogPage
        {
            Heading = plan.FullChains.Count > 0
                ? (selected.Count == 1
                    ? $"Delete this full backup and its {plan.FullChains[0].Incrementals.Count} incremental backup(s)?"
                    : $"Delete {all.Count} backups, including the incremental backups of the full backups?")
                : all.Count == 1 ? "Delete this backup?" : $"Delete {all.Count} backups?",
            Text = text.ToString(),
            Icon = TaskDialogIcon.Warning,
            Buttons = { delete, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        if (Prompt.Show(this, page) != delete) return;

        // Incremental backups go first and full backups last, so stopping part-way never strands an incremental backup.
        var deleted = 0;
        try
        {
            foreach (var item in all)
            {
                if (item.IsZip) WorldBackup.Unlock(item.Path); // a full backup is read-only (the locked master)
                RecycleBin.Delete(item.Path, isFolder: !item.IsZip);
                deleted++;
                Log($"Deleted the {TypeText(item).ToLowerInvariant()} backup of \"{item.World}\" from {item.Created:g} " +
                    $"(moved to the Recycle Bin): {item.Path}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Error((deleted == 0 ? "The backup could not be deleted." : $"{deleted} of {all.Count} backups were deleted, then deleting stopped.") +
                  $"\n\n{ex.Message}");
        }
        RefreshBackupList();
    }
}