namespace BdsManager;

/// <summary>Settings remembered between runs, stored in settings.json in the Data folder next to BDS-Manager.exe.</summary>
public sealed class AppSettings
{
    [AppWide]
    public string? ServerDirectory { get; set; }

    /// <summary>Every instance BDS Manager knows. Null in settings from before there were instances.</summary>
    [AppWide]
    public List<Instance>? Instances { get; set; }

    /// <summary>The loaded instance.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Instance? CurrentInstance => Instances is { } all ? BdsManager.Instances.Find(all, ServerDirectory) : null;

    /// <summary>Servers in the Instances folder that the user took off the list: they aren't listed again until they are opened or added.</summary>
    [AppWide]
    public List<string> HiddenInstances { get; set; } = [];

    /// <summary>World folders in "world_backups" that the user chose to leave where they are, instead of giving them to an instance.</summary>
    [AppWide]
    public List<string> BackupsLeft { get; set; } = [];

    /// <summary>The language: the name of a file in Data\languages without .json. Empty: the language of Windows.</summary>
    [AppWide]
    public string Language { get; set; } = "";

    /// <summary>Version last installed into <see cref="ServerDirectory"/> by this utility (or detected).</summary>
    public string? InstalledVersion { get; set; }

    /// <summary>The server folders with the Preview version of the server (see <see cref="BdsManager.PreviewServers"/>).</summary>
    [AppWide]
    public List<string> PreviewServers { get; set; } = [];

    /// <summary>
    /// "Check for updates automatically" on the Server page: when on, minecraft.net is checked each time BDS Manager
    /// starts and every <see cref="UpdateCheckInterval"/> while it runs. (The name is kept from earlier versions so the choice carries over.)
    /// </summary>
    public bool CheckForUpdatesOnStartup { get; set; } = true;

    /// <summary>
    /// Install an update found by the automatic checks without asking, once no players have been online for
    /// <see cref="AutoInstallQuietTime"/>. Off by default.
    /// </summary>
    public bool AutoInstallUpdates { get; set; }

    public static readonly DurationSetting DefaultUpdateCheckInterval = new(24, DurationUnit.Hours);
    public static readonly DurationSetting DefaultAutoInstallQuietTime = new(90, DurationUnit.Minutes);

    /// <summary>Automatic checks are never closer together than this, to go easy on minecraft.net.</summary>
    public const int MinUpdateCheckMinutes = 5;

    public const int MinQuietMinutes = 1;

    private DurationSetting _updateCheckInterval = DefaultUpdateCheckInterval;
    private DurationSetting _autoInstallQuietTime = DefaultAutoInstallQuietTime;

    /// <summary>How often the automatic checks run while BDS Manager is running.</summary>
    public DurationSetting UpdateCheckInterval
    {
        get => _updateCheckInterval;
        set => _updateCheckInterval = DurationSetting.Normalize(value, DefaultUpdateCheckInterval, MinUpdateCheckMinutes);
    }

    /// <summary>How long nobody must have been online before an update is installed automatically.</summary>
    public DurationSetting AutoInstallQuietTime
    {
        get => _autoInstallQuietTime;
        set => _autoInstallQuietTime = DurationSetting.Normalize(value, DefaultAutoInstallQuietTime, MinQuietMinutes);
    }

    /// <summary>Start the server again when it stops unexpectedly. Off by default.</summary>
    public bool RestartAfterCrash { get; set; }

    /// <summary>Restart the server every day at <see cref="DailyRestartMinute"/>. Off by default.</summary>
    public bool DailyRestart { get; set; }

    private int _dailyRestartMinute = 4 * 60;
    private RestartWithPlayers _dailyRestartWithPlayers;

    /// <summary>The time of the daily restart, in minutes after midnight (4 AM unless changed).</summary>
    public int DailyRestartMinute
    {
        get => _dailyRestartMinute;
        set => _dailyRestartMinute = Math.Clamp(value, 0, 24 * 60 - 1);
    }

    public RestartWithPlayers DailyRestartWithPlayers
    {
        get => _dailyRestartWithPlayers;
        set => _dailyRestartWithPlayers = Enum.IsDefined(value) ? value : RestartWithPlayers.Warn;
    }

    /// <summary>What is posted on Discord, and where. Off until an address is there.</summary>
    public DiscordSettings Discord { get => _discord; set => _discord = value ?? new(); }

    private DiscordSettings _discord = new();

    /// <summary>Keep the visits of players. See <see cref="PlayerHistory"/>.</summary>
    public bool KeepPlayerHistory { get; set; } = true;

    /// <summary>After how many days visits are deleted; 0 for never.</summary>
    public int PlayerHistoryDays { get; set; } = 365;

