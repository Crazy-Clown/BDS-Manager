using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BdsManager;

public sealed partial class MainForm : Form
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PublicIpCheckInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan AutoCheckTimerTick = TimeSpan.FromMinutes(1); // checks whether the chosen time has passed, so sleep doesn't delay it long
    private static readonly TimeSpan AutoCheckRetryDelay = TimeSpan.FromHours(1);  // after a check that failed (or sooner, if checks are more frequent)
    private static readonly TimeSpan SameUpdateOfferDelay = TimeSpan.FromHours(24); // frequent checks don't keep asking about the same version
    private const int MaxLogChars = 200_000;

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ServerController _server = new();
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _checkTimer = new();
    private readonly CheckBox _autoUpdateBox = new()
    {
        Text = "Check for updates automatically when BDS Manager starts, and every",
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 3, 3, 3),
    };
    private readonly NumericUpDown _checkEveryValue = DurationValueBox("Time between update checks");
    private readonly ComboBox _checkEveryUnit = DurationUnitBox("Unit for the time between update checks");
    private readonly Icon _appIcon = LoadAppIcon();
    private readonly Icon _trayIcon = LoadAppIcon(SystemInformation.SmallIconSize); // crisp at the tray's size

    private ServerRelease? _latest;
    private PendingInstall? _pending; // downloaded but not installed yet
    private bool _installStarted;
    private bool _busy;
    private bool _exiting;
    private bool _allowShow;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 3, 8) };
    private TabPage? _consoleTab;
    private TabPage? _worldsTab;
    private bool _trayHintShown;

    // Controls
    private readonly TextBox _folderBox = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly Label _installedValue = ValueLabel();
    private readonly Label _latestValue = ValueLabel();
    private readonly Label _serverValue = ValueLabel();
    private readonly Button _browseButton = new() { Text = "Browse…", AutoSize = true };
    private readonly Button _openFolderButton = new() { Text = "Open Dir", AutoSize = true };
    private readonly CheckBox _darkModeBox = new() { Text = "Dark mode", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 3, 3) };
    private readonly Button _startButton = new() { Text = "Start Server", AutoSize = true };
    private readonly Button _stopButton = new() { Text = "Stop Server", AutoSize = true };
    private readonly Button _stopAndQuitButton = new() { Text = "Stop Server and Quit", AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
    private readonly Button _installPendingButton = new() { AutoSize = true, Visible = false, Margin = new Padding(10, 0, 3, 0) };
    private readonly Label _worldValue = ValueLabel();
    private readonly Button _newWorldButton = new() { Text = "New World…", AutoSize = true, Margin = new Padding(10, 0, 3, 0) };
    private readonly Button _updateButton = new()
    {
        Text = "Check for Updates",
        AutoSize = true,
        Padding = new Padding(12, 6, 12, 6),
        Font = new Font(SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont, FontStyle.Bold),
    };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 22 };
    private readonly Label _progressLabel = new() { AutoSize = true, Text = "Idle", Anchor = AnchorStyles.Left };
    private readonly Dictionary<string, CheckBox> _overwriteBoxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBox _logBox = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font(FontFamily.GenericMonospace, 9f),
        BackColor = SystemColors.Window,
    };
    private readonly TextBox _commandBox = new() { Dock = DockStyle.Fill, PlaceholderText = "Server command, e.g. list or say Hello" };
    private readonly Button _sendButton = new() { Text = "Send", AutoSize = true };
    private readonly CheckBox _darkConsoleBox = new() { Text = "Dark console", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 5, 3, 3) };
    private readonly Button _openLogsButton = new() { Text = "Open Logs", AutoSize = true, Margin = new Padding(8, 3, 3, 3) };

    // Tray menu items whose state changes
    private readonly ToolStripMenuItem _trayUpdate = new("Check for Updates");
    private readonly ToolStripMenuItem _trayInstallPending = new() { Visible = false };
    private readonly ToolStripMenuItem _trayStart = new("Start Server");
    private readonly ToolStripMenuItem _trayStop = new("Stop Server");

    /// <param name="updated">True the first time a new version of BDS Manager starts.</param>
    /// <param name="startServer">Start the server straight away: it was stopped to update BDS Manager.</param>
    public MainForm(bool startMinimized, bool updated = false, bool startServer = false)
    {
        // Start in the tray only when there is a server to look after; otherwise show the window so it can be set up.
        _allowShow = !startMinimized || ServerNeedsSetup;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F); // sizes below are at 100% scaling; scale for the monitor's DPI
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "BDS Manager";
        Icon = _appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(780, 840);
        MinimumSize = new Size(720, 640);
        Font = SystemFonts.MessageBoxFont ?? Font;

        BuildLayout();
        Theme.FixAll(this);
        ResumeLayout(performLayout: true);
        _tray = BuildTray();
        WireEvents();
        SetUpAutoInstall();

        if (string.IsNullOrWhiteSpace(_settings.InstalledVersion) && !string.IsNullOrWhiteSpace(_settings.ServerDirectory))
            _settings.InstalledVersion = DetectInstalledVersion(_settings.ServerDirectory);
        FindPendingDownload();

        RefreshAll();
        ApplyBackupSchedule();
        Log($"BDS Manager {Application.ProductVersion.Split('+')[0]} started.");
        if (updated) Log("BDS Manager was updated.");
        if (_pending != null)
            Log($"Version {_pending.Release.VersionText} is downloaded but not installed. Use \"Install downloaded {_pending.Release.VersionText}\" when ready.");
        if (AppSettings.DataFolderNote is { } dataNote) Log(dataNote);
        Log($"Settings and downloads are kept in {AppSettings.AppDataDirectory}");
        Log($"This log is also saved to {_activityLog.TodayPath} (one file per day, kept for {ActivityLog.DaysToKeep} days).");

        // With automatic checks on: check shortly after start-up, then every so often (as chosen) while BDS Manager runs.
        var startupCheck = new System.Windows.Forms.Timer { Interval = 1500 };
        startupCheck.Tick += async (_, _) =>
        {
            startupCheck.Stop();
            startupCheck.Dispose();
            _ = AutoCheckAppUpdateAsync(); // in the background: it never opens a window
            if (startServer) StartServer(interactive: false);
            // No server yet (first launch, or the folder was deleted while BDS Manager was closed): offer to set one up.
            if (ServerNeedsSetup)
            {
                await OfferSetupAtStartupAsync();
                if (ServerNeedsSetup) return; // not set up: nothing to update yet
            }
            // Public IP first: it is quick and silent, while the update check may open a prompt.
            if (_settings.AutoUpdatePublicIp) await AutoUpdatePublicIpAsync(force: true);
            if (_settings.CheckForUpdatesOnStartup) await CheckForUpdatesAsync(userInitiated: false, atStartup: true);
        };
        startupCheck.Start();
        PreloadAbout();
        _checkTimer.Interval = (int)AutoCheckTimerTick.TotalMilliseconds;
        _checkTimer.Tick += async (_, _) =>
        {
            _ = AutoCheckAppUpdateAsync();
            if (DateTime.Now >= _nextPublicIpTick)
            {
                _nextPublicIpTick = DateTime.Now.AddHours(1); // hourly, so a failed lookup isn't repeated every minute
                await AutoUpdatePublicIpAsync(force: false);
            }
            await AutoCheckIfDueAsync();
        };
        _checkTimer.Start();
    }

    // ───────────────────────────── Layout ─────────────────────────────

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // groups take the window's width, never more
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // server folder
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // tabs (the activity log and console is a tab of its own)
        Controls.Add(root);

        // Server folder
        var folderGrid = Grid(3);
        folderGrid.Dock = DockStyle.Top;
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _folderBox.Margin = new Padding(3, 5, 3, 3);
        folderGrid.Controls.Add(_folderBox, 0, 0);
        folderGrid.Controls.Add(_browseButton, 1, 0);
        folderGrid.Controls.Add(_openFolderButton, 2, 0);
        var exeStatus = BuildExeStatusLine();
        folderGrid.Controls.Add(exeStatus, 0, 1);
        folderGrid.SetColumnSpan(exeStatus, 2);
        _darkModeBox.Checked = _settings.DarkMode;
        folderGrid.Controls.Add(_darkModeBox, 2, 1); // under Open Dir
        root.Controls.Add(Group("Server folder", folderGrid));

        // Status
        // Two columns of facts: versions, server and world on the left; players, uptime and the Start/Stop buttons
        // just after them (not pushed to the far right: the last column takes the spare width).
        var statusGrid = Grid(4);
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusGrid.Controls.Add(NameLabel("Installed version:"), 0, 0);
        statusGrid.Controls.Add(_installedValue, 1, 0);
        statusGrid.Controls.Add(NameLabel("Latest on minecraft.net:"), 0, 1);
        var latestRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = Padding.Empty,
        };
        _latestValue.Anchor = AnchorStyles.Left;
        latestRow.Controls.AddRange([_latestValue, _installPendingButton]);
        statusGrid.Controls.Add(latestRow, 1, 1);
        var playersLabel = NameLabel("Players:");
        playersLabel.Margin = new Padding(40, 4, 12, 4); // a gap after the left-hand values
        statusGrid.Controls.Add(playersLabel, 2, 0);
        _runPlayersValue.MaximumSize = new Size(300, 0); // a long list of names wraps within the column
        statusGrid.Controls.Add(_runPlayersValue, 3, 0);
        var uptimeLabel = NameLabel("Uptime:");
        uptimeLabel.Margin = playersLabel.Margin;
        statusGrid.Controls.Add(uptimeLabel, 2, 1);
        statusGrid.Controls.Add(_runUptimeValue, 3, 1);
        statusGrid.Controls.Add(NameLabel("Server:"), 0, 2);
        statusGrid.Controls.Add(_serverValue, 1, 2);
        statusGrid.SetColumnSpan(_serverValue, 3);
        statusGrid.Controls.Add(NameLabel("World:"), 0, 3);
        statusGrid.Controls.Add(_runWorldValue, 1, 3);
        statusGrid.SetColumnSpan(_runWorldValue, 3);
        // Start and Stop on their own row, underneath World.
        var statusButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 0),
        };
        statusButtons.Controls.AddRange([_startButton, _stopButton]);
        statusGrid.Controls.Add(statusButtons, 0, 4);
        statusGrid.SetColumnSpan(statusButtons, 3);
        _stopAndQuitButton.Margin = new Padding(3, 7, 3, 3); // level with Start and Stop
        statusGrid.Controls.Add(_stopAndQuitButton, 3, 4); // bottom right of the Status box

        var statusGroup = Group("Status", statusGrid);

        // Update: Check for Updates with the download/install progress beside it, then the automatic update settings.
        // The bar and the status text ("Idle", "Downloading… 42%") share the space beside the button half and half.
        var updateGrid = Grid(3);
        updateGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updateGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        updateGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        updateGrid.Controls.Add(_updateButton, 0, 0);
        _progress.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _progress.Margin = new Padding(10, 3, 3, 3);
        updateGrid.Controls.Add(_progress, 1, 0);
        _progressLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right; // a long message wraps inside its half
        _progressLabel.Margin = new Padding(10, 3, 3, 3);
        updateGrid.Controls.Add(_progressLabel, 2, 0);
        _autoUpdateBox.Checked = _settings.CheckForUpdatesOnStartup;
        var checkRow = Row(_autoUpdateBox, _checkEveryValue, _checkEveryUnit);
        checkRow.Margin = new Padding(0, 5, 0, 0);
        updateGrid.Controls.Add(checkRow, 0, 1);
        updateGrid.SetColumnSpan(checkRow, 3);
        var installRow = Row(_autoInstallBox, _quietTimeValue, _quietTimeUnit);
        updateGrid.Controls.Add(installRow, 0, 2);
        updateGrid.SetColumnSpan(installRow, 3);
        var updateGroup = Group("Bedrock Server Updater", updateGrid);

        // Files to overwrite
        var filesGrid = Grid(1);
        var note = new Label
        {
            AutoSize = true,
            Text = "Ticked files are replaced with the new version's defaults; unticked files keep your changes.\n" +
                   "When unticked, server.properties keeps your settings and gains the new version's, and\n" +
                   "packetlimitconfig.json and profanity_filter.wlist are updated only if you never changed them.\n" +
                   "World folders are never overwritten. Automatic installs treat every file as unticked.",
            Margin = new Padding(3, 3, 3, 6),
        };
        filesGrid.Controls.Add(note, 0, 0);
        const int boxColumns = 3;
        var boxes = Grid(boxColumns);
        for (var c = 0; c < boxColumns; c++) boxes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / boxColumns));
        for (var i = 0; i < ProtectedFiles.All.Count; i++)
        {
            var name = ProtectedFiles.All[i];
            var box = new CheckBox { Text = name, AutoSize = true, Checked = false };
            _overwriteBoxes[name] = box;
            boxes.Controls.Add(box, i % boxColumns, i / boxColumns);
        }
        filesGrid.Controls.Add(boxes, 0, 1);
        var overwriteGroup = Group("Overwrite during update", filesGrid);

        var tabs = _tabs;
        tabs.TabPages.Add(TabWith("Server", statusGroup, updateGroup, overwriteGroup));
        tabs.TabPages.Add(_consoleTab = new TabPage("Console") { Padding = new Padding(6), UseVisualStyleBackColor = true });
        tabs.TabPages.Add(_worldsTab = BuildWorldsTab());
        tabs.TabPages.Add(TabWith("Permissions", BuildPermissionsGroups()));
        tabs.TabPages.Add(BuildAddonsTab());
        tabs.TabPages.Add(TabWith("Public Access", BuildInternetGroup(), BuildRouterGroup()));
        tabs.TabPages.Add(BuildBackupsTab());
        tabs.TabPages.Add(_aboutTab = BuildAboutTab());
        root.Controls.Add(tabs);

        // Log and console
        var logGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        logGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logGrid.Controls.Add(_logBox, 0, 0);
        logGrid.SetColumnSpan(_logBox, 4);
        _commandBox.Margin = new Padding(3, 5, 3, 3);
        logGrid.Controls.Add(_commandBox, 0, 1);
        logGrid.Controls.Add(_sendButton, 1, 1);
        logGrid.Controls.Add(_darkConsoleBox, 2, 1);
        logGrid.Controls.Add(_openLogsButton, 3, 1);
        _openLogsButton.Click += (_, _) => OpenLogsFolder();
        _darkConsoleBox.Checked = _settings.DarkConsole;
        ApplyConsoleColours();
        _darkConsoleBox.CheckedChanged += (_, _) =>
        {
            _settings.DarkConsole = _darkConsoleBox.Checked;
            SaveSettings();
            ApplyConsoleColours();
        };
        var logGroup = new ThemedGroupBox { Text = "Activity and server console", Dock = DockStyle.Fill, Padding = new Padding(8) };
        logGroup.Controls.Add(logGrid);
        _consoleTab.Controls.Add(logGroup);
        tabs.SelectedIndexChanged += (_, _) =>
        {
            if (tabs.SelectedTab != _consoleTab) return;
            // Lines added while the tab was hidden don't scroll it, so show the newest ones on arrival.
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
            if (_commandBox.Enabled) _commandBox.Focus();
        };

        _folderBox.TabStop = false;
        ActiveControl = _updateButton;
    }

    /// <summary>White text on black (the default), or black on white, as chosen with the Dark console box.</summary>
    private void ApplyConsoleColours()
    {
        // A read-only TextBox only uses ForeColor when BackColor is set explicitly, which it always is here.
        _logBox.BackColor = _settings.DarkConsole ? Color.Black : Color.White;
        _logBox.ForeColor = _settings.DarkConsole ? Color.White : Color.Black;
    }

    /// <summary>Switches every open window between light and dark straight away, and remembers the choice.</summary>
    private void ApplyDarkMode()
    {
        if (_settings.DarkMode == _darkModeBox.Checked) return;
        _settings.DarkMode = _darkModeBox.Checked;
        SaveSettings();
        Theme.Switch(_settings.DarkMode);
        _darkModeBox.Focus();
        _logBox.SelectionStart = _logBox.TextLength; // back to the newest lines
        _logBox.ScrollToCaret();
    }

    private NotifyIcon BuildTray()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open BDS Manager", null, (_, _) => ShowMainWindow()) { Font = new Font(menu.Font, FontStyle.Bold) };
        menu.Items.Add(open);
        _trayUpdate.Click += async (_, _) => { ShowMainWindow(); await CheckForUpdatesAsync(userInitiated: true); };
        menu.Items.Add(_trayUpdate);
        _trayInstallPending.Click += async (_, _) => await InstallPendingAsync();
        menu.Items.Add(_trayInstallPending);
        menu.Items.Add(new ToolStripSeparator());
        _trayStart.Click += (_, _) => StartServer();
        _trayStop.Click += async (_, _) => await StopServerAsync();
        menu.Items.Add(_trayStart);
        menu.Items.Add(_trayStop);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync()));

        var tray = new NotifyIcon { Icon = _trayIcon, Text = "BDS Manager", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => ShowMainWindow();
        tray.BalloonTipClicked += async (_, _) =>
        {
            ShowMainWindow();
            if (_firewallRepairWaiting) await OfferFirewallRepairAsync();
            else if (_updateOfferWaiting) await OfferUpdateAsync();
        };
        return tray;
    }

    private void WireEvents()
    {
        _browseButton.Click += async (_, _) => await BrowseForFolderAsync();
        _openFolderButton.Click += (_, _) => OpenServerFolder();
        _darkModeBox.CheckedChanged += (_, _) => BeginInvoke(ApplyDarkMode); // after the click: the box itself is renewed
        _autoUpdateBox.CheckedChanged += async (_, _) => await SetAutoUpdateAsync(_autoUpdateBox.Checked);
        _startButton.Click += (_, _) => StartServer();
        _stopButton.Click += async (_, _) => await StopServerAsync();
        _stopAndQuitButton.Click += async (_, _) => await StopServerAndQuitAsync();
        _updateButton.Click += async (_, _) => await CheckForUpdatesAsync(userInitiated: true);
        _installPendingButton.Click += async (_, _) => await InstallPendingAsync();
        _sendButton.Click += (_, _) => SendConsoleCommand();
        _commandBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SendConsoleCommand();
        };

        _server.OutputReceived += line => RunOnUi(() => OnServerOutput(line));
        _server.Exited += code => RunOnUi(() =>
        {
            Log($"Server stopped (exit code {code}).");
            _players.ServerStopped(DateTime.Now);
            _playersPanel?.Reload();
            _loadedWorld = null;
            RefreshServerState();
            RefreshWorld();
        });

        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
        Activated += (_, _) => RefreshVersions(); // picks up a bedrock_server.exe replaced while the window was in the background
    }

    // ───────────────────────────── Window / tray behaviour ─────────────────────────────

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    private void ShowMainWindow()
    {
        _allowShow = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void HideToTray()
    {
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray.ShowBalloonTip(3000, "BDS Manager is still running",
            "It stays in the notification area. Right-click the icon for options, or choose Exit to close it.", ToolTipIcon.Info);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        if (_server.IsRunning)
        {
            // Windows is shutting down (or exit was forced): give the server a chance to save.
            if (!_server.StopAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult()) _server.Kill();
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _tray.Visible = false;
        _tray.Dispose();
        _checkTimer.Dispose();
        _exeStatusTimer.Dispose();
        _exePlayersTip.Dispose();
        _backupTimer.Dispose();
        _server.Dispose();
        _warningsForm?.Dispose();
        _activityLog.Dispose();
        base.OnFormClosed(e);
    }

    private async Task ExitAsync()
    {
        if (_busy)
        {
            ShowMainWindow();
            Info("Please wait for the current download or install to finish before exiting.");
            return;
        }

        if (_server.IsRunning)
        {
            ShowMainWindow();
            if (Ask("The server is running under BDS Manager. Stop it safely and exit?\n\n" +
                    "Choose No to keep BDS Manager (and the server) running.") != DialogResult.Yes)
                return;
            if (!await StopServerAsync("Exiting BDS Manager")) return;
        }

        _exiting = true;
        Close();
    }

    /// <summary>
    /// The Status box's Stop Server and Quit button: stops the server safely (warning first if players are online) and
    /// closes BDS Manager, instead of hiding it in the tray. Always asks first, listing any players who'd be disconnected.
    /// </summary>
    private async Task StopServerAndQuitAsync()
    {
        if (_busy)
        {
            Info("Please wait for the current download or install to finish before quitting.");
            return;
        }
        if (ConfirmStopAndQuit() is not { } warned)
        {
            Log("Stop Server and Quit cancelled.");
            return;
        }
        if (warned.Count > 0) Log($"Stop Server and Quit: disconnecting {warned.Count} player(s) online ({string.Join(", ", warned)}).");
        // The players listed were accepted already; anyone who joined while the question was open is asked about.
        if (_server.IsRunning && !await StopServerAsync("Stopping the server and quitting BDS Manager", warned)) return;

        Log("Quitting BDS Manager.");
        _exiting = true;
        Close();
    }

    // ───────────────────────────── Server folder ─────────────────────────────

    private async Task BrowseForFolderAsync()
    {
        if (_busy) return;
        if (_server.IsRunning)
        {
            Info("Stop the server before choosing a different folder.");
            return;
        }

        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the folder that contains (or will contain) bedrock_server.exe",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = _settings.ServerDirectory ?? "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var folder = dialog.SelectedPath;
        var setUp = false;
        if (!File.Exists(Path.Combine(folder, ServerInstaller.ServerExe)))
        {
            switch (AskToSetUp(folder, heading: "Bedrock Dedicated Server isn't installed in this folder",
                        intro: $"There is no {ServerInstaller.ServerExe} in:\n{folder}",
                        other: "Use Folder Without Installing"))
            {
                case SetupChoice.SetUp: setUp = true; break;
                case SetupChoice.Other: break;
                default: return;
            }
        }
        UseServerFolder(folder);
        if (setUp) await SetUpServerAsync();
    }

    /// <summary>Makes <paramref name="folder"/> the server folder and refreshes everything shown.</summary>
    private void UseServerFolder(string folder)
    {
        _settings.ServerDirectory = folder;
        _settings.InstalledVersion = DetectInstalledVersion(folder);
        _pending = null;
        FindPendingDownload();
        SaveSettings();
        Log($"Server folder set to {folder}");
        RefreshAll();
    }

    private void OpenServerFolder()
    {
        if (ServerDirectory is { } dir && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private string? ServerDirectory => string.IsNullOrWhiteSpace(_settings.ServerDirectory) ? null : _settings.ServerDirectory;

    /// <summary>
    /// The installed version is read from bedrock_server.exe's file properties, so it's right whether or not the
    /// server is running, and follows the exe if it's replaced outside BDS Manager.
    /// </summary>
    private void SyncInstalledVersionFromExe()
    {
        if (ServerDirectory is not { } dir) return;
        string? fromExe;
        if (!File.Exists(Path.Combine(dir, ServerInstaller.ServerExe))) fromExe = null;
        else if ((fromExe = DetectInstalledVersion(dir)) == null) return; // no version in the exe: keep what the server reported
        if (fromExe == _settings.InstalledVersion) return;
        _settings.InstalledVersion = fromExe;
        SaveSettings();
    }

    private static string? DetectInstalledVersion(string folder)
    {
        var exe = Path.Combine(folder, ServerInstaller.ServerExe);
        if (!File.Exists(exe)) return null;
        FileVersionInfo info;
        try { info = FileVersionInfo.GetVersionInfo(exe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        foreach (var candidate in new[] { info.ProductVersion, info.FileVersion })
        {
            var m = VersionPattern().Match(candidate ?? "");
            if (m.Success && Version.TryParse(m.Value, out var v) && v.Major >= 1 && v.Minor > 0) return m.Value;
        }
        return null; // learned from the server's start-up output instead
    }

    [GeneratedRegex(@"\d+\.\d+\.\d+(?:\.\d+)?")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"\bVersion:?\s+(?<v>\d+\.\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex ServerVersionLine();

    // ───────────────────────────── Update check / download / install ─────────────────────────────

    private async Task CheckForUpdatesAsync(bool userInitiated, bool atStartup = false)
    {
        if (_busy && userInitiated) return;
        var reinstall = false;
        try
        {
            if (userInitiated) SetStatus("Checking minecraft.net for the latest version…", marquee: true);
            _latest = await UpdateChecker.GetLatestAsync(Http);
            _settings.LastUpdateCheck = DateTime.Now;
            SaveSettings();
            RefreshVersions();
            if (IsUpdateAvailable())
            {
                Log($"Update available: {_settings.InstalledVersion} → {_latest.VersionText}");
                if (!userInitiated && AutoInstallOn)
                {
                    QueueAutoInstall(_latest); // installs by itself once no players have been online for the chosen time
                    await TryAutoInstallAsync();
                }
                else if (!atStartup && !userInitiated && _lastOffer is { } offer &&
                         offer.Version == _latest.Version && DateTime.Now - offer.At < SameUpdateOfferDelay)
                    return; // a frequent automatic check found the version already asked about today
                else if (atStartup || userInitiated || _settings.CheckForUpdatesOnStartup)
                    await OfferUpdateAsync(); // asks now, or via a notification if BDS Manager is in the tray
                else if (!Visible)
                    _tray.ShowBalloonTip(5000, "Bedrock server update available",
                        $"Version {_latest.VersionText} is available (installed: {_settings.InstalledVersion}). Click to open BDS Manager.",
                        ToolTipIcon.Info);
            }
            else if (userInitiated)
            {
                Log($"Latest version on minecraft.net: {_latest.VersionText}");
                SetStatus("Idle");
                reinstall = OfferReinstall(_latest);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            Log($"Update check failed: {ex.Message}");
            if (userInitiated) Error("Could not check for updates.\n\n" + ex.Message);
        }
        finally
        {
            if (userInitiated && !_busy) SetStatus("Idle");
        }
        if (reinstall) await DownloadAndInstallAsync(confirmed: true);
    }

    /// <summary>
    /// After Check for Updates finds no newer version: says so, and offers to download and install the latest
    /// version anyway (to repair a server, or when BDS Manager doesn't know the installed version yet).
    /// </summary>
    private bool OfferReinstall(ServerRelease latest)
    {
        var unknown = string.IsNullOrEmpty(_settings.InstalledVersion);
        var install = new TaskDialogButton(unknown ? "Download and Install" : "Reinstall Anyway");
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = unknown ? $"The latest server on minecraft.net is version {latest.VersionText}"
                : _server.IsRunning || HasExternalServer() ? $"The server is already running the latest version, {_settings.InstalledVersion}"
                : $"Your server is already on the latest version, {_settings.InstalledVersion}",
            Text = unknown
                ? "BDS Manager doesn't know which version your server has yet; it finds out the next time the server starts. " +
                  "You can also download and install the latest version now."
                : "No update is needed. To repair the server's files, you can download and install this version again. " +
                  "Your worlds are never touched, and you choose which settings files to keep before anything is installed.",
            Icon = TaskDialogIcon.Information,
            Buttons = { install, TaskDialogButton.Close },
            DefaultButton = TaskDialogButton.Close,
        };
        return Prompt.Show(this, page) == install;
    }

    private bool _updateOfferWaiting;
    private (Version Version, DateTime At)? _lastOffer; // the update last asked about, and when
    private DateTime? _lastAutoCheckAttempt;            // including checks that failed
    private bool _autoCheckRunning;
    private DateTime _nextPublicIpTick = DateTime.Now.AddHours(1);

    /// <summary>Runs every minute: checks minecraft.net if automatic checks are on and the chosen time has passed.</summary>
    private async Task AutoCheckIfDueAsync()
    {
        if (!_settings.CheckForUpdatesOnStartup || _busy || _autoCheckRunning || ServerNeedsSetup) return;
        var interval = _settings.UpdateCheckInterval.Span;
        if (_settings.LastUpdateCheck is { } last && DateTime.Now - last < interval) return;
        var retryDelay = interval < AutoCheckRetryDelay ? interval : AutoCheckRetryDelay;
        if (_lastAutoCheckAttempt is { } attempt && DateTime.Now - attempt < retryDelay) return;
        _lastAutoCheckAttempt = DateTime.Now;
        _autoCheckRunning = true;
        try
        {
            Log($"Automatic update check (every {_settings.UpdateCheckInterval})…");
            await CheckForUpdatesAsync(userInitiated: false);
        }
        finally
        {
            _autoCheckRunning = false;
        }
    }

    private async Task SetAutoUpdateAsync(bool enabled)
    {
        if (_settings.CheckForUpdatesOnStartup == enabled) return;
        _settings.CheckForUpdatesOnStartup = enabled;
        SaveSettings();
        EnableUpdateSettings();
        RefreshVersions();
        Log(enabled
            ? $"Automatic update checks turned on: at start-up and every {_settings.UpdateCheckInterval}."
            : "Automatic update checks turned off. Use Check for Updates to check yourself.");
        if (enabled) await AutoCheckIfDueAsync(); // check now if one is due
    }

    /// <summary>
    /// When minecraft.net has a newer server than the one installed (at start-up, or after Check for Updates), asks whether to update now.
    /// If BDS Manager started in the tray, a notification is shown instead, and clicking it asks.
    /// </summary>
    private async Task OfferUpdateAsync()
    {
        if (_latest is not { } latest || !IsUpdateAvailable()) return;
        _lastOffer = (latest.Version, DateTime.Now);
        if (!Visible)
        {
            _updateOfferWaiting = true;
            _tray.ShowBalloonTip(10000, "Bedrock server update available",
                $"Version {latest.VersionText} is available (installed: {_settings.InstalledVersion}). Click here to update.",
                ToolTipIcon.Info);
            return;
        }
        _updateOfferWaiting = false;
        if (_busy) return;

        var serverRunning = _server.IsRunning || HasExternalServer();
        var update = new TaskDialogButton("Update Now");
        var later = new TaskDialogButton("Not Now");
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = $"Bedrock Dedicated Server {latest.VersionText} is available",
            Text = $"You have version {_settings.InstalledVersion}.\n\n" +
                   "Update now? BDS Manager will download it" + (serverRunning ? ", stop the server safely," : "") +
                   " and install it. Your worlds are never touched, and you can choose which settings files to keep " +
                   "before anything is installed.",
            Icon = TaskDialogIcon.Information,
            Buttons = { update, later },
            DefaultButton = update,
        };
        if (Prompt.Show(this, page) != update)
        {
            Log($"Update to {latest.VersionText} postponed. Click Update Available on the Server tab when you're ready.");
            return;
        }

        if (_pending is { } pending && pending.Release.Version >= latest.Version)
            await InstallPendingAsync();
        else
            await DownloadAndInstallAsync();
    }

    private bool IsUpdateAvailable() =>
        _latest != null && Version.TryParse(_settings.InstalledVersion, out var installed) && (installed < _latest.Version || TestForceUpdate);

    /// <param name="confirmed">True if the user already chose to reinstall the version they have.</param>
    private Task DownloadAndInstallAsync(bool confirmed = false) => RunUpdateOperationAsync(async () =>
    {
        SetStatus("Checking minecraft.net for the latest version…", marquee: true);
        var release = await UpdateChecker.GetLatestAsync(Http);
        _latest = release;
        RefreshVersions();

        if (!confirmed && Version.TryParse(_settings.InstalledVersion, out var installed) && installed >= release.Version &&
            Ask($"Your server is already on version {_settings.InstalledVersion}, the latest available.\n\n" +
                "Download and reinstall it anyway?") != DialogResult.Yes)
            return;

        var zipPath = await DownloadReleaseAsync(release);
        await OfferInstallAsync(release, zipPath, "has been downloaded");
    });

    /// <summary>Downloads a release (or reuses a complete earlier download), showing progress in the status bar.</summary>
    private async Task<string> DownloadReleaseAsync(ServerRelease release)
    {
        Log($"Downloading {release.FileName}…");
        var lastPercent = -1;
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.TotalBytes is not > 0) { SetStatus($"Downloading… {p.BytesRead / 1048576.0:N1} MB", marquee: true); return; }
            var percent = (int)(p.BytesRead * 100 / p.TotalBytes.Value);
            if (percent == lastPercent) return;
            lastPercent = percent;
            SetStatus($"Downloading {release.FileName}… {p.BytesRead / 1048576.0:N1} of {p.TotalBytes.Value / 1048576.0:N1} MB", percent: percent);
        });
        var zipPath = await Downloader.DownloadAsync(Http, release, AppSettings.DownloadsDirectory, progress);
        Log($"Saved {zipPath}");
        SetStatus($"Downloaded version {release.VersionText}.", percent: 100);
        return zipPath;
    }

    /// <summary>Installs a download the user postponed earlier.</summary>
    private Task InstallPendingAsync() => RunUpdateOperationAsync(async () =>
    {
        if (_pending is not { } pending) return;
        if (!Downloader.IsServerPackage(pending.ZipPath))
        {
            _pending = null;
            RefreshVersions();
            Info($"The downloaded file for version {pending.Release.VersionText} is missing or damaged. " +
                 $"Click {_updateButton.Text} on the Server tab to download it again.");
            return;
        }
        await OfferInstallAsync(pending.Release, pending.ZipPath, "is ready to install");
    });

    /// <summary>Shared wrapper: one update operation at a time, with errors reported in one place.</summary>
    private async Task RunUpdateOperationAsync(Func<Task> operation)
    {
        if (_busy) return;
        ShowMainWindow();
        if (ServerDirectory == null)
        {
            Info("Choose the server folder first (Browse…).");
            return;
        }

        SetBusy(true);
        _installStarted = false;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            Log($"Update failed: {ex.Message}");
            SetStatus("Update failed.");
            Error("The update did not complete.\n\n" + ex.Message + "\n\n" +
                  (_installStarted
                      ? "Any files already replaced were restored from the backup, and your worlds were not touched."
                      : "Your server folder was not changed."));
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Asks to install a downloaded package; if the user says no, keeps it available behind the Install button.</summary>
    private async Task OfferInstallAsync(ServerRelease release, string zipPath, string state)
    {
        var serverDir = ServerDirectory!;
        var overwrite = _overwriteBoxes.Where(kv => kv.Value.Checked).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keep = ProtectedFiles.All.Where(f => !overwrite.Contains(f)).ToList();
        var summary =
            $"Bedrock Dedicated Server {release.VersionText} {state}.\n\n" +
            $"Install it now into:\n{serverDir}\n\n" +
            "If the server is running it will be stopped safely first. World folders are never overwritten.\n\n" +
            (keep.Count > 0 ? "Keeping your: " + string.Join(", ", keep) + "\n" : "") +
            (keep.Contains(ServerProperties.FileName) ? $"New settings are added to {ServerProperties.FileName}.\n" : "") +
            (keep.Any(ProtectedFiles.UpdatesWhenUnchanged)
                ? $"Updated if you never changed them: {string.Join(", ", keep.Where(ProtectedFiles.UpdatesWhenUnchanged))}\n" : "") +
            (overwrite.Count > 0 ? "Replacing with new defaults: " + string.Join(", ", overwrite) + "\n" : "");
        if (Ask(summary) != DialogResult.Yes)
        {
            SetPending(release, zipPath);
            Log($"Install postponed. Click \"Install {release.VersionText}\" when you are ready.");
            return;
        }

        SetStatus("Stopping the server…", marquee: true);
        if (!await EnsureServerStoppedAsync(serverDir, $"Installing version {release.VersionText}"))
        {
            SetPending(release, zipPath);
            Log("Install cancelled: the server is still running.");
            return;
        }

        await InstallPackageAsync(release, zipPath, serverDir, overwrite);
        if (Ask($"The server has been updated to version {release.VersionText}.\n\nStart the server now?") == DialogResult.Yes)
            StartServer();
    }

    /// <summary>Installs a downloaded package into the server folder with the progress window, and records the new version.</summary>
    private async Task InstallPackageAsync(ServerRelease release, string zipPath, string serverDir, IReadOnlySet<string> overwrite,
        bool quiet = false)
    {
        SetStatus("Installing…", percent: 0);
        _installStarted = true;
        var installLog = new Progress<string>(Log);
        InstallResult result;
        if (quiet)
        {
            // Automatic installs show no window: progress goes to the status bar only.
            var status = new Progress<InstallProgress>(p =>
                SetStatus($"Installing: {p.StageText.ToLowerInvariant()}… {p.Percent}%", percent: p.Percent));
            result = await Task.Run(() => ServerInstaller.Install(zipPath, serverDir, overwrite,
                AppSettings.AppDataDirectory, status, installLog));
        }
        else
        using (var progressWindow = new InstallProgressForm(release.VersionText, Icon!,
                   p => SetStatus($"Installing: {p.StageText.ToLowerInvariant()}… {p.Percent}%", percent: p.Percent)))
        {
            progressWindow.Show(this);
            try
            {
                result = await Task.Run(() => ServerInstaller.Install(zipPath, serverDir, overwrite,
                    AppSettings.AppDataDirectory, progressWindow, installLog));
                progressWindow.Flush();
            }
            finally
            {
                progressWindow.Close();
            }
        }

        _pending = null;
        _settings.InstalledVersion = release.VersionText;
        SaveSettings();
        RefreshVersions();
        Log($"Installed version {release.VersionText}: {result.FilesWritten} files written, " +
            $"{result.FilesUnchanged} unchanged files skipped.");
        if (result.Merge is { } merge)
        {
            Log($"Merged {ServerProperties.FileName}: the new version's file with your settings. New settings: " +
                (merge.Added.Count > 0 ? string.Join(", ", merge.Added) : "none") + ".");
            if (merge.NotInNewVersion.Count > 0)
                Log($"These settings of yours aren't in the new version's {ServerProperties.FileName}. They were kept at the end of the file, " +
                    "but the server may ignore them: " + string.Join(", ", merge.NotInNewVersion));
            if (merge.DifferentFromDefault.Count > 0)
                Log("Your settings that differ from the new version's defaults: " + string.Join(", ", merge.DifferentFromDefault));
            RefreshInternet();
        }
        if (result.DefaultsUpdated.Count > 0)
            Log("Updated to the new version (you hadn't changed them): " + string.Join(", ", result.DefaultsUpdated));
        if (result.FilesRetained.Count > 0) Log("Kept your: " + string.Join(", ", result.FilesRetained));
        if (result.WorldEntriesSkipped.Count > 0) Log($"Skipped {result.WorldEntriesSkipped.Count} world file(s) in the package.");
        Log($"Previous files backed up to {result.BackupDirectory}");
        SetStatus($"Version {release.VersionText} installed.", percent: 100);
    }

    private void SetPending(ServerRelease release, string zipPath)
    {
        _pending = new PendingInstall(release, zipPath);
        RefreshVersions();
    }

    /// <summary>
    /// On start-up, offers the newest valid download that is newer than the installed version
    /// (or any download, if the installed version is unknown), so a postponed install survives a restart.
    /// </summary>
    private void FindPendingDownload()
    {
        if (ServerDirectory == null || !Directory.Exists(AppSettings.DownloadsDirectory)) return;
        var newest = Directory.GetFiles(AppSettings.DownloadsDirectory, "bedrock-server-*.zip")
            .Select(path => (Path: path, Release: UpdateChecker.FromUrl(
                "https://www.minecraft.net/bedrockdedicatedserver/bin-win/" + Path.GetFileName(path))))
            .Where(x => x.Release != null)
            .OrderByDescending(x => x.Release!.Version)
            .FirstOrDefault();
        if (newest.Release == null) return;
        if (Version.TryParse(_settings.InstalledVersion, out var installed) && installed >= newest.Release.Version) return;
        if (!Downloader.IsServerPackage(newest.Path)) return;
        _pending = new PendingInstall(newest.Release, newest.Path);
    }

    private sealed record PendingInstall(ServerRelease Release, string ZipPath);

    /// <summary>Stops every server using the folder: ours via its console, others by typing "stop" into theirs.</summary>
    private async Task<bool> EnsureServerStoppedAsync(string serverDir, string action = "Stopping the server")
    {
        if (_server.IsRunning && !await StopServerAsync(action)) return false;

        foreach (var (process, locationKnown) in _server.FindExternalServers(serverDir))
        {
            using var owned = process;
            var where = locationKnown ? "from this server folder" : "(its folder could not be checked; it may be running as administrator)";
            if (Ask($"{ServerInstaller.ServerExe} (process {process.Id}) is running {where}, " +
                    "but was not started by BDS Manager.\n\nStop it safely by sending it the \"stop\" command?") != DialogResult.Yes)
                return false;

            Log($"Sending \"stop\" to process {process.Id}…");
            var sent = ConsoleCommandSender.TrySend(process.Id, "stop");
            if (sent && await ServerController.WaitForExitAsync(process, StopTimeout))
            {
                Log($"Process {process.Id} stopped.");
                continue;
            }

            var problem = sent
                ? $"The server (process {process.Id}) did not stop within {StopTimeout.TotalSeconds:N0} seconds."
                : $"BDS Manager could not send the stop command to process {process.Id}. " +
                  "It may be running as administrator or as a service.";
            if (Ask(problem + "\n\nForce it to close? Anything not yet saved may be lost.\n\n" +
                    "Choose No to cancel the install and stop the server yourself.", MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;

            try
            {
                process.Kill(entireProcessTree: true);
                await ServerController.WaitForExitAsync(process, TimeSpan.FromSeconds(15));
                Log($"Process {process.Id} was force-closed.");
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Error($"Could not close process {process.Id}: {ex.Message}");
                return false;
            }
        }
        return true;
    }

    // ───────────────────────────── New world ─────────────────────────────

    private string? PropertiesPath => ServerDirectory is { } dir ? Path.Combine(dir, ServerProperties.FileName) : null;

    /// <param name="afterSetUp">
    /// Opened from the "server is installed" message: the world is then created straight away by starting the server
    /// quietly once, and only then is the user asked whether to start the server.
    /// </param>
    private async Task CreateNewWorldAsync(bool afterSetUp = false)
    {
        if (_busy) return;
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
        current.TryGetValue(ServerProperties.LevelName, out var oldName);

        // Start from server.properties, overlaid with the settings last used in this form.
        // The dialog's UDP ports start from the Public Access tab, so both always show the same range.
        var start = new Dictionary<string, string>(current);
        var remembered = _settings.NewWorldSettings is { Count: > 0 };
        if (remembered)
            foreach (var (key, value) in _settings.NewWorldSettings!) start[key] = value;
        using var dialog = new NewWorldDialog(Path.Combine(ServerDirectory!, "worlds"), _appIcon, start,
            _udpPortsBox.Text.Trim(), _localPortsBox.Text.Trim(), remembered);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var name = dialog.WorldName;
        var seed = dialog.Seed;

        var values = new Dictionary<string, string>(dialog.Settings)
        {
            [ServerProperties.LevelName] = name,
            [ServerProperties.LevelSeed] = seed,
        };
        AddUdpPorts(dialog, current, values);

        // Confirm the world plus whichever settings actually change.
        string Was(string key) => current.TryGetValue(key, out var v) ? v : "";
        var changes = values
            .Where(kv => kv.Key is ServerProperties.LevelName or ServerProperties.LevelSeed || Was(kv.Key) != kv.Value)
            .Select(kv => $"    {kv.Key}={kv.Value}" +
                          (kv.Key == ServerProperties.LevelSeed && kv.Value.Length == 0 ? "   (blank: random seed)" :
                           kv.Key is ServerProperties.LevelName or ServerProperties.LevelSeed ? "" : $"   (was {Was(kv.Key)})"))
            .ToList();
        if (Ask($"Update {ServerProperties.FileName} for the new world?\n\n" + string.Join("\n", changes) + "\n\n" +
                "The server creates the world the next time it starts. " +
                (string.IsNullOrEmpty(oldName) ? "" :
                    $"Your current world \"{oldName}\" is not deleted; switch back to it on the Worlds tab to play it again. ") +
                $"A backup of {ServerProperties.FileName} is kept.") != DialogResult.Yes)
            return;

        try
        {
            var backupDir = Path.Combine(AppSettings.AppDataDirectory, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-new-world");
            var backup = ServerProperties.Update(propertiesPath, values, backupDir);
            Log($"New world \"{name}\" set in {ServerProperties.FileName} (seed: {(seed.Length == 0 ? "random" : seed)}); " +
                $"{changes.Count} setting(s) written. Previous file backed up to {backup}");
            _settings.NewWorldSettings = new Dictionary<string, string>(dialog.Settings); // the form's starting values next time
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
            return;
        }

        // Empty pack lists in the new world's folder, so add-ons can be managed before the server first loads it.
        if (WorldsDirectory is { } worldsDir)
        {
            try
            {
                var created = AddonPacks.CreateWorldLists(Path.Combine(worldsDir, name));
                if (created.Count > 0)
                    Log($"Created {string.Join(" and ", created.Select(Path.GetFileName))} in \"{name}\", ready for add-ons before the world is first loaded.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log($"Could not create the pack lists for \"{name}\": {ex.Message}. The server creates the world without them.");
            }
        }

        await SyncPortsFromWorldDialogAsync(dialog, current, values);

        if (_server.IsRunning)
        {
            if (Ask($"The server is running. Restart it now to create and load \"{name}\"?") != DialogResult.Yes) return;
            SetBusy(true);
            try
            {
                if (!await StopServerAsync($"Restarting the server to create and load \"{name}\"")) return;
            }
            finally
            {
                SetBusy(false);
            }
            StartServer();
        }
        else if (HasExternalServer())
        {
            Info($"Your server is running outside BDS Manager. Restart it to create and load \"{name}\".");
        }
        else if (afterSetUp)
        {
            await CreateWorldQuietlyAsync(name);
        }
        else if (Ask($"Start the server now to create \"{name}\"?") == DialogResult.Yes)
        {
            StartServer();
        }
    }

    private bool HasExternalServer()
    {
        if (ServerDirectory is not { } dir) return false;
        var others = _server.FindExternalServers(dir);
        var found = others.Any(o => o.LocationKnown);
        foreach (var o in others) o.Process.Dispose();
        return found;
    }

    private void RefreshWorld()
    {
        string text;
        if (PropertiesPath is not { } path || !File.Exists(path))
        {
            text = "—";
        }
        else
        {
            try
            {
                var props = ServerProperties.Read(path);
                props.TryGetValue(ServerProperties.LevelName, out var name);
                props.TryGetValue(ServerProperties.LevelSeed, out var seed);
                var exists = !string.IsNullOrEmpty(name) && Directory.Exists(Path.Combine(ServerDirectory!, "worlds", name));
                text = $"{(string.IsNullOrEmpty(name) ? "(not set)" : name)}   " +
                       $"(seed: {(string.IsNullOrEmpty(seed) ? "random" : seed)}" +
                       $"{(exists || string.IsNullOrEmpty(name) ? "" : ", created on next start")})";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                text = $"Could not read {ServerProperties.FileName}";
            }
        }
        _worldValue.Text = text;
        _newWorldButton.Enabled = !_busy && PropertiesPath is { } p && File.Exists(p);
        RefreshWorldList();
        RefreshBackupUi();
        RefreshPlayers();
        RefreshAddons();
    }

    // ───────────────────────────── Server control ─────────────────────────────

    /// <summary>
    /// Starts the server after checking the firewall rules. <paramref name="interactive"/> is false for starts nobody
    /// asked for just now (after an automatic update): those don't wait for an answer about the firewall.
    /// </summary>
    private async void StartServer(bool interactive = true)
    {
        try
        {
            await StartServerAsync(interactive);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log($"Could not start the server: {ex.Message}");
        }
    }

    private async Task StartServerAsync(bool interactive)
    {
        if (_server.IsRunning || _startChecking) return;
        if (!CanStartHere(out var dir)) return;

        _startChecking = true;
        RefreshServerState();
        bool go;
        try
        {
            go = await FirewallReadyForStartAsync(Path.Combine(dir, ServerInstaller.ServerExe), interactive);
        }
        finally
        {
            _startChecking = false;
        }
        // Things may have changed while the firewall was checked: started elsewhere, or another folder chosen.
        if (!go || _server.IsRunning || !CanStartHere(out var now) || !string.Equals(now, dir, StringComparison.OrdinalIgnoreCase))
        {
            RefreshServerState();
            return;
        }

        try
        {
            ResetServerProblems();
            _server.Start(dir);
            Log($"Server started (process {_server.ProcessId}).");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"Could not start the server: {ex.Message}");
            Error("Could not start the server.\n\n" + ex.Message);
        }
        RefreshServerState();
    }

    /// <summary>True if the server folder has bedrock_server.exe and it isn't already running outside BDS Manager.</summary>
    private bool CanStartHere(out string dir)
    {
        dir = ServerDirectory ?? "";
        if (ServerDirectory == null || !File.Exists(Path.Combine(dir, ServerInstaller.ServerExe)))
        {
            ShowMainWindow();
            Info($"There is no {ServerInstaller.ServerExe} in the server folder yet. Download and install the server first.");
            return false;
        }

        var others = _server.FindExternalServers(dir);
        var alreadyRunning = others.Any(o => o.LocationKnown);
        foreach (var o in others) o.Process.Dispose();
        if (alreadyRunning)
        {
            ShowMainWindow();
            Info("This server is already running outside BDS Manager.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Stops the server BDS Manager runs. <paramref name="action"/> says what the stop is for ("Installing version …"),
    /// for the warning shown when players are online. False if the user cancelled or the server didn't stop.
    /// </summary>
    private async Task<bool> StopServerAsync(string action = "Stopping the server", IReadOnlyCollection<string>? alreadyWarnedAbout = null)
    {
        if (!_server.IsRunning) return true;
        if (!ConfirmDisconnectingPlayers(action, alreadyWarnedAbout))
        {
            Log($"{action}: cancelled, because players are online.");
            RefreshServerState();
            return false;
        }
        Log("Stopping the server (saving worlds)…");
        _stopButton.Enabled = _trayStop.Enabled = false;
        if (await _server.StopAsync(StopTimeout)) return true;

        ShowMainWindow();
        if (Ask($"The server did not stop within {StopTimeout.TotalSeconds:N0} seconds.\n\n" +
                "Force it to close? Anything not yet saved may be lost.", MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            RefreshServerState();
            return false;
        }
        _server.Kill();
        Log("Server was force-closed.");
        return true;
    }

    private void SendConsoleCommand()
    {
        var command = _commandBox.Text.Trim();
        if (command.Length == 0) return;
        if (!_server.SendCommand(command))
        {
            Log("The server is not running under BDS Manager, so the command was not sent.");
            return;
        }
        Log($"> {command}");
        _commandBox.Clear();
    }

    private void OnServerOutput(string line)
    {
        AppendLog(line);
        if (ServerProblems.Parse(line, DateTime.Now) is { } problem) ReportServerProblem(problem);
        RememberPlayer(line);
        // Who is on: for automatic installs (how long nobody has been on) and the players count under the server folder.
        if (_players.OnLine(line, DateTime.Now))
        {
            RefreshExeStatus();
            _playersPanel?.Reload();
        }
        if (LoadedWorldLine().Match(line) is { Success: true } level) _loadedWorld = level.Groups["name"].Value.Trim(); // "Level Name: Bedrock level"
        if (line.Contains("Server started", StringComparison.OrdinalIgnoreCase))
        {
            RefreshWorld(); // the world folder now exists
            RefreshExeStatus();
        }
        var m = ServerVersionLine().Match(line);
        if (m.Success && m.Groups["v"].Value != _settings.InstalledVersion)
        {
            _settings.InstalledVersion = m.Groups["v"].Value;
            SaveSettings();
            RefreshVersions();
        }
    }

    // ───────────────────────────── UI state ─────────────────────────────

    private void RefreshAll()
    {
        _folderBox.Text = ServerDirectory ?? "(not set — click Browse… to choose your server folder)";
        RefreshVersions();
        RefreshServerState();
        RefreshWorld();
        RefreshInternet();
        MigrateBackupFolder();
        RefreshBackupList();
    }

    private void RefreshVersions()
    {
        SyncInstalledVersionFromExe();
        _installedValue.Text = _settings.InstalledVersion ??
            (ServerDirectory == null ? "—" :
             File.Exists(Path.Combine(ServerDirectory, ServerInstaller.ServerExe)) ? "Unknown (start the server once to detect it)" :
             $"Not installed (no {ServerInstaller.ServerExe} in the server folder)");
        _latestValue.Text = _latest == null ? "Not checked yet" :
            _latest.VersionText + (!IsUpdateAvailable() ? "" :
                _autoInstallTarget != null && AutoInstallOn ? $"   ← update available; installs automatically when no players have been on for {_settings.AutoInstallQuietTime}" :
                "   ← update available");
        _updateButton.Text = IsUpdateAvailable() ? "Update Available" : "Check for Updates"; // either way it checks, then offers the update
        _latestValue.ForeColor = IsUpdateAvailable() ? Theme.Green : SystemColors.ControlText;
        _tray.Text = IsUpdateAvailable() ? $"BDS Manager: update {_latest!.VersionText} available" : "BDS Manager";

        // A postponed download stays installable until that version (or newer) is installed.
        if (_pending != null && Version.TryParse(_settings.InstalledVersion, out var installed) &&
            installed >= _pending.Release.Version)
            _pending = null;
        var pendingText = _pending == null ? "" : $"Install downloaded {_pending.Release.VersionText}";
        _installPendingButton.Text = _trayInstallPending.Text = pendingText;
        _installPendingButton.Visible = _trayInstallPending.Visible = _pending != null;
    }

    private void RefreshServerState()
    {
        var running = _server.IsRunning;
        _serverValue.Text = running ? $"Running (process {_server.ProcessId})" : "Not running under BDS Manager";
        _serverValue.ForeColor = running ? Theme.Green : SystemColors.ControlText;
        _startButton.Enabled = _trayStart.Enabled = !running && !_busy && !_startChecking && ServerDirectory != null;
        _stopButton.Enabled = _trayStop.Enabled = running && !_busy;
        _stopAndQuitButton.Enabled = !_busy;
        _sendButton.Enabled = _commandBox.Enabled = running;
        _browseButton.Enabled = !running && !_busy;
        _openFolderButton.Enabled = ServerDirectory != null;
        RefreshExeStatus();
        RefreshAbout(); // only while the About tab is shown
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _updateButton.Enabled = _trayUpdate.Enabled = !busy;
        _installPendingButton.Enabled = _trayInstallPending.Enabled = !busy;
        foreach (var box in _overwriteBoxes.Values) box.Enabled = !busy;
        if (!busy && _progress.Style == ProgressBarStyle.Marquee) SetStatus(_progressLabel.Text);
        RefreshServerState();
        RefreshWorld(); // also re-reads server.properties after an install
        RefreshInternet();
    }

    private void SetStatus(string text, bool marquee = false, int? percent = null)
    {
        _progressLabel.Text = text;
        if (marquee)
        {
            _progress.Style = ProgressBarStyle.Marquee;
        }
        else
        {
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Value = Math.Clamp(percent ?? 0, 0, 100);
        }
    }

    private void Log(string message) => RunOnUi(() => AppendLog($"[{DateTime.Now:HH:mm:ss}] {message}"));

    /// <summary>Opens Data\logs (one log file per day) in File Explorer.</summary>
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(_activityLog.Directory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_activityLog.Directory}\"") { UseShellExecute = true });
    }

    private void AppendLog(string line)
    {
        if (_logBox.TextLength > MaxLogChars)
            _logBox.Text = _logBox.Text[^(MaxLogChars / 2)..];
        _logBox.AppendText(line + Environment.NewLine);
        _activityLog.Write(line);
    }

    // ───────────────────────────── Log file and server warnings ─────────────────────────────

    /// <summary>The activity and server console on the disk: Data\logs\yyyy-MM-dd.log.</summary>
    private readonly ActivityLog _activityLog = new(Path.Combine(AppSettings.AppDataDirectory, "logs"));
    private ServerWarningsForm? _warningsForm;
    private bool _warningsIgnored; // Ignore Until Restart was clicked during this run of the server

    /// <summary>
    /// Adds a WARN or ERROR line from the server to the warnings window, and shows the window unless the user chose
    /// to ignore it until the server is started again.
    /// </summary>
    private void ReportServerProblem(ServerProblem problem)
    {
        _warningsForm ??= new ServerWarningsForm(_appIcon, _activityLog.Directory, () =>
        {
            _warningsIgnored = true;
            Log("Server warnings and errors won't open a window again until the server is next started. They are still logged here.");
        });
        _warningsForm.Add(problem);
        if (_warningsIgnored || _warningsForm.Visible) return;
        _warningsForm.Show();
    }

    /// <summary>A new run of the server: earlier warnings are cleared, and the window can open again.</summary>
    private void ResetServerProblems()
    {
        _warningsIgnored = false;
        _warningsForm?.Clear();
        _warningsForm?.Hide();
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }

    private void SaveSettings()
    {
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"Could not save settings: {ex.Message}"); }
    }

    // Prompts open centred over BDS Manager (see Prompt).
    private DialogResult Ask(string text, MessageBoxIcon icon = MessageBoxIcon.Question) =>
        Prompt.YesNo(this, text, icon == MessageBoxIcon.Warning ? TaskDialogIcon.Warning : null,
            yesIsDefault: icon != MessageBoxIcon.Warning)
            ? DialogResult.Yes
            : DialogResult.No;

    private void Info(string text) => Prompt.Message(this, text, TaskDialogIcon.Information);

    private void Error(string text) => Prompt.Message(this, text, TaskDialogIcon.Error);

    // ───────────────────────────── Helpers ─────────────────────────────

    private static TabPage TabWith(string title, params Control[] groups)
    {
        var page = new LiveScrollTabPage(title) { Padding = new Padding(6), UseVisualStyleBackColor = true };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var group in groups) stack.Controls.Add(group);
        page.Controls.Add(stack);
        return page;
    }

    /// <summary>A label and controls on one line, e.g. "Seed:" [box] [button].</summary>
    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = Padding.Empty,
        };
        foreach (var c in controls)
        {
            if (c is Label or CheckBox) c.Anchor = AnchorStyles.Left; // centre text beside taller buttons
            row.Controls.Add(c);
        }
        return row;
    }

    private static TableLayoutPanel Grid(int columns) =>
        new() { ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

    private static GroupBox Group(string title, Control content)
    {
        var group = new ThemedGroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8),
            Margin = new Padding(3, 3, 3, 6),
        };
        group.Controls.Add(content);
        return group;
    }

    private static Label NameLabel(string text) =>
        new() { Text = text, AutoSize = true, Margin = new Padding(3, 4, 12, 4) };

    private static Label ValueLabel() =>
        new() { AutoSize = true, Margin = new Padding(3, 4, 3, 4) };

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(100) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) BDS-Manager/2.0");
        return http;
    }

    /// <summary>The grass-and-dirt block icon embedded from app.ico (see tools/make-icon.cs).</summary>
    private static Icon LoadAppIcon(Size? size = null)
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("BdsManager.app.ico")
            ?? throw new InvalidOperationException("The app icon resource is missing.");
        return size is { } s ? new Icon(stream, s) : new Icon(stream);
    }
}
