namespace BdsManager;

// The server's state in the sidebar (whether it is online, and how many are playing), bedrock_server.exe's path under
// the server folder, and the firewall check made before every start.
public sealed partial class MainForm
{
    private readonly Label _exeDot = new() { Text = "■", AutoSize = true, Margin = new Padding(0, 1, 0, 0) };
    /// <summary>A bar in the colour of the open instance, under the light: beside its world and its state.</summary>
    private readonly Panel _exeBar = new() { Width = 9, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left, Margin = new Padding(5, 4, 0, 2), Visible = false, AccessibleRole = AccessibleRole.Graphic };
    private readonly Label _exeState = new() { AutoSize = true, Font = Ore.BodyBold, AutoEllipsis = true, UseMnemonic = false, MaximumSize = new Size(210, 19), Margin = Padding.Empty };
    private readonly Label _exeWorld = new() { AutoSize = true, AutoEllipsis = true, UseMnemonic = false, MaximumSize = new Size(210, 19), Margin = new Padding(0, 1, 0, 0) };
    private readonly LeadColourLabel _exePlayers = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(0, 1, 0, 0), LeadColour = Ore.Green };
    private readonly ToolTip _exePlayersTip = Ore.NewToolTip();
    private readonly System.Windows.Forms.Timer _exeStatusTimer = new() { Interval = 2000 };

    private (Size, Font)? _exeBarFor;

    /// <summary>
    /// Puts the bar exactly under the light and makes it exactly as wide. The light is a character, and where its square begins
    /// and ends inside the label depends on the font and the scaling: so it is measured on a picture of the label.
    /// </summary>
    private void AlignExeBar()
    {
        if (!_exeDot.IsHandleCreated || _exeDot.Width < 2 || _exeDot.Height < 2 || _exeBarFor == (_exeDot.Size, _exeDot.Font)) return;
        using var picture = new Bitmap(_exeDot.Width, _exeDot.Height);
        _exeDot.DrawToBitmap(picture, new Rectangle(Point.Empty, _exeDot.Size));
        if (InkOf(picture, _exeDot.ForeColor) is not { } ink) return;
        _exeBarFor = (_exeDot.Size, _exeDot.Font);
        var margin = new Padding(_exeDot.Margin.Left + ink.Left, _exeBar.Margin.Top, 0, _exeBar.Margin.Bottom);
        if (_exeBar.Margin != margin) _exeBar.Margin = margin;
        if (_exeBar.Width != ink.Width) _exeBar.Width = ink.Width;
    }

    /// <summary>The columns of a picture that are drawn in a colour: the first, and how many. Null if there are none.</summary>
    internal static (int Left, int Width)? InkOf(Bitmap picture, Color colour)
    {
        var paper = picture.GetPixel(0, 0);
        static int Apart(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        int first = -1, last = -1;
        for (var x = 0; x < picture.Width; x++)
            for (var y = 0; y < picture.Height; y++)
            {
                var pixel = picture.GetPixel(x, y);
                if (Apart(pixel, paper) < 48) continue; // paper. The coloured fringes of smoothed text are part of the square: the eye sees it that wide
                if (first < 0) first = x;
                last = x;
                break;
            }
        return first < 0 ? null : (first, last - first + 1);
    }

    /// <summary>The state and the number of players, for the sidebar.</summary>
    private Control BuildServerState()
    {
        var state = new TableLayoutPanel { ColumnCount = 2, RowCount = 3, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        state.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        state.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 3; i++) state.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        state.Controls.Add(_exeDot, 0, 0);
        state.Controls.Add(_exeState, 1, 0);
        state.Controls.Add(_exeBar, 0, 1);
        state.SetRowSpan(_exeBar, 2);
        _exeDot.SizeChanged += (_, _) => AlignExeBar();
        _exeDot.FontChanged += (_, _) => AlignExeBar();
        state.Controls.Add(_exeWorld, 1, 1);
        state.Controls.Add(_exePlayers, 1, 2);
        // Refreshed every few seconds while the window is shown, so a server started or stopped outside BDS Manager shows up.
        _exeStatusTimer.Tick += (_, _) => { if (Visible && WindowState != FormWindowState.Minimized) For(null, RefreshExeStatus); };
        _exeStatusTimer.Start();
        return state;
    }

    /// <summary>A notification about the instance at hand, which it names if there are several.</summary>
    private void Notify(int milliseconds, string title, string text, ToolTipIcon icon)
    {
        if (ServiceLink.Headless) return;
        _tray.ShowBalloonTip(milliseconds, AllInstances.Count > 1 && Here.Instance is { } instance ? $"{instance.Name}: {title}" : title, text, icon);
    }

    private readonly InstanceChoice _instanceSelector = new() { OnlyNames = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 4, 6, 3) };

    /// <summary>The selector on the Server page, and whose status is below it.</summary>
    private void ShowInstancesOnServerPage(IReadOnlyList<InstanceInfo> all)
    {
        var running = all.Where(i => i.Running).ToList();
        var (count, total) = (running.Count, all.Count);
        // Beside the title of BDS Instance Manager: the label as the names in Status, the number as their values.
        _instanceManagerSection?.SetBeside([(T("Servers running:"), Ore.Label, Ore.Text),
            (total == 0 ? "—" : T($"{count} of {total}"), Ore.Body, count > 0 ? Ore.Green : Ore.Text)]);
        _instanceSelector.Show(all);
        if (_statusSection is not { } section) return;
        var shown = total > 1 ? all.FirstOrDefault(i => i.IsOpen) : null;
        section.Text = shown is { Name: var name } ? T($"Status of \"{name}\"") : T("Status");
        section.Mark = shown?.Colour;
        // The ports of the open instance, as on its card in Instance Management.
        var open = all.FirstOrDefault(i => i.IsOpen);
        _tcpPortValue.Text = open?.Tcp ?? "—";
        _udpPortValue.Text = open?.Udp ?? "—";
        if (_resetSection is not { } reset) return;
        reset.Text = shown is { Name: var server } ? T($"Reset Server Configurations of \"{server}\"") : T("Reset Server Configurations");
    }

    private OreSection? _statusSection, _resetSection;

    private void RefreshExeStatus()
    {
        var wasExternal = _external != null;
        FindExternal();
        RefreshInstances(); // the sidebar and Instance Management, for all instances
        if (Elsewhere) return;
        if (wasExternal != (_external != null)) _playersPanel?.Reload(); // whether it is known who is online
        RefreshRunDetails();
    }

    /// <summary>Looks for a server in the folder of the instance at hand that BDS Manager didn't start.</summary>
    private void FindExternal()
    {
        _external = null;
        if (_server.IsRunning || ServerExePath is not { } exe || !File.Exists(exe)) return;
        foreach (var other in _server.FindExternalServers(ServerDirectory!))
        {
            if (other.LocationKnown && _external == null) _external = (SafeId(other.Process), SafeStart(other.Process));
            other.Process.Dispose();
        }

        static int? SafeId(System.Diagnostics.Process p)
        {
            try { return p.Id; } catch (InvalidOperationException) { return null; }
        }
        static DateTime? SafeStart(System.Diagnostics.Process p)
        {
            try { return p.StartTime; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        }
    }

    /// <summary>What the server of the instance at hand is doing, in a few words.</summary>
    private (string Text, Color Colour) StateText()
    {
        if (ServerExePath is not { } exe) return (T("No instance is open"), Ore.Muted);
        if (_server.IsRunning)
            return _server.IsStopping ? (T($"Stopping… (process {_server.ProcessId})"), Ore.Orange)
                : _server.HasStarted ? (T($"Online (process {_server.ProcessId})"), Ore.Green)
                : (T($"Starting… (process {_server.ProcessId})"), Ore.Orange);
        if (_startChecking) return (T("Checking the network before starting…"), Ore.Orange);
        if (_crashRestartAt != null) return (T("Stopped unexpectedly. Starting again in a moment…"), Ore.Orange);
        if (!File.Exists(exe)) return (T("Not installed"), Ore.Red);
        return _external is { Id: var external } ? (T($"Running outside BDS Manager (process {external})"), Ore.Blue) : (T("Offline"), Ore.Muted);
    }

    // ───────────────────────────── World, players and uptime (Server page) ─────────────────────────────

    private readonly Label _runWorldValue = ValueLabel();
    private readonly Label _runPlayersValue = ValueLabel();
    private readonly Label _runUptimeValue = ValueLabel();
    private readonly Label _privateIpValue = ValueLabel(), _publicIpValue = ValueLabel();
    private readonly Label _tcpPortValue = ValueLabel(), _udpPortValue = ValueLabel();
    private OrePage _serverTab = null!;

    /// <summary>The last seed read, so level.dat isn't read again on every refresh.</summary>
    private (string World, DateTime Written, string Seed)? _seedCache;

    [System.Text.RegularExpressions.GeneratedRegex(@"\bLevel Name:\s*(?<name>.+)$")]
    private static partial System.Text.RegularExpressions.Regex LoadedWorldLine();

    /// <summary>The World, Players and Uptime rows under "Server:" on the Server page.</summary>
    private void RefreshRunDetails()
    {
        var running = _server.IsRunning;
        var external = !running && _external != null;

        // World: the one the running server loaded, else the one it loads next (level-name).
        var world = running ? _loadedWorld ?? ActiveWorldName() : ActiveWorldName();
        if (world == null)
        {
            _runWorldValue.Text = "—";
        }
        else
        {
            var note = running || external ? "" : T("   (loads when the server starts)");
            _runWorldValue.Text = T($"{world}   (seed: {SeedOf(world)}){note}");
        }

        // Players: counted from the console, so only for a server BDS Manager runs.
        if (running && _server.HasStarted)
        {
            var names = _players.OnlineNames;
            var count = $"{names.Count}" + (MaxPlayers() is { } max ? $"/{max}" : "");
            _runPlayersValue.Text = names.Count == 0 ? T($"{count}   (nobody online)") : $"{count}:  {string.Join(", ", names)}";
        }
        else
        {
            _runPlayersValue.Text = running ? T("—   (starting)") : external ? T("Not known") : "—";
        }

        // Uptime: since the server process started.
        var started = running ? _server.StartedAt : _external?.Started;
        _runUptimeValue.Text = started is { } since
            ? T($"{SystemSummary.FormatDuration(DateTime.Now - since)}   (since {since.ToString(since.Date == DateTime.Today ? "t" : "g", System.Globalization.CultureInfo.CurrentCulture)})")
            : external ? T("Not known") : "—";
        ShowAddresses();
    }

    /// <summary>The address of this PC in its network, on the interface of the open instance, and the one on the internet.</summary>
    private void ShowAddresses()
    {
        _privateIpValue.Text = AdapterOf()?.Ip ?? "—";
        _publicIpValue.Text = PublicIpHere() ?? "—";
    }

    /// <summary>The world's seed from its level.dat; for a world not created yet, level-seed from server.properties or "random".</summary>
    private string SeedOf(string world)
    {
        var folder = WorldsDirectory is { } dir ? Path.Combine(dir, world) : null;
        var levelDat = folder != null ? Path.Combine(folder, "level.dat") : null;
        if (levelDat != null && File.Exists(levelDat))
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(levelDat);
                if (_seedCache is not { } cached || cached.World != world || cached.Written != written)
                {
                    var seed = LevelDat.TryReadSeed(folder!);
                    _seedCache = (world, written, seed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? T("unknown"));
                }
                return _seedCache.Value.Seed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return T("unknown"); }
        }
        return SeedInProperties() is { Length: > 0 } planned ? planned : T("random");
    }

    /// <summary>
    /// Before something stops the server: when players are online, warns that <paramref name="action"/> will disconnect
    /// them, naming who is on. True to go ahead (also when nobody is on).
    /// </summary>
    private bool ConfirmDisconnectingPlayers(string? action, IReadOnlyCollection<string>? alreadyWarnedAbout = null) =>
        ConfirmDisconnecting([Here], action, alreadyWarnedAbout);

    /// <summary>Who is online on these servers, for a question.</summary>
    private static List<(string Name, string Server, Color Colour)> OnlineOn(IEnumerable<InstanceRun> runs) =>
        [.. runs.Where(r => r.Server.IsRunning).SelectMany(r => r.Players.OnlineNames.Select(n => (n, r.Instance?.Name ?? "", r.Instance is { } i ? InstanceColours.Of(i) : Ore.Muted)))];

    /// <summary>The same for several servers that are stopped together: one question for all.</summary>
    private bool ConfirmDisconnecting(IReadOnlyList<InstanceRun> runs, string? action, IReadOnlyCollection<string>? alreadyWarnedAbout = null)
    {
        var online = OnlineOn(runs);
        var names = online.Select(p => p.Name).ToList();
        if (names.Count == 0) return true;
        var several = runs.Count > 1;
        // Already accepted for exactly these players (or fewer): don't ask twice. Someone who joined since is asked about.
        if (alreadyWarnedAbout != null && names.All(alreadyWarnedAbout.Contains)) return true;

        var go = new TaskDialogButton(T("Disconnect and Continue"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: players online"),
            Heading = names.Count == 1 ? T("1 player is online") : T($"{names.Count} players are online"),
            Text = (several ? "" : InstanceLine()) + (action == null ? "" : action + "\n\n") + WhoIsDisconnected(names.Count),
            Icon = TaskDialogIcon.Warning,
            Buttons = { go, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel, // the safe choice, if Enter is pressed by habit
            AllowCancel = true,
        };
        ShowMainWindow();
        var accepted = Prompt.Show(this, page, general: several, players: new PromptPlayers(online, T("They can join again once the server is running again."))) == go;
        if (accepted) Log($"Stopping the server disconnects {names.Count} player(s) online: {string.Join(", ", names)}.");
        return accepted;
    }

    private static string WhoIsDisconnected(int players) => players == 1 ? T("Stopping the server disconnects this player:") : T("Stopping the server disconnects these players:");

    /// <summary>
    /// The one question Stop Servers and Quit asks, always: what will happen, and who will be disconnected if players
    /// are online. Returns the players it warned about (empty if none), or null if the user cancelled.
    /// </summary>
    private IReadOnlyList<string>? ConfirmStopAndQuit()
    {
        var runs = RunningRuns;
        var running = runs.Count > 0;
        var online = OnlineOn(runs);
        var names = online.Select(p => p.Name).ToList();
        PromptPlayers? players = null;
        var several = runs.Count > 1;
        var listed = InstanceNames(runs);
        var quit = new TaskDialogButton(running ? QuitText : T("Quit"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: stop server and quit"),
            AllowCancel = true,
            Buttons = { quit, TaskDialogButton.Cancel },
        };
        if (names.Count > 0)
        {
            page.Heading = names.Count == 1 ? T("1 player is online") : T($"{names.Count} players are online");
            page.Text = (several ? T($"These servers are stopped: {listed}") + "\n\n" : "") + WhoIsDisconnected(names.Count);
            players = new PromptPlayers(online, T("The world is saved, the server stops, and BDS Manager closes. Continue?"));
            page.Icon = TaskDialogIcon.Warning;
            page.DefaultButton = TaskDialogButton.Cancel; // players would be kicked: the safe choice is the default
        }
        else
        {
            page.Heading = several ? T($"Stop {runs.Count} servers and quit BDS Manager?") : running ? T("Stop the server and quit BDS Manager?") : T("Quit BDS Manager?");
            page.Text = several ? T($"Nobody is online. The worlds are saved, these servers stop, and BDS Manager closes:\n{listed}") : running
                ? T("Nobody is online. The world is saved, the server stops, and BDS Manager closes.")
                : T("The server isn't running under BDS Manager. BDS Manager closes; it won't be in the tray any more.");
            page.Icon = TaskDialogIcon.Information;
            page.DefaultButton = quit;
        }
        ShowMainWindow();
        return Prompt.Show(this, page, players: players) == quit ? names : null;
    }

    /// <summary>max-players from server.properties, read again only when the file changes.</summary>
    private int? MaxPlayers()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return null;
        try
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (written != _maxPlayers.Written)
            {
                ServerProperties.Read(path).TryGetValue("max-players", out var text);
                _maxPlayers = (written, int.TryParse(text, out var max) && max > 0 ? max : null);
            }
            return _maxPlayers.Max;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ───────────────────────────── Firewall check before starting ─────────────────────────────

    /// <summary>The rules for this server, checked against server-port and the UDP ports on the Network Settings page.</summary>
    private async Task<(FirewallCheck? Check, int Tcp, UdpPortRange? Udp)> CheckFirewallAsync(string program)
    {
        var tcp = ServerPortInFile();
        if (!TryGetFirewallUdpPorts(out var udp, out _)) udp = null; // an unfinished UDP box: check the TCP rule only
        var rules = await FirewallRules.QueryAsync(program);
        return (rules == null ? null : FirewallRules.Check(rules, program, tcp, udp, HereName, ChosenAdapterName), tcp, udp);
    }

    /// <summary>
    /// Before a start: true to go ahead. When the rules are missing, turned off or made for another bedrock_server.exe,
    /// asks whether to repair them first. Starts nobody asked for (after an automatic update) aren't held up: they
    /// go ahead and a notification offers the repair.
    /// </summary>
    private async Task<bool> FirewallReadyForStartAsync(string program, bool interactive)
    {
        if (!await UsesFirewallAsync()) return true;
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check == null)
        {
            LogNetwork("The Windows Firewall rules couldn't be read before starting; starting anyway.");
            return true;
        }
        if (check.State == FirewallState.Allowed) return true;

        Log($"Windows Firewall check before starting: {check.Summary}");
        if (!interactive && check.State == FirewallState.OldName) return true; // players can connect; the next start by the user asks
        // With a network interface of its own, the server must not be reachable on another network.
        var wrongNetwork = check.State == FirewallState.WrongAdapter && AdapterHere != null;
        if (!interactive && wrongNetwork)
        {
            _firewallRepairWaiting = true;
            _discordBackSoon = false;
            LogNetwork("The server was not started: the firewall rules don't keep it to its network interface.");
            Notify(10000, T("The server was not started"),
                T("The firewall rules would let players in on another network. Click here to repair the Windows Firewall rules, then start the server."), ToolTipIcon.Error);
            return false;
        }
        if (!interactive)
        {
            _firewallRepairWaiting = true;
            Notify(10000, T("Firewall rules need repairing"),
                T("Players may not be able to connect to the server. Click here to repair the Windows Firewall rules."), ToolTipIcon.Warning);
            return true;
        }
        ShowMainWindow();
        var choice = AskFirewallRepair(check, program, tcp, udp, starting: true);
        if (choice == FirewallRepairChoice.Cancel) return false;
        if (choice != FirewallRepairChoice.Repair || await RepairOrInvestigateAsync(program, tcp, udp, canStart: !wrongNetwork)) return true;
        LogNetwork(wrongNetwork ? "The server was not started: the firewall rules don't keep it to its network interface." : "The server was not started: the Windows Firewall rules were not set.");
        return false;
    }

    /// <summary>
    /// Sets the firewall rules. If that fails, or the permission prompt of Windows is dismissed, says so and offers to try
    /// again or to go to the network settings of the instance. True if they were set, or the server starts without them.
    /// </summary>
    /// <param name="canStart">A server is waiting to be started, and may be without the rules.</param>
    private async Task<bool> RepairOrInvestigateAsync(string program, int tcp, UdpPortRange? udp, bool canStart)
    {
        while (true)
        {
            string? problem = null;
            if (await RepairFirewallAsync(program, tcp, udp, p => problem = p)) return true;
            var name = HereName;
            var again = new TaskDialogButton(T("Try Again")) { ShowShieldIcon = !FirewallRules.IsAdministrator() };
            var network = new TaskDialogButton(T("Go to Network Settings"));
            var anyway = new TaskDialogButton(T("Start Anyway"));
            var page = new TaskDialogPage
            {
                Caption = T("BDS Manager: Windows Firewall"),
                Heading = T($"The Windows Firewall rules of \"{name}\" were not set"),
                Text = (problem ?? T("The Windows Firewall rules were not set, because Windows didn't get your permission.")) + "\n\n" +
                       T("Players may not be able to connect. The Network Settings page shows the ports of this instance and its firewall rules, so you can find out what is wrong and set them with Update Firewall Rules."),
                Icon = TaskDialogIcon.Warning,
                Buttons = { again, network },
                DefaultButton = again,
                AllowCancel = true,
            };
            if (canStart) page.Buttons.Add(anyway);
            page.Buttons.Add(canStart ? TaskDialogButton.Cancel : TaskDialogButton.Close);
            var choice = Prompt.Show(this, page);
            if (choice == again) continue;
            if (choice == network && Here.Instance is { } instance) For(null, () => ShowNetworkOf(instance));
            if (choice != anyway) return false;
            Log("Starting the server anyway; the firewall rules can be set with Update Firewall Rules on the Network Settings page.");
            return true;
        }
    }

    /// <summary>Said in every window that comes just before Windows asks, so its PowerShell prompt is no surprise.</summary>
    private static string FirewallPermissionText =>
        T("When you continue, Windows asks whether Windows PowerShell may make changes to your device (User Account Control). " +
          "That is BDS Manager changing the firewall rules: choose Yes.");

    private enum FirewallRepairChoice { Repair, StartAnyway, Cancel }

    private FirewallRepairChoice AskFirewallRepair(FirewallCheck check, string program, int tcp, UdpPortRange? udp, bool starting)
    {
        var admin = FirewallRules.IsAdministrator();
        var rules = T($"TCP {tcp}") + (udp is { } u ? T($" and UDP {u}") : "");
        var blocked = check.State == FirewallState.Blocked;
        var renamed = check.State == FirewallState.OldName;
        var wrongNetwork = check.State == FirewallState.WrongAdapter && AdapterHere != null;
        var name = HereName;
        var repair = new TaskDialogButton(renamed ? starting ? T("Update and Start") : T("Update Rules") : starting ? T("Repair and Start") : T("Repair")) { ShowShieldIcon = !admin };
        var anyway = new TaskDialogButton(T("Start Anyway"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = renamed ? T($"Name the Windows Firewall rules after \"{name}\"?")
                : blocked ? T($"The Windows Firewall is blocking the server of \"{name}\"") : T($"The Windows Firewall rules of \"{name}\" need repairing"),
            Text = (wrongNetwork ? T($"The network interface of this instance is {ChosenAdapterName}, but the rules don't match it:\n{check.Summary}") + "\n\n" : renamed ? T($"Players can connect, but the rules can't be recognized by the name of the instance:\n{check.Summary}") + "\n\n" : T($"Players may not be able to connect to the server:\n" + $"{check.Summary}" + $"\n\n")) +
                   (blocked
                       ? T("Repairing sets BDS Manager's own rules again, but the blocking rule stays until you remove or turn it off in " +
                           "Windows Defender Firewall (Advanced settings, Inbound Rules).")
                       : T($"BDS Manager can set its rules again and turn them on, for {rules}, for:\n{program}")) +
                   (wrongNetwork ? "\n\n" + T("The server isn't started until the rules are right, so that it can't be reached on the wrong network. To let players in through every adapter instead, choose the default interface as its network interface.") : "") +
                   (admin ? "" : "\n\n" + FirewallPermissionText),
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
        };
        page.Buttons.Add(repair);
        if (starting && !wrongNetwork) page.Buttons.Add(anyway);
        page.Buttons.Add(TaskDialogButton.Cancel);
        page.DefaultButton = repair;

        var choice = Prompt.Show(this, page);
        if (choice == repair) return FirewallRepairChoice.Repair;
        if (choice == anyway)
        {
            LogNetwork("Starting without repairing the Windows Firewall rules.");
            return FirewallRepairChoice.StartAnyway;
        }
        return FirewallRepairChoice.Cancel;
    }

    /// <summary>Sets BDS Manager's firewall rules for <paramref name="program"/> without asking first. True if they were set.</summary>
    /// <param name="failed">Is told what went wrong, instead of a message.</param>
    private async Task<bool> RepairFirewallAsync(string program, int tcp, UdpPortRange? udp, Action<string>? failed = null)
    {
        var admin = FirewallRules.IsAdministrator();
        LogNetwork(admin ? "Repairing the Windows Firewall rules…" : "Repairing the Windows Firewall rules… (approve the Windows permission prompt)");
        var result = await FirewallRules.ApplyAsync([FirewallEntryHere(program, tcp, udp)]);
        switch (result.Outcome)
        {
            case FirewallOutcome.Updated:
                RememberFirewall(program, tcp, udp);
                LogNetwork($"Windows Firewall rules set: TCP {tcp}" + (udp is { } r ? $", UDP {r}" : "") + $" for {program}");
                RefreshInternet();
                return true;
            case FirewallOutcome.Cancelled:
                LogNetwork("The Windows Firewall rules were not changed: the permission prompt was cancelled.");
                return false;
            default:
                LogNetwork($"The Windows Firewall rules could not be set: {result.Error}");
                (failed ?? Error)(T($"The Windows Firewall rules could not be set.\n\n{result.Error}"));
                return false;
        }
    }

    /// <summary>
    /// From the notification after an automatic start: check again and offer the repair. After an instance was moved
    /// (<paramref name="quietWhenFine"/>), the same, without a word when the rules already fit its new folder.
    /// </summary>
    private async Task OfferFirewallRepairAsync(bool quietWhenFine = false)
    {
        _firewallRepairWaiting = false;
        if (!await UsesFirewallAsync()) return;
        if (ServerExePath is not { } program || !File.Exists(program)) return;
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check == null || check.State == FirewallState.Allowed)
        {
            if (check != null && !quietWhenFine) Info(T($"The Windows Firewall rules are fine now: " + $"{check.Summary}"));
            return;
        }
        if (AskFirewallRepair(check, program, tcp, udp, starting: false) == FirewallRepairChoice.Repair)
            await RepairOrInvestigateAsync(program, tcp, udp, canStart: false);
    }

    /// <summary>Says what is about to change and what the Windows prompt is for. False to go on without the rules.</summary>
    private bool ConfirmFirewallForNewServer(string program, int tcp, UdpPortRange? udp)
    {
        var admin = FirewallRules.IsAdministrator();
        var rules = T($"TCP {tcp}") + (udp is { } u ? T($" and UDP {u}") : "");
        var set = new TaskDialogButton(T("Continue")) { ShowShieldIcon = !admin };
        var skip = new TaskDialogButton(T("Skip"));
        return Prompt.Show(this, new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = T("The Windows Firewall rules need to be set for the new server"),
            Text = T($"So that players can connect, BDS Manager allows incoming connections on {rules}, only for:\n{program}\n\n" +
                     $"Its rules are named after the instance. Those of other instances stay.") +
                   (admin ? "" : "\n\n" + FirewallPermissionText) +
                   "\n\n" + T("Skip goes on with the set-up without changing the rules. Players may not be able to connect until you use " +
                              "Update Firewall Rules on the Network Settings page."),
            Icon = TaskDialogIcon.Shield,
            AllowCancel = true,
            Buttons = { set, skip },
            DefaultButton = set,
        }) == set;
    }

    /// <summary>
    /// After another instance was opened: offers to set the firewall rules for it. Nothing is asked if they allow it already.
    /// </summary>
    private async Task OfferFirewallForInstanceAsync()
    {
        if (ServerExePath is not { } program || !File.Exists(program) || _settings.CurrentInstance is not { Name: var name }) return;
        if (!await UsesFirewallAsync()) return;
        SetBusy(true, "Add Windows Firewall rules");
        try
        {
            SetStatus(T("Checking the Windows Firewall rules…"), marquee: true);
            var (check, tcp, udp) = await CheckFirewallAsync(program);
            SetStatus(T("Idle"));
            if (check == null) LogNetwork("The Windows Firewall rules couldn't be read after opening the instance.");
            if (check == null || check.State == FirewallState.Allowed) return;
            Log($"Windows Firewall check for \"{name}\": {check.Summary}");

            bool update;
            if (check.State == FirewallState.Blocked) update = AskFirewallRepair(check, program, tcp, udp, starting: false) == FirewallRepairChoice.Repair;
            else
            {
                var admin = FirewallRules.IsAdministrator();
                var rules = T($"TCP {tcp}") + (udp is { } u ? T($" and UDP {u}") : "");
                var set = new TaskDialogButton(T("Update Rules")) { ShowShieldIcon = !admin };
                update = Prompt.Show(this, new TaskDialogPage
                {
                    Caption = T("BDS Manager: Windows Firewall"),
                    Heading = T($"Update the Windows Firewall rules for \"{name}\"?"),
                    Text = T($"So that players can connect, BDS Manager allows incoming connections on {rules}, only for:\n{program}\n\n" +
                             $"Its rules are named after the instance. Those of other instances stay.") +
                           (admin ? "" : "\n\n" + FirewallPermissionText) +
                           "\n\n" + T("With Not Now, the rules stay as they are and BDS Manager asks again when you start the server."),
                    Icon = TaskDialogIcon.Shield,
                    AllowCancel = true,
                    Buttons = { set, new TaskDialogButton(T("Not Now")) },
                    DefaultButton = set,
                }) == set;
            }
            if (!update)
            {
                LogNetwork($"The Windows Firewall rules were not changed for \"{name}\".");
                return;
            }
            SetStatus(T("Updating the Windows Firewall rules…"), marquee: true);
            await RepairOrInvestigateAsync(program, tcp, udp, canStart: false);
            SetStatus(T("Idle"));
        }
        finally { SetBusy(false); }
    }

    /// <summary>The same for the New Instance window, where the user has chosen already and sees what came of it.</summary>
    private async Task SetFirewallAsync(bool wanted, NewInstanceWindow window)
    {
        if (ServerExePath is not { } program || !File.Exists(program))
        {
            window.End(SetupStage.Firewall, "", SetupState.Skipped);
            return;
        }
        if (!await UsesFirewallAsync() && wanted && OtherFirewall == null)
        {
            _main.UseWindowsFirewall = true; // turned on in the window
            SaveSettings();
            Log("BDS Manager makes and checks rules in the Windows Firewall.");
            ShowFirewallUse();
        }
        if (!UsesFirewall)
        {
            Log("BDS Manager doesn't use the Windows Firewall, so no rules were made for the new server. Allow its ports in the firewall of this PC yourself.");
            window.End(SetupStage.Firewall, T("No rules, so players may not be able to connect"), SetupState.Skipped);
            return;
        }
        var later = T("Players may not be able to connect until you use Update Firewall Rules on the Network Settings page.");
        if (!wanted)
        {
            LogNetwork("The Windows Firewall rules were not set for the new server, as chosen. Use Update Firewall Rules on the Network Settings page to set them later.");
            window.End(SetupStage.Firewall, T("No rules, so players may not be able to connect"), SetupState.Skipped);
            return;
        }
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        var rules = $"TCP {tcp}" + (udp is { } u ? $", UDP {u}" : "");
        if (check?.State != FirewallState.Allowed)
        {
            window.Status(FirewallRules.IsAdministrator() ? T("Setting the Windows Firewall rules for the new server…") : T("Windows asks for permission: click Yes"), marquee: true, null);
            string? problem = null;
            if (!await RepairFirewallAsync(program, tcp, udp, p => problem = p))
            {
                window.Warn(SetupStage.Firewall, T("The rules were not set"), (problem ?? T("The Windows Firewall rules were not set, because Windows didn't get your permission.")) + " " + later);
                return;
            }
        }
        window.End(SetupStage.Firewall, T($"Players are let through on {rules}"));
    }

    /// <summary>
    /// For a newly set-up server folder: points the firewall rules at its bedrock_server.exe before it first runs,
    /// so players can connect and Windows doesn't ask about the firewall itself.
    /// </summary>
    private async Task SetFirewallForNewServerAsync()
    {
        if (ServerExePath is not { } program || !File.Exists(program)) return;
        if (!await UsesFirewallAsync())
        {
            Log("BDS Manager doesn't use the Windows Firewall, so no rules were made for the new server. Allow its ports in the firewall of this PC yourself.");
            AskToAllowPorts();
            return;
        }
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check?.State == FirewallState.Allowed)
        {
            LogNetwork("The Windows Firewall rules already allow this server.");
            return;
        }
        if (!ConfirmFirewallForNewServer(program, tcp, udp))
        {
            LogNetwork("The Windows Firewall rules were not set for the new server. Use Update Firewall Rules on the Network Settings page to set them later.");
            return;
        }
        SetStatus(T("Setting the Windows Firewall rules for the new server…"), marquee: true);
        await RepairFirewallAsync(program, tcp, udp);
    }
}