    /// <summary>For how many days the daily log files are kept; 0 for no limit.</summary>
    [AppWide]
    public int LogDays { get; set; } = 30;

    /// <summary>The histories were filled from the log files, which is done once.</summary>
    [AppWide]
    public bool PlayerHistoryFromLogs { get; set; }

    /// <summary>When minecraft.net was last checked successfully (automatically or by Check for Updates).</summary>
    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>"Automatic updates" on the About page: look for a new BDS Manager on GitHub at start-up and every 24 hours. On by default.</summary>
    [AppWide]
    public bool CheckForAppUpdates { get; set; } = true;

    /// <summary>When GitHub was last checked successfully for a new BDS Manager.</summary>
    [AppWide]
    public DateTime? LastAppUpdateCheck { get; set; }

    /// <summary>Folder chosen for backups; a "world_backups" folder is created inside it. Null means BDS Manager's Data folder (before 2.1 it meant the server folder; existing backups there are kept by setting this to the server folder).</summary>
    public string? BackupLocation { get; set; }

    public bool AutoBackupEnabled { get; set; }

    public int AutoBackupMinutes { get; set; } = 60;

    public int BackupsToKeep { get; set; } = 24;

    /// <summary>
    /// Backup type on the Backups page: true for incremental (one full backup, the locked master, then only the files
    /// that changed), false for a full backup every time. Used by scheduled backups and as the choice offered first by
    /// Back Up Now.
    /// </summary>
    public bool IncrementalBackups { get; set; } = true;

    /// <summary>The sections of the Server and About pages that the user folded out (see MainForm.Sections.cs).</summary>
    [AppWide]
    public List<string> OpenSections { get; set; } = [];

    /// <summary>Those that are open at first, and that the user folded in.</summary>
    [AppWide]
    public List<string> ClosedSections { get; set; } = [];

    /// <summary>The cards of Server Metrics that are paused (see MetricCard).</summary>
    [AppWide]
    public List<string> PausedMetrics { get; set; } = [];

    /// <summary>
    /// The activity and server console colours: true (the default) for white text on black, false for the usual
    /// black text on white. Set with the Dark console box under the console.
    /// </summary>
    [AppWide]
    public bool DarkConsole { get; set; } = true;

    public DateTime? LastBackup { get; set; }
    /// <summary>The same for the worlds of a Preview server, from before there were instances. Read only, to bring it across.</summary>
    public DateTime? LastPreviewBackup { get; set; }

    /// <summary>Public UDP port range last applied to server.properties, e.g. "19135-19155".</summary>
    public string? UdpPorts { get; set; }

    /// <summary>Local UDP port range, if different from <see cref="UdpPorts"/>; null means the same.</summary>
    public string? LocalUdpPorts { get; set; }

    /// <summary>
    /// "Keep the public IP up to date automatically" on the Public Access page: when on, the public IP is looked up each
    /// time BDS Manager starts and every 24 hours, and server-public-ip is updated silently if it changed.
    /// Off by default; when off, server-public-ip is never changed automatically (the About page still looks the IP up to show it).
    /// </summary>
    public bool AutoUpdatePublicIp { get; set; }

    /// <summary>Whether the public IP on the Public Access page is IPv6 rather than IPv4 (the default). server-public-ip holds one address.</summary>
    public bool PublicIpV6 { get; set; }

    /// <summary>When the public IP was last looked up automatically.</summary>
    public DateTime? LastPublicIpCheck { get; set; }

    /// <summary>Ports in the firewall rules BDS Manager last created, and when. This PC has one set of them, for the program they name.</summary>
    [AppWide]
    public int? FirewallTcpPort { get; set; }

    [AppWide]
    public string? FirewallUdpPorts { get; set; }

    [AppWide]
    public string? FirewallProgram { get; set; }

    [AppWide]
    public DateTime? FirewallUpdated { get; set; }

    /// <summary>
    /// Players seen joining the server while BDS Manager ran it (or found in allowlist.json), XUID → gamertag.
    /// permissions.json only stores XUIDs, so this is how operators are shown by name.
    /// </summary>
    public Dictionary<string, string> KnownPlayers { get; set; } = [];

    /// <summary>
    /// The server, gameplay and network settings last used in the New World form (server.properties key → value),
    /// so the form starts with them next time. Null until a world has been created with the form.
    /// </summary>
    public Dictionary<string, string>? NewWorldSettings { get; set; }

    /// <summary>The gameplay settings of each world, by the full path of its folder. See <see cref="BdsManager.WorldSettings"/>.</summary>
    public Dictionary<string, Dictionary<string, string>> WorldSettings { get; set; } = [];

