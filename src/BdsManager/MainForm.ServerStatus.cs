namespace BdsManager;

// The server's state in the sidebar (whether it is online, and how many are playing), bedrock_server.exe's path under
// the server folder, and the firewall check made before every start.
public sealed partial class MainForm
{
    private readonly Label _exeDot = new() { Text = "■", AutoSize = true, Margin = new Padding(0, 1, 0, 0) };
    private readonly Label _exeState = new() { AutoSize = true, Font = Ore.BodyBold, MaximumSize = new Size(210, 0), Margin = Padding.Empty };
    private readonly Label _exePlayers = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(0, 1, 0, 0) };
    private readonly ToolTip _exePlayersTip = Ore.NewToolTip();
    private (DateTime Written, int? Max) _maxPlayers;
    private readonly Label _exePath = new() { AutoSize = true, Margin = new Padding(3, 4, 3, 2), UseMnemonic = false, ForeColor = Ore.Muted };
    private readonly System.Windows.Forms.Timer _exeStatusTimer = new() { Interval = 2000 };

    /// <summary>True while the firewall is being checked before a start.</summary>
    private bool _startChecking;

    /// <summary>The state and the number of players, for the sidebar.</summary>
    private Control BuildServerState()
    {
        var state = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        state.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        state.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        state.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        state.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        state.Controls.Add(_exeDot, 0, 0);
        state.Controls.Add(_exeState, 1, 0);
        state.Controls.Add(_exePlayers, 1, 1);
        // Refreshed every few seconds while the window is shown, so a server started or stopped outside BDS Manager shows up.
        _exeStatusTimer.Tick += (_, _) => { if (Visible && WindowState != FormWindowState.Minimized) RefreshExeStatus(); };
        _exeStatusTimer.Start();
        return state;
    }

    private void RefreshExeStatus()
    {
        var wasExternal = _external != null;
        _external = null;
        RefreshExeStatusLine();
        if (wasExternal != (_external != null)) _playersPanel?.Reload(); // whether it is known who is online
        RefreshRunDetails();
    }

    private void RefreshExeStatusLine()
    {
        if (ServerExePath is not { } exe)
        {
            SetExeStatus(T("No instance is open"), Ore.Muted, "");
            return;
        }
        if (_server.IsRunning)
        {
            if (_server.IsStopping) SetExeStatus(T($"Stopping… (process {_server.ProcessId})"), Ore.Orange, exe);
            else if (_server.HasStarted) SetExeStatus(T($"Online (process {_server.ProcessId})"), Ore.Green, exe, showPlayers: true);
            else SetExeStatus(T($"Starting… (process {_server.ProcessId})"), Ore.Orange, exe);
            return;
        }
        if (_startChecking)
        {
            SetExeStatus(T("Checking the firewall before starting…"), Ore.Orange, exe);
            return;
        }
        if (_crashRestartAt != null)
        {
            SetExeStatus(T("Stopped unexpectedly. Starting again in a moment…"), Ore.Orange, exe);
            return;
        }
        if (!File.Exists(exe))
        {
            SetExeStatus(T("Not installed"), Ore.Red, T($"{exe}" + $" (not found)"));
            return;
        }

        int? external = null;
        foreach (var other in _server.FindExternalServers(ServerDirectory!))
        {
            if (other.LocationKnown && external == null)
            {
                external = SafeId(other.Process);
                _external = (external, SafeStart(other.Process));
            }
            other.Process.Dispose();
        }
        if (external != null)
            SetExeStatus(T($"Running outside BDS Manager (process {external})"), Ore.Blue, exe);
        else
            SetExeStatus(T("Offline"), Ore.Muted, exe);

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

    private void SetExeStatus(string state, Color color, string path, bool showPlayers = false)
    {
        // Players are counted from the console, so only for a server BDS Manager runs.
        var names = _players.OnlineNames;
        var players = showPlayers ? T($"Players: {names.Count}") + (MaxPlayers() is { } max ? $"/{max}" : "") : "";
        // On every page: which of the two kinds of server this is.
        _exePlayers.Text = !ServerIsPreview ? players : players.Length > 0 ? $"{players}  •  {T("Preview server")}" : T("Preview server");
        _exePlayers.ForeColor = ServerIsPreview ? Ore.Orange : Ore.Muted;
        _exePlayersTip.SetToolTip(_exePlayers, !showPlayers ? null : names.Count == 0 ? T("Nobody is online.") : T("Online now:\n") + string.Join("\n", names));
        _exeDot.ForeColor = color;
        _exeState.Text = state;
        _exePath.Text = path;
        _scene.Day = _server is { IsRunning: true, HasStarted: true, IsStopping: false } || _external is { Id: not null };
    }

    // ───────────────────────────── World, players and uptime (Server page) ─────────────────────────────

    private readonly Label _runWorldValue = ValueLabel();
    private readonly Label _runPlayersValue = ValueLabel();
    private readonly Label _runUptimeValue = ValueLabel();

    /// <summary>The world the running server loaded, from its "Level Name: …" line; null when it isn't running.</summary>
    private string? _loadedWorld;

    /// <summary>A server from this folder that BDS Manager didn't start: its process and when it started (if readable).</summary>
    private (int? Id, DateTime? Started)? _external;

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
    private bool ConfirmDisconnectingPlayers(string? action, IReadOnlyCollection<string>? alreadyWarnedAbout = null)
    {
        var names = _players.OnlineNames;
        if (!_server.IsRunning || names.Count == 0) return true;
        // Already accepted for exactly these players (or fewer): don't ask twice. Someone who joined since is asked about.
        if (alreadyWarnedAbout != null && names.All(alreadyWarnedAbout.Contains)) return true;

        var who = PlayerListText(names);
        var go = new TaskDialogButton(T("Disconnect and Continue"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: players online"),
            Heading = names.Count == 1 ? T("1 player is online") : T($"{names.Count} players are online"),
            Text = (action == null ? "" : action + "\n\n") +
                   (names.Count == 1 ? T("Stopping the server disconnects this player:") : T("Stopping the server disconnects these players:")) +
                   T($"\n{who}\n\n" +
                                                                                                                                              $"They can join again once the server is running again."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { go, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel, // the safe choice, if Enter is pressed by habit
            AllowCancel = true,
        };
        ShowMainWindow();
        var accepted = Prompt.Show(this, page) == go;
        if (accepted) Log($"Stopping the server disconnects {names.Count} player(s) online: {string.Join(", ", names)}.");
        return accepted;
    }

    /// <summary>"Alex, Steve", or the first ten names and "and 3 more".</summary>
    private static string PlayerListText(IReadOnlyList<string> names)
    {
        const int listed = 10;
        return names.Count <= listed
            ? string.Join(", ", names)
            : string.Join(", ", names.Take(listed)) + T($" and {names.Count - listed} more");
    }

    /// <summary>
    /// The one question Stop Server and Quit asks, always: what will happen, and who will be disconnected if players
    /// are online. Returns the players it warned about (empty if none), or null if the user cancelled.
    /// </summary>
    private IReadOnlyList<string>? ConfirmStopAndQuit()
    {
        var running = _server.IsRunning;
        var names = running ? _players.OnlineNames : [];
        var quit = new TaskDialogButton(running ? T("Stop Server and Quit") : T("Quit"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: stop server and quit"),
            AllowCancel = true,
            Buttons = { quit, TaskDialogButton.Cancel },
        };
        if (names.Count > 0)
        {
            page.Heading = names.Count == 1 ? T("1 player is online") : T($"{names.Count} players are online");
            page.Text = (names.Count == 1 ? T("Stopping the server disconnects this player:") : T("Stopping the server disconnects these players:")) +
                        T($"\n{PlayerListText(names)}\n\n" +
                          $"The world is saved, the server stops, and BDS Manager closes. Continue?");
            page.Icon = TaskDialogIcon.Warning;
            page.DefaultButton = TaskDialogButton.Cancel; // players would be kicked: the safe choice is the default
        }
        else
        {
            page.Heading = running ? T("Stop the server and quit BDS Manager?") : T("Quit BDS Manager?");
            page.Text = running
                ? T("Nobody is online. The world is saved, the server stops, and BDS Manager closes.")
                : T("The server isn't running under BDS Manager. BDS Manager closes; it won't be in the tray any more.");
            page.Icon = TaskDialogIcon.Information;
            page.DefaultButton = quit;
        }
        ShowMainWindow();
        return Prompt.Show(this, page) == quit ? names : null;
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

    /// <summary>The rules for this server, checked against server-port and the UDP ports on the Public Access page.</summary>
    private async Task<(FirewallCheck? Check, int Tcp, UdpPortRange? Udp)> CheckFirewallAsync(string program)
    {
        var tcp = ServerPortInFile();
        if (!TryGetFirewallUdpPorts(out var udp, out _)) udp = null; // an unfinished UDP box: check the TCP rule only
        var rules = await FirewallRules.QueryAsync(program);
        return (rules == null ? null : FirewallRules.Check(rules, program, tcp, udp), tcp, udp);
    }

    /// <summary>
    /// Before a start: true to go ahead. When the rules are missing, turned off or made for another bedrock_server.exe,
    /// asks whether to repair them first. Starts nobody asked for (after an automatic update) aren't held up: they
    /// go ahead and a notification offers the repair.
    /// </summary>
    private async Task<bool> FirewallReadyForStartAsync(string program, bool interactive)
    {
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check == null)
        {
            Log("The Windows Firewall rules couldn't be read before starting; starting anyway.");
            return true;
        }
        if (check.State == FirewallState.Allowed) return true;

        Log($"Windows Firewall check before starting: {check.Summary}");
        if (!interactive)
        {
            _firewallRepairWaiting = true;
            _tray.ShowBalloonTip(10000, T("Firewall rules need repairing"),
                T("Players may not be able to connect to the server. Click here to repair the Windows Firewall rules."), ToolTipIcon.Warning);
            return true;
        }
        ShowMainWindow();
        var choice = AskFirewallRepair(check, program, tcp, udp, starting: true);
        if (choice == FirewallRepairChoice.Cancel) return false;
        if (choice == FirewallRepairChoice.Repair && !await RepairFirewallAsync(program, tcp, udp))
            Log("Starting the server anyway; the firewall rules can be set with Update Firewall Rules on the Public Access page.");
        return true;
    }

    /// <summary>Said in every window that comes just before Windows asks, so its PowerShell prompt is no surprise.</summary>
    private static string FirewallPermissionText =>
        T("When you continue, Windows asks whether Windows PowerShell may make changes to your device (User Account Control). " +
          "That is BDS Manager changing the firewall rules: choose Yes.");

    private enum FirewallRepairChoice { Repair, StartAnyway, Cancel }

    /// <summary>Set when a notification about the firewall is shown, so clicking it opens the repair prompt.</summary>
    private bool _firewallRepairWaiting;

    private FirewallRepairChoice AskFirewallRepair(FirewallCheck check, string program, int tcp, UdpPortRange? udp, bool starting)
    {
        var admin = FirewallRules.IsAdministrator();
        var rules = T($"TCP {tcp}") + (udp is { } u ? T($" and UDP {u}") : "");
        var blocked = check.State == FirewallState.Blocked;
        var repair = new TaskDialogButton(starting ? T("Repair and Start") : T("Repair")) { ShowShieldIcon = !admin };
        var anyway = new TaskDialogButton(T("Start Anyway"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = blocked ? T("The Windows Firewall is blocking the server") : T("The Windows Firewall rules need repairing"),
            Text = T($"Players may not be able to connect to the server:\n" + $"{check.Summary}" + $"\n\n") +
                   (blocked
                       ? T("Repairing sets BDS Manager's own rules again, but the blocking rule stays until you remove or turn it off in " +
                           "Windows Defender Firewall (Advanced settings, Inbound Rules).")
                       : T($"BDS Manager can set its rules again and turn them on, for {rules}, for:\n{program}")) +
                   (admin ? "" : "\n\n" + FirewallPermissionText),
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
        };
        page.Buttons.Add(repair);
        if (starting) page.Buttons.Add(anyway);
        page.Buttons.Add(TaskDialogButton.Cancel);
        page.DefaultButton = repair;

        var choice = Prompt.Show(this, page);
        if (choice == repair) return FirewallRepairChoice.Repair;
        if (choice == anyway)
        {
            Log("Starting without repairing the Windows Firewall rules.");
            return FirewallRepairChoice.StartAnyway;
        }
        return FirewallRepairChoice.Cancel;
    }

    /// <summary>Sets BDS Manager's firewall rules for <paramref name="program"/> without asking first. True if they were set.</summary>
    private async Task<bool> RepairFirewallAsync(string program, int tcp, UdpPortRange? udp)
    {
        var admin = FirewallRules.IsAdministrator();
        Log(admin ? "Repairing the Windows Firewall rules…" : "Repairing the Windows Firewall rules… (approve the Windows permission prompt)");
        var result = await FirewallRules.ApplyAsync(program, tcp, udp);
        switch (result.Outcome)
        {
            case FirewallOutcome.Updated:
                _settings.FirewallTcpPort = tcp;
                _settings.FirewallUdpPorts = udp?.ToString();
                _settings.FirewallProgram = program;
                _settings.FirewallUpdated = DateTime.Now;
                SaveSettings();
                Log($"Windows Firewall rules set: TCP {tcp}" + (udp is { } r ? $", UDP {r}" : "") + $" for {program}");
                RefreshInternet();
                return true;
            case FirewallOutcome.Cancelled:
                Log("The Windows Firewall rules were not changed: the permission prompt was cancelled.");
                return false;
            default:
                Log($"The Windows Firewall rules could not be set: {result.Error}");
                Error(T($"The Windows Firewall rules could not be set.\n\n{result.Error}"));
                return false;
        }
    }

    /// <summary>From the notification after an automatic start: check again and offer the repair.</summary>
    private async Task OfferFirewallRepairAsync()
    {
        _firewallRepairWaiting = false;
        if (ServerExePath is not { } program) return;
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check == null || check.State == FirewallState.Allowed)
        {
            if (check != null) Info(T($"The Windows Firewall rules are fine now: " + $"{check.Summary}"));
            return;
        }
        if (AskFirewallRepair(check, program, tcp, udp, starting: false) == FirewallRepairChoice.Repair)
            await RepairFirewallAsync(program, tcp, udp);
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
                     $"Rules that BDS Manager set for another server folder are replaced.") +
                   (admin ? "" : "\n\n" + FirewallPermissionText) +
                   "\n\n" + T("Skip goes on with the set-up without changing the rules. Players may not be able to connect until you use " +
                              "Update Firewall Rules on the Public Access page."),
            Icon = TaskDialogIcon.Shield,
            AllowCancel = true,
            Buttons = { set, skip },
            DefaultButton = set,
        }) == set;
    }

    /// <summary>
    /// After another instance was opened: the firewall rules are for one server at a time, so this offers to set them for
    /// this one. Nothing is asked if they allow it already.
    /// </summary>
    private async Task OfferFirewallForInstanceAsync()
    {
        if (ServerExePath is not { } program || !File.Exists(program) || _settings.CurrentInstance is not { Name: var name }) return;
        SetBusy(true);
        try
        {
            SetStatus(T("Checking the Windows Firewall rules…"), marquee: true);
            var (check, tcp, udp) = await CheckFirewallAsync(program);
            SetStatus(T("Idle"));
            if (check == null) Log("The Windows Firewall rules couldn't be read after opening the instance.");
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
                             $"Rules that BDS Manager set for another server folder are replaced.") +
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
                Log($"The Windows Firewall rules were not changed for \"{name}\".");
                return;
            }
            SetStatus(T("Updating the Windows Firewall rules…"), marquee: true);
            await RepairFirewallAsync(program, tcp, udp);
            SetStatus(T("Idle"));
        }
        finally { SetBusy(false); }
    }

    /// <summary>
    /// For a newly set-up server folder: points the firewall rules at its bedrock_server.exe before it first runs,
    /// so players can connect and Windows doesn't ask about the firewall itself.
    /// </summary>
    private async Task SetFirewallForNewServerAsync()
    {
        if (ServerExePath is not { } program || !File.Exists(program)) return;
        var (check, tcp, udp) = await CheckFirewallAsync(program);
        if (check?.State == FirewallState.Allowed)
        {
            Log("The Windows Firewall rules already allow this server.");
            return;
        }
        if (!ConfirmFirewallForNewServer(program, tcp, udp))
        {
            Log("The Windows Firewall rules were not set for the new server. Use Update Firewall Rules on the Public Access page to set them later.");
            return;
        }
        SetStatus(T("Setting the Windows Firewall rules for the new server…"), marquee: true);
        await RepairFirewallAsync(program, tcp, udp);
    }
}
