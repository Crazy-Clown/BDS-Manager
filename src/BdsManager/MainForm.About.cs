using System.ComponentModel;
using System.Text;

namespace BdsManager;

/// <summary>The About page: an overview of BDS Manager, the server, the loaded world, the network and this PC.</summary>
public sealed partial class MainForm
{
    private static readonly TimeSpan AboutPublicIpMaxAge = TimeSpan.FromMinutes(10);

    private OrePage? _aboutTab;
    private readonly List<(string Group, string Name, Label Value)> _aboutRows = [];
    private readonly Dictionary<string, Label> _aboutValues = new(StringComparer.Ordinal);
    private readonly System.Windows.Forms.Timer _aboutTimer = new() { Interval = 5000 };
    private readonly OreButton _aboutOpenServerButton = new() { Text = T("Open Server Folder"), AutoSize = true };
    private readonly OreButton _aboutOpenWorldButton = new() { Text = T("Open World Folder"), AutoSize = true };
    private readonly OreButton _aboutEditPropertiesButton = new() { Text = T("Open server.properties"), AutoSize = true };
    private readonly OreButton _aboutRefreshButton = new() { Text = T("Refresh"), AutoSize = true };
    private readonly OreButton _aboutOpenLogsButton = new() { Text = T("Open Logs"), AutoSize = true };
    private readonly OreButton _aboutCopyButton = new() { Text = T("Copy Details"), AutoSize = true };

    // Slower facts, filled in the background: public IP (kept for a while), firewall rules, folder sizes, backups.
    private string? _aboutPublicIp;
    private DateTime _aboutPublicIpAt;
    private bool _aboutSlowRunning;
    private bool _aboutSlowAgain; // asked for while already running: run once more afterwards
    private bool _aboutForceIp;   // ... including the public IP (Refresh)
    private (string Exe, int Tcp, string? Udp)? _aboutFirewallFor; // what the Firewall row shown was checked against
    private (string Folder, long Size)? _aboutWorldSize;

    private OrePage BuildAboutTab()
    {
        // Two rows of equal-width buttons (as on the Worlds page): folders on top, files and this page underneath.
        var buttons = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 3,
            RowCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
        };
        for (var c = 0; c < 3; c++) buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        for (var r = 0; r < 2; r++) buttons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        OreButton[] buttonOrder =
        [
            _aboutOpenServerButton, _aboutOpenWorldButton, _aboutOpenLogsButton,
            _aboutEditPropertiesButton, _aboutCopyButton, _aboutRefreshButton,
        ];
        for (var i = 0; i < buttonOrder.Length; i++)
        {
            buttonOrder[i].Anchor = AnchorStyles.Left | AnchorStyles.Right; // full column width, natural height
            buttons.Controls.Add(buttonOrder[i], i % 3, i / 3);
        }
        var buttonsGrid = Grid(1);
        buttonsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // the buttons share the full width
        buttonsGrid.Controls.Add(buttons, 0, 0);

        var page = TabWith(T("About"), OreIcons.About,
            WithPicture(Group(T("Quick links"), buttonsGrid), OreIcons.Links),
            WithPicture(AboutGroup("BDS Manager", "Version", "Software updates", "Program", "Data folder", "Server update checks", "Administrator"), OreIcons.About),
            Foldable("about-server", AboutGroup("Bedrock Dedicated Server", "Server folder", "Server version", "Status", "Server name", "Ports", "Backups", "All instances"), OreIcons.Server),
            Foldable("about-world", BuildAboutWorld(), OreIcons.Worlds),
            Foldable("about-network", AboutGroup("Network", "Computer name", "Private IP", "Public IP", "Players connect to", "Windows Firewall", "Firewall", "Ports of all instances"), OreIcons.PublicAccess),
            Foldable("about-pc", AboutGroup("This PC", "Windows", "Processor", "Memory", "Disk space", "Running for"), OreIcons.ThisPc));

