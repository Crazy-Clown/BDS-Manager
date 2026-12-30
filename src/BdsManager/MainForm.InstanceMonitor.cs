namespace BdsManager;

// Instance Management on the Server page: every instance with its server. And the list that the Server
// Actions button opens, and the same in the menu of the tray icon.
public sealed partial class MainForm
{
    private readonly InstanceCards _instanceCards = new();
    private readonly Label _monitorEmpty = PlainLabel(T("There are no instances yet."));
    private OreSection? _monitorSection;
    private ServerActionsPopup? _actionsPopup;

    private OreSection BuildInstanceMonitor()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_monitorEmpty);
        grid.Controls.Add(_instanceCards);
        _instanceCards.StartClicked += i => For(RunOf(i), () => StartServer());
        _instanceCards.StopClicked += async i => await ForAsync(RunOf(i), () => StopServerAsync());
        _instanceCards.RestartClicked += async i => await ForAsync(RunOf(i), RestartServerAsync);
        _instanceCards.OpenClicked += async i => await ShowInstanceAsync(i);
        _instanceCards.MoveRequested += MoveInstance;
        _instanceCards.PageClicked += async (i, page) => await ShowPageOfAsync(i, page);
        _instanceCards.UpdateClicked += async i => await UpdateInstanceAsync(i);
        _instanceCards.ManageClicked += async i => await ManageInstancesAsync(i);
        _instanceCards.ColourClicked += i =>
        {
            if (_instanceCards.SwatchOf(i) is { } swatch) ColourPalette.Open(swatch, i.Colour ?? -1, colour => SetInstanceColour(i, colour));
        };
        return _monitorSection = Group(T("Instance Management"), grid);
    }

    /// <summary>The Restart button of an instance: stops its server safely, after asking if players are online, and starts it again.</summary>
    private Task RestartServerAsync() => RestartServerAsync(null);

    /// <param name="alreadyWarnedAbout">The players the user knows will be disconnected.</param>
    private async Task RestartServerAsync(IReadOnlyCollection<string>? alreadyWarnedAbout)
    {
        if (!_server.IsRunning || _server.IsStopping || _busy || _startChecking) return;
        var here = Here;
        here.Restarting = true; // its button stays, greyed out, until the server is up again
        SetBusy(true, "Restart server");
        bool stopped;
        try { stopped = await StopServerAsync(T("Restarting the server"), alreadyWarnedAbout); }
        finally { SetBusy(false); }
        if (stopped && !_exiting) StartServer(interactive: false);
        else here.Restarting = false;
        RefreshInstances();
    }

    private void SetInstanceColour(Instance instance, int colour)
    {
        if (instance.Colour == colour) return;
        instance.Colour = colour;
        SaveSettings();
        ShowInstanceList();
    }

    /// <summary>After names, colours, labels or the instances themselves changed: everything that lists them.</summary>
    private void ShowInstanceList()
    {
        RefreshInstances();
        BuildNetworkSections();
        RefreshBackupList();
        ShowDiscord();
        RefreshAbout();
    }

    // ───────────────────────────── The menu of the tray icon ─────────────────────────────

    private readonly List<ToolStripItem> _trayServers = [];

    /// <summary>Each time the menu opens: Start or Stop for every instance, in its colour, and for all at once if there are several.</summary>
    private void ShowTrayServers(ContextMenuStrip menu) => For(null, () =>
    {
        foreach (var old in _trayServers)
        {
            menu.Items.Remove(old);
            (old as ToolStripMenuItem)?.Image?.Dispose();
            old.Dispose();
        }
        _trayServers.Clear();
        var all = AllInfo;
        foreach (var info in all)
        {
            var (instance, name) = (info.Instance, info.Name);
            var text = all.Count == 1 ? info.Running ? T("Stop Server") : T("Start Server") : info.Running ? T($"Stop \"{name}\"") : T($"Start \"{name}\"");
            var square = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(square)) InstanceColours.Paint(g, info.Colour, new Rectangle(1, 1, 14, 14), 1);
            var item = new ToolStripMenuItem(text.Replace("&", "&&"), square) { Enabled = info.Running ? info.CanStop : info.CanStart };
            if (info.Running) item.Click += async (_, _) => await ForAsync(RunOf(instance), () => StopServerAsync());
            else item.Click += (_, _) => For(RunOf(instance), () => StartServer());
            _trayServers.Add(item);
        }
        if (all.Count > 1)
        {
            var (start, stop) = (new ToolStripMenuItem(T("Start All")) { Enabled = all.Any(i => i.CanStart) }, new ToolStripMenuItem(T("Stop All")) { Enabled = all.Any(i => i.CanStop) });
            start.Click += async (_, _) => await ForAsync(null, StartAllAsync);
            stop.Click += async (_, _) => await ForAsync(null, StopAllNowAsync);
            _trayServers.AddRange([start, stop]);
        }
        var at = menu.Items.IndexOf(_trayServersEnd);
        foreach (var item in _trayServers) menu.Items.Insert(at++, item);
    });

    // ───────────────────────────── Server Actions ─────────────────────────────

    /// <summary>The point is on the window but outside what is inside it: its title bar (or its frame).</summary>
    internal static bool OnTitleBar(Rectangle window, Rectangle client, Point at) => window.Contains(at) && !client.Contains(at);

    private void ShowServerActions()
    {
        var popup = new ServerActionsPopup(DeviceDpi);
        popup.StartClicked += i => For(RunOf(i), () => StartServer());
        popup.StopClicked += async i => await ForAsync(RunOf(i), () => StopServerAsync());
        popup.RestartClicked += async i => await ForAsync(RunOf(i), RestartServerAsync);
        popup.StartAllClicked += async () => await StartAllAsync();
        popup.StopAllClicked += async () => await StopAllNowAsync();
        popup.RestartAllClicked += async () => await RestartAllAsync();
        popup.AutoStartChanged += SetAutoStart;
        popup.WindowsStartChanged += on => _windowsStartBox.Checked = on;
        // It stays under its button when the window is moved, instead of being left behind on the screen; minimised, it closes.
        void Follow(object? sender, EventArgs e)
        {
            if (!popup.Visible) return;
            if (WindowState == FormWindowState.Minimized) { popup.Close(); return; }
            var at = _actionsButton.PointToScreen(new Point(0, _actionsButton.Height + 2));
            if (popup.Location != at) popup.Location = at;
        }
        Move += Follow;
        Resize += Follow;
        // A click on the window's title bar, to drag the window, leaves it open: it then moves with the window. A click
        // anywhere else closes it as before.
        popup.Closing += (_, e) =>
        {
            if (e.CloseReason is ToolStripDropDownCloseReason.AppClicked or ToolStripDropDownCloseReason.AppFocusChange
                && OnTitleBar(Bounds, RectangleToScreen(ClientRectangle), MousePosition) && WindowState != FormWindowState.Minimized)
                e.Cancel = true;
        };
        popup.Closed += (_, _) =>
        {
            Move -= Follow;
            Resize -= Follow;
            if (_actionsPopup == popup) _actionsPopup = null;
            BeginInvoke(popup.Dispose);
        };
        ShowWindowsStart(); // it may have been changed in Task Manager
        popup.Show(AllInfo, _windowsStartBox.Checked);
        _actionsPopup = popup;
        popup.Show(_actionsButton, new Point(0, _actionsButton.Height + 2));
    }

    /// <summary>
    /// Restarts every server that runs, all at the same time. Players online on any of them are asked about once, with
    /// their names, before any server is stopped.
    /// </summary>
    private async Task RestartAllAsync()
    {
        var runs = AllInfo.Where(i => i.Running && i.Process != null && i.CanRestart).Select(i => RunOf(i.Instance)).ToList();
        if (runs.Count == 0) return;
        if (!ConfirmDisconnecting(runs, T("Restarting the servers")))
        {
            Log("Restart All was cancelled, because players are online.");
            return;
        }
        var warned = OnlineOn(runs).Select(p => p.Name).ToList();
        Log($"Restart All: restarting {runs.Count} server(s): {InstanceNames(runs)}.");
        await Task.WhenAll(runs.Select(run => ForAsync(run, () => RestartServerAsync(warned))));
    }

    /// <summary>Starts every server that is stopped, one after the other, so each can check its ports against those before it.</summary>
    private async Task StartAllAsync()
    {
        foreach (var instance in AllInfo.Where(i => i.CanStart).Select(i => i.Instance))
            await ForAsync(RunOf(instance), async () =>
            {
                try { await StartServerAsync(interactive: true, showPorts: false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Log($"Could not start the server: {ex.Message}"); }
            });
    }

    private async Task StopAllNowAsync()
    {
        foreach (var run in _runs.Values) run.CrashRestartAt = null; // one that was about to start again stays stopped too
        await StopAllAsync(T("Stopping all servers"));
        RefreshInstances();
    }

    private void SetAutoStart(Instance instance, bool on)
    {
        // The switch in Server Actions is "Auto Start Instance on BDS Manager Launch" of that instance.
        For(RunOf(instance), () => SetStartOnLaunch(on));
    }

    /// <summary>
    /// At sign-in to Windows, while "Auto start configured instances…" is on: the instances with Auto start, and those whose
    /// servers ran when BDS Manager last ended without being closed as usual (a crash, or Windows going down). After an update
    /// of BDS Manager: the ones that ran before it.
    /// </summary>
    private void StartAfterLaunch()
    {
        var before = AllInstances.Where(i => _main.StartAfterUpdate.Contains(i.Name)).ToList();
        if (_main.StartAfterUpdate.Count > 0)
        {
            _main.StartAfterUpdate = [];
            SaveSettings();
        }
        var wereRunning = _main.RunningNow.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (before.Count == 0)
            before = [.. AllInstances.Where(i => Instances.HasServer(i.Folder) && For(RunOf(i), () => _settings.RestartAfterCrash
                && (_settings.StartOnLaunch || wereRunning.Contains(i.Name))))];
        if (before.Count == 0) Log("No server was started: none has Auto start on, and none was running when BDS Manager last ended unexpectedly.");
        else Log($"Auto start: starting {before.Count} server(s) ({string.Join(", ", before.Select(i => i.Name))}).");
        _appLog.Info(before.Count == 0 ? "Auto start: no server to start" : $"Auto start: starting {before.Count} server(s)");
        foreach (var each in before) For(RunOf(each), () => StartServer(interactive: false));
    }

    /// <summary>Whether <see cref="NoteRunning"/> keeps the list: not before the servers that ran last time have been looked at, nor while closing.</summary>
    private bool _runningNoted;

    /// <summary>Keeps <see cref="AppSettings.RunningNow"/>: the instances whose servers run under BDS Manager now.</summary>
    private void NoteRunning()
    {
        if (!_runningNoted) return;
        List<string> names = [.. RunningRuns.Select(r => r.Instance!.Name).Order(StringComparer.OrdinalIgnoreCase)];
        if (names.SequenceEqual(_main.RunningNow, StringComparer.OrdinalIgnoreCase)) return;
        _main.RunningNow = names;
        SaveSettings();
    }

    /// <summary>"Auto Start Instance on BDS Manager Launch": BDS Manager was opened by hand, and the servers of the instances that have it on are started.</summary>
    private void StartOnLaunch()
    {
        var all = AllInstances.Where(i => Instances.HasServer(i.Folder) && !RunOf(i).Server.IsRunning && For(RunOf(i), () => _settings.StartOnLaunch)).ToList();
        if (all.Count == 0) return;
        Log($"Auto Start Instance on BDS Manager Launch: starting {all.Count} server(s) ({string.Join(", ", all.Select(i => i.Name))}).");
        _appLog.Info($"Auto start on launch: starting {all.Count} server(s)");
        foreach (var each in all) For(RunOf(each), () => StartServer(interactive: false));
    }

    private static string InstanceNames(IEnumerable<InstanceRun> runs) => string.Join(", ", runs.Select(r => $"\"{r.Instance!.Name}\""));

    /// <summary>Stops every server at the same time, after asking about the players online. False if one still runs.</summary>
    private Task<bool> StopAllAsync(string action, IReadOnlyCollection<string>? alreadyWarnedAbout = null, bool quitting = false, Action? begins = null) =>
        StopRunsAsync(RunningRuns, action, alreadyWarnedAbout, quitting, begins);

    private StoppingWindow? _stoppingWindow;

    /// <summary>How long stopping the servers may take before the pop-up with the dots is shown: no time at all, it comes up at once.</summary>
    internal static TimeSpan StoppingShownAfter { get; set; } = TimeSpan.Zero;

    /// <summary>The window with the dots, while the servers are stopped to quit. Only over a window that is on the screen.</summary>
    internal bool StoppingShown => _stoppingWindow is { Shown: true };

    /// <summary>The same for some of the servers: the others go on running.</summary>
    /// <param name="quitting">BDS Manager closes afterwards: the window is blurred behind a pop-up with moving dots until the servers have stopped, if that takes more than a moment.</param>
    /// <param name="begins">Called once nothing is asked any more.</param>
    private async Task<bool> StopRunsAsync(IReadOnlyList<InstanceRun> running, string action, IReadOnlyCollection<string>? alreadyWarnedAbout = null, bool quitting = false, Action? begins = null)
    {
        if (running.Count == 0) return true;
        if (running.FirstOrDefault(r => r.Backup != null) is { } backedUp && StopRefusedForBackup(backedUp)) return false; // before anything is asked
        if (!ConfirmDisconnecting(running, action, alreadyWarnedAbout))
        {
            Log("Stopping the servers was cancelled, because players are online.");
            return false;
        }
        begins?.Invoke();
        var stopping = Task.WhenAll(running.Select(run => ForAsync(run, () => StopServerAsync(action, [.. run.Players.OnlineNames]))));
        // The pop-up comes up at once, so it is clear right away that the click was taken and the servers are being stopped.
        if (quitting && await Task.WhenAny(stopping, Task.Delay(StoppingShownAfter)) != stopping
            && Visible && WindowState != FormWindowState.Minimized && !IsDisposed)
        {
            _stoppingWindow = new StoppingWindow(this, running.Count, _appIcon);
            _stoppingWindow.Open();
        }
        var stopped = await stopping;
        var all = stopped.All(s => s);
        // Stopped: it stays until the program closes. Not stopped: BDS Manager stays open, and can be used again.
        if (!all && _stoppingWindow is { } window)
        {
            _stoppingWindow = null;
            window.Done();
            window.Dispose();
        }
        return all;
    }

    // ───────────────────────────── What is shown ─────────────────────────────

    /// <summary>server.properties of the instance at hand, read again only when the file changes. Empty if there is none.</summary>
    private Dictionary<string, string> KnownProperties()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return [];
        try
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (Here.Properties is { } known && known.Path == path && known.Written == written) return known.Values;
            var values = ServerProperties.Read(path);
            Here.Properties = (path, written, values);
            return values;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Here.Properties?.Values ?? []; }
    }

    private InstancePorts PortsHere() => InstancePorts.Of(KnownProperties());

    private InstanceInfo InfoOf(Instance instance) => For(RunOf(instance), () =>
    {
        if (!Here.VersionLookedUp && InstalledText == null && Instances.HasServer(instance.Folder)) _settings.InstalledVersion = DetectInstalledVersion(instance.Folder);
        Here.VersionLookedUp = true;
        var (state, colour) = StateText();
        var running = _server.IsRunning;
        var up = running && _server.HasStarted;
        var world = running && _loadedWorld is { } loaded ? loaded : KnownProperties().TryGetValue(ServerProperties.LevelName, out var name) && name.Length > 0 ? name : "—";
        var (newer, known) = UpdateHere();
        var canRestart = up && !_busy && !_startChecking && !_server.IsStopping;
        // Restarted: up again, or it didn't start after all.
        if (Here.Restarting && (canRestart || (!running && !_busy && !_startChecking))) Here.Restarting = false;
        return new InstanceInfo(instance, instance.Name, InstanceColours.Of(instance), InstanceTags.Join(instance.Tags), world, PortsHere(), state, colour,
            Running: running || _external != null,
            CanStart: !running && !_busy && !_startChecking && _external == null && Instances.HasServer(instance.Folder),
            CanStop: running && !_busy && !_server.IsStopping,
            Process: running ? _server.ProcessId : _external?.Id,
            Players: up ? $"{_players.OnlineCount}" + (MaxPlayers() is { } max ? $"/{max}" : "") : null,
            IsOpen: instance == _main.CurrentInstance, Version: InstalledText,
            Update: newer, UpToDate: known && newer == null, CanUpdate: !_busy && !_startChecking, AutoStart: _settings.RestartAfterCrash, StartOnLaunch: _settings.StartOnLaunch,
            CanRestart: canRestart, Restarting: Here.Restarting,
            // From the click, through the checks before it, until the server says that it has started.
            Starting: _external == null && !Here.Restarting && (_startChecking || (running && !_server.HasStarted && !_server.IsStopping)));
    });

    private List<InstanceInfo> AllInfo => [.. AllInstances.Select(InfoOf)];

    private bool _instancesQueued;

    /// <summary>Shows the state of every instance: in the sidebar, in Instance Management and on the Network Settings page. Several calls at once are one.</summary>
    private void RefreshInstances()
    {
        if (_instancesQueued || !IsHandleCreated) return;
        _instancesQueued = true;
        BeginInvoke(() =>
        {
            _instancesQueued = false;
            if (IsDisposed) return;
            For(null, ShowInstances);
            SendWebInstances(); // the web pages show the cards too
        });
    }

    private void ShowInstances()
    {
        ShowAutoStart(); // one may have been added
        NoteRunning(); // for Auto start, if BDS Manager ends unexpectedly
        ShowRefreshInstances();
        ShowQuitText(); // one instance or more
        var all = AllInfo;
        ShowSidebar(all);
        _instanceCards.Show(all);
        var running = all.Count(i => i.Running);
        _monitorSection?.SetSummary(all.Count == 0 ? "" : T($"{running} of {all.Count} running"), running > 0 ? Ore.Green : Ore.Muted);
        _monitorEmpty.Visible = all.Count == 0;
        _instanceBar.Show(all);
        if (AboutShown) _aboutInstance.Show(all);
        _instanceBar.Visible = !SingleMode && all.Count > 0 && _tabs.SelectedTab is { } page && InstancePages.Contains(page.Icon);
        ShowRunningPorts(all);
        ShowInstancesOnServerPage(all);
        ShowRouterInstances(all);
    }

    /// <summary>The sidebar shows the state and the players of the open instance.</summary>
    private void ShowSidebar(IReadOnlyList<InstanceInfo> all)
    {
        var info = all.FirstOrDefault(i => i.IsOpen);
        var run = RunOf(info?.Instance);
        _exeDot.ForeColor = info?.StateColour ?? Ore.Muted;
        if (info != null && _exeBar.BackColor != info.Colour) _exeBar.BackColor = info.Colour;
        if (_exeBar.Visible != (info != null)) _exeBar.Visible = info != null;
        AlignExeBar();
        _exeState.Text = info == null ? T("No instance is open") : info.Name;
        _exeWorld.Text = info?.World;
        _exeWorld.Visible = info?.World is { Length: > 1 };
        var players = info?.Players is { } online ? T($"Players: {online}") : "";
        var preview = info != null && PreviewServers.Contains(_main.PreviewServers, info.Instance.Folder);
        var otherNames = all.Where(i => i.Running && !i.IsOpen).Select(i => i.Name).ToList();
        var others = otherNames.Count;
        var parts = new List<string>();
        if (info != null) parts.Add(info.StateColour == Ore.Red ? info.State : ShortState(run, info));
        if (players.Length > 0) parts.Add(players);
        if (preview) parts.Add(T("Preview server"));
        if (others > 0) parts.Add($"+{others}"); // the line has no room for more; the tip says what it means
        var more = others > 0 ? "\n\n" + T($"+{others} more running") + ":\n" + string.Join("\n", otherNames) : "";
        _exePlayers.Text = string.Join("  •  ", parts);
        _exePlayers.Lead = parts.Count > 0 && parts[0] == T("Online") ? parts[0] : ""; // in green, as "Up to date" in the instance panel
        _exePlayers.ForeColor = preview ? Ore.Orange : Ore.Muted;
        var names = run.Players.OnlineNames;
        _exePlayersTip.SetToolTip(_exePlayers, ((info?.Players == null ? "" : names.Count == 0 ? T("Nobody is online.") : T("Online now:\n") + string.Join("\n", names)) + more).Trim());
        _exePlayersTip.SetToolTip(_exeState, info == null ? "" : info.Name + "\n" + info.State + more);
        _exePlayersTip.SetToolTip(_exeWorld, info == null ? "" : T("World:") + " " + info.World);
        _scene.Day = run.Server is { IsRunning: true, HasStarted: true, IsStopping: false } || run.External is { Id: not null };

        BuildMetricSections();
        ShowActionsButton(all);
        _actionsPopup?.Show(all, _windowsStartBox.Checked);
        _stopAndQuitButton.Enabled = RunsAsService || !AnyOccupied; // with a backup running it asks what to do about it
    }

    /// <summary>
    /// The big button in the sidebar. Multi-Instance Mode: Server Actions. Single-Instance Mode: Start Server in green, or Stop
    /// Server in red while it runs. While no instance is open, in both: Create Instance, in green.
    /// </summary>
    private void ShowActionsButton(IReadOnlyList<InstanceInfo> all)
    {
        var none = _main.CurrentInstance == null;
        var only = SingleMode && !none ? all.FirstOrDefault(i => i.IsOpen) : null;
        var (text, name, kind) =
            none ? (T("CREATE INSTANCE"), T("Create Instance"), ButtonKind.Primary)
            : only is { Running: true, Starting: false } ? (T("STOP SERVER"), T("Stop Server"), ButtonKind.Destructive)
            : only != null ? (T("START SERVER"), T("Start Server"), ButtonKind.Primary)
            : (T("SERVER ACTIONS"), T("Server Actions"), ButtonKind.Caution);
        if (_actionsButton.Text != text) (_actionsButton.Text, _actionsButton.AccessibleName) = (text, name);
        if (_actionsButton.Kind != kind) _actionsButton.Kind = kind;
        _actionsButton.Busy = only is { Starting: true };
        _actionsButton.Enabled = none || (only != null ? only.Starting || (only.Running ? only.CanStop : only.CanStart) : all.Count > 0);
    }

    private async Task ActionsClickedAsync()
    {
        if (_main.CurrentInstance is not { } open) await (AllInstances.Count == 0 ? WelcomeAsync() : NewInstanceAsync()); // before the first, the welcome again
        else if (!SingleMode) ShowServerActions();
        else if (InfoOf(open) is { Starting: true }) return; // already on its way
        else if (InfoOf(open).Running) await ForAsync(RunOf(open), () => StopServerAsync());
        else For(RunOf(open), () => StartServer());
    }

    private static string ShortState(InstanceRun run, InstanceInfo info) =>
        !run.Server.IsRunning ? info.Running ? T("Outside BDS Manager") : T("Offline") : run.Server.IsStopping ? T("Stopping…") : run.Server.HasStarted ? T("Online") : T("Starting…");

    // ───────────────────────────── Ports at the start ─────────────────────────────

    /// <summary>
    /// Before a start: the ports must not be those of another server that runs, or of another program. With those of another
    /// server, for instance after its settings file was edited by hand, the instance is not started and the user is told
    /// which ports to change. With those of another program it gets free ports of its own.
    /// </summary>
    private bool PortsReadyForStart(bool interactive)
    {
        if (!SetMissingPorts()) return false;
        var mine = PortsHere();
        var (tcpInUse, udpInUse) = PortsInUse();
        var others = RunningRuns.Where(r => r != Here).Select(r => (r.Instance!.Name, Ports: For(r, PortsHere))).ToList();
        var clashes = others.Select(o => (o.Name, Ports: mine.ClashesWith(o.Ports))).Where(c => c.Ports.Count > 0).ToList();
        var byProgram = others.All(o => o.Ports.Tcp != mine.Tcp) && tcpInUse(mine.Tcp);
        if (clashes.Count == 0 && !byProgram) return true;
        if (clashes.Count > 0)
        {
            var name = Here.Instance?.Name ?? "";
            var shared = clashes.Select(c => $"\"{c.Name}\": {string.Join(", ", c.Ports)}").ToList();
            Log($"Not started: the ports are also used by another running server ({string.Join("; ", shared)}). Configure other ports for this instance.");
            if (interactive)
            {
                // Only the local network is shared: other ports wouldn't help, the switch does.
                var onlyLan = clashes.All(c => c.Ports.All(p => p == InstancePorts.ShownOnLan));
                var onlyRange = others.Any(o => mine.SharesRangeWith(o.Ports)) && !others.Any(o => mine.SharesPortWith(o.Ports));
                var listed = onlyLan ? string.Join(", ", clashes.Select(c => c.Name)) : string.Join("\n", shared);
                Prompt.Show(this, new TaskDialogPage
                {
                    Text = onlyLan
                        ? T($"\"{name}\" was not started: it shows itself on the local network, and so does another instance that is running ({listed}). Only one server at a time can do that.\n\nSwitch off \"Show on the Local Network\" for one of them, then start it again.")
                        : onlyRange
                        ? T($"\"{name}\" was not started: its port range is already used by another instance that is running.\n\n{listed}\n\nConfigure another port range for use in Network Settings, then start it again.")
                        : T($"\"{name}\" was not started: its ports are already used by another instance that is running.\n\n{listed}\n\nConfigure another port for use in Network Settings, then start it again."),
                    Icon = TaskDialogIcon.Warning, Buttons = { TaskDialogButton.Close }, AllowCancel = true,
                });
            }
            return false;
        }
        var byWhat = T("Another program on this PC") + ": " + $"TCP {mine.Tcp}";
        // Free of the servers that are stopped too, so this doesn't happen again when one of those starts.
        var changes = mine.FreeFrom(PortsOfOthers(), tcpInUse, udpInUse).ChangesTo(KnownProperties());
        Log($"Ports also used by another program: {byWhat}. This instance gets ports of its own; players and router rules need the new ones.");
        return ChangePorts(changes);
    }

    /// <summary>The ports of every instance except the one at hand. One that was removed from BDS Manager doesn't count.</summary>
    private List<InstancePorts> PortsOfOthers() => [.. AllInstances.Where(i => i != Here.Instance && Instances.HasServer(i.Folder)).Select(i => For(RunOf(i), PortsHere))];

    /// <summary>The ports that are in use on this PC now, by any program.</summary>
    private static (Func<int, bool> Tcp, Func<int, bool> Udp) PortsInUse()
    {
        try
        {
            var pc = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties();
            return (pc.GetActiveTcpListeners().Select(l => l.Port).ToHashSet().Contains, pc.GetActiveUdpListeners().Select(l => l.Port).ToHashSet().Contains);
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return (_ => false, _ => false); }
    }

    /// <summary>
    /// A server without a valid TCP port or UDP range would take any ports, which no firewall or router rule is for: gives it
    /// free ones for what is missing. What is set stays. False if that can't be saved.
    /// </summary>
    private bool SetMissingPorts()
    {
        var current = KnownProperties();
        if (current.Count == 0 || InstancePorts.AreSet(current)) return true; // without the file, the server makes it at its first start
        var (tcpInUse, udpInUse) = PortsInUse();
        var (now, free) = (InstancePorts.Of(current), InstancePorts.Of(current).ForNew(PortsOfOthers(), tcpInUse, udpInUse));
        var changes = new Dictionary<string, string>();
        if (!int.TryParse(current.GetValueOrDefault(ServerProperties.ServerPort), out var port) || port is < 1 or > 65535) changes[ServerProperties.ServerPort] = $"{free.Tcp}";
        if (now.V6 == null && !InstancePorts.AreSet(new Dictionary<string, string>(current) { [ServerProperties.ServerPort] = "1" }))
            foreach (var (key, value) in UdpPortsSetting.PortChanges(current, free.Udp!.Value, free.Udp.Value)) changes[key] = value;
        return ChangePorts(changes);
    }

    /// <summary>Writes new ports for the instance at hand.</summary>
    private bool ChangePorts(Dictionary<string, string> changes)
    {
        if (changes.Count == 0 || PropertiesPath is not { } path) return true;
        try
        {
            ServerProperties.Update(path, changes, PropertiesBackupDirectory("ports"));
            Log($"Set {Describe(changes, ", ")}, for this instance.");
            RefreshInternet(reset: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
            return false;
        }
    }

    /// <summary>
    /// A new or copied instance gets the next free TCP port and block of UDP ports, so it can run next to the others, and its
    /// public IP is kept up to date from the start.
    /// </summary>
    /// <param name="plan">The ports the user chose for it, if any.</param>
    private Task SetUpNetworkAsync(Instance instance, InstancePlan? plan = null) => ForAsync(RunOf(instance), async () =>
    {
        var (tcpInUse, udpInUse) = PortsInUse();
        var free = PortsHere().ForNew(PortsOfOthers(), tcpInUse, udpInUse);
        ChangePorts((plan?.PortsFrom(free) ?? free).ChangesTo(KnownProperties()));
        _settings.AutoUpdatePublicIp = true;
        SaveSettings();
        if (Here.Net is { } net) net.AutoPublicIpBox.Checked = true;
        await KeepPublicIpAsync(whileBusy: true);
    });

    private async Task ShowWarningsAfterPortsAsync()
    {
        await PortsWindowClosedAsync();
        if (!_exiting && !_warningsIgnored && _server.IsRunning && _warningsForm is { IsDisposed: false, Visible: false } form) form.Show();
    }

    private PortsWindow? _portsWindow;
    private readonly OreCheckBox _showPortsBox = KeepRunningSwitch(T("Show the ports of a server in a window each time it is started"));

    /// <summary>Waits until the user has closed the window with the ports, so a question doesn't come on top of it.</summary>
    private async Task PortsWindowClosedAsync()
    {
        while (_portsWindow is { IsDisposed: false, Visible: true } window)
        {
            var closed = new TaskCompletionSource();
            window.FormClosed += (_, _) => closed.TrySetResult();
            await closed.Task;
            await Task.Yield(); // it is gone from the screen
        }
    }

    /// <summary>The ports players need, after a start the user asked for.</summary>
    private void ShowStartPorts()
    {
        if (!_main.ShowPortsAtStart || Here.Instance is not { } instance) return;
        var info = InfoOf(instance);
        var address = PublicIpHere();
        var local = LocalIpHere ?? T("this PC");
        _portsWindow?.Close();
        _portsWindow = new PortsWindow(info, address, local, UsesFirewall && _protection?.WindowsDecides != false ? null : FirewallNote(), _appIcon, always => _showPortsBox.Checked = always, () => ShowNetworkOf(instance));
        _portsWindow.Show(this);
    }
}