    /// <summary>Worlds made with New World that the server hasn't created yet, by the full path of their folder.</summary>
    public Dictionary<string, NewWorld> NewWorlds { get; set; } = [];

    /// <summary>When each imported world was imported, by the full path of its folder. See <see cref="BdsManager.ImportedWorlds"/>.</summary>
    public Dictionary<string, DateTime> ImportedWorlds { get; set; } = [];

    /// <summary>Permissions for players who haven't joined yet. See <see cref="BdsManager.WaitingPermissions"/>.</summary>
    public Dictionary<string, Dictionary<string, string>> WaitingPermissions { get; set; } = [];

    /// <summary>Each world has its own allowlist and permissions, instead of one set for all worlds.</summary>
    public bool PlayersPerWorld { get; set; }

    /// <summary>The allowlist and permissions of the worlds that aren't loaded, by the full path of their folder.</summary>
    public Dictionary<string, WorldPlayers> WorldPlayers { get; set; } = [];

    /// <summary>XUIDs of the players who joined each world while BDS Manager ran it, by the full path of the world's folder.</summary>
    public Dictionary<string, List<string>> WorldJoined { get; set; } = [];

    /// <summary>
    /// Where BDS-Updater (this app's name before 2.0) kept its data before version 1.8, and when it couldn't write next
    /// to its exe: %LOCALAPPDATA%\BDS-Updater. Read only, to bring that data across.
    /// </summary>
    public static string LegacyDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BDS-Updater");

    /// <summary>Where BDS Manager keeps its data when the exe's folder can't be written to: %LOCALAPPDATA%\BDS Manager.</summary>
    public static string FallbackDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BDS Manager");

    /// <summary>What happened when the data folder was chosen at start-up, for the activity log; null if nothing to report.</summary>
    public static string? DataFolderNote { get; private set; }

    /// <summary>
    /// Everything BDS Manager keeps (settings, downloads, install backups, file hashes) lives in a "Data" folder next to
    /// BDS-Manager.exe. If the exe's folder can't be written to (Program Files, say), %LOCALAPPDATA%\BDS Manager is used.
    /// The first time, data from %LOCALAPPDATA%\BDS-Updater (the old name) is copied across, so nothing is lost; the old
    /// folder is left as it was. A BDS-Updater "Data" folder next to the exe needs nothing: it's the same folder.
    /// </summary>
    public static string AppDataDirectory { get; } = ChooseDataDirectory();

    private static string ChooseDataDirectory()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "Data");
        var chosen = portable;
        if (!CanWriteTo(portable))
        {
            DataFolderNote = $"The folder BDS-Manager.exe runs from can't be written to, so its data is kept in {FallbackDataDirectory} instead.";
            chosen = FallbackDataDirectory;
        }
        if (!File.Exists(Path.Combine(chosen, "settings.json")) && File.Exists(Path.Combine(LegacyDataDirectory, "settings.json")))
        {
            try
            {
                var copied = DataMigration.CopyMissing(LegacyDataDirectory, chosen);
                DataFolderNote = (DataFolderNote == null ? "" : DataFolderNote + " ") +
                                 $"Copied {copied} file(s) of BDS-Updater data from {LegacyDataDirectory} to {chosen}. " +
                                 "The old folder was left as it was; delete it once you no longer need it.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DataFolderNote = $"Some BDS-Updater data could not be copied from {LegacyDataDirectory}: {ex.Message}";
            }
        }
        return chosen;
    }

    private static bool CanWriteTo(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string DownloadsDirectory => Path.Combine(AppDataDirectory, "downloads");

    /// <summary>Where new instances go: a folder next to BDS-Manager.exe, or in the data folder if that can't be written to.</summary>
    public static string InstancesDirectory => Path.Combine(AppDataDirectory == FallbackDataDirectory ? FallbackDataDirectory : AppContext.BaseDirectory, BdsManager.Instances.FolderName);

    public static SettingsStore Store { get; } = new(AppDataDirectory);

    public static AppSettings Load() => Store.Load();

    public void Save() => Store.Save(this);
}

public static class DataMigration
{
    /// <summary>
    /// Copies every file under <paramref name="source"/> into the same place under <paramref name="destination"/>,
    /// skipping files that already exist there (nothing is overwritten) and leaving the source untouched.
    /// Returns the number of files copied.
    /// </summary>
    public static int CopyMissing(string source, string destination)
    {
        if (!Directory.Exists(source) ||
            string.Equals(Path.GetFullPath(source).TrimEnd('\\'), Path.GetFullPath(destination).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return 0;
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            if (File.Exists(target) || file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
            copied++;
        }
        return copied;
    }
}