        _aboutOpenServerButton.Click += (_, _) => OpenServerFolder();
        _aboutOpenWorldButton.Click += (_, _) => OpenActiveWorldFolder();
        _aboutEditPropertiesButton.Click += (_, _) => OpenPropertiesInEditor();
        _aboutRefreshButton.Click += async (_, _) =>
        {
            RefreshAbout();
            await RefreshAboutSlowAsync(forcePublicIp: true);
        };
        _aboutCopyButton.Click += (_, _) => CopyAboutDetails();
        _aboutOpenLogsButton.Click += (_, _) => OpenLogsRoot(); // both the logs of the instances and that of BDS Manager
        _tabs.SelectedIndexChanged += async (_, _) =>
        {
            var shown = _tabs.SelectedTab == _aboutTab;
            _aboutTimer.Enabled = shown;
            if (!shown) return;
            RefreshAbout();
            _aboutTab!.AutoScrollPosition = Point.Empty; // open at the top
            await RefreshAboutSlowAsync(forcePublicIp: false);
        };
        _aboutTimer.Tick += (_, _) =>
        {
            if (Visible && WindowState != FormWindowState.Minimized) For(null, () => RefreshAbout());
        };
        return page;
    }

    private OreSection AboutGroup(string title, params string[] names)
    {
        var grid = Grid(2);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0, row = 0; i < names.Length; i++, row++)
        {
            var value = ValueLabel();
            value.Text = "—";
            value.UseMnemonic = false; // show "&" in names and paths as typed
            grid.Controls.Add(NameLabel(T($"{T(names[i])}:")), 0, row);
            grid.Controls.Add(value, 1, row);
            if (names[i] == "Software updates") grid.Controls.Add(BuildAppUpdateControls(), 1, ++row);
            _aboutRows.Add((title, names[i], value));
            _aboutValues[names[i]] = value;
        }
        grid.SizeChanged += (_, _) => FitAboutValues(grid);
        grid.Layout += (_, _) => FitAboutValues(grid);
        return Group(T(title), grid);
    }

    /// <summary>
    /// Long values (paths, firewall rules) wrap. A label only reports its wrapped height when it has a maximum width,
    /// so each value gets the width left beside the names; otherwise the group stays one line short and cuts rows off.
    /// </summary>
    private static void FitAboutValues(TableLayoutPanel grid)
    {
        foreach (Control control in grid.Controls)
        {
            if (grid.GetColumn(control) != 1 || control.Left <= 0 || control is ComboBox) continue; // a list keeps its width
            var width = Math.Max(120, grid.ClientSize.Width - control.Left - control.Margin.Right - 2);
            if (control.MaximumSize.Width != width) control.MaximumSize = new Size(width, 0);
        }
    }

    private void SetAbout(string name, string text, Color? color = null)
    {
        var label = _aboutValues[name];
        if (label.Text != text) label.Text = text; // unchanged text causes no layout
        label.ForeColor = color ?? Ore.Text;
    }

    private readonly InstanceChoice _aboutInstance = new() { Width = 330, MinimumSize = new Size(330, 0), Margin = new Padding(3, 2, 3, 8) };

    /// <summary>Chooses the instance whose world is shown, which is the same one as on the other pages.</summary>
    private OreSection BuildAboutWorld()
    {
        var section = AboutGroup("World and game", "Loaded world", "World folder", "Seed", "Last played", "Game mode", "Difficulty",
            "Cheats", "Max players", "Allowlist", "Operators", "Default permission", "View distance");
        var grid = section.Controls.OfType<TableLayoutPanel>().Single();
        foreach (var control in grid.Controls.Cast<Control>().Select(c => (c, Row: grid.GetRow(c))).OrderByDescending(c => c.Row).ToList()) grid.SetRow(control.c, control.Row + 1);
        grid.Controls.Add(NameLabel(T("Instance:")), 0, 0);
        grid.Controls.Add(_aboutInstance, 1, 0);
        _aboutInstance.Chosen += i => BeginInvoke(async () =>
        {
            await ForAsync(null, () => ShowInstanceAsync(i));
            await ForAsync(null, async () =>
            {
                RefreshAbout();
                await RefreshAboutSlowAsync(forcePublicIp: false);
            });
        }); // once the list has closed
        return section;
    }

    private bool AboutShown => _aboutTab != null && _tabs.SelectedTab == _aboutTab;

    // ───────────────────────────── Quick facts (read straight away) ─────────────────────────────

    /// <summary>
    /// Fills the page in the background just after BDS Manager starts, so everything is there when it is first opened.
    /// Opening the page still refreshes it.
    /// </summary>
    private void PreloadAbout()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 300 }; // once the window is on screen
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            await ForAsync(null, () =>
            {
                RefreshAbout(evenIfHidden: true);
                return RefreshAboutSlowAsync(forcePublicIp: false, evenIfHidden: true);
            });
        };
        timer.Start();
    }

    /// <summary>Refreshes the facts that are quick to read. Does nothing while another page is shown, unless asked to.</summary>
    private void RefreshAbout(bool evenIfHidden = false)
    {
        if (Elsewhere || !AboutShown && !evenIfHidden) return;

        // BDS Manager
        SetAbout("Version", Application.ProductVersion.Split('+')[0]);
        SetAbout("Program", Environment.ProcessPath ?? Application.ExecutablePath);
        SetAbout("Data folder", AppSettings.AppDataDirectory);
        RefreshAppUpdate();
        SetAbout("Server update checks", (_settings.CheckForUpdatesOnStartup ? T($"Automatic (at start-up and every {_settings.UpdateCheckInterval})") : T("Manual only")) +
                                         (AutoInstallOn ? T($", installed automatically after {_settings.AutoInstallQuietTime} with no players") : "") +
                                         (_settings.LastUpdateCheck is { } checkedAt ? T($", last checked {checkedAt:g}") : ""));
        SetAbout("Administrator", FirewallRules.IsAdministrator()
            ? T("Yes, BDS Manager is running as administrator")
            : T("No (Windows asks for permission when firewall rules are changed)"));

        // Server
        var dir = ServerDirectory;
        SetAbout("Server folder", dir ?? T("Not set: create or open an instance on the Server page"));
        var installed = InstalledText;
        SetAbout("Server version",
            installed == null ? (dir != null && File.Exists(Path.Combine(dir, ServerInstaller.ServerExe)) ? T("Unknown") : T("Not installed")) :
                        _latest == null ? T($"{installed} (latest not checked yet)") :
                        IsUpdateAvailable() ? T($"{installed} (update {_latest.DisplayText} available)") : T($"{installed} (up to date)"),
            IsUpdateAvailable() ? Ore.Orange : null);
        if (_server.IsRunning)
        {
            var up = _server.StartedAt is { } started ? T($", running for {SystemSummary.FormatDuration(DateTime.Now - started)}") : "";
            var online = _players.OnlineCount;
            var who = online == 1 ? T("1 player online") : online > 0 ? T($"{online} players online")
                : T($"no players online for {SystemSummary.FormatDuration(_players.QuietFor(DateTime.Now))}");
            SetAbout("Status", T($"Running under BDS Manager (process {_server.ProcessId}{up}; {who})"), Ore.Green);
        }
        else if (HasExternalServer())
        {
            SetAbout("Status", T("Running outside BDS Manager"), Ore.Orange);
        }
        else
        {
            SetAbout("Status", T("Stopped"));
        }

        var props = ReadPropertiesForAbout();
        string Prop(string key, string fallback = "—") => props.TryGetValue(key, out var v) && v.Length > 0 ? v : fallback;
        SetAbout("Server name", Prop("server-name"));
        var udpPorts = Prop(ServerProperties.ServerUdpPorts, "");
        SetAbout("Ports", T($"IPv4 {Prop(ServerProperties.ServerPort, DefaultServerPort.ToString())}, IPv6 {Prop("server-portv6", "19133")}") +
                          (udpPorts.Length > 0 ? T($"; server-udp-ports {udpPorts}") : "") +
                          (Prop(ServerProperties.ServerPublicIp, "") is { Length: > 0 } publicIp ? T($"; server-public-ip {publicIp}") : ""));

        var all = AllInfo;
        SetAbout("All instances", all.Count == 0 ? "—" : string.Join("\n\n", all.Select(i =>
        {
            var (strategy, backups) = (BackupStrategies.Of(Strategies, i.Instance), _backups.Where(b => b.Instance == i.Instance).ToList());
            var (plan, count) = (strategy.Name, backups.Count);
            return $"{i.Name}: {i.State}\n" + $"{i.Version ?? T("Unknown")}  ·  {i.World}  ·  TCP {i.Tcp}  ·  UDP {i.Udp}\n" +
                   T($"Backups: {count}") + (count > 0 ? "  ·  " + T($"Last backup: {backups[0].Info.Created:g}") : "") + "  ·  " + T($"Strategy: {plan}") + $" ({strategy.Summary()})";
        })));
        SetAbout("Ports of all instances", all.Count == 0 ? "—" : string.Join("\n", all.Select(i => $"{i.Name}: TCP {i.Tcp}, UDP {i.Udp} ({(i.Running ? T("Running") : T("Offline"))})")));

        // World and game
        _aboutInstance.Show(all);
        var world = ActiveWorldName();
        var worldDir = world != null && WorldsDirectory is { } worlds ? Path.Combine(worlds, world) : null;
        var worldExists = worldDir != null && Directory.Exists(worldDir);
        SetAbout("Loaded world", world == null ? "—" : worldExists ? world : T($"{world} (created the next time the server starts)"));
        SetAbout("World folder", worldDir == null ? "—" :
                        !worldExists ? T($"{worldDir} (not created yet)") :
                        _aboutWorldSize is { } known && known.Folder == worldDir ? $"{worldDir}  ({SystemSummary.FormatBytes(known.Size)})" : worldDir);
        var details = worldExists ? LevelDat.TryReadDetails(worldDir!) : null;
        var seedInFile = Prop(ServerProperties.LevelSeed, "");
        SetAbout("Seed", details?.Seed is { } seed ? seed.ToString() : seedInFile.Length > 0 ? seedInFile : worldExists ? T("Unknown") : T("Random"));
        SetAbout("Last played", details?.LastPlayed is { } played ? played.ToString("g") : "—");
        SetAbout("Game mode", Title(Prop("gamemode")) + (Prop("force-gamemode", "false") == "true" ? T(" (forced for every player)") : ""));
        SetAbout("Difficulty", Title(Prop("difficulty")));
        SetAbout("Cheats", Prop("allow-cheats", "false") == "true" ? T("Allowed") : T("Off"));
        SetAbout("Max players", Prop("max-players"));
        SetAbout("Default permission", Title(Prop(NewWorldDialog.DefaultPermission)));
        SetAbout("View distance", T($"{Prop("view-distance")} chunks (tick distance: {Prop(NewWorldDialog.TickDistance, "4")} chunks)"));
        int? listed = null, operators = null;
        if (dir != null)
        {
            try { listed = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile)).Count; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            try { operators = PlayerLists.ReadPermissions(Path.Combine(dir, PlayerLists.PermissionsFile)).Count(p => p.Permission == PlayerLists.Operator); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
        var allowlistOn = Prop("allow-list", "false") == "true";
        SetAbout("Allowlist", (allowlistOn ? T("On: only listed players can join") : T("Off: anyone can join")) +
                              (listed is { } n ? n == 1 ? T(" (1 player listed)") : T($" ({n} players listed)") : ""));
        SetAbout("Operators", operators?.ToString() ?? "—");

        // Network
        SetAbout("Computer name", Environment.MachineName);
        var localIp = LocalIpHere;
        SetAbout("Private IP", localIp ?? T("Not connected to a network"));
        UpdateAboutConnect(props, localIp);

        // This PC
        SetAbout("Windows", SystemSummary.WindowsVersion());
        SetAbout("Processor", SystemSummary.Processor());
        SetAbout("Memory", SystemSummary.Memory() is { } memory
            ? T($"{SystemSummary.FormatBytes(memory.Total)} ({SystemSummary.FormatBytes(memory.Available)} free)")
            : "—");
        SetAbout("Disk space", DiskSpaceText(dir));
        SetAbout("Running for", T($"{SystemSummary.FormatDuration(TimeSpan.FromMilliseconds(Environment.TickCount64))}" + $" since Windows started"));

        _aboutOpenServerButton.Enabled = dir != null && Directory.Exists(dir);
        _aboutOpenWorldButton.Enabled = worldExists;
        _aboutEditPropertiesButton.Enabled = PropertiesPath is { } pp && File.Exists(pp);
    }

    private Dictionary<string, string> ReadPropertiesForAbout()
    {
        if (PropertiesPath is { } path && File.Exists(path))
        {
            try { return ServerProperties.Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>"survival" → "Survival"; "—" stays as it is.</summary>
    private static string Title(string value) => Lang.Value(value);

    private static string DiskSpaceText(string? folder)
    {
        if (folder == null || Path.GetPathRoot(Path.GetFullPath(folder)) is not { Length: > 0 } root) return "—";
        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return "—";
            return T($"{SystemSummary.FormatBytes(drive.AvailableFreeSpace)} free of {SystemSummary.FormatBytes(drive.TotalSize)} on {drive.Name.TrimEnd('\\')}") +
                   (drive.AvailableFreeSpace < 2L * 1024 * 1024 * 1024 ? T(" (low: updates and backups need room)") : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "—";
        }
    }

    /// <summary>The addresses players use, and whether server.properties still has the current public IP.</summary>
    private void UpdateAboutConnect(Dictionary<string, string> props, string? localIp)
    {
        var port = props.TryGetValue(ServerProperties.ServerPort, out var p) && p.Length > 0 ? p : DefaultServerPort.ToString();
        var parts = new List<string>();
        if (localIp != null) parts.Add(T($"{localIp} port {port} on your network"));
        if (_aboutPublicIp != null) parts.Add(T($"{_aboutPublicIp} port {port} from the internet"));
        SetAbout("Players connect to", parts.Count == 0 ? "—" : string.Join("\n", parts));

        if (_aboutPublicIp == null) return;
        var inFile = UdpPortsSetting.PublicIp(props);
        if (inFile != null && !UdpPortsSetting.SameIp(inFile, _aboutPublicIp))
            SetAbout("Public IP", T($"{_aboutPublicIp}\nserver.properties still has {inFile}: apply the new address on the Network Settings page"), Ore.Orange);
        else
            SetAbout("Public IP", _aboutPublicIp);
    }

    // ───────────────────────────── Slower facts (read in the background) ─────────────────────────────

    /// <summary>Public IP, firewall rules, world size and backups. The public IP is looked up again after 10 minutes, or on Refresh. What is shown stays until the new answer arrives.</summary>
    private async Task RefreshAboutSlowAsync(bool forcePublicIp, bool evenIfHidden = false)
    {
        if (Elsewhere || !AboutShown && !evenIfHidden) return;
        if (_aboutSlowRunning)
        {
            _aboutSlowAgain = true;
            _aboutForceIp |= forcePublicIp;
            return;
        }
        _aboutSlowRunning = true;
        try
        {
            var dir = ServerDirectory;
            var exe = ServerExePath;
            var world = ActiveWorldName();
            var worldDir = world != null && WorldsDirectory is { } worlds ? Path.Combine(worlds, world) : null;
            var backupRoot = BackupRoot;
            var tcpPort = ServerPortInFile();
            var udpOk = TryGetFirewallUdpPorts(out var udp, out _);

            var needIp = forcePublicIp || _aboutPublicIp == null || DateTime.Now - _aboutPublicIpAt > AboutPublicIpMaxAge;
            if (_aboutPublicIp == null || forcePublicIp) SetAbout("Public IP", T("Finding…"), Ore.Muted);
            (string, int, string?)? firewallFor = exe != null ? (exe, tcpPort, udpOk ? udp?.ToString() : "invalid") : null;
            if (_aboutFirewallFor != firewallFor || forcePublicIp) SetAbout("Firewall", T("Checking…"), Ore.Muted);

            var ipv6 = _settings.PublicIpV6;
            var ipTask = needIp ? LookUpPublicIpAsync(forcePublicIp ? TimeSpan.Zero : TimeSpan.FromMinutes(10)) : null;
            var firewallTask = exe != null ? FirewallRules.QueryAsync(exe) : Task.FromResult<IReadOnlyList<FirewallRuleInfo>?>(null);
            var filesTask = Task.Run(() =>
            {
                long? worldSize = null;
                if (worldDir != null && Directory.Exists(worldDir))
                {
                    try { worldSize = SystemSummary.FolderSize(worldDir); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                IReadOnlyList<WorldBackupInfo> backups = [];
                if (backupRoot != null)
                {
                    try { backups = WorldBackup.ListAllBackups(backupRoot); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                return (worldSize, backups);
            });

            var (worldSize, backups) = await filesTask;
            if (worldDir != null && worldSize is { } size && worldDir == WorldFolderShown())
            {
                _aboutWorldSize = (worldDir, size);
                SetAbout("World folder", $"{worldDir}  ({SystemSummary.FormatBytes(size)})");
            }
            var ofWorld = world == null ? [] : backups.Where(b => b.World.Equals(world, StringComparison.OrdinalIgnoreCase)).ToList();
            var schedule = BackupEvery() is { } minutes ? T($"automatic every {minutes} min") : T("automatic backups off");
            SetAbout("Backups", backups.Count == 0
                ? T($"None yet ({schedule})")
                : T($"{backups.Count} in all, {ofWorld.Count} of this world, {SystemSummary.FormatBytes(backups.Sum(b => b.Size))}; " +
                    $"newest {backups[0].Created:g} ({schedule})"));

            if (ipTask != null)
            {
                try
                {
                    var found = (await ipTask).ToString();
                    if (ipv6 == _settings.PublicIpV6) // otherwise IPv4/IPv6 was switched meanwhile: look it up again next time
                    {
                        _aboutPublicIp = found;
                        _aboutPublicIpAt = DateTime.Now;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
                {
                    _aboutPublicIp = null;
                    SetAbout("Public IP", T("Couldn't find it (no internet connection?)"), Ore.Orange);
                }
            }
            UpdateAboutConnect(ReadPropertiesForAbout(), LocalIpHere);

            var rules = await firewallTask;
            await UsesFirewallAsync();
            var (firewallState, firewallColour) = FirewallStateShown();
            SetAbout("Windows Firewall", firewallState, firewallColour);
            _aboutFirewallFor = rules != null ? firewallFor : null;
            if (exe == null)
            {
                SetAbout("Firewall", "—");
            }
            else if (!UsesFirewall) SetAbout("Firewall", FirewallNote(), Ore.Orange);
            else if (rules == null)
            {
                SetAbout("Firewall", T("Couldn't read the firewall rules"), Ore.Orange);
            }
            else
            {
                var check = FirewallRules.Check(rules, exe, tcpPort, udpOk ? udp : null, HereName, ChosenAdapterName);
                var listedRules = string.Join("\n", rules.Select(r =>
                    $"  {r.Name}: {(r.Allow ? T("allow") : T("block"))} {r.Protocol} {r.LocalPort}" +
                    (r.EveryAdapter ? "" : $" ({r.Interface!.Replace("|", ", ")})") +
                    (r.Enabled ? "" : T(" (off)")) +
                    (r.Inbound ? "" : T(" (outbound)"))));
                var text = check.Summary +
                           (check.State == FirewallState.NotFound
                    ? T(" Use Update Firewall Rules on the Network Settings page.")
                    : "\n" + listedRules);
                SetAbout("Firewall", text, check.State switch
                {
                    FirewallState.Allowed or FirewallState.OldName => Ore.Green,
                    FirewallState.Blocked => Ore.Red,
                    _ => Ore.Orange,
                });
            }
        }
        finally
        {
            _aboutSlowRunning = false;
        }
        if (!_aboutSlowAgain) return;
        var forceIp = _aboutForceIp;
        _aboutSlowAgain = _aboutForceIp = false;
        await RefreshAboutSlowAsync(forceIp);
    }

    private string? WorldFolderShown() =>
        ActiveWorldName() is { } world && WorldsDirectory is { } worlds ? Path.Combine(worlds, world) : null;

    // ───────────────────────────── Buttons ─────────────────────────────

    private void OpenActiveWorldFolder()
    {
        if (ActiveWorldName() is { } world && WorldsDirectory is { } worlds && Path.Combine(worlds, world) is var folder &&
            Directory.Exists(folder))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        else
        {
            Info(T("The loaded world has no folder yet. The server creates it the next time it starts."));
        }
    }

    private void OpenPropertiesInEditor()
    {
        if (PropertiesPath is not { } path || !File.Exists(path))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return;
        }
        try
        {
            TextEditor.Open(path, Handle);
        }
        catch (Win32Exception ex)
        {
            Error(T($"Couldn't open {ServerProperties.FileName} in a text editor: {ex.Message}"));
        }
    }

    private void CopyAboutDetails()
    {
        var text = new StringBuilder();
        foreach (var group in _aboutRows.GroupBy(r => r.Group))
        {
            if (text.Length > 0) text.AppendLine();
            text.AppendLine(T(group.Key));
            foreach (var (_, name, value) in group)
                text.AppendLine($"  {T(name)}: {value.Text.Replace("\n", "\n    ")}");
        }
        try
        {
            Clipboard.SetText(text.ToString());
            Log("Copied the About details to the clipboard.");
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Error(T($"Couldn't copy to the clipboard: {ex.Message}"));
        }
    }
}
