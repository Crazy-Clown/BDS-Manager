using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BdsManager;

public sealed partial class MainForm : OreForm
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PublicIpCheckInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan AutoCheckTimerTick = TimeSpan.FromMinutes(1); // checks whether the chosen time has passed, so sleep doesn't delay it long
    private static readonly TimeSpan AutoCheckRetryDelay = TimeSpan.FromHours(1);  // after a check that failed (or sooner, if checks are more frequent)
    private static readonly TimeSpan SameUpdateOfferDelay = TimeSpan.FromHours(24); // frequent checks don't keep asking about the same version
    /// <summary>How long the update checks wait after the start: until the servers and the web UI are started, and the network is there after signing in to Windows.</summary>
    private static readonly TimeSpan StartupCheckDelay = TimeSpan.FromSeconds(12);
    private const int MaxLogChars = 200_000;

    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _checkTimer = new();
    private readonly OreCheckBox _autoUpdateBox = new()
    {
        Text = T("Automatic Bedrock server update check every"),
        Switch = true,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 3, 3, 3),
    };
    private readonly OreCheckBox _checkAtStartupBox = new() { Text = T("Check on startup"), Switch = true, AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly OreNumberBox _checkEveryValue = DurationValueBox(T("Time between update checks"));
    private readonly OreComboBox _checkEveryUnit = DurationUnitBox(T("Unit for the time between update checks"));
    private readonly Icon _appIcon = LoadAppIcon();
    private readonly Icon _trayIcon = LoadAppIcon(SystemInformation.SmallIconSize); // crisp at the tray's size

    private bool _exiting;
    private bool _allowShow;
    private readonly OrePages _tabs = new() { Dock = DockStyle.Fill };
    private OrePage? _consoleTab;
    private OrePage? _worldsTab;
    private OrePage? _addonsTab;
    private bool _trayHintShown;

    // Controls
    private readonly Label _installedValue = ValueLabel();
    private readonly Label _latestValue = ValueLabel();
    private readonly Label _serverValue = ValueLabel();
    private readonly OreButton _actionsButton = HeroButton(T("SERVER ACTIONS"), T("Server Actions"), ButtonKind.Caution);
    private readonly OreButton _stopAndQuitButton = new() { Text = T("Stop Servers and Quit"), Dock = DockStyle.Fill, Kind = ButtonKind.Destructive };
    private readonly OreButton _installPendingButton = new() { AutoSize = true, Visible = false, Kind = ButtonKind.Primary, Margin = new Padding(10, 0, 3, 0) };
    private readonly Label _worldValue = ValueLabel();
    private readonly OreButton _newWorldButton = new() { Text = T("New World…"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _updateButton = new()
    {
        Text = T("Check for Updates"),
        AutoSize = true,
        Kind = ButtonKind.Primary,
    };
    private readonly OreProgressBar _progress = new() { AccessibleName = T("Update progress") };
    private readonly Label _progressLabel = new() { AutoSize = true, Text = T("Idle"), Anchor = AnchorStyles.Left };
    private readonly ConsoleBox _logBox = new() { Dock = DockStyle.Fill };
    private readonly OreTextBox _commandBox = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, PlaceholderText = T("Server command, e.g. list or say Hello") };
    private readonly OreButton _sendButton = new() { Text = T("Send"), AutoSize = true };
    private readonly OreCheckBox _darkConsoleBox = new() { Text = T("Dark console"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 5, 3, 3) };

    // Tray menu items whose state changes
    private readonly ToolStripMenuItem _trayUpdate = new(T("Check for Server Updates"));
    private readonly ToolStripMenuItem _trayAppUpdate = new(T("Check for BDS Manager Updates"));
    private readonly ToolStripMenuItem _trayInstallPending = new() { Visible = false };
    private readonly ToolStripSeparator _trayServersEnd = new();

    /// <param name="updated">True the first time a new version of BDS Manager starts.</param>
    /// <param name="startServer">Start the server straight away: it was stopped to update BDS Manager.</param>
    public MainForm(bool startMinimized, bool updated = false, bool startServer = false)
    {
        _activityLog.DaysToKeep = _appLog.DaysToKeep = _settings.LogDays;
        _appLog.Start();
        NoteStartup("making the window");
        TimeWindowWorkAtStartup(); // what comes back to the window after a wait, logged when it holds the window
        CheckWebRuleWhileStarting(); // in the background, while the window is made
        if (ServiceLink.Headless) _appLog.Info("Started by the service, without a window");
        else if (startMinimized) _appLog.Info("Started with Windows");
        if (updated) _appLog.Info("Started after updating BDS Manager");
        var instancesLog = LoadInstances();
        StartupStepDone("loading the instances");
        // Start in the tray only when there is a server to look after; otherwise show the window so it can be set up.
        _allowShow = !ServiceLink.Headless && (!startMinimized || ServerNeedsSetup);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F); // sizes below are at 100% scaling; scale for the monitor's DPI
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "BDS Manager";
        Icon = _appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 840);
        MinimumSize = SmallestSize; // less on a smaller screen: see FitToScreen

        _discord = new DiscordSender(problem => RunOnUi(() =>
        {
            Log(problem);
            ShowDiscord();
        }));
        Prompt.AboutInstance = InstanceOf;
        if (ServiceLink.Headless) Prompt.NotAsked = text => _appLog.Info($"Not shown, because no window is open: {text}");
        TitleStrip.AllColours = () => [.. AllInstances.Select(InstanceColours.Of)];
        BuildLayout();
        ResumeLayout(performLayout: true);
        StartupStepDone("laying out the window");
        FoldSections(); // once everything inside has its size
        StartupStepDone("folding its sections");
        _tray = BuildTray();
        WireEvents();
        ShowWhenStartedAgain();
        SetUpAutoInstall();
        SetUpActiveBackups();
        StartupStepDone("the tray, events, updates and backups");

        if (string.IsNullOrWhiteSpace(_settings.InstalledVersion) && !string.IsNullOrWhiteSpace(_settings.ServerDirectory))
            _settings.InstalledVersion = DetectInstalledVersion(_settings.ServerDirectory);
        FindPendingDownload();
        StartupStepDone("the installed version and downloads");

        LangForms.Remember(this, _tray.ContextMenuStrip!, _worldMenu, _worldListMenu, _adapterMenu);
        RefreshAll(backups: false); // read once the window is on screen: see ReadBackupsAfterStartAsync
        StartupStepDone("filling in every page");
        ApplyBackupSchedule();
        var settingsFolders = AllInstances.Select(Store.FolderOf).ToList();
        Task.Run(() =>
        {
            foreach (var folder in settingsFolders) SettingsBackups.Prune(Path.Combine(folder, "backups"));
        });
        Log($"BDS Manager {Application.ProductVersion.Split('+')[0]} started.");
        if (updated)
        {
            Log("BDS Manager was updated.");
            DiscordAppUpdated();
        }
        foreach (var line in instancesLog) Log(line);
        FollowMoveForWindowsStart();
        _ = ReadProtectionAsync();
        OpenHistory();
        _ = FillHistoryFromLogsAsync();
        StartupStepDone("the log and the player history");
        if (Lang.StartNote is { } languageNote) Log(languageNote);
        if (_pending != null)
            Log($"Version {_pending.Release.DisplayText} is downloaded but not installed. Use \"Install downloaded {_pending.Release.DisplayText}\" when ready.");
        if (AppSettings.DataFolderNote is { } dataNote) Log(dataNote);
        Log($"Settings and downloads are kept in {AppSettings.AppDataDirectory}");
        Log($"This log is also saved to {_activityLog.TodayPath} (one file per day, {(_settings.LogDays == 0 ? "kept without a limit" : $"kept for {_settings.LogDays} days")}).");

        // With automatic checks on: check shortly after start-up, then every so often (as chosen) while BDS Manager runs.
        // Without a mode or an instance the BDS Mode window is the first thing to see: at once, not after the wait.
        var modeFirst = _main.Mode == null || AllInstances.Count == 0;
        var startupCheck = new System.Windows.Forms.Timer { Interval = modeFirst ? 1 : 1500 };
        startupCheck.Tick += async (_, _) =>
        {
            startupCheck.Stop();
            startupCheck.Dispose();
            if (IsDisposed || _exiting) return;
            WatchStartup(); // in the tray, the window is never shown: watched from here
            _ = TimeStartupAsync("reading the backups", ReadBackupsAfterStartAsync);
            var settled = Task.Delay(StartupCheckDelay);
            _ = CheckAppUpdateOnceAsync(settled); // in the background: it never opens a window
            if (!modeFirst) await ForAsync(null, OfferServersHereAsync);
            if (_exiting || IsDisposed) return;
            if (!modeFirst && await ForAsync(null, OfferServiceRepairAsync)) return;
            // After an update of BDS Manager exactly the servers that ran before it are started, so with none of them, none.
            if (RunsAsService) HeldAtStartup("starting the servers", StartWithService);
            else if (startServer || _main.StartAfterUpdate.Count > 0) HeldAtStartup("starting the servers", StartAfterLaunch);
            else if (updated) Log("No server was running before the update of BDS Manager, so none is started.");
            else if (!modeFirst) HeldAtStartup("starting the servers", StartOnLaunch);
            _runningNoted = !_serviceStopping; // the servers that ran last time have been looked at: from now on, what runs is noted
            _ = TimeStartupAsync("the public address", () => ForAsync(null, () => KeepPublicIpsAsync(force: true))); // quick and silent
            // The first start, or the first one of a version with modes: Single-Instance or Multi-Instance Mode, before anything else is asked.
            // Also whenever there is no instance at all, whatever mode was chosen before: the mode comes first, then the welcome.
            if (!ServiceLink.Headless && (_main.Mode == null || AllInstances.Count == 0) && (Visible || ServerNeedsSetup))
            {
                ShowMainWindow();
                await ForAsync(null, () => ChooseModeAsync(atStart: true));
                if (_exiting || IsDisposed) return; // closed without a choice: nothing more is asked
            }
            // From here on, also when the question below stays open or the instance that was open is gone: the others are checked all the same (AutoCheckServers).
            foreach (var run in AllInstances.Select(RunOf)) run.StartupCheckOwed = true;
            // No server yet (first launch, or the folder was deleted while BDS Manager was closed): offer to set one up.
            if (ServerNeedsSetup && !ServiceLink.Headless)
            {
                await OfferSetupAtStartupAsync();
                return; // just set up or opened, so its updates are checked already
            }
            await settled;
            if (_exiting || IsDisposed) return;
            await TimeStartupAsync("the checks of the instances", CheckAllAtStartupAsync);
            await TimeStartupAsync("looking up releases", () => ForAsync(null, LookUpReleasesAsync));
            NoteStartup("the checks at start-up are done");
        };
        startupCheck.Start();
        // With the Web Management UI switched on, the web server starts as soon as the window is made, not with the checks.
        var webStart = new System.Windows.Forms.Timer { Interval = 1 };
        webStart.Tick += (_, _) =>
        {
            webStart.Stop();
            webStart.Dispose();
            For(null, TakeOverServers); // the first thing of all: the web pages show them too
            _ = TimeStartupAsync("starting the web UI", () => ForAsync(null, StartWebUiAtLaunchAsync));
        };
        webStart.Start();
        StartupStepDone("the start-up timers");
        NoteStartup("the window is made");
        PreloadAbout();
        _checkTimer.Interval = (int)AutoCheckTimerTick.TotalMilliseconds;
        _checkTimer.Tick += (_, _) =>
        {
            _ = ForAsync(null, AutoCheckAppUpdateAsync);
            var publicIp = DateTime.Now >= _nextPublicIpTick;
            if (publicIp) _nextPublicIpTick = DateTime.Now.AddHours(1); // hourly, so a failed lookup isn't repeated every minute
            if (publicIp) _ = ForAsync(null, () => KeepPublicIpsAsync(force: false));
            For(null, AutoCheckServers);
            _ = ForAsync(null, LookUpReleasesAsync);
        };
        _checkTimer.Start();
    }

    // ───────────────────────────── Layout ─────────────────────────────

    private void BuildLayout()
    {
        // The instances, to choose the one that this and the other pages show
        var folderGrid = Grid(4);
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var selectLabel = NameLabel(T("Select instance:"));
        selectLabel.Margin = new Padding(3, 11, 10, 3); // level with the list
        folderGrid.Controls.Add(selectLabel, 0, 0);
        folderGrid.Controls.Add(_instanceSelector, 1, 0);
        folderGrid.Controls.Add(_newInstanceButton, 2, 0);
        folderGrid.Controls.Add(_manageInstancesButton, 3, 0);
        _instanceSelector.Chosen += i => BeginInvoke(async () => await ForAsync(null, () => ShowInstanceAsync(i)));
        var folderGroup = Group(T("BDS Instance Manager"), folderGrid);
        folderGroup.PutOnTitle(_refreshInstancesButton); // level with the title, above Manage Instances
        _instanceManagerSection = folderGroup;

        // Status
        // Three columns of facts: versions, server and world on the left; players and uptime just after them, then the
        // addresses (not pushed to the far right: the last column takes the spare width). Start and Stop are in the sidebar.
        var statusGrid = Grid(7);
        for (var c = 0; c < 6; c++) statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusGrid.Controls.Add(NameLabel(T("Installed version:")), 0, 0);
        statusGrid.Controls.Add(_installedValue, 1, 0);
        statusGrid.Controls.Add(NameLabel(T("Latest on minecraft.net:")), 0, 1);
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
        var playersLabel = NameLabel(T("Players:"));
        playersLabel.Margin = new Padding(40, 5, 14, 5); // a gap after the left-hand values
        statusGrid.Controls.Add(playersLabel, 2, 0);
        statusGrid.Controls.Add(_runPlayersValue, 3, 0);
        var uptimeLabel = NameLabel(T("Uptime:"));
        uptimeLabel.Margin = playersLabel.Margin;
        statusGrid.Controls.Add(uptimeLabel, 2, 1);
        statusGrid.Controls.Add(_runUptimeValue, 3, 1);
        var (privateIpLabel, publicIpLabel) = (NameLabel(T("Private IP:")), NameLabel(T("Public IP:")));
        var (tcpLabel, udpLabel) = (NameLabel(T("TCP Ports:")), NameLabel(T("UDP Ports:")));
        // A long list of names wraps within the column, and in a narrow window the gaps get smaller: the addresses need the room.
        Padding Units(int left, int top, int right, int bottom) => new(LogicalToDeviceUnits(left), LogicalToDeviceUnits(top), LogicalToDeviceUnits(right), LogicalToDeviceUnits(bottom));
        void FitStatus()
        {
            var narrow = statusGrid.Width < LogicalToDeviceUnits(850);
            _runPlayersValue.MaximumSize = _runUptimeValue.MaximumSize = new Size(LogicalToDeviceUnits(narrow ? 110 : 190), 0);
            playersLabel.Margin = uptimeLabel.Margin = Units(narrow ? 16 : 40, 5, narrow ? 8 : 14, 5);
            privateIpLabel.Margin = publicIpLabel.Margin = tcpLabel.Margin = udpLabel.Margin = Units(narrow ? 8 : 24, 5, narrow ? 4 : 14, 5);
        }
        statusGrid.SizeChanged += (_, _) => FitStatus();
        statusGrid.Controls.Add(privateIpLabel, 4, 0);
        statusGrid.Controls.Add(_privateIpValue, 5, 0);
        statusGrid.Controls.Add(publicIpLabel, 4, 1);
        statusGrid.Controls.Add(_publicIpValue, 5, 1);
        // The ports of the instance shown, under its addresses.
        statusGrid.Controls.Add(tcpLabel, 4, 2);
        statusGrid.Controls.Add(_tcpPortValue, 5, 2);
        statusGrid.Controls.Add(udpLabel, 4, 3);
        statusGrid.Controls.Add(_udpPortValue, 5, 3);
        statusGrid.Controls.Add(NameLabel(T("Server:")), 0, 2);
        statusGrid.Controls.Add(_serverValue, 1, 2);
        statusGrid.SetColumnSpan(_serverValue, 3); // the ports are beside it
        statusGrid.Controls.Add(NameLabel(T("World:")), 0, 3);
        statusGrid.Controls.Add(_runWorldValue, 1, 3);
        statusGrid.SetColumnSpan(_runWorldValue, 3);
        var statusGroup = _statusSection = Group(T("Status"), statusGrid);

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
        _checkAtStartupBox.Checked = _settings.CheckAtStartup;
        var startupRow = Row(_checkAtStartupBox);
        startupRow.Margin = new Padding(0, 5, 0, 0);
        updateGrid.Controls.Add(startupRow, 0, 1);
        updateGrid.SetColumnSpan(startupRow, 3);
        var checkRow = Row(_autoUpdateBox, _checkEveryValue, _checkEveryUnit);
        updateGrid.Controls.Add(checkRow, 0, 2);
        updateGrid.SetColumnSpan(checkRow, 3);
        var installRow = Row(_autoInstallBox, _quietTimeValue, _quietTimeUnit);
        updateGrid.Controls.Add(installRow, 0, 3);
        updateGrid.SetColumnSpan(installRow, 3);
        var updateGroup = _updateSection = Group(T("Bedrock Server Updater"), updateGrid);

        folderGroup.Picture = OreIcons.Instances;
        statusGroup.Picture = OreIcons.Status;
        StartupStepDone("the instance manager and status");
        _tabs.Add(_serverTab = TabWith(T("Server"), OreIcons.Server, folderGroup, Foldable("status", statusGroup, OreIcons.Status, openAtFirst: true),
            Foldable("updater", updateGroup, OreIcons.Updater), Foldable("instance-monitor", BuildInstanceMonitor(), OreIcons.Instances, openAtFirst: true),
            Foldable("keep-running", BuildKeepRunningGroup(), OreIcons.KeepRunning),
            Foldable("discord", BuildDiscordGroup(), OreIcons.Notifications), Foldable("email", BuildEmailGroup(), OreIcons.Email), BuildAdvancedGroup(), Foldable("core-settings", BuildSettingsGroup(), OreIcons.Settings)));
        StartupStepDone("the Server page");
        _tabs.Add(_consoleTab = new OrePage(T("Console"), OreIcons.Console));
        _tabs.Add(_worldsTab = BuildWorldsTab());
        StartupStepDone("the Worlds page");
        _tabs.Add(BuildGameRulesTab());
        StartupStepDone("the Game Rules page");
        _tabs.Add(_permissionsTab = TabWith(T("Permissions"), OreIcons.Permissions, BuildPermissionsGroups()));
        FillPlayersToBottom(_permissionsTab);
        StartupStepDone("the Permissions page");
        _tabs.Add(_addonsTab = BuildAddonsTab());
        StartupStepDone("the Add-Ons page");
        _tabs.Add(_networkTab = TabWith(T("Network Settings"), OreIcons.Network, BuildRunningPortsGroup(), BuildNetworkSettingsGroup(), BuildAdaptersGroup(), BuildRouterGroup()));
        StartupStepDone("the Network Settings page");
        _tabs.Add(BuildWebManagementTab());
        StartupStepDone("the Web Management page");
        _tabs.Add(BuildBackupsTab());
        StartupStepDone("the Backups page");
        _tabs.Add(BuildMetricsTab());
        StartupStepDone("the Metrics page");
        _tabs.Add(BuildLogsTab());
        StartupStepDone("the Logs page");
        _tabs.Add(_aboutTab = BuildAboutTab());
        StartupStepDone("the About page");
        BuildShell();
        StartupStepDone("the window around the pages");

        // Log and console
        var logGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        logGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var logFrame = new OreFrame(_logBox);
        logGrid.Controls.Add(logFrame, 0, 0);
        logGrid.SetColumnSpan(logFrame, 4);
        BuildCommandKind();
        // The buttons left of the box share one cell that shrinks with them, so the box always starts right after the last one shown.
        _commandButtons.Controls.AddRange([_commandKindButton, _commandColourButton, _commandToButton]);
        logGrid.Controls.Add(_commandButtons, 0, 1);
        logGrid.Controls.Add(_commandBox, 1, 1);
        logGrid.Controls.Add(_sendButton, 2, 1);
        logGrid.Controls.Add(_discordPostBox, 3, 1);
        MatchConsoleToTheme();
        _darkConsoleBox.Checked = _settings.DarkConsole;
        ApplyConsoleColours();
        _darkConsoleBox.CheckedChanged += (_, _) => SetDarkConsole(_darkConsoleBox.Checked);
        var logGroup = WithPicture(Group(T("Activity and server console"), logGrid), OreIcons.Console);
        logGroup.AutoSize = false; // fills the page
        // The switch for the dark console sits in the title bar, at its right end, with the button for the banner before it.
        logGroup.Controls.Add(_darkConsoleBox);
        logGroup.Controls.Add(_consoleBannerButton);
        _consoleBannerButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _consoleBannerButton.BringToFront();
        _consoleBannerButton.Click += (_, _) => ChooseConsoleBanner();
        _darkConsoleBox.Font = Ore.Label;
        _darkConsoleBox.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _darkConsoleBox.BringToFront();
        int MiddleOfTitle(Control control) => Math.Max(LogicalToDeviceUnits(3), (logGroup.Padding.Top + logGroup.Font.Height - control.Height) / 2 + LogicalToDeviceUnits(4));
        void PlaceDarkBox()
        {
            _darkConsoleBox.Location = new Point(logGroup.Width - _darkConsoleBox.Width - logGroup.Padding.Right, MiddleOfTitle(_darkConsoleBox));
            _consoleBannerButton.Location = new Point(_darkConsoleBox.Left - _consoleBannerButton.Width - LogicalToDeviceUnits(12), MiddleOfTitle(_consoleBannerButton));
        }
        logGroup.Layout += (_, _) => PlaceDarkBox();
        _darkConsoleBox.SizeChanged += (_, _) => PlaceDarkBox();
        _consoleTab.Controls.Add(logGroup);
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedTab != _consoleTab) return;
            // Lines added while the page was hidden don't scroll it, so show the newest ones on arrival.
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
            if (_commandBox.Enabled) _commandBox.Focus();
        };

        ActiveControl = _updateButton;
    }

    /// <summary>White text on black (the default), or black on white, as chosen with the Dark console box.</summary>
    /// <summary>The console and the log viewer are dark, or light: one setting, with a switch on each of the two pages.</summary>
    private void SetDarkConsole(bool dark)
    {
        _darkConsoleBox.Checked = _logDarkBox.Checked = dark; // the other switch follows
        if (_settings.DarkConsole == dark) return;
        _settings.DarkConsole = dark;
        SaveSettings();
        ApplyConsoleColours();
        ShowConsole(); // its colours again, for the new background
        ShowLogLines();
    }

    /// <summary>
    /// A dark theme has a dark console and log viewer, a light theme light ones. Done once for each choice of theme, also for
    /// a theme chosen before this was so; after that the Dark console switch decides until another theme is chosen.
    /// </summary>
    private void MatchConsoleToTheme()
    {
        if (_main.ConsoleTheme == Ore.Theme.Id) return;
        _main.ConsoleTheme = Ore.Theme.Id;
        _main.DarkConsole = Ore.Theme.Dark;
        SaveSettings();
    }

    private void ApplyConsoleColours()
    {
        // A read-only TextBox only uses ForeColor when BackColor is set explicitly, which it always is here.
        _logBox.BackColor = _logFileBox.BackColor = _settings.DarkConsole ? Color.Black : Color.White;
        _logBox.ForeColor = _logFileBox.ForeColor = _settings.DarkConsole ? Color.White : Color.Black;
    }

    private NotifyIcon BuildTray()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem(T("Open BDS Manager"), null, (_, _) => OpenFromTray()) { Font = new Font(menu.Font, FontStyle.Bold) };
        menu.Items.Add(open);
        _trayUpdate.Click += async (_, _) => { ShowMainWindow(); await CheckForUpdatesAsync(userInitiated: true); };
        menu.Items.Add(_trayUpdate);
        _trayInstallPending.Click += async (_, _) => await InstallPendingAsync();
        menu.Items.Add(_trayInstallPending);
        _trayAppUpdate.Click += async (_, _) => await CheckAppUpdateFromTrayAsync();
        menu.Items.Add(_trayAppUpdate);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_trayServersEnd);
        var exit = new ToolStripMenuItem(T("Exit"), null, async (_, _) => await (RunningRuns.Count > 0 && !RunsAsService ? StopServerAndQuitAsync() : ExitAsync()));
        if (RunsAsService)
        {
            menu.Items.Add(new ToolStripMenuItem(T("Restart Service"), null, async (_, _) => await ForAsync(null, RestartServiceAsync)));
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(exit);
        menu.Opening += (_, _) =>
        {
            ShowTrayServers(menu);
            exit.Text = RunsAsService ? T("Close (the Service Keeps Running)") : RunningRuns.Count > 0 ? T("Stop All and Exit") : T("Exit"); // it never leaves a server behind
        };

        var tray = new NotifyIcon { Icon = _trayIcon, Text = "BDS Manager", ContextMenuStrip = menu, Visible = !ServiceLink.Headless };
        tray.DoubleClick += (_, _) => OpenFromTray();
        tray.BalloonTipClicked += async (_, _) =>
        {
            ShowMainWindow();
            if (_runs.Values.FirstOrDefault(r => r.FirewallRepairWaiting) is { } repair) await ForAsync(repair, () => OfferFirewallRepairAsync());
            else if (Open.UpdateOfferWaiting) await ForAsync(Open, OfferUpdateAsync);
        };
        return tray;
    }

    private void WireEvents()
    {
        // Before the first instance, the welcome again: New Instance, Import existing Server to BDS Manager, or Later.
        _newInstanceButton.Click += async (_, _) => await (AllInstances.Count == 0 ? WelcomeAsync() : NewInstanceAsync());
        _manageInstancesButton.Click += async (_, _) => await ManageInstancesAsync();
        _refreshInstancesButton.Click += (_, _) => For(null, ForgetMissingInstances);
        _autoUpdateBox.CheckedChanged += async (_, _) => await SetAutoUpdateAsync(_autoUpdateBox.Checked);
        _checkAtStartupBox.CheckedChanged += (_, _) => SetCheckAtStartup(_checkAtStartupBox.Checked);
        _actionsButton.Click += async (_, _) => await ActionsClickedAsync();
        _modeButton.Click += async (_, _) => await ForAsync(null, () => ChooseModeAsync(atStart: false));
        if (RunsAsService) _stopAndQuitButton.Kind = ButtonKind.Secondary; // it stops nothing
        _stopAndQuitButton.Click += async (_, _) =>
        {
            if (RunsAsService) Close(); // as the X does: the icon stays in the notification area
            else await StopServerAndQuitAsync();
        };
        _updateButton.Click += async (_, _) => await CheckForUpdatesAsync(userInitiated: true);
        _installPendingButton.Click += async (_, _) => await InstallPendingAsync();
        _sendButton.Click += (_, _) => SendConsoleCommand();
        _discordPostBox.CheckedChanged += (_, _) =>
        {
            if (_showingInstance || _main.ConsoleToDiscord == _discordPostBox.Checked) return;
            _main.ConsoleToDiscord = _discordPostBox.Checked;
            SaveSettings();
        };
        _commandBox.KeyDown += (_, e) =>
        {
            if (e.KeyData is Keys.Up or Keys.Down) { ShowCommandFromHistory(e); return; }
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            // Choosing a suggestion, with a click or the arrow keys, only fills it in: Windows presses Enter for a click by itself.
            // It is sent with the next Enter, or with Send.
            if (_commandFromList)
            {
                _commandFromList = false;
                _commandBox.SelectionStart = _commandBox.TextLength;
                return;
            }
            SendConsoleCommand();
        };

        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
        Activated += (_, _) =>
        {
            For(null, RefreshVersions); // picks up a bedrock_server.exe replaced while the window was in the background
            ShowWindowsStart(); // may have been changed in Task Manager
        };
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

    private static readonly Size SmallestSize = new(1080, 660);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToScreen(resize: true);
        // The resolution can change while it runs, such as when someone connects with Remote Desktop.
        void Changed(object? sender, EventArgs args) => RunOnUi(() => FitToScreen(resize: true));
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += Changed;
        Disposed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= Changed;
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        FitToScreen(resize: false); // perhaps moved to another screen
    }

    /// <summary>
    /// The window may be smaller than its usual minimum on a screen that is too small for that. Otherwise its bottom, with the
    /// button to stop the servers, would be off the screen.
    /// </summary>
    /// <param name="resize">Also make it fit now; not when the user has just placed it.</param>
    private void FitToScreen(bool resize)
    {
        if (IsDisposed || WindowState == FormWindowState.Minimized) return;
        var work = Screen.FromControl(this).WorkingArea;
        var usual = LogicalToDeviceUnits(SmallestSize);
        MinimumSize = new Size(Math.Min(usual.Width, work.Width), Math.Min(usual.Height, work.Height));
        if (resize && WindowState == FormWindowState.Normal && (Width > work.Width || Height > work.Height)) Bounds = WindowPlacement.Within(Bounds, work);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        NoteStartup("the window is on screen");
        WatchStartup();
        if (StoppingWindow.Opening != null)
        {
            Update(); // drawn before the other one goes
            Activate();
            StoppingWindow.EndOpening();
        }
        // Focusing the first button scrolled the page before it had its final size: begin at the top.
        BeginInvoke(() => { if (_tabs.SelectedTab is { } page) page.AutoScrollPosition = Point.Empty; });
    }

    private void ShowMainWindow()
    {
        if (ServiceLink.Headless) return;
        _allowShow = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        // A question on top of the window is what can be answered now.
        if (OwnedForms.LastOrDefault(f => f is { Visible: true, Modal: true }) is { } question) question.Activate();
    }

    /// <summary>Starting BDS Manager while it runs shows this window instead of a second one.</summary>
    private void ShowWhenStartedAgain()
    {
        if (ServiceLink.Headless) return; // no window to show; and the service of another folder has an account that can't share the name
        var listener = RunningCopy.Listen(() =>
        {
            try
            {
                if (IsHandleCreated) BeginInvoke(() => { if (!_exiting) ShowMainWindow(); });
            }
            catch (InvalidOperationException) { } // closing
        });
        Disposed += (_, _) => listener.Dispose();
    }

    private void OpenFromTray()
    {
        ShowMainWindow();
    }

    private void HideToTray()
    {
        Hide();
        _backupsWindow?.Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray.ShowBalloonTip(3000, T("BDS Manager is still running"),
            RunsAsService ? T("It stays in the notification area. Right-click the icon for options.") : T("It stays in the notification area. Right-click the icon for options, or choose Exit to close it."), ToolTipIcon.Info);
    }

    /// <summary>How long a server gets to save and stop when Windows shuts down or the exit is forced.</summary>
    private static readonly TimeSpan ShutdownStopTimeout = TimeSpan.FromSeconds(30);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(IntPtr window, string reason);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShutdownBlockReasonDestroy(IntPtr window);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_playersPanel?.ConfirmLeave() != false && LeaveNetworkSettings()) HideToTray();
            return;
        }

        // Closed as usual: nothing is left to start again. When Windows goes down, the servers that run are noted, for Auto start.
        _runningNoted = false;
        if (RunsAsService)
        {
            Closing(SayGoodbyeToService); // the servers go on, whatever the reason
            base.OnFormClosing(e);
            return;
        }
        if (e.CloseReason != CloseReason.WindowsShutDown && _main.RunningNow.Count > 0)
        {
            _main.RunningNow = [];
            SaveSettings();
        }

        // Windows is shutting down (or exit was forced): give the servers a chance to save.
        _appLog.Info(e.CloseReason == CloseReason.WindowsShutDown ? "Windows is shutting down: stopping the servers" : "Shutting down: stopping the servers");
        var running = RunningRuns;
        // Tells Windows why it has to wait: otherwise it ends programs that take more than a few seconds, and a world would not be saved.
        var waiting = running.Count > 0 && e.CloseReason == CloseReason.WindowsShutDown && IsHandleCreated
                      && ShutdownBlockReasonCreate(Handle, T("Stopping the Minecraft servers and saving their worlds…"));
        try
        {
            var stopping = running.Select(r => (r.Server, r.Instance, Stopped: r.Server.StopAsync(ShutdownStopTimeout))).ToList();
            foreach (var (server, instance, stopped) in stopping)
            {
                bool ended;
                try { ended = stopped.GetAwaiter().GetResult(); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { ended = !server.IsRunning; } // it ended just then
                if (ended)
                {
                    if (server.QuitCorrectly) _appLog.Info($"Server stopped, world saved and closed, quit correctly: {instance?.Name}");
                    else _appLog.Warning($"Server stopped without reporting \"Quit correctly\": {instance?.Name}");
                    continue;
                }
                server.Kill();
                _appLog.Warning($"Server was force-closed while shutting down, it did not stop within {ShutdownStopTimeout.TotalSeconds:N0} seconds: {instance?.Name}");
            }
        }
        finally { if (waiting) ShutdownBlockReasonDestroy(Handle); }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        EndIfClosingHangs();
        // Off the screen first: what follows can take a moment, and nothing should stand still while it does.
        Closing(() => { if (_stoppingWindow is { HasSteps: false } window) window.Hide(); }); // with steps it goes with BDS Manager, which opens again
        Closing(Hide);
        Closing(() => _tray.Visible = false);
        Closing(_tray.Dispose);
        Closing(_checkTimer.Dispose);
        Closing(_keepRunningTimer.Dispose);
        if (!RunsAsService) foreach (var run in _runs.Values) Closing(() => run.History?.EveryoneLeft(DateTime.UtcNow));
        Closing(_historyTimer.Dispose);
        Closing(_logSearchTimer.Dispose);
        Closing(_exeStatusTimer.Dispose);
        Closing(_metricsTimer.Dispose);
        Closing(_exePlayersTip.Dispose);
        Closing(_webUserTimer.Dispose);
        Closing(CancelWebRestart);
        Closing(_webUi.Dispose); // the web server stops with BDS Manager
        Closing(() => { if (_webLogId != 0) _appLog.End(_webLogId); });
        Closing(FinishDiscord);
        foreach (var run in _runs.Values) Closing(run.Dispose);
        Closing(() => _warningsForm?.Dispose());
        Closing(() => _discordWindow?.Dispose());
        Closing(_activityLog.Dispose);
        Closing(_appLog.Stop);
        Closing(_appLog.Dispose);
        Closing(() => _service?.Dispose()); // the last: the next BDS Manager begins once this one has let go of its files
        Closing(() => base.OnFormClosed(e));
    }

    /// <summary>
    /// A step of closing. One that fails is logged and the others still follow: an error here would leave BDS Manager running
    /// without a window or an icon, and neither an update nor a new start could get past it.
    /// </summary>
    private void Closing(Action step, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(step))] string what = "")
    {
        try { step(); }
        catch (Exception ex) { _appLog.Error($"Closing: {what} failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>The steps after the window has closed take 15 seconds at the very most. If BDS Manager still runs long after that, it hangs, and is ended.</summary>
    private static readonly TimeSpan ClosingLimit = TimeSpan.FromSeconds(25);

    private static void EndIfClosingHangs() => new Thread(() =>
    {
        Thread.Sleep(ClosingLimit);
        Process.GetCurrentProcess().Kill();
    }) { IsBackground = true, Name = "Closing watch" }.Start();

    private async Task ExitAsync()
    {
        if (!await SettleBackupsBeforeExitAsync(T("Please wait for the current download or install to finish before exiting."))) return;

        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;

        if (!RunsAsService && RunningRuns is { Count: > 0 } running)
        {
            ShowMainWindow();
            var (count, names) = (running.Count, InstanceNames(running));
            if (Ask(count == 1 ? T("The server is running under BDS Manager. Stop it safely and exit?\n\n" +
                        "Choose No to keep BDS Manager (and the server) running.")
                    : T($"{count} servers are running under BDS Manager: {names}.\n\nStop them safely and exit? Choose No to keep BDS Manager and the servers running.")) != DialogResult.Yes)
                return;
            if (!await StopAllAsync(T("Exiting BDS Manager"), quitting: true)) return;
        }

        await SendLastDiscordAsync();
        _exiting = true;
        Close();
    }

    /// <summary>BDS Manager is closing once the backups that run have ended: no other backup is started.</summary>
    private bool _leaving;

    /// <summary>
    /// Before BDS Manager closes. Other work has to end first. With a backup running it asks: let it finish and then exit,
    /// cancel it and exit, or stay. It waits for the backups either way, so none is cut off half-written. False to stay.
    /// </summary>
    private async Task<bool> SettleBackupsBeforeExitAsync(string busyText)
    {
        if (AnyOccupied)
        {
            ShowMainWindow();
            Info(busyText);
            return false;
        }
        var backups = _activeBackups.Where(b => b.Result == null).ToList();
        if (backups.Count == 0) return !AnyBusy;

        ShowMainWindow();
        var several = backups.Count > 1;
        var finish = new TaskDialogButton(several ? T("Finish Backups, Then Exit") : T("Finish Backup, Then Exit"));
        var cancel = new TaskDialogButton(several ? T("Cancel Backups and Exit") : T("Cancel Backup and Exit")) { Tag = ButtonKind.Caution };
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = several ? T("Backups are in progress") : T("A backup is in progress"),
            Text = string.Join("\n", backups.Select(b => $"    {b.Instance}: {b.World}")) + "\n\n" +
                   T("BDS Manager can close once the backup has finished, or cancel it and close now. A cancelled backup is not saved."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { finish, cancel, TaskDialogButton.Cancel },
            DefaultButton = finish,
        };
        var answer = Prompt.Show(this, page, general: true);
        if (answer != finish && answer != cancel) return false;
        if (answer == cancel)
        {
            Log("Exiting: the running backups are cancelled.");
            foreach (var backup in backups) backup.Cancel();
        }
        else Log("Exiting once the running backups have finished.");

        _leaving = true;
        StoppingWindow? window = null;
        try
        {
            if (AnyBusy && Visible && WindowState != FormWindowState.Minimized)
            {
                window = new StoppingWindow(this, _appIcon, answer == cancel ? T("Cancelling the Backup") : T("Finishing the Backup"),
                    answer == cancel ? T("Cancelling the backup.") : T("Waiting for the backup to finish."), T("BDS Manager closes when this is done."));
                window.Open();
            }
            while (AnyBusy)
            {
                await Task.Delay(200);
                if (IsDisposed) return false;
            }
        }
        finally
        {
            _leaving = false;
            window?.Done();
            window?.Dispose();
        }
        return true;
    }

    /// <summary>Before quitting: asks about permission and allowlist changes that aren't applied yet. False to keep BDS Manager open.</summary>
    private bool ConfirmPlayerChanges()
    {
        if (_playersPanel is { HasChanges: true }) ShowMainWindow();
        return _playersPanel?.ConfirmLeave() ?? true;
    }

    /// <summary>
    /// The Status box's Stop Servers and Quit button: stops the server safely (warning first if players are online) and
    /// closes BDS Manager, instead of hiding it in the tray. Always asks first, listing any players who'd be disconnected.
    /// </summary>
    private async Task StopServerAndQuitAsync()
    {
        if (RunsAsService)
        {
            await ExitAsync(); // the button says so: the servers go on in the service
            return;
        }
        if (AnyOccupied)
        {
            Info(T("Please wait for the current download or install to finish before quitting."));
            return;
        }
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
        if (ConfirmStopAndQuit() is not { } warned)
        {
            Log("Stop Servers and Quit cancelled.");
            return;
        }
        // A backup that runs: finish it or cancel it first, or stay.
        if (!await SettleBackupsBeforeExitAsync(T("Please wait for the current download or install to finish before quitting."))) return;
        if (warned.Count > 0) Log($"Stop Servers and Quit: disconnecting {warned.Count} player(s) online ({string.Join(", ", warned)}).");
        // The players listed were accepted already; anyone who joined while the question was open is asked about.
        if (!await StopAllAsync(T("Stopping the server and quitting BDS Manager"), warned, quitting: true)) return;

        Log("Quitting BDS Manager.");
        await SendLastDiscordAsync();
        _exiting = true;
        Close();
    }

    // ───────────────────────────── Server folder ─────────────────────────────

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

    internal static string? DetectInstalledVersion(string folder)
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
            if (userInitiated) SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
            var latest = await LookUpReleaseAsync(ServerIsPreview, userInitiated ? TimeSpan.Zero : SharedAnswer);
            if (latest.Preview != ServerIsPreview) return; // another server folder was chosen meanwhile
            _latest = latest;
            _settings.LastUpdateCheck = DateTime.Now;
            Here.StartupCheckOwed = false; // whoever asked: there is an answer
            SaveSettings();
            RefreshVersions();
            if (IsUpdateAvailable())
            {
                Log($"Update available: {InstalledText} → {_latest.DisplayText}");
                DiscordUpdateFound(_latest);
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
                    Notify(5000, T("Bedrock server update available"),
                        T($"Version {_latest.DisplayText} is available (installed: {InstalledText}). Click to open BDS Manager."),
                        ToolTipIcon.Info);
            }
            else if (userInitiated)
            {
                Log($"Latest version on minecraft.net: {_latest.DisplayText}");
                SetStatus(T("Idle"));
                reinstall = OfferReinstall(_latest);
            }
            else Log($"The Bedrock server is up to date: {InstalledText} is installed, {_latest.DisplayText} is the latest on minecraft.net.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            if (!atStartup) Log($"Update check failed: {ex.Message}");
            else if (Here.StartupCheckFailures++ == 0) Log($"The update check at start-up failed, and is tried again every minute: {ex.Message}");
            if (userInitiated) Error(T($"Could not check for updates.\n\n" + $"{ex.Message}"));
        }
        finally
        {
            if (userInitiated && !_busy) SetStatus(T("Idle"));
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
        var install = new TaskDialogButton(unknown ? T("Download and Install") : T("Reinstall Anyway"));
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = unknown ? T($"The latest server on minecraft.net is version {latest.DisplayText}")
                : _server.IsRunning || HasExternalServer() ? T($"The server is already running the latest version, {InstalledText}")
                : T($"Your server is already on the latest version, {InstalledText}"),
            Text = unknown
                ? T("BDS Manager doesn't know which version your server has yet; it finds out the next time the server starts. " +
                    "You can also download and install the latest version now.")
                : T("No update is needed. To repair the server's files, you can download and install this version again. " +
                    "Your worlds are never touched, and you choose which settings files to keep before anything is installed."),
            Icon = TaskDialogIcon.Information,
            Buttons = { install, TaskDialogButton.Close },
            DefaultButton = TaskDialogButton.Close,
        };
        return Prompt.Show(this, page, about: HereMark) == install;
    }

    private DateTime _nextPublicIpTick = DateTime.Now.AddHours(1);

    /// <summary>
    /// Runs every minute: one check of minecraft.net for all instances with automatic checks, when the time that one of them
    /// has chosen has passed. The others of the same kind (official or Preview) use that answer if more than half of their
    /// own time has passed, so from then on they are checked together.
    /// </summary>
    private void AutoCheckServers()
    {
        // Those whose check at start-up had no answer yet (no network, or the instance was busy).
        foreach (var run in _runs.Values.Where(r => r.StartupCheckOwed && (r.LastAutoCheckAttempt is not { } at || DateTime.Now - at >= StartupRetryAfter(r.StartupCheckFailures) / 2)).ToList())
            _ = ForAsync(run, CheckAtStartupAsync);
        foreach (var kind in ActiveRuns.GroupBy(r => For(r, () => ServerIsPreview)).ToList())
        {
            if (!kind.Any(r => For(r, () => AutoCheckDue(1)))) continue;
            foreach (var run in kind.Where(r => For(r, () => AutoCheckDue(0.5)))) _ = ForAsync(run, AutoCheckNowAsync);
        }
    }

    /// <summary>Whether automatic checks are on for the instance at hand, and this part of the time between them has passed.</summary>
    private bool AutoCheckDue(double part)
    {
        if (!_settings.CheckForUpdatesOnStartup || _busy || _autoCheckRunning || ServerNeedsSetup) return false;
        var interval = _settings.UpdateCheckInterval.Span;
        if (_settings.LastUpdateCheck is { } last && DateTime.Now - last < interval * part) return false;
        var retryDelay = interval < AutoCheckRetryDelay ? interval : AutoCheckRetryDelay;
        return _lastAutoCheckAttempt is not { } attempt || DateTime.Now - attempt >= retryDelay * part;
    }

    private async Task AutoCheckNowAsync()
    {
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
            ? (_settings.CheckAtStartup ? $"Automatic update checks turned on: at start-up and every {_settings.UpdateCheckInterval}." : $"Automatic update checks turned on: every {_settings.UpdateCheckInterval}.")
            : "Automatic update checks turned off. Use Check for Updates to check yourself.");
        if (enabled && AutoCheckDue(1)) await AutoCheckNowAsync(); // check now if one is due
    }

    /// <summary>
    /// At start-up, every instance with a server and "Check on startup" on is checked, each for its own kind (official or
    /// Preview). Those of a kind share one look at minecraft.net. They don't wait for each other, so a question about one, or
    /// its automatic install, doesn't hold up the rest. Another instance with an update is mentioned in a notification.
    /// One that gets no answer, or is busy, is checked again by <see cref="AutoCheckServers"/>.
    /// </summary>
    private Task CheckAllAtStartupAsync() => Task.WhenAll(AllInstances.Where(i => Instances.HasServer(i.Folder)).Select(RunOf)
        .OrderByDescending(r => r == Open).ToList().Select(run => ForAsync(run, CheckAtStartupAsync)));

    /// <summary>How long after a check at start-up that failed it is tried again at most: a minute, and an hour once it failed ten times.</summary>
    internal static TimeSpan StartupRetryAfter(int failures) => failures < 10 ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1);

    /// <summary>The start-up check of the instance at hand, if it wants one.</summary>
    private async Task CheckAtStartupAsync()
    {
        if (!Here.StartupCheckOwed || !_settings.CheckForUpdatesOnStartup || !_settings.CheckAtStartup || _busy || _autoCheckRunning || ServerNeedsSetup) return;
        _lastAutoCheckAttempt = DateTime.Now;
        _autoCheckRunning = true;
        try { await CheckForUpdatesAsync(userInitiated: false, atStartup: true); }
        finally { _autoCheckRunning = false; }
    }

    /// <summary>"Check on startup": whether the automatic checks also check each time BDS Manager starts.</summary>
    private void SetCheckAtStartup(bool enabled)
    {
        if (_settings.CheckAtStartup == enabled) return;
        _settings.CheckAtStartup = enabled;
        SaveSettings();
        RefreshVersions();
        Log(enabled
            ? "Update checks at start-up turned on: minecraft.net is checked each time BDS Manager starts."
            : $"Update checks at start-up turned off: minecraft.net is only checked every {_settings.UpdateCheckInterval}.");
    }

    /// <summary>
    /// When minecraft.net has a newer server than the one installed (at start-up, or after Check for Updates), asks whether to update now.
    /// If BDS Manager started in the tray, a notification is shown instead, and clicking it asks.
    /// </summary>
    private async Task OfferUpdateAsync()
    {
        if (_latest is not { } latest || !IsUpdateAvailable()) return;
        _lastOffer = (latest.Version, DateTime.Now);
        if (Elsewhere)
        {
            var other = HereName;
            Notify(10000, T("Bedrock server update available"),
                T($"Version {latest.DisplayText} is available for \"{other}\" (installed: {InstalledText}). Open that instance to update it."), ToolTipIcon.Info);
            return;
        }
        if (!Visible)
        {
            _updateOfferWaiting = true;
            Notify(10000, T("Bedrock server update available"),
                T($"Version {latest.DisplayText} is available (installed: {InstalledText}). Click here to update."),
                ToolTipIcon.Info);
            return;
        }
        _updateOfferWaiting = false;
        if (_busy) return;

        var serverRunning = _server.IsRunning || HasExternalServer();
        var update = new TaskDialogButton(T("Update Now"));
        var later = new TaskDialogButton(T("Not Now"));
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = T($"Bedrock Dedicated Server {latest.DisplayText} is available"),
            Text = serverRunning
                ? T($"You have version {InstalledText}.\n\n" +
                    "Update now? BDS Manager will download it, stop the server safely, and install it. Your worlds are never " +
                    "touched, and you can choose which settings files to keep before anything is installed.")
                : T($"You have version {InstalledText}.\n\n" +
                    "Update now? BDS Manager will download it and install it. Your worlds are never touched, and you can " +
                    "choose which settings files to keep before anything is installed."),
            Icon = TaskDialogIcon.Information,
            Buttons = { update, later },
            DefaultButton = update,
        };
        if (Prompt.Show(this, page, about: HereMark) != update)
        {
            Log($"Update to {latest.DisplayText} postponed. Click Update Available on the Server page when you're ready.");
            return;
        }

        if (_pending is { } pending && pending.Release.Version >= latest.Version)
            await InstallPendingAsync();
        else
            await DownloadAndInstallAsync();
    }

    private bool IsUpdateAvailable() =>
        _latest != null && _latest.Preview == ServerIsPreview && Version.TryParse(_settings.InstalledVersion, out var installed) && (installed < _latest.Version || TestForceUpdate);

    /// <param name="confirmed">True if the user already chose to reinstall the version they have.</param>
    private Task DownloadAndInstallAsync(bool confirmed = false) => RunUpdateOperationAsync("Update BDS", async () =>
    {
        SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
        var release = await LookUpReleaseAsync(ServerIsPreview, SharedAnswer);
        _latest = release;
        RefreshVersions();

        if (!confirmed && Version.TryParse(_settings.InstalledVersion, out var installed) && installed >= release.Version &&
            Ask(T($"Your server is already on version {InstalledText}, the latest available.\n\n" +
                  $"Download and reinstall it anyway?")) != DialogResult.Yes)
            return;

        var zipPath = await DownloadReleaseAsync(release);
        await OfferInstallAsync(release, zipPath, justDownloaded: true);
    });

    /// <summary>Downloads a release (or reuses a complete earlier download), showing progress in the status bar.</summary>
    private async Task<string> DownloadReleaseAsync(ServerRelease release)
    {
        if (Downloader.Has(AppSettings.DownloadsDirectory, release)) return Path.Combine(AppSettings.DownloadsDirectory, release.FileName);
        Log($"Downloading {release.FileName}…");
        var lastPercent = -1;
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.TotalBytes is not > 0) { SetStatus(T($"Downloading… {p.BytesRead / 1048576.0:N1} MB"), marquee: true); return; }
            var percent = (int)(p.BytesRead * 100 / p.TotalBytes.Value);
            if (percent == lastPercent) return;
            lastPercent = percent;
            SetStatus(T($"Downloading {release.FileName}… {p.BytesRead / 1048576.0:N1} of {p.TotalBytes.Value / 1048576.0:N1} MB"), percent: percent);
        });
        var zipPath = await Downloader.DownloadAsync(Http, release, AppSettings.DownloadsDirectory, progress);
        Log($"Saved {zipPath}");
        SetStatus(T($"Downloaded version {release.DisplayText}."), percent: 100);
        return zipPath;
    }

    /// <summary>Installs a download the user postponed earlier.</summary>
    private Task InstallPendingAsync() => RunUpdateOperationAsync("Install downloaded BDS update", async () =>
    {
        if (_pending is not { } pending) return;
        if (!Downloader.IsServerPackage(pending.ZipPath))
        {
            _pending = null;
            RefreshVersions();
            Info(T($"The downloaded file for version {pending.Release.DisplayText} is missing or damaged. " +
                   $"Click {_updateButton.Text} on the Server page to download it again."));
            return;
        }
        await OfferInstallAsync(pending.Release, pending.ZipPath, justDownloaded: false);
    });

    /// <summary>Shared wrapper: one update operation at a time, with errors reported in one place.</summary>
    /// <param name="needsServer">False when it is about a new instance, so none has to be open.</param>
    private async Task RunUpdateOperationAsync(string process, Func<Task> operation, bool needsServer = true)
    {
        if (needsServer ? _busy : Occupied) return; // a new instance can be set up while the open one is backed up
        _besideBackup = !needsServer && Here.Backup != null;
        ShowMainWindow();
        if (needsServer && ServerDirectory == null)
        {
            Info(T("Create or open an instance first (on the Server page)."));
            return;
        }

        SetBusy(true, process);
        _installStarted = false;
        try
        {
            await (needsServer ? ForAsync(Here, operation) : operation()); // its questions say which instance they are about
        }
        catch (Exception ex)
        {
            Log($"Update failed: {ex.Message}");
            SetStatus(T("Update failed."));
            Error(T($"The update did not complete.\n\n" + $"{ex.Message}" + $"\n\n") +
                  (_installStarted
                      ? T("Any files already replaced were restored from the backup, and your worlds were not touched.")
                      : T("Your server folder was not changed.")));
        }
        finally
        {
            _besideBackup = false;
            SetBusy(false);
        }
    }

    /// <summary>Asks to install a downloaded package; if the user says no, keeps it available behind the Install button.</summary>
    private async Task OfferInstallAsync(ServerRelease release, string zipPath, bool justDownloaded)
    {
        var serverDir = ServerDirectory!;
        var summary =
            (justDownloaded ? T($"Bedrock Dedicated Server {release.DisplayText} has been downloaded.\n\n") : T($"Bedrock Dedicated Server {release.DisplayText} is ready to install.\n\n")) +
            T($"Install it now into:\n{serverDir}\n\n" +
              $"If the server is running it will be stopped safely first. World folders are never overwritten.\n\n") +
            T($"Your settings, allowlist and permissions are kept. New settings are added to {ServerProperties.FileName}.");
        if (Ask(summary) != DialogResult.Yes)
        {
            SetPending(release, zipPath);
            Log($"Install postponed. Click \"Install {release.DisplayText}\" when you are ready.");
            return;
        }

        SetStatus(T("Stopping the server…"), marquee: true);
        if (!await EnsureServerStoppedAsync(serverDir, T($"Installing version {release.DisplayText}")))
        {
            SetPending(release, zipPath);
            Log("Install cancelled: the server is still running.");
            return;
        }

        await InstallPackageAsync(release, zipPath, serverDir);
        if (Ask(T($"The server has been updated to version {release.DisplayText}.\n\nStart the server now?")) == DialogResult.Yes)
            StartServer();
    }

    /// <summary>Installs a downloaded package into the server folder with the progress window, and records the new version.</summary>
    private async Task InstallPackageAsync(ServerRelease release, string zipPath, string serverDir, bool quiet = false)
    {
        SetStatus(T("Installing…"), percent: 0);
        _installStarted = true;
        var installLog = new Progress<string>(Log);
        var dataDir = ServerDataDirectory;
        InstallResult result;
        if (quiet)
        {
            // Automatic installs show no window: progress goes to the status bar only.
            var status = new Progress<InstallProgress>(p =>
                SetStatus($"{p.StageText}… {p.Percent}%", percent: p.Percent));
            result = await Task.Run(() => ServerInstaller.Install(zipPath, serverDir,
                dataDir, status, installLog));
        }
        else
        using (var progressWindow = new InstallProgressForm(release.DisplayText, Icon!,
                   p => SetStatus($"{p.StageText}… {p.Percent}%", percent: p.Percent), HereMark))
        {
            progressWindow.Show(this);
            try
            {
                result = await Task.Run(() => ServerInstaller.Install(zipPath, serverDir,
                    dataDir, progressWindow, installLog));
                progressWindow.Flush();
            }
            finally
            {
                progressWindow.Close();
            }
        }

        _pending = null;
        var updated = _settings.InstalledVersion is { Length: > 0 } before && before != release.VersionText;
        _settings.InstalledVersion = release.VersionText;
        SaveSettings();
        RefreshVersions();
        if (updated) DiscordUpdated(release);
        Log($"Installed version {release.DisplayText}: {result.FilesWritten} files written, " +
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
        SetStatus(T($"Version {release.DisplayText} installed."), percent: 100);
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
            .Select(path => (Path: path, Release: UpdateChecker.FromFileName(Path.GetFileName(path), ServerIsPreview)))
            .Where(x => x.Release != null)
            .OrderByDescending(x => x.Release!.Version)
            .FirstOrDefault();
        if (newest.Release == null) return;
        if (Version.TryParse(_settings.InstalledVersion, out var installed) && installed >= newest.Release.Version) return;
        if (!Downloader.IsServerPackage(newest.Path)) return;
        _pending = new PendingInstall(newest.Release, newest.Path);
    }

    /// <summary>Stops every server using the folder: ours via its console, others by typing "stop" into theirs.</summary>
    private async Task<bool> EnsureServerStoppedAsync(string serverDir, string? action = null, IReadOnlyCollection<string>? alreadyWarnedAbout = null)
    {
        if (_server.IsRunning && !await StopServerAsync(action, alreadyWarnedAbout)) return false;
        return await StopExternalServersAsync(serverDir);
    }

    /// <summary>Stops the servers using the folder that BDS Manager didn't start, after asking.</summary>
    /// <param name="forInstall">Whether it is stopped for an install (as the question then says), or for something else, such as an import.</param>
    private async Task<bool> StopExternalServersAsync(string serverDir, bool forInstall = true)
    {
        foreach (var (process, locationKnown) in _server.FindExternalServers(serverDir))
        {
            using var owned = process;
            if (Ask((locationKnown
                        ? T($"{ServerInstaller.ServerExe} (process {process.Id}) is running from this server folder, but was not started by BDS Manager.")
                        : T($"{ServerInstaller.ServerExe} (process {process.Id}) is running, but was not started by BDS Manager. Its folder could not be checked; it may be running as administrator.")) +
                    T("\n\nStop it safely by sending it the \"stop\" command?")) != DialogResult.Yes)
                return false;

            Log($"Sending \"stop\" to process {process.Id}…");
            var sent = ConsoleCommandSender.TrySend(process.Id, "stop");
            if (sent && await ServerController.WaitForExitAsync(process, StopTimeout))
            {
                Log($"Process {process.Id} stopped.");
                continue;
            }

            var problem = sent
                ? T($"The server (process {process.Id}) did not stop within {StopTimeout.TotalSeconds:N0} seconds.")
                : T($"BDS Manager could not send the stop command to process {process.Id}. " +
                    $"It may be running as administrator or as a service.");
            if (Ask(problem + "\n\n" + (forInstall
                    ? T("Force it to close? Anything not yet saved may be lost.\n\nChoose No to cancel the install and stop the server yourself.")
                    : T("Force it to close? Anything not yet saved may be lost.\n\nChoose No to cancel and stop the server yourself.")), MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;

            try
            {
                process.Kill(entireProcessTree: true);
                await ServerController.WaitForExitAsync(process, TimeSpan.FromSeconds(15));
                Log($"Process {process.Id} was force-closed.");
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Error(T($"Could not close process {process.Id}: {ex.Message}"));
                return false;
            }
        }
        return true;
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
        if (Elsewhere)
        {
            ApplyWaitingPermissions();
            return;
        }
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
                var world = string.IsNullOrEmpty(name) ? T("(not set)") : name;
                var seedText = string.IsNullOrEmpty(seed) ? T("random") : seed;
                text = string.IsNullOrEmpty(name) || (exists && LevelDat.IsCreated(Path.Combine(ServerDirectory!, "worlds", name)))
                    ? T($"{world}   (seed: {seedText})")
                    : exists ? T($"{world}   (seed: {seedText}, created on next start)")
                    : T($"None. The server creates \"{world}\" the next time it starts."); // deleted, or never made
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                text = T($"Could not read {ServerProperties.FileName}");
            }
        }
        _worldValue.Text = text;
        _newWorldButton.Enabled = !Occupied && PropertiesPath is { } p && File.Exists(p);
        RefreshWorldList();
        RefreshBackupUi();
        RefreshPlayers();
        if (_tabs.SelectedTab == _addonsTab) RefreshAddons(); // else when the page is opened
        RefreshAdvanced();
    }

    // ───────────────────────────── Server control ─────────────────────────────

    /// <summary>
    /// Starts the server after checking the firewall rules. <paramref name="interactive"/> is false for starts nobody
    /// asked for just now (after an automatic update): those don't wait for an answer about the firewall.
    /// </summary>
    /// <param name="askFirewall">False if it starts for a world: the firewall rules are about the instance, so there is no question about them then.</param>
    private async void StartServer(bool interactive = true, bool askFirewall = true)
    {
        try
        {
            await ForAsync(Here, () => StartServerAsync(interactive, askFirewall: askFirewall));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log($"Could not start the server: {ex.Message}");
        }
    }

    private async Task StartServerAsync(bool interactive, bool showPorts = true, bool askFirewall = true)
    {
        if (_server.IsRunning || _startChecking) return;
        _crashRestartAt = null;
        if (interactive) _crashRestarts.Reset();
        if (!CanStartHere(out var dir)) return;
        if (interactive && !WorldReadyForStart()) return;

        _startChecking = true;
        RefreshServerState();
        bool go, connected;
        try
        {
            connected = await AdapterReadyForStartAsync(interactive);
            go = connected && PortsReadyForStart(interactive) && await FirewallReadyForStartAsync(Path.Combine(dir, ServerInstaller.ServerExe), interactive && askFirewall);
        }
        finally
        {
            _startChecking = false;
        }
        if (!connected)
        {
            RefreshServerState();
            if (!_exiting) RefuseStartWithoutAdapter(interactive);
            return;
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
            if (_history == null) OpenHistory();
            if (_restartSchedule == null) ApplyDailyRestart();
            Here.StartedWith = new Dictionary<string, string>(KnownProperties(), StringComparer.OrdinalIgnoreCase);
            Here.AdvancedChanged = false;
            _server.Start(dir);
            ApplyBackupSchedule();
            Log($"Server started (process {_server.ProcessId}, instance \"{HereName}\").");
            _appLog.Info(interactive ? "Server started" : "Server started automatically");
            if (interactive && showPorts) ShowStartPorts();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"Could not start the server: {ex.Message}");
            _appLog.Error("Server could not start");
            Error(T($"Could not start the server.\n\n" + $"{ex.Message}"));
        }
        RefreshServerState();
    }

    /// <summary>
    /// True if the server has a world to start with. When all its worlds were deleted, the server would quietly make one from
    /// the settings left behind, so the user is asked to create one in the New World window instead.
    /// </summary>
    private bool WorldReadyForStart()
    {
        if (WorldsDirectory is not { } worlds || !Directory.Exists(worlds)) return true; // a new server: it makes its first world
        if (LevelDat.ListWorlds(worlds).Count > 0 || NewWorlds.Names(_settings.NewWorlds, worlds).Count > 0) return true;

        ShowMainWindow();
        var create = new TaskDialogButton(T("New World…"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Caption = T("BDS Manager: Worlds"),
            Heading = T($"\"{HereName}\" has no worlds"),
            Text = T("All worlds of this instance were deleted. Create a new world to start the server with: you choose its name, game mode, difficulty and seed."),
            Icon = TaskDialogIcon.Information,
            Buttons = { create, TaskDialogButton.Cancel },
            DefaultButton = create,
            AllowCancel = true,
        });
        if (answer == create) CreateNewWorld(afterSetUp: true);
        else Log("The server was not started: it has no worlds.");
        return false;
    }

    /// <summary>True if the server folder has bedrock_server.exe and it isn't already running outside BDS Manager.</summary>
    private bool CanStartHere(out string dir)
    {
        dir = ServerDirectory ?? "";
        if (ServerDirectory == null || !File.Exists(Path.Combine(dir, ServerInstaller.ServerExe)))
        {
            ShowMainWindow();
            Info(T($"There is no {ServerInstaller.ServerExe} in the server folder yet. Download and install the server first."));
            return false;
        }

        var others = _server.FindExternalServers(dir);
        var alreadyRunning = others.Any(o => o.LocationKnown);
        foreach (var o in others) o.Process.Dispose();
        if (alreadyRunning)
        {
            ShowMainWindow();
            Info(T("This server is already running outside BDS Manager."));
            return false;
        }
        return true;
    }

    /// <summary>
    /// Stops the server BDS Manager runs. <paramref name="action"/> says what the stop is for ("Installing version …"),
    /// for the warning shown when players are online. False if the user cancelled or the server didn't stop.
    /// </summary>
    private Task<bool> StopServerAsync(string? action = null, IReadOnlyCollection<string>? alreadyWarnedAbout = null) =>
        ForAsync(Here, () => StopThisServerAsync(action, alreadyWarnedAbout));

    /// <summary>
    /// A server whose world is being backed up is not stopped, whatever asks for it: the backup reads the world from the
    /// running server, and would be cut off or left incomplete. True if it was refused, which is said once.
    /// </summary>
    private bool StopRefusedForBackup(InstanceRun run)
    {
        if (run.Backup is not { } backup || !run.Server.IsRunning) return false;
        Log($"The server of \"{backup.Instance}\" was not stopped: its world \"{backup.World}\" is being backed up.");
        Info(T($"The world \"{backup.World}\" of \"{backup.Instance}\" is being backed up, so its server can't be stopped now. It can be stopped when the backup has finished."));
        return true;
    }

    private async Task<bool> StopThisServerAsync(string? action, IReadOnlyCollection<string>? alreadyWarnedAbout)
    {
        if (!_server.IsRunning) return true;
        if (StopRefusedForBackup(Here))
        {
            RefreshServerState();
            return false;
        }
        if (!ConfirmDisconnectingPlayers(action, alreadyWarnedAbout))
        {
            Log("Stopping the server was cancelled, because players are online.");
            RefreshServerState();
            return false;
        }
        Log("Stopping the server (saving worlds)…");
        var stopped = _server.StopAsync(StopTimeout);
        RefreshServerState(); // it is stopping
        if (await stopped)
        {
            if (_server.QuitCorrectly)
            {
                Log("The server saved and closed its world, and quit correctly.");
                _appLog.Info("Server stopped: world saved and closed, quit correctly");
            }
            else
            {
                // It has exited, so there is nothing left to wait for: but it is said, so that it can be looked into.
                Log("The server stopped, but it did not report \"Quit correctly\". Check its log before relying on the last minutes of the world.");
                _appLog.Warning("Server stopped without reporting \"Quit correctly\"");
            }
            return true;
        }

        ShowMainWindow();
        if (Ask(T($"The server did not stop within {StopTimeout.TotalSeconds:N0} seconds.\n\n" +
                  $"Force it to close? Anything not yet saved may be lost."), MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            RefreshServerState();
            return false;
        }
        _server.Kill();
        Log("Server was force-closed.");
        _appLog.Warning("Server was force-closed: it did not stop in time");
        return true;
    }

    private void SendConsoleCommand()
    {
        var typed = _commandBox.Text.Trim();
        if (typed.Length == 0) return;
        var entered = typed;
        if (_commandKind == CommandKind.Console && ConsoleInput.Setting(typed, _advancedKnown) is var (option, value))
        {
            SetFromConsole(option, value);
            _commandHistory.Add(entered);
            return;
        }
        var kind = _commandKind;
        var to = kind is CommandKind.Console or CommandKind.Say ? null : _commandTo;
        // "@Steve hello" is for Steve alone. A "say" can't be for one player, so it is whispered then.
        if (kind != CommandKind.Console && ConsoleInput.Addressed(typed, _players.OnlineNames) is var (name, message))
        {
            if (message.Length == 0) return; // the message is still to be typed
            (to, typed) = (name, message);
            if (kind == CommandKind.Say) kind = CommandKind.Whisper;
        }
        if (to != null && _server.IsRunning && !_players.OnlineNames.Contains(to))
        {
            Log($"{to} is not online, so the message was not sent. Choose who it is for again.");
            return;
        }
        var colour = kind == CommandKind.Console ? null : _commandColour; // a command is sent as typed
        var command = ConsoleInput.Command(kind, typed, colour, to);
        // A tellraw or a title is for the players who are there: with nobody online the server only reports an error.
        if (to == null && kind is CommandKind.Whisper or CommandKind.Tellraw or CommandKind.Title && _server.IsRunning && _players.OnlineCount == 0)
        {
            Log("No players are online, so the message was not sent to the game.");
            DiscordConsoleCommand(kind == CommandKind.Whisper ? ConsoleInput.Command(CommandKind.Say, typed, colour) : command);
            _commandHistory.Add(entered);
            _commandBox.Clear();
            return;
        }
        if (!_server.SendCommand(command))
        {
            Log("The server is not running under BDS Manager, so the command was not sent.");
            return;
        }
        Log($"> {command}");
        _commandHistory.Add(entered);
        // On Discord a tellraw or a title reads like a "say": the words, without the colour. A message for one player stays between the two.
        if (to == null) DiscordConsoleCommand(kind == CommandKind.Whisper ? ConsoleInput.Command(CommandKind.Say, typed, colour) : command);
        _commandBox.Clear();
    }

    private void OnServerOutput(string line)
    {
        var (refusedRule, quiet) = NoteGameRules(line);
        if (quiet) return; // only for the Game Rules page
        AppendServerLine(line);
        if (!refusedRule && ServerProblems.Parse(line, DateTime.Now) is { } problem) ReportServerProblem(problem);
        var firstTime = IsFirstTime(line);
        NoteVisit(line); // before the list of players is shown again
        RememberPlayer(line);
        // Who is on: for automatic installs (how long nobody has been on) and the players count under the server folder.
        if (_players.OnLine(line, DateTime.Now))
        {
            RefreshExeStatus();
            ReloadPlayersPanel();
            DiscordPlayer(line, firstTime);
        }
        if (LoadedWorldLine().Match(line) is { Success: true } level) _loadedWorld = level.Groups["name"].Value.Trim(); // "Level Name: Bedrock level"
        if (line.Contains("Level Name:", StringComparison.Ordinal))
        {
            ShowWorldStatus();
            ShowAddonWorld();
        }
        if (line.Contains("Server started", StringComparison.OrdinalIgnoreCase))
        {
            RefreshWorld(); // the world folder now exists
            RefreshExeStatus();
            RefreshGameRules();
            DiscordServerOnline();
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

    /// <param name="backups">False while the window is made: the backups are read after it is on screen (see ReadBackupsAfterStartAsync).</param>
    private void RefreshAll(bool backups = true)
    {
        if (Elsewhere) return;
        RefreshVersions();
        RefreshServerState();
        RefreshWorld();
        RefreshInternet();
        if (backups) RefreshBackupList();
    }

    private void RefreshVersions()
    {
        SyncInstalledVersionFromExe();
        if (Elsewhere)
        {
            if (_pending != null && Version.TryParse(_settings.InstalledVersion, out var has) && has >= _pending.Release.Version) _pending = null;
            return;
        }
        _installedValue.Text = InstalledText ??
            (ServerDirectory == null ? "—" :
                          File.Exists(Path.Combine(ServerDirectory, ServerInstaller.ServerExe)) ? T("Unknown (start the server once to detect it)") :
             T($"Not installed (no {ServerInstaller.ServerExe} in the server folder)"));
        _latestValue.Text = _latest == null ? T("Not checked yet") :
            _latest.DisplayText +
            (!IsUpdateAvailable() ? "" :
                                _autoInstallTarget != null && AutoInstallOn ? T($"   ← update available; installs automatically when no players have been on for {_settings.AutoInstallQuietTime}") :
                T("   ← update available"));
        _updateButton.Text = IsUpdateAvailable() ? T("Update Available") : T("Check for Updates"); // either way it checks, then offers the update
        ShowUpdateSummary();
        _latestValue.ForeColor = IsUpdateAvailable() ? Ore.Green : Ore.Text;
        ShowTrayText();

        // A postponed download stays installable until that version (or newer) is installed.
        if (_pending != null && Version.TryParse(_settings.InstalledVersion, out var installed) &&
            installed >= _pending.Release.Version)
            _pending = null;
        var pendingText = _pending == null ? "" : T($"Install downloaded {_pending.Release.DisplayText}");
        _installPendingButton.Text = _trayInstallPending.Text = pendingText;
        _installPendingButton.Visible = _trayInstallPending.Visible = _pending != null;
    }

    private void RefreshServerState()
    {
        RefreshInstances();
        if (Elsewhere) return;
        var running = _server.IsRunning;
        _serverValue.Text = running ? T($"Running (process {_server.ProcessId})") : T("Not running under BDS Manager");
        _serverValue.ForeColor = running ? Ore.Green : Ore.Text;
        ShowWorldStatus();
        ShowAddonWorld();
        RefreshGameRules();
        RefreshAdvanced();
        _sendButton.Enabled = _commandBox.Enabled = _commandKindButton.Enabled = _commandColourButton.Enabled = _commandToButton.Enabled = running;
        _newInstanceButton.Enabled = !Occupied && !_startChecking; // also while a world of the open one is backed up
        _manageInstancesButton.Enabled = !OpenBlocked;
        _resetSettingsButton.Enabled = _restoreSettingsButton.Enabled = !_busy && ServerDirectory != null;
        RefreshExeStatus();
        RefreshAbout(); // only while the About page is shown
    }

    /// <param name="process">What it is busy with, for the log of BDS Manager itself ("Update BDS"): no instance or world names.</param>
    /// <param name="ofBackup">It is the backup itself that starts or has ended.</param>
    private void SetBusy(bool busy, string? process = null, bool ofBackup = false)
    {
        // A backup keeps its instance busy until it ends. Other work that goes on beside it neither takes that over nor ends it.
        if (Here.Backup != null && !ofBackup) return;
        if (Here.AppProcess is { } running && (!busy || process != null))
        {
            _appLog.End(running);
            Here.AppProcess = null;
        }
        if (busy && process != null) Here.AppProcess = _appLog.Begin(process);
        _busy = busy;
        if (Elsewhere)
        {
            RefreshServerState();
            RefreshInternet();
            return;
        }
        _updateButton.Enabled = _trayUpdate.Enabled = !busy;
        _installPendingButton.Enabled = _trayInstallPending.Enabled = !busy;
        if (!busy && _progress.Style == ProgressBarStyle.Marquee) SetStatus(_progressLabel.Text);
        RefreshServerState();
        RefreshWorld(); // also re-reads server.properties after an install
        RefreshInternet();
    }

    private void SetStatus(string text, bool marquee = false, int? percent = null)
    {
        if (Elsewhere) return; // the updater on the Server page is about the open instance
        _newInstanceWindow?.Status(text, marquee, percent);
        _progressLabel.Text = text;
        ShowUpdateSummary();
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

    /// <summary>Opens Data\logs, with the folders "content" and "BDS-Manager logs", in File Explorer.</summary>
    private static void OpenLogsRoot()
    {
        Directory.CreateDirectory(LogsRoot);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogsRoot}\"") { UseShellExecute = true })?.Dispose();
    }

    private void AppendLog(string line)
    {
        WriteActivity(line);
        ShowConsoleLine(line);
    }

    /// <summary>To the log file. It has the lines of every instance, so each says whose it is.</summary>
    private void WriteActivity(string line) => _activityLog.Write(AllInstances.Count > 1 && Here.Instance is { } instance ? $"[{instance.Name}] {line}" : line);

    private void ShowConsoleLine(string line)
    {
        Here.AddToConsole(line);
        SendWebConsoleLine(line); // to the web pages too, while the web server runs
        if (Elsewhere) return;
        if (_logBox.TextLength > MaxLogChars)
        {
            var all = Here.Console; // has this line already
            _logBox.ShowAll(all[^Math.Min(all.Length, MaxLogChars / 2)..]);
            return;
        }
        _logBox.AddLine(line);
    }

    // ───────────────────────────── Log file and server warnings ─────────────────────────────

    /// <summary>The activity and server console on the disk: Data\logs\content\yyyy-MM-dd.log.</summary>
    private readonly ActivityLog _activityLog = new(Path.Combine(LogsRoot, InstanceLogs.ContentFolder));

    /// <summary>Data\logs: "content" with the logs of the instances and worlds, and "BDS-Manager logs" with that of BDS Manager itself.</summary>
    private static string LogsRoot => Path.Combine(AppSettings.AppDataDirectory, "logs");

    /// <summary>The log of BDS Manager itself (logs\BDS-Manager logs): its starts and stops and its processes, no instance or world data.</summary>
    private readonly AppLog _appLog = new(LogsRoot);
    private ServerWarningsForm? _warningsForm;

    /// <summary>
    /// Adds a WARN or ERROR line from the server to the warnings window, and shows the window unless the user chose
    /// to ignore it until the server is started again.
    /// </summary>
    private void ReportServerProblem(ServerProblem problem)
    {
        if (_emptyAllowlist.Includes(problem, out var complete))
        {
            // Not while the server only runs for a moment to create its files: it is said again when it really starts.
            if (complete && !_busy) BeginInvoke((Action)(async () => await WarnEmptyAllowlistAsync()));
            return;
        }
        _warningsForm ??= new ServerWarningsForm(_appIcon, _activityLog.Directory, () =>
        {
            foreach (var run in _runs.Values) run.WarningsIgnored = true;
            Log("Server warnings and errors won't open a window again until the server is next started. They are still logged here.");
        });
        _warningsForm.Add(RunningRuns.Count > 1 ? problem with { Message = $"[{HereName}] {problem.Message}" } : problem, HereMark);
        if (_warningsIgnored || _warningsForm.Visible) return;
        if (_portsWindow is { IsDisposed: false, Visible: true }) _ = ShowWarningsAfterPortsAsync();
        else _warningsForm.Show();
    }

    /// <summary>A new run of the server: earlier warnings are cleared, and the window can open again.</summary>
    private void ResetServerProblems()
    {
        _warningsIgnored = false;
        _emptyAllowlist.Reset();
        if (RunningRuns.Count > 0) return; // those of another server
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

    private static OrePage TabWith(string title, string[] icon, params Control[] groups)
    {
        var page = new OrePage(title, icon);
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
            c.Anchor = AnchorStyles.Left; // centred on the line
            row.Controls.Add(c);
        }
        return row;
    }

    /// <summary>Makes the text boxes and drop-downs on a line as high as its buttons, so their edges line up.</summary>
    private static void SameHeight(Control line)
    {
        line.Layout += (_, _) =>
        {
            if (line.Controls.OfType<OreButton>().FirstOrDefault() is not { } button) return;
            foreach (Control c in line.Controls)
            {
                if (c is OreComboBox box) box.SetBoxHeight(button.Height);
                else if (c is OreTextBox && c.Height != button.Height) c.Height = button.Height;
            }
        };
    }

    private static TableLayoutPanel Grid(int columns) =>
        new() { ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

    private static OreSection Group(string title, Control content)
    {
        var group = new OreSection
        {
            Text = title,
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        group.Controls.Add(content);
        return group;
    }

    private static Label NameLabel(string text) =>
        new() { Text = text, AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 4, 14, 4) };

    private static Label ValueLabel() =>
        new() { AutoSize = true, Margin = new Padding(3, 5, 3, 4) };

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
            ?? throw new InvalidOperationException(T("The app icon resource is missing."));
        return size is { } s ? new Icon(stream, s) : new Icon(stream);
    }
}
