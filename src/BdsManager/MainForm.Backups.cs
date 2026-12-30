using System.Diagnostics;

namespace BdsManager;

// Backups page: backup settings, the list of the saved backups of every instance, and restoring one. Which instance is
// backed up how is in MainForm.Strategies.cs.
public sealed partial class MainForm
{
    private static readonly TimeSpan BackupPrepareTimeout = TimeSpan.FromMinutes(2);

    private readonly OreTextBox _backupFolderBox = new() { ReadOnly = true, TabStop = false };
    private readonly OreButton _changeBackupFolderButton = new() { Text = T("Change…"), AutoSize = true };
    private readonly OreButton _openBackupFolderButton = new() { Text = T("Open"), AutoSize = true };

    /// <summary>A backup in the list, with the instance its world is from.</summary>
    private sealed record SavedBackup(Instance Instance, WorldBackupInfo Info);

    private readonly OreComboBox _backupInstanceFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = T("Instance") };
    private readonly OreComboBox _backupWorldFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = T("World") };
    private readonly OreButton _refreshBackupsButton = new() { Text = T("Refresh"), AutoSize = true };
    private readonly OreListView _backupList = new()
    {
        ColourOf = item => InstanceColours.Of(((SavedBackup)item.Tag!).Instance),
        MultiSelect = true, // Ctrl+click and Shift+click select several backups, to delete them together
        Dock = DockStyle.Fill,
        MinimumSize = new Size(0, 90),
    };
    private readonly Label _backupListEmpty = new()
    {
        AutoSize = false,
        AutoEllipsis = true, // shows the whole text as a tooltip when it doesn't fit
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Ore.Muted,
        Margin = new Padding(8, 3, 3, 3),
    };
    private readonly OreButton _restoreBackupButton = new() { Text = T("Restore World…"), AutoSize = true };
    private readonly OreButton _showBackupButton = new() { Text = T("Show in Folder"), AutoSize = true };
    private readonly OreButton _deleteBackupButton = new() { Text = T("Delete Backup…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private IReadOnlyList<SavedBackup> _backups = [];
    private OreSection? _backupListGroup;
    private Control? _backupFilterRow;
    private Control? _backupBottomRow;

    private readonly OreCheckBox _backupsOnBox = KeepRunningSwitch(T("Enable Backups"));
    private readonly List<Control> _backupSettingRows = [];
    private readonly Label _backupsOffNote = new()
    {
        AutoSize = true, ForeColor = Ore.Muted, MaximumSize = new Size(820, 0), Margin = new Padding(3, 4, 3, 3),
        Text = T("While world backups are off, nothing is backed up, and the saved backups below can't be restored, imported, exported or deleted. They are all kept, with your settings, for when you turn backups on again."),
    };
    private OreSection? _strategiesSection;
    private readonly OreComboBox _backupsAtOnceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70, AccessibleName = T("Backups at the same time") };
    private BackupQueue? _backupQueue;

    /// <summary>Every world backup goes through it, so that no more run at once than was chosen on the Backups page.</summary>
    private BackupQueue Queue => _backupQueue ??= new BackupQueue(() => _main.BackupsAtOnce);

    private readonly OreCheckBox _backupNetworkBox = KeepRunningSwitch(T("Back up network settings"));
    private readonly ToolTip _backupNetworkTip = Ore.NewToolTip();

    /// <summary>What goes into a backup of the instance at hand, if the user wants that.</summary>
    private string? NetworkForBackup => _main.BackupNetworkSettings ? InstanceNetwork.Of(_settings).ToText() : null;

    // ───────────────────────────── Layout ─────────────────────────────

    private OreSection BuildBackupGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // the folder row fits the group's width
        _backupNetworkBox.Margin = new Padding(40, 3, 3, 3); // beside the switch for backups, apart from it
        _backupNetworkBox.AccessibleDescription = T("Ports, public IP and network interface of the instance");
        _backupNetworkTip.SetToolTip(_backupNetworkBox, _backupNetworkBox.AccessibleDescription);
        grid.Controls.Add(Row(_backupsOnBox, _backupNetworkBox));
        grid.Controls.Add(_backupsOffNote);
        _backupsOnBox.Checked = _main.BackupsOn;
        _backupsOnBox.CheckedChanged += (_, _) => For(null, () =>
        {
            if (_main.BackupsOn == _backupsOnBox.Checked) return;
            _main.BackupsOn = _backupsOnBox.Checked;
            SaveSettings();
            Log(_main.BackupsOn ? "World backups are on: each instance is backed up as its strategy says." : "World backups are off for all instances: no backup is made by itself.");
            foreach (var run in _runs.Values) For(run, () => { if (run.Server.IsRunning) ApplyBackupSchedule(); }); // starts or stops counting
            ApplyBackupsOn();
            ShowStrategies();
        });

        var folderRow = Grid(4);
        folderRow.Margin = Padding.Empty;
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var saveTo = NameLabel(T("Save backups in:"));
        saveTo.Anchor = AnchorStyles.Left;
        folderRow.Controls.Add(saveTo, 0, 0);
        _backupFolderBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        folderRow.Controls.Add(_backupFolderBox, 1, 0);
        folderRow.Controls.Add(_changeBackupFolderButton, 2, 0);
        folderRow.Controls.Add(_openBackupFolderButton, 3, 0);
        grid.Controls.Add(folderRow);
        _backupSettingRows.Add(folderRow);

        var strategyRow = BuildDefaultStrategyRow();
        grid.Controls.Add(strategyRow);
        grid.Controls.Add(_defaultStrategyNote);
        var atOnceNote = new Label { Text = T("The others wait their turn."), AutoSize = true, ForeColor = Ore.Muted, UseMnemonic = false, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 3, 0) };
        var atOnceRow = Row(NameLabel(T("Backups at the same time:")), _backupsAtOnceBox, atOnceNote);
        grid.Controls.Add(atOnceRow);
        _backupSettingRows.AddRange([strategyRow, _defaultStrategyNote, _backupNetworkBox, atOnceRow]);
        for (var n = 1; n <= BackupQueue.Most; n++) _backupsAtOnceBox.Items.Add(n.ToString(System.Globalization.CultureInfo.CurrentCulture));
        _backupsAtOnceBox.SelectedIndex = Math.Clamp(_main.BackupsAtOnce, 1, BackupQueue.Most) - 1;
        _backupsAtOnceBox.SelectedIndexChanged += (_, _) => For(null, () =>
        {
            var chosen = _backupsAtOnceBox.SelectedIndex + 1;
            if (chosen < 1 || chosen == _main.BackupsAtOnce) return;
            _main.BackupsAtOnce = chosen;
            SaveSettings();
            Log(chosen == 1 ? "World backups run one at a time. Others wait their turn." : $"Up to {chosen} world backups run at the same time. Others wait their turn.");
            Queue.Recheck(); // more may run now: those that wait and fit start
        });
        _backupNetworkBox.Checked = _main.BackupNetworkSettings;
        _backupNetworkBox.CheckedChanged += (_, _) => For(null, () =>
        {
            _main.BackupNetworkSettings = _backupNetworkBox.Checked;
            SaveSettings();
            Log(_backupNetworkBox.Checked ? "New world backups include the network settings of their instance, and restoring one offers to bring them back." : "World backups don't include the network settings of the instances any more.");
        });
        var about = new Label
        {
            AutoSize = true,
            ForeColor = Ore.Muted,
            MaximumSize = new Size(820, 0),
            Margin = new Padding(3, 6, 3, 3),
            Text = T("A world's first backup is a full ZIP, the locked master; incremental backups then store only the files that " +
                     "changed. Backups include the server's settings files, and are taken live while BDS Manager runs the server."),
        };
        grid.Controls.Add(about);
        _backupSettingRows.Add(about);

        _changeBackupFolderButton.Click += (_, _) => ChooseBackupFolder();
        _openBackupFolderButton.Click += (_, _) => OpenBackupFolder();
        return WithPicture(Group(T("Backup settings"), grid), OreIcons.Settings);
    }

    /// <summary>
    /// While world backups are off, only the switch is shown, as on the Server Metrics page: their settings and the strategies
    /// are folded away. The saved backups can still be restored.
    /// </summary>
    private void ApplyBackupsOn()
    {
        var on = _main.BackupsOn;
        foreach (var row in _backupSettingRows) row.Visible = on;
        _backupsOffNote.Visible = !on;
        if (_strategiesSection != null) _strategiesSection.Visible = on;
        UpdateBackupButtons();
        UpdateWorldButtons();
    }

    /// <summary>The Backups page: settings at the top, and the backup list filling the rest of the page.</summary>
    private OrePage? _backupsTab;

    private OrePage BuildBackupsTab()
    {
        var page = _backupsTab = new OrePage(T("Backups"), OreIcons.Backups);
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var settings = BuildBackupGroup();
        stack.Controls.Add(settings, 0, 0);
        var strategies = _strategiesSection = BuildStrategiesGroup();
        ApplyBackupsOn();
        stack.Controls.Add(strategies, 0, 1);
        stack.Controls.Add(BuildBackupListGroup(), 0, 2);
        page.Controls.Add(stack);

        // The saved backups keep room for the list at its minimum height and the rows above and below it: in a short
        // window the page scrolls instead of letting the list overlap its buttons. The room is added up from the real
        // heights (they depend on the font and the monitor's scaling). Docked controls fill AutoScrollMinSize when it
        // is taller than the page.
        void KeepRoomForList()
        {
            if (_backupListGroup is not { } listGroup || _backupFilterRow is not { } top || _backupBottomRow is not { } bottom) return;
            var caption = listGroup.Height - listGroup.DisplayRectangle.Height; // the group's title and padding
            var wanted = page.Padding.Vertical +
                         settings.Height + settings.Margin.Vertical +
                         (strategies.Visible ? strategies.Height + strategies.Margin.Vertical : 0) +
                         listGroup.Margin.Vertical + caption +
                         top.Height + top.Margin.Vertical +
                         _backupList.Parent!.MinimumSize.Height + _backupList.Parent.Margin.Vertical +
                         bottom.Height + bottom.Margin.Vertical +
                         page.LogicalToDeviceUnits(4);
            if (page.AutoScrollMinSize.Height != wanted) page.AutoScrollMinSize = new Size(0, wanted);
        }
        settings.SizeChanged += (_, _) => KeepRoomForList();
        strategies.SizeChanged += (_, _) => KeepRoomForList();
        strategies.VisibleChanged += (_, _) => KeepRoomForList();
        _backupBottomRow!.SizeChanged += (_, _) => KeepRoomForList();
        page.HandleCreated += (_, _) => KeepRoomForList();
        page.DpiChangedAfterParent += (_, _) => KeepRoomForList();
        return page;
    }

    private OreSection BuildBackupListGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // filter, Restore World and Refresh
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // list
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Delete, Show in Folder and the count

        // Restore World sits beside Refresh at the top, where it stays in view however tall the window is.
        var show = NameLabel(T("Show:"));
        _restoreBackupButton.Margin = new Padding(12, 3, 3, 3);
        // Import and Export are at the far right: they are about whole folders, not the selected backup.
        var top = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var left = Row(show, _backupInstanceFilter, _backupWorldFilter, _restoreBackupButton, _refreshBackupsButton);
        var right = Row(_importBackupsButton, _exportBackupsButton);
        top.Controls.Add(left, 0, 0);
        top.Controls.Add(right, 1, 0);
        // Where the buttons need the room (longer words, a narrow window), the world filter gives way.
        void FitFilter()
        {
            var others = left.PreferredSize.Width + left.Margin.Horizontal - _backupWorldFilter.Width - _backupInstanceFilter.Width + right.PreferredSize.Width + right.Margin.Horizontal;
            var width = Math.Clamp((top.ClientSize.Width - others) / 2, top.LogicalToDeviceUnits(90), top.LogicalToDeviceUnits(220));
            if (_backupWorldFilter.Width != width) _backupWorldFilter.Width = _backupInstanceFilter.Width = width;
        }
        top.SizeChanged += (_, _) => FitFilter();
        right.SizeChanged += (_, _) => FitFilter();
        grid.Controls.Add(top);
        _backupFilterRow = top;

        _backupList.Columns.Add(T("Instance"), 150);
        _backupList.Columns.Add(T("World"), 150);
        _backupList.Columns.Add(T("Backed up"), 200);
        _backupList.Columns.Add(T("Type"), 150);
        _backupList.Columns.Add(T("Size"), 80, HorizontalAlignment.Right);
        _backupList.Columns.Add(T("Note"), 230);
        _backupList.ContextMenuStrip = BuildBackupMenu();
        grid.Controls.Add(new OreFrame(_backupList));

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

        _backupInstanceFilter.SelectedIndexChanged += (_, _) => { if (_fillingFilters) return; FillWorldFilter(); if (ShownInstance is { } chosen) FollowChoice(chosen); };
        _backupWorldFilter.SelectedIndexChanged += (_, _) => { if (!_fillingFilters) FillBackupList(); };
        _refreshBackupsButton.Click += (_, _) => RefreshBackupList();
        _importBackupsButton.Click += async (_, _) => await ForBackupsOfAsync(_importBackupsButton, import: true);
        _exportBackupsButton.Click += async (_, _) => await ForBackupsOfAsync(_exportBackupsButton, import: false);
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
        var group = WithPicture(Group(T("World backups"), grid), OreIcons.Backups);
        group.AutoSize = false; // fills the rest of the page
        _backupListGroup = group;
        return group;
    }

    // ───────────────────────────── Settings ─────────────────────────────

    /// <summary>The folder that holds "world_backups": the chosen folder, or BDS Manager's Data folder by default.</summary>
    private string BackupLocation => _main.BackupsFolder ?? AppSettings.AppDataDirectory;

    /// <summary>"&lt;chosen folder or Data folder&gt;\world_backups\&lt;instance&gt;". Null if no instance is open.</summary>
    private string? BackupRoot => _settings.CurrentInstance is { } instance ? InstanceBackups.RootOf(BackupLocation, instance) : null;

    private void RefreshBackupUi()
    {
        _backupFolderBox.Text = Path.Combine(BackupLocation, WorldBackup.FolderName);
        _changeBackupFolderButton.Enabled = !AnyBusy;
        ShowStrategies();
        UpdateBackupButtons();
    }

    private void ChooseBackupFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Backup Location"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = BackupLocation,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var chosen = dialog.SelectedPath;
        chosen = InstanceBackups.LocationFrom(chosen);

        _main.BackupsFolder = Instances.Same(chosen, AppSettings.AppDataDirectory) ? null : chosen;
        SaveSettings();
        Log($"Backups will be saved in {Path.Combine(BackupLocation, WorldBackup.FolderName)}, in a folder for each instance. The ones made before stay where they are.");
        CheckServiceFolders();
        RefreshBackupUi();
        RefreshBackupList();
    }

    private void OpenBackupFolder()
    {
        var root = Path.Combine(BackupLocation, WorldBackup.FolderName);
        Directory.CreateDirectory(root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
    }

    // ───────────────────────────── Backing up ─────────────────────────────

    /// <param name="worldName">
    /// The world to back up (Back Up World on the Worlds page); null for the active world. A world that isn't active
    /// isn't in use by the server, so its files are copied directly, even while the server runs.
    /// </param>
    private Task BackUpNowAsync(bool scheduled, string? worldName = null) => ForAsync(Here, () => BackUpAsync(scheduled, worldName)); // it stays with its instance when another one is opened

    private async Task BackUpAsync(bool scheduled, string? worldName)
    {
        // Scheduled backups only run while BDS Manager is running the server; otherwise the world isn't changing.
        if (scheduled && !_server.IsRunning) return;
        if (_leaving) return; // BDS Manager closes once the backups that run have ended
        if (StrategyHere.Off)
        {
            var strategy = StrategyHere.Name;
            Log($"No backup was made: \"{HereName}\" uses the backup strategy \"{strategy}\", which makes no backups.");
            if (!scheduled) Info(T($"No backup was made: \"{HereName}\" uses the backup strategy \"{strategy}\", which makes no backups. Choose another strategy for it on the Backups page to back it up."));
            return;
        }
        if (_busy)
        {
            if (scheduled) Log("Scheduled backup skipped: another task is in progress.");
            else Info(T("Please wait for the current task to finish."));
            return;
        }
        if (ServerDirectory is null || BackupRoot is not { } root || WorldsDirectory is not { } worldsDir)
        {
            Info(T("Create or open an instance first (on the Server page)."));
            return;
        }
        var active = ActiveWorldName();
        var isActive = worldName == null || string.Equals(worldName, active, StringComparison.OrdinalIgnoreCase);
        if ((worldName ?? active) is not { } world || !LevelDat.IsCreated(Path.Combine(worldsDir, world)))
        {
            if (!scheduled)
                Info(worldName == null
                    ? T("The active world hasn't been created yet. Start the server once, then back it up.")
                    : T($"\"{worldName}\" hasn't been created yet. Start the server with it once, then back it up."));
            return;
        }

        var running = isActive && _server.IsRunning; // only the active world is in use by the server
        if (isActive && !running && HasExternalServer())
        {
            Info(T("Your server is running outside BDS Manager, so BDS Manager can't read the server's replies to its " +
                   "backup commands.\n\nTo back up live, stop the server and start it from BDS Manager (Start Server). " +
                   "Or stop the server and back it up while it's stopped."));
            return;
        }

        // Scheduled backups follow the strategy; Back Up Now asks for a note, and full or incremental once a full backup exists.
        var incremental = StrategyHere.Incremental;
        var hasFull = HasFullBackup(root, world);
        var typed = new PromptInput(T("Note (optional, shown in the list of backups):"), WorldBackup.MaxNoteLength);
        if (!scheduled)
        {
            var incrementalChoice = new TaskDialogRadioButton(T("Incremental: save only the files that changed since the last backup"))
                { Checked = incremental };
            var fullChoice = new TaskDialogRadioButton(T("Full: save the whole world as a new locked master backup")) { Checked = !incremental };
            var backUp = new TaskDialogButton(T("Back Up"));
            var page = new TaskDialogPage
            {
                Heading = T($"Back up \"{world}\""),
                Text = InstanceLine() + (!hasFull
                    ? T("This is the world's first backup, so it is a full backup: the locked master that later incremental backups build on.") +
                      "\n\n" + T("The server's settings files are saved with every backup.")
                    : T("A full backup of this world already exists. An incremental backup is quicker and smaller, and can " +
                         "still be restored on its own: BDS Manager rebuilds it from the full backup and checks every file.\n\n" +
                         "The server's settings files are saved with every backup.")),
                Icon = TaskDialogIcon.Information,
                Buttons = { backUp, TaskDialogButton.Cancel },
                DefaultButton = backUp,
                AllowCancel = true,
            };
            if (hasFull)
            {
                page.RadioButtons.Add(incrementalChoice);
                page.RadioButtons.Add(fullChoice);
            }
            if (Prompt.Show(this, page, typed) != backUp) return;
            if (hasFull) incremental = incrementalChoice.Checked;
        }

        var job = new BackupJob
        {
            WorldsDirectory = worldsDir, WorldName = world, BackupsRoot = root, Keep = StrategyHere.Keep,
            Incremental = incremental, ConfigDirectory = ServerDirectory, NetworkSettings = NetworkForBackup, Note = WorldBackup.CleanNote(typed.Text),
        };
        using var cancel = new CancellationTokenSource();
        string? saved = null;
        var kind = (hasFull && incremental ? T("Incremental backup") : T("Full backup")) + (scheduled ? "  ·  " + T("scheduled") : "") + (running ? "  ·  " + T("while the server runs") : "");
        var progress = AddActiveBackup(world, kind, scheduled, cancel.Cancel);
        SetBusy(true, scheduled ? "Scheduled world backup" : "World backup", ofBackup: true);
        Log(running ? $"Backing up \"{world}\" live…" : $"Backing up \"{world}\"…");
        var entered = false;
        try
        {
            // Not more at once than was chosen: it waits its turn here, before the server is asked to pause saving.
            await Queue.EnterAsync(first: !scheduled, cancel.Token, () =>
            {
                progress.Waiting = true;
                Log($"The backup of \"{world}\" waits for its turn: as many backups as may run at the same time are running.");
                FollowBackups();
            });
            entered = true;
            if (progress.Waiting)
            {
                progress.Waiting = false;
                FollowBackups();
                running = isActive && _server.IsRunning; // the server may have gone down meanwhile
                Log(running ? $"It is the turn of the backup of \"{world}\": backing it up live…" : $"It is the turn of the backup of \"{world}\"…");
            }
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
            saved = T($"Saved ({FormatSize(result.ArchiveSize)})");
            var what = result.Type == BackupType.Full
                ? T("Full backup (locked master)")
                : T($"Incremental backup ({result.ChangedFiles} changed file(s), {FormatSize(result.ChangedBytes)})");
            Log($"{(scheduled ? "Scheduled: " : "")}{what} of \"{world}\" saved to {result.ArchivePath}: " +
                $"world {result.FileCount} files, {FormatSize(result.BytesBackedUp)}; ZIP {FormatSize(result.ArchiveSize)}" +
                (running ? $"; saving was paused for {result.HoldTime.TotalSeconds:N1} s." : ".") +
                (result.FullBackupReason is { } reason ? $" A full backup was made because {reason}." : "") +
                (job.Note is { } noted ? $" Note: {noted}" : ""));
            DiscordBackupSaved(world);
        }
        catch (OperationCanceledException)
        {
            EndActiveBackup(progress, null);
            Log($"Backup of \"{world}\" cancelled. Nothing was saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or InvalidOperationException or TimeoutException)
        {
            EndActiveBackup(progress, null); // before the message
            Log($"Backup failed: {ex.Message}");
            DiscordBackupFailed(world);
            if (scheduled)
                Notify(5000, T("World backup failed"), ex.Message, ToolTipIcon.Warning);
            else
                Error(T($"The backup did not complete.\n\n" + $"{ex.Message}"));
        }
        finally
        {
            if (entered) Queue.Leave(); // the next one that waits starts
            EndActiveBackup(progress, saved);
            SetBusy(false);
            RefreshBackupList();
        }
    }

    /// <summary>"Instance: …" above a question, if there are several.</summary>
    private string InstanceLine()
    {
        var name = HereName;
        return AllInstances.Count > 1 ? T($"Instance: {name}") + "\n\n" : "";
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

    private static string TypeText(WorldBackupInfo backup) => backup.Type == BackupType.Full ? T("Full (locked master)") : T("Incremental");

    // ───────────────────────────── Backup list ─────────────────────────────

    /// <summary>The backups of the worlds of the instance at hand, newest first.</summary>
    private IEnumerable<WorldBackupInfo> BackupsHere => _backups.Where(b => b.Instance == Here.Instance).Select(b => b.Info);

    private bool _fillingFilters;
    private List<Instance> _filterInstances = [];

    /// <summary>The instance chosen above the list; null for all of them.</summary>
    private Instance? ShownInstance => _backupInstanceFilter.SelectedIndex is > 0 and var index && index <= _filterInstances.Count ? _filterInstances[index - 1] : null;

    private void RefreshBackupList()
    {
        if (_readingBackupsAtStart) return; // filled once they are read; reading them here too would hold the window for seconds
        For(null, ReadBackupList);
    }

    private bool _readingBackupsAtStart;

    /// <summary>
    /// The backups, read after the window is on screen instead of before: each one is opened for its note, and a full backup
    /// of a big world (tens of thousands of files) takes a second or more to open. They are read in the background first,
    /// which keeps what was read, so the list is then filled at once.
    /// </summary>
    private async Task ReadBackupsAfterStartAsync()
    {
        var roots = AllInstances.Select(i => For(RunOf(i), () => BackupRoot)).OfType<string>().ToList();
        _readingBackupsAtStart = true;
        try
        {
            await Task.Run(() =>
            {
                foreach (var root in roots)
                {
                    try { WorldBackup.ListAllBackups(root); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // said when the list is filled
                }
            });
        }
        finally { _readingBackupsAtStart = false; }
        if (!_exiting && !IsDisposed) HeldAtStartup("filling in the backups", RefreshBackupList);
    }

    private void ReadBackupList()
    {
        _backupsSeen = BackupsStamp();
        var found = new List<SavedBackup>();
        foreach (var instance in AllInstances)
        {
            try
            {
                if (For(RunOf(instance), () => BackupRoot) is { } root) found.AddRange(WorldBackup.ListAllBackups(root).Select(b => new SavedBackup(instance, b)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"Couldn't read the backups folder of \"{instance.Name}\": {ex.Message}"); }
        }
        _backups = [.. found.OrderByDescending(b => b.Info.Created)];

        var shown = _backupsFor ?? ShownInstance;
        _backupsFor = null;
        _fillingFilters = true;
        _filterInstances = [.. AllInstances];
        _backupInstanceFilter.BeginUpdate();
        _backupInstanceFilter.Items.Clear();
        _backupInstanceFilter.Items.Add(T("All instances"));
        foreach (var instance in _filterInstances) _backupInstanceFilter.Items.Add(instance.Name);
        _backupInstanceFilter.EndUpdate();
        _backupInstanceFilter.SelectedIndex = shown == null ? 0 : _filterInstances.IndexOf(shown) + 1;
        _fillingFilters = false;
        FillWorldFilter();
        ShowStrategies();
        RefreshWorldList(); // its "Last backup" column
    }

    /// <summary>The worlds to choose from are those of the chosen instance.</summary>
    private void FillWorldFilter()
    {
        var selected = _backupWorldFilter.SelectedIndex <= 0 ? null : _backupWorldFilter.SelectedItem as string;
        _fillingFilters = true;
        _backupWorldFilter.BeginUpdate();
        _backupWorldFilter.Items.Clear();
        _backupWorldFilter.Items.Add(T("All worlds"));
        foreach (var world in _backups.Where(b => ShownInstance is not { } only || b.Instance == only).Select(b => b.Info.World).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Order(StringComparer.CurrentCultureIgnoreCase))
            _backupWorldFilter.Items.Add(world);
        _backupWorldFilter.EndUpdate();
        var index = selected == null ? 0 : _backupWorldFilter.Items.IndexOf(selected);
        _backupWorldFilter.SelectedIndex = index >= 0 ? index : 0;
        _fillingFilters = false;
        FillBackupList();
    }

    private void FillBackupList()
    {
        var keepPaths = SelectedBackups.Select(b => b.Info.Path).ToHashSet(StringComparer.OrdinalIgnoreCase); // keep the selection
        var filter = _backupWorldFilter.SelectedIndex <= 0 ? null : _backupWorldFilter.SelectedItem as string; // the first is "All worlds"
        var shown = _backups.Where(b => (ShownInstance is not { } only || b.Instance == only) && (filter is null || b.Info.World.Equals(filter, StringComparison.OrdinalIgnoreCase)));

        _backupList.BeginUpdate();
        _backupList.Items.Clear();
        foreach (var saved in shown)
        {
            var backup = saved.Info;
            var note = backup.Note == WorldBackup.BeforeRestoreNote ? T("Saved automatically before a restore") : backup.UserNote ?? "";
            var item = new ListViewItem([saved.Instance.Name, backup.World, backup.Created.ToString("yyyy-MM-dd  h:mm:ss tt"), TypeText(backup),
                FormatSize(backup.Size), note])
            {
                Tag = saved,
            };
            _backupList.Items.Add(item);
            if (keepPaths.Contains(backup.Path)) item.Selected = true;
        }
        _backupList.FitColumns();
        _backupList.EndUpdate();

        _backupListEmpty.Text = _backups.Count == 0
            ? T("No backups yet. Use Backup now, or turn on automatic backups.")
            : T($"{_backupList.Items.Count} backup(s) shown. Double-click one to restore it; Ctrl+click or Shift+click to select several.");
        UpdateBackupButtons();
    }

    /// <summary>Right-click menu on the backup list: the same actions as the buttons.</summary>
    private ContextMenuStrip BuildBackupMenu()
    {
        var menu = new ContextMenuStrip();
        var restore = new ToolStripMenuItem(T("Restore World…"), null, async (_, _) => await RestoreSelectedBackupAsync())
        {
            Font = new Font(menu.Font, FontStyle.Bold),
        };
        var show = new ToolStripMenuItem(T("Show in Folder"), null, (_, _) => ShowSelectedBackup());
        var delete = new ToolStripMenuItem(T("Delete Backup…"), null, (_, _) => DeleteSelectedBackups());
        var export = new ToolStripMenuItem(T("Export Backups…"), null, async (_, _) => await ForBackupsOfAsync(_exportBackupsButton, import: false));
        var import = new ToolStripMenuItem(T("Import Backups…"), null, async (_, _) => await ForBackupsOfAsync(_importBackupsButton, import: true));
        var line = new ToolStripSeparator();
        menu.Items.AddRange([restore, show, export, import, line, delete]);
        menu.Opening += (_, e) =>
        {
            if (!_main.BackupsOn)
            {
                e.Cancel = true; // no menu while world backups are off
                return;
            }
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
            export.Enabled = _exportBackupsButton.Enabled;
            import.Enabled = _importBackupsButton.Enabled;
            // With nothing selected only importing makes sense.
            restore.Visible = show.Visible = export.Visible = line.Visible = delete.Visible = SelectedBackups.Count > 0;
        };
        return menu;
    }

    /// <summary>Every selected backup, in list order (newest first).</summary>
    private List<SavedBackup> SelectedBackups =>
        _backupList.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<SavedBackup>().ToList();

    /// <summary>The selected backup when exactly one is selected (restore and Show in Folder act on one).</summary>
    private SavedBackup? SelectedBackup => SelectedBackups is [var only] ? only : null;

    private void UpdateBackupButtons()
    {
        var selected = SelectedBackups;
        var (count, busy) = (selected.Count, selected.Any(b => RunOf(b.Instance).Busy));
        var on = _main.BackupsOn; // while world backups are off, nothing can be done with them
        _restoreBackupButton.Enabled = on && count == 1 && !busy && Directory.Exists(selected[0].Instance.Folder);
        _showBackupButton.Enabled = on && count == 1;
        _deleteBackupButton.Enabled = on && count > 0 && !busy;
        _deleteBackupButton.Text = count > 1 ? T($"Delete {count} Backups…") : T("Delete Backup…");
        _importBackupsButton.Enabled = on && !AnyBusy && AllInstances.Count > 0;
        _exportBackupsButton.Enabled = on && !AnyBusy && _backups.Count > 0;
    }

    private void ShowSelectedBackup()
    {
        if (SelectedBackup is not { Info: var backup }) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{backup.Path}\"") { UseShellExecute = true });
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => T($"{bytes / (double)(1L << 30):N2} GB"),
        >= 1L << 20 => T($"{bytes / (double)(1L << 20):N1} MB"),
        >= 1L << 10 => T($"{bytes / 1024.0:N0} KB"),
        _ => T($"{bytes} bytes"),
    };

    // ───────────────────────────── Restoring ─────────────────────────────

    private async Task RestoreSelectedBackupAsync()
    {
        if (SelectedBackup is { } saved) await ForAsync(RunOf(saved.Instance), () => RestoreBackupAsync(saved.Info));
    }

    private async Task RestoreBackupAsync(WorldBackupInfo backup)
    {
        if (_busy) return;
        if (ServerDirectory is not { } dir || WorldsDirectory is not { } worldsDir || BackupRoot is not { } root) return;
        if (!File.Exists(backup.Path))
        {
            Error(T("That backup no longer exists."));
            RefreshBackupList();
            return;
        }

        // An incremental backup needs the full backup and earlier incremental ones it is built on.
        var missing = WorldBackup.MissingArchives(backup);
        if (missing.Count > 0)
        {
            Error(T("This backup can't be restored because backups it is built on are missing:\n\n") +
                  string.Join("\n", missing.Select(m => "    " + m)) +
                  T("\n\nNothing was changed."));
            return;
        }
        var (chainBase, chainCount) = WorldBackup.ChainOf(backup);

        IReadOnlyList<string> configFiles;
        InstanceNetwork? savedNetwork = null;
        var savedPorts = new Dictionary<string, string>();
        try
        {
            configFiles = [.. WorldBackup.ConfigFilesIn(backup).Where(f => f != InstanceNetwork.FileName)];
            if (_main.BackupNetworkSettings) savedNetwork = InstanceNetwork.Parse(WorldBackup.ReadConfigFile(backup, InstanceNetwork.FileName));
            if (savedNetwork != null && WorldBackup.ReadConfigFile(backup, ServerProperties.FileName) is { } text) savedPorts = InstanceNetwork.PortsIn(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error(T($"That backup can't be read.\n\n{ex.Message}"));
            return;
        }

        // Step 1: if the backup has the server's settings files, ask whether to bring them back too.
        var (replaceConfig, replaceNetwork) = (false, false);
        if (configFiles.Count > 0 || savedNetwork != null)
        {
            var keep = new TaskDialogRadioButton(T("Keep the settings files that are in the server folder now")) { Checked = true };
            var replace = new TaskDialogRadioButton(T("Replace them with the ones saved in this backup"));
            var next = new TaskDialogButton(T("Continue…"));
            var choice = new TaskDialogPage
            {
                Heading = T("Restore the server's settings files too?"),
                Text = T($"This backup also saved the server's settings files as they were on {backup.Created:g}:\n\n") +
                       string.Join("\n", configFiles.Select(f => "    " + f)) +
                       T("\n\n" +
                                                                                  "Replacing them brings back that day's server settings, allowlist and permissions. " +
                                                                                  "Your current files are backed up first."),
                Icon = TaskDialogIcon.Information,
                RadioButtons = { keep, replace },
                Buttons = { next, TaskDialogButton.Cancel },
                DefaultButton = next,
            };
            TaskDialogVerificationCheckBox? network = null;
            if (savedNetwork != null) choice.Verification = network = new TaskDialogVerificationCheckBox(T("Also restore the network settings of the instance: ports, public IP and network interface"));
            if (Prompt.Show(this, choice) != next) return;
            replaceConfig = replace.Checked;
            replaceNetwork = network?.Checked == true;
        }

        // The ports that would come back must not be those of another instance: then the instance keeps the ones it has.
        string[] portKeys = [ServerProperties.ServerPort, InstancePorts.PortV6, ServerProperties.ServerUdpPorts];
        var keptPorts = new Dictionary<string, string>();
        if (replaceConfig || replaceNetwork)
        {
            var now = KnownProperties();
            Dictionary<string, string> coming;
            try { coming = WorldBackup.ReadConfigFile(backup, ServerProperties.FileName) is { } saved ? InstanceNetwork.PortsIn(saved) : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { coming = []; }
            var (lines, rangeOnly) = NewPortClashes(now, coming.Where(p => portKeys.Contains(p.Key)).ToDictionary());
            if (lines.Count > 0)
            {
                var listed = string.Join("\n", lines);
                var without = new TaskDialogButton(T("Restore Without Ports"));
                if (Prompt.Show(this, new TaskDialogPage
                    {
                        Text = rangeOnly
                            ? T($"The port range in this backup is already configured to be used for another instance.\n\n{listed}\n\nRestore without it? The instance keeps the ports it has now, and everything else is restored.")
                            : T($"The port(s) in this backup are already configured to be used for another instance.\n\n{listed}\n\nRestore without them? The instance keeps the ports it has now, and everything else is restored."),
                        Icon = TaskDialogIcon.Warning, Buttons = { without, TaskDialogButton.Cancel }, DefaultButton = without, AllowCancel = true,
                    }) != without) return;
                keptPorts = portKeys.Where(now.ContainsKey).ToDictionary(k => k, k => now[k].Trim());
                savedPorts = savedPorts.Where(p => !portKeys.Contains(p.Key)).ToDictionary();
            }
        }

        var isActive = string.Equals(ActiveWorldName(), backup.World, StringComparison.OrdinalIgnoreCase);
        var serverRunning = _server.IsRunning || HasExternalServer();
        var mustStop = serverRunning && (isActive || replaceConfig || replaceNetwork);
        var worldExists = Directory.Exists(Path.Combine(worldsDir, backup.World));
        var restoredLevel = replaceConfig ? LevelNameIn(backup) : null;

        // Step 2: confirm exactly what will happen before anything changes.
        var details = InstanceLine() +
            T($"World: {backup.World}\n" +
              $"Backup from: {Lang.LongDate(backup.Created)}\n" +
              $"Type: {TypeText(backup)}\n" +
              $"Size: {FormatSize(backup.Size)}\n\n") +
            (backup.UserNote is { } userNote ? T($"Note: {userNote}") + "\n\n" : "") +
            (chainBase != null
                ? T($"This incremental backup is rebuilt from the full backup {chainBase} plus {chainCount} incremental backup(s), " +
                    $"and every file is checked against its saved hash before your world is touched.\n\n")
                : "") +
            (worldExists
                ? T($"The \"{backup.World}\" folder in worlds will be replaced with this backup. Anything that happened in " +
                    $"the world after this backup was taken will be undone.\n\n" +
                    $"The world as it is now is saved first as a \"before restore\" backup, so you can go back to it.")
                : T($"\"{backup.World}\" will be recreated in the worlds folder from this backup.")) +
            (configFiles.Count == 0 ? "" :
                                replaceConfig
                    ? T($"\n\nSettings files: replaced with the ones from the backup ({string.Join(", ", configFiles)}). " +
                        $"Your current ones are backed up first.") +
                      (restoredLevel != null && !restoredLevel.Equals(ActiveWorldName(), StringComparison.OrdinalIgnoreCase)
                          ? T($" The restored server.properties makes \"{restoredLevel}\" the active world.") : "")
                    : T("\n\nSettings files: the ones in the server folder now are kept.")) +
            (replaceNetwork
                ? T("\n\nNetwork settings of the instance: replaced with the ones from the backup.") + "\n" + string.Join("\n", savedPorts.Select(p => $"    {p.Key}={p.Value}").Concat(keptPorts.Count > 0 ? ["    " + T("Ports: the ones the instance has now are kept, because another instance uses those of the backup.")] : Array.Empty<string>()).Append("    " + T("Network interface:") + " " + (savedNetwork!.AdapterName ?? T("Default interface"))))
                : "") +
            (keptPorts.Count > 0 && !replaceNetwork ? "\n\n" + T("Ports: the ones the instance has now are kept, because another instance uses those of the backup.") : "") +
            (mustStop ? T("\n\nThe server is running and has to be stopped first. You'll be asked before it is stopped.") : "");

        var restoreButton = new TaskDialogButton(T("Restore"));
        var page = new TaskDialogPage
        {
            Heading = T($"Restore \"{backup.World}\" from this backup?"),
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
            var stopButton = new TaskDialogButton(T("Stop Server and Restore"));
            var stopPage = new TaskDialogPage
            {
                Heading = T("Stop the server to restore?"),
                Text = (isActive
                           ? T($"The server is running \"{backup.World}\", so it has to stop before the world can be replaced.")
                           : T("The server's settings files are being replaced, so the server has to stop first.")) +
                       T("\n\nIt is stopped safely: the world is saved, then the server closes. Players on the server are " +
                         "disconnected.\n\nWhen the restore has finished you'll be asked whether to start it again."),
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

        SetBusy(true, "Restore world backup");
        var stopped = false;
        RestoreResult result;
        try
        {
            if (mustStop)
            {
                if (!await EnsureServerStoppedAsync(dir, T("Restoring the backup")))
                {
                    Log("Restore cancelled: the server is still running.");
                    return;
                }
                stopped = true;
            }

            Log($"Restoring \"{backup.World}\"…");
            var configBackup = PropertiesBackupDirectory("restore-settings");
            var activeBefore = ActiveWorldName();
            if (replaceConfig)
            {
                RememberWorldSettings(); // the restored server.properties may belong to another world
                if (_settings.PlayersPerWorld)
                {
                    try { KeepWorldPlayers(dir, activeBefore); }
                    catch (InvalidDataException ex) { Log($"The lists of \"{activeBefore}\" aren't noted: {ex.Message}"); } // a damaged file may be why they restore
                }
            }
            result = await Task.Run(() => WorldBackup.Restore(backup, worldsDir, root, replaceConfig, configBackup, NetworkForBackup));
            if (replaceNetwork) await RestoreNetworkAsync(savedNetwork!, replaceConfig ? [] : savedPorts, configBackup);
            if (keptPorts.Count > 0 && replaceConfig && PropertiesPath is { } restored && File.Exists(restored))
            {
                ServerProperties.Update(restored, keptPorts, configBackup); // the file of the backup came back whole: its ports go out again
                Log($"The ports of the backup are those of another instance, so this one keeps its own: {Describe(keptPorts, ", ")}.");
            }
            if (replaceConfig)
            {
                RememberWorldSettings();
                // The lists came back with it; who is waited for is in BDS Manager's own settings.
                if (_settings.PlayersPerWorld && ActiveWorldName() is { } loadedNow && !loadedNow.Equals(activeBefore, StringComparison.OrdinalIgnoreCase))
                    UseWaitingPermissions(dir, WorldPlayers.Find(_settings.WorldPlayers, Path.Combine(worldsDir, loadedNow))?.Waiting ?? []);
            }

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
            RefreshBackupList();
            // The server was stopped for nothing: offer it back, since the world is as it was.
            if (stopped)
            {
                if (Ask(T($"The restore did not complete. The world folder was left as it was.\n\n" +
                          $"{ex.Message}" +
                          $"\n\nStart the server again now?"), MessageBoxIcon.Warning) == DialogResult.Yes)
                    StartServer();
            }
            else
            {
                Error(T($"The restore did not complete. The world folder was left as it was.\n\n" + $"{ex.Message}"));
            }
            return;
        }
        finally
        {
            if (_busy)
            {
                SetBusy(false);
                RefreshAll(); // the settings files may have changed: ports, allowlist, active world
                RefreshBackupList();
            }
        }

        // Step 4: done. Offer to start the server when it runs the restored world (or its restored settings).
        var activeNow = string.Equals(ActiveWorldName(), backup.World, StringComparison.OrdinalIgnoreCase);
        var restoredText = T($"\"{backup.World}\" has been restored") +
                           (result.ConfigFilesRestored.Count > 0 ? T(", with its settings files") : "") +
                           "." + (replaceNetwork ? " " + T("The network settings of the instance were restored too.") : "");
        var canStart = !_server.IsRunning && !HasExternalServer() && File.Exists(Path.Combine(dir, ServerInstaller.ServerExe));
        if (canStart && (stopped || activeNow || replaceNetwork || result.ConfigFilesRestored.Count > 0))
        {
            if (Ask(restoredText + (stopped ? T("\n\nStart the server again now?") : T("\n\nStart the server now?"))) == DialogResult.Yes)
                StartServer();
        }
        else
        {
            Info(restoredText +
                 (activeNow ? "" : T("\n\nIt isn't the active world. To play it, select it on the Worlds page and click Load World.")));
        }
    }

    /// <param name="ports">What to put into server.properties; nothing if the whole file came back already.</param>
    private async Task RestoreNetworkAsync(InstanceNetwork network, Dictionary<string, string> ports, string backupDirectory)
    {
        if (ports.Count > 0 && PropertiesPath is { } path && File.Exists(path)) ServerProperties.Update(path, ports, backupDirectory);
        await ReadAdaptersNowAsync();
        if (!network.ApplyTo(_settings, _adapters)) LogNetwork($"The network interface of the backup ({network.AdapterName}) isn't in this PC, so \"{HereName}\" keeps the one it has.");
        SaveSettings();
        if (Here.Net is { } net)
        {
            (net.Ipv4Radio.Checked, net.Ipv6Radio.Checked, net.AutoPublicIpBox.Checked) = (!_settings.PublicIpV6, _settings.PublicIpV6, _settings.AutoUpdatePublicIp);
            ShowAdapterHere();
        }
        LogNetwork($"The network settings of \"{HereName}\" were restored. The firewall rules are checked when the server starts.");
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
    private async void DeleteSelectedBackups()
    {
        var chosen = SelectedBackups;
        if (_deletingBackups || chosen.Count == 0 || chosen.Any(b => RunOf(b.Instance).Busy)) return;
        var several = AllInstances.Count > 1;
        // The ones deleted along with them are in the same folders, so each is of the same instance.
        var instances = chosen.GroupBy(b => Path.GetDirectoryName(b.Info.Path)!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Instance.Name, StringComparer.OrdinalIgnoreCase);
        string From(WorldBackupInfo b) => several && instances.TryGetValue(Path.GetDirectoryName(b.Path)!, out var name) ? $"{name}: " : "";
        var selected = chosen.Select(b => b.Info).ToList();

        DeletionPlan plan;
        try { plan = WorldBackup.PlanDeletion(selected); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"The backups couldn't be read, so nothing was deleted.\n\n{ex.Message}"));
            return;
        }
        var all = plan.All;

        string Line(WorldBackupInfo b) => $"    {From(b)}{b.World}, {b.Created:g}, {TypeText(b)}, {FormatSize(b.Size)}";
        string List(IReadOnlyList<WorldBackupInfo> items, int max = 8) =>
            string.Join("\n", items.Take(max).Select(Line)) + (items.Count > max ? T($"\n    …and {items.Count - max} more") : "");

        // Many backups: no list of every one and of every chain, which is long to read and slow to show.
        const int named = 5;
        var everything = all.Count > 1 && selected.Count == _backupList.Items.Count; // every backup in the list
        var text = new System.Text.StringBuilder();
        if (everything)
        {
            // Only the warning: nothing is named.
        }
        else if (all.Count > named)
        {
            // The full backups first, then the newest incremental ones.
            var first = all.OrderBy(b => b.Type == BackupType.Full ? 0 : 1).ThenByDescending(b => b.Created).Take(named).ToList();
            text.Append(T($"These {all.Count} backups are deleted:") + "\n" + string.Join("\n", first.Select(Line)) + "\n    " + T("…and others") + "\n\n");
            if (plan.AlsoDeleted.Count > 0 || plan.FullChains.Count > 0)
                text.Append(T("Incremental backups can't be restored without the backups they are built on, so the ones built on these are deleted too.") + "\n\n");
        }
        else if (selected.Count == 1)
        {
            var only = selected[0];
            if (several) text.Append(T($"Instance: {chosen[0].Instance.Name}") + "\n");
            text.Append(T($"World: {only.World}\nBackup from: {Lang.LongDate(only.Created)}\n" +
                          $"Type: {TypeText(only)}\nSize: {FormatSize(only.Size)}\n\n"));
        }
        else
        {
            text.Append(T($"Selected ({selected.Count}):\n{List(selected)}\n\n"));
        }

        // Deleting a full backup purges its incremental backups: say so plainly, for each one.
        var detailed = !everything && all.Count <= named;
        foreach (var (full, incrementals) in detailed ? plan.FullChains : [])
        {
            text.Append(T($"The full backup from {full.Created:g} (\"{full.World}\") is the locked master of its backup chain. " +
                          $"Its {incrementals.Count} incremental backup(s) are rebuilt from it and can't be restored without it, " +
                          $"so they will also be deleted:\n{List(incrementals)}\n\n"));
        }
        var otherDependents = plan.AlsoDeleted
            .Where(d => !plan.FullChains.Any(c => c.Incrementals.Any(i => i.Path.Equals(d.Path, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        if (detailed && otherDependents.Count > 0)
            text.Append(T($"Later incremental backups built on the selected ones can't be restored without them, so they will also be deleted:\n" +
                          $"{List(otherDependents)}\n\n"));

        text.Append(all.Count == 1
            ? T("The world itself isn't touched.")
            : T($"All {all.Count} backups ({FormatSize(all.Sum(b => b.Size))}) are deleted. The worlds themselves aren't touched."));
        // Where there is a Recycle Bin, a tick chooses to pass it by; it is set each time.
        var hasBin = all.All(b => HasRecycleBin(b.Path));
        if (!hasBin) text.Append(" " + (all.Count == 1 ? T("It is deleted for good: this drive has no Recycle Bin.") : T("They are deleted for good: this drive has no Recycle Bin.")));
        var forGood = hasBin ? new TaskDialogVerificationCheckBox(T("Delete for good, without the Recycle Bin")) { Checked = true } : null;

        var delete = new TaskDialogButton(all.Count == 1 ? T("Delete Backup") : T($"Delete {all.Count} Backups"));
        var page = new TaskDialogPage
        {
            Heading = everything ? T($"Delete all {all.Count} backups in the list?") : plan.FullChains.Count > 0
                ? (selected.Count == 1
                    ? T($"Delete this full backup and its {plan.FullChains[0].Incrementals.Count} incremental backup(s)?")
                    : T($"Delete {all.Count} backups, including the incremental backups of the full backups?"))
                : all.Count == 1 ? T("Delete this backup?") : T($"Delete {all.Count} backups?"),
            Text = text.ToString(),
            Icon = TaskDialogIcon.Warning,
            Buttons = { delete, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            Verification = forGood,
        };
        if (Prompt.Show(this, page) != delete) return;
        var bin = forGood is { Checked: false };

        // Not on the window's own thread, so the window stays alive while many or big backups go. Their instances are busy
        // meanwhile, so that no backup is made of a world whose backups are being deleted.
        var runs = chosen.Select(b => RunOf(b.Instance)).Distinct().ToList();
        _deletingBackups = true;
        foreach (var run in runs) For(run, () => SetBusy(true, "Delete world backups"));
        var done = new List<WorldBackupInfo>();
        Exception? failed = null;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                // Incremental backups go first and full backups last, so stopping part-way never strands an incremental backup.
                foreach (var item in all)
                {
                    WorldBackup.Unlock(item.Path); // a full backup is read-only (the locked master)
                    RecycleBin.Delete(item.Path, isFolder: false, forGood: !bin);
                    done.Add(item);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { failed = ex; }
            finally { finished.SetResult(); }
        }) { IsBackground = true, Name = "Delete backups" };
        worker.SetApartmentState(ApartmentState.STA); // the Recycle Bin is the shell's
        worker.Start();

        // Quick work shows nothing. Longer work shows the dots, with a way to carry on meanwhile.
        StoppingWindow? window = null;
        void CloseWindow()
        {
            if (window is not { } open) return;
            window = null;
            open.Done();
            open.Dispose();
        }
        try
        {
            if (await Task.WhenAny(finished.Task, Task.Delay(300)) != finished.Task && Visible && WindowState != FormWindowState.Minimized && !IsDisposed)
            {
                window = new StoppingWindow(this, _appIcon, T("Deleting Backups"),
                    all.Count == 1 ? T("Deleting the backup.") : T($"Deleting {all.Count} backups."),
                    T("The list of backups is updated when this is done."), T("Run in Background"));
                window.ButtonPressed += CloseWindow;
                window.Open();
            }
            await finished.Task;
        }
        finally
        {
            CloseWindow();
            _deletingBackups = false;
            if (!IsDisposed)
            {
                foreach (var item in done)
                    Log($"Deleted the {TypeText(item).ToLowerInvariant()} backup of \"{item.World}\" from {item.Created:g} " +
                        $"({(bin ? "moved to the Recycle Bin" : "for good")}): {item.Path}");
                foreach (var run in runs) For(run, () => SetBusy(false));
                if (failed != null)
                    Error((done.Count == 0 ? T("The backup could not be deleted.") : T($"{done.Count} of {all.Count} backups were deleted, then deleting stopped.")) +
                          $"\n\n{failed.Message}");
                RefreshBackupList();
            }
        }
    }

    private bool _deletingBackups;
}