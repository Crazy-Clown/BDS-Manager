namespace BdsManager;

/// <summary>Settings remembered between runs, stored in settings.json in the Data folder next to BDS-Manager.exe.</summary>
public sealed class AppSettings
{
    /// <summary>The settings of BDS Manager itself: one set, shared by the settings of every instance that runs.</summary>
    private sealed class AppWideValues
    {
        public List<Instance>? Instances;
        public List<string> HiddenInstances = [];
        public List<string> BackupsLeft = [];
        public string Language = "";
        public List<string> PreviewServers = [];
        public int LogDays = 30;
        public bool PlayerHistoryFromLogs;
        public bool CheckForAppUpdates = true;
        public DateTime? LastAppUpdateCheck;
        public bool AutoInstallAppUpdates;
        public DurationSetting AppUpdateQuietTime = DefaultAppUpdateQuietTime;
        public string? AppUpdateTried;
        public List<string> OpenSections = [];
        public List<string> ClosedSections = [];
        public List<string> PausedMetrics = [MetricsPanel.Storage];
        public bool DarkConsole = true;
        public bool LogNewestFirst;
        public string Theme = "bedrock";
        public string ConsoleTheme = "";
        public bool LogDeleteForGood = true;
        public bool ConsoleToDiscord = true;
        public List<string> StartAfterUpdate = [];
        public List<string> RunningNow = [];
        public List<string> UsesServersOf = [];
        public bool AutoStartAll;
        public bool MetricsOn;
        public bool WebUiOn;
        public int WebUiPort = WebUiHost.DefaultPort;
        public string WebUiCertificateKey = "";
        public WebHttps? WebUiHttps;
        public bool AdvancedOn;
        public bool? UseWindowsFirewall;
        public bool ToldFirewallOff;
        public DateTime? LastPublicIpCheck;
        public bool ShowPortsAtStart = true;
        public bool BackupNetworkSettings;
        public int BackupsAtOnce = 1;
        public bool BackupsOff;
        public bool DefaultNoneMadeDefault;
        public bool? SeveralAdapters;
        public List<BackupStrategy>? BackupStrategies;
        public string? BackupsFolder;
        public BdsMode? Mode;
        public bool DiscordModule;
        public string? DiscordAppUpdatePosted;
        public bool EmailModule;
        public List<string> EmailTriggers = [];
        public string? EmailAppUpdateSent;
        public SmtpSettings? Smtp;
        public bool SmtpPerInstance;
        public List<string> EmailRecipients = [];
        public bool EmailWebUsers;
        public string EmailSubjectPrefix = EmailSender.DefaultSubjectPrefix;
    }

    private AppWideValues _wide = new();
    private AppSettings? _main;

    /// <summary>
    /// For an instance that isn't open: makes these the settings of that instance, next to those of the open one in
    /// <paramref name="main"/>. What is app-wide is the same for both.
    /// </summary>
    public AppSettings For(Instance instance, AppSettings main)
    {
        (_main, _wide, ServerDirectory) = (main, main._wide, instance.Folder);
        return this;
    }

    [AppWide]
    public string? ServerDirectory { get; set; }

    /// <summary>Every instance BDS Manager knows. Null in settings from before there were instances.</summary>
    [AppWide]
    public List<Instance>? Instances { get => _wide.Instances; set => _wide.Instances = value; }

    /// <summary>The loaded instance.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Instance? CurrentInstance => Instances is { } all ? BdsManager.Instances.Find(all, ServerDirectory) : null;

    /// <summary>Servers in the Instances folder that the user took off the list: they aren't listed again until they are opened or added.</summary>
    [AppWide]
    public List<string> HiddenInstances { get => _wide.HiddenInstances; set => _wide.HiddenInstances = value; }

    /// <summary>World folders in "world_backups" that the user chose to leave where they are, instead of giving them to an instance.</summary>
    [AppWide]
    public List<string> BackupsLeft { get => _wide.BackupsLeft; set => _wide.BackupsLeft = value; }

    /// <summary>The language: the name of a file in Data\languages without .json. Empty: the language of Windows.</summary>
    [AppWide]
    public string Language { get => _wide.Language; set => _wide.Language = value; }

    /// <summary>Version last installed into <see cref="ServerDirectory"/> by this utility (or detected).</summary>
    public string? InstalledVersion { get; set; }

    /// <summary>The server folders with the Preview version of the server (see <see cref="BdsManager.PreviewServers"/>).</summary>
    [AppWide]
    public List<string> PreviewServers { get => _wide.PreviewServers; set => _wide.PreviewServers = value; }

    /// <summary>
    /// "Check for updates automatically" on the Server page: when on, minecraft.net is checked each time BDS Manager
    /// starts and every <see cref="UpdateCheckInterval"/> while it runs. (The name is kept from earlier versions so the choice carries over.)
    /// </summary>
    public bool CheckForUpdatesOnStartup { get; set; } = true;

    /// <summary>With automatic checks on: also check each time BDS Manager starts. When off, only the time between checks counts.</summary>
    public bool CheckAtStartup { get; set; } = true;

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

    /// <summary>
    /// "Auto start": start the server again when it stops unexpectedly, and when BDS Manager starts with Windows. Off by
    /// default. (The name is from before it was also about Windows, so the choice carries over.)
    /// </summary>
    public bool RestartAfterCrash { get; set; }

    /// <summary>"Auto Start Instance on BDS Manager Launch": the server of this instance is started each time BDS Manager is opened by hand. Off by default.</summary>
    public bool StartOnLaunch { get; set; }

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

    /// <summary>What this instance posts on Discord, and where: a public and a private channel. Nothing until a webhook is set up.</summary>
    public DiscordSettings Discord { get => _discord; set => _discord = value ?? new(); }

    private DiscordSettings _discord = new();

    /// <summary>Keep the visits of players. See <see cref="PlayerHistory"/>.</summary>
    public bool KeepPlayerHistory { get; set; } = true;

    /// <summary>After how many days visits are deleted; 0 for never.</summary>
    public int PlayerHistoryDays { get; set; } = 365;

    /// <summary>For how many days the daily log files are kept; 0 for no limit.</summary>
    [AppWide]
    public int LogDays { get => _wide.LogDays; set => _wide.LogDays = value; }

    /// <summary>The histories were filled from the log files, which is done once.</summary>
    [AppWide]
    public bool PlayerHistoryFromLogs { get => _wide.PlayerHistoryFromLogs; set => _wide.PlayerHistoryFromLogs = value; }

    /// <summary>When minecraft.net was last checked successfully (automatically or by Check for Updates).</summary>
    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>"Automatic updates" on the About page: look for a new BDS Manager on GitHub at start-up and every 24 hours. On by default.</summary>
    [AppWide]
    public bool CheckForAppUpdates { get => _wide.CheckForAppUpdates; set => _wide.CheckForAppUpdates = value; }

    /// <summary>Install updates of BDS Manager itself without asking, once nobody has been online on any server for <see cref="AppUpdateQuietTime"/>. Off by default.</summary>
    [AppWide]
    public bool AutoInstallAppUpdates { get => _wide.AutoInstallAppUpdates; set => _wide.AutoInstallAppUpdates = value; }

    public static readonly DurationSetting DefaultAppUpdateQuietTime = new(120, DurationUnit.Minutes);

    [AppWide]
    public DurationSetting AppUpdateQuietTime
    {
        get => _wide.AppUpdateQuietTime;
        set => _wide.AppUpdateQuietTime = DurationSetting.Normalize(value, DefaultAppUpdateQuietTime, MinQuietMinutes);
    }

    /// <summary>The version BDS Manager last closed for to install by itself. If it is still an update afterwards, that didn't work and isn't repeated.</summary>
    [AppWide]
    public string? AppUpdateTried { get => _wide.AppUpdateTried; set => _wide.AppUpdateTried = value; }

    /// <summary>When GitHub was last checked successfully for a new BDS Manager.</summary>
    [AppWide]
    public DateTime? LastAppUpdateCheck { get => _wide.LastAppUpdateCheck; set => _wide.LastAppUpdateCheck = value; }

    /// <summary>The sections of the Server and About pages that the user folded out (see MainForm.Sections.cs).</summary>
    [AppWide]
    public List<string> OpenSections { get => _wide.OpenSections; set => _wide.OpenSections = value; }

    /// <summary>Those that are open at first, and that the user folded in.</summary>
    [AppWide]
    public List<string> ClosedSections { get => _wide.ClosedSections; set => _wide.ClosedSections = value; }

    /// <summary>BDS Manager makes and checks rules in the Windows Firewall. Null until the user chose: then it does if that is the firewall of this PC.</summary>
    [AppWide]
    public bool? UseWindowsFirewall { get => _wide.UseWindowsFirewall; set => _wide.UseWindowsFirewall = value; }

    /// <summary>The user was told that the Windows Firewall is off; told again only after it was on in between.</summary>
    [AppWide]
    public bool ToldFirewallOff { get => _wide.ToldFirewallOff; set => _wide.ToldFirewallOff = value; }

    /// <summary>Server Metrics is on. Off by default: then nothing is measured at all.</summary>
    [AppWide]
    public bool MetricsOn { get => _wide.MetricsOn; set => _wide.MetricsOn = value; }

    /// <summary>The master switch of the Web Management UI: BDS Manager from a phone or a browser. Off by default.</summary>
    [AppWide]
    public bool WebUiOn { get => _wide.WebUiOn; set => _wide.WebUiOn = value; }

    /// <summary>The TCP port of the Web Management UI. 8080 at first.</summary>
    [AppWide]
    public int WebUiPort
    {
        get => _wide.WebUiPort is > 0 and < 65536 ? _wide.WebUiPort : WebUiHost.DefaultPort;
        set => _wide.WebUiPort = value;
    }

    /// <summary>The password of the web server's certificate, encrypted for this Windows user (see <see cref="WebUiSecret"/>).</summary>
    [AppWide]
    public string WebUiCertificateKey { get => _wide.WebUiCertificateKey; set => _wide.WebUiCertificateKey = value; }

    /// <summary>The Let's Encrypt certificate of the Web Management UI and its Cloudflare name. Null: the self-signed certificate.</summary>
    [AppWide]
    public WebHttps? WebUiHttps { get => _wide.WebUiHttps; set => _wide.WebUiHttps = value; }

    /// <summary>Advanced Server Configurations shows the settings. Off by default: then they aren't read, and no cards are made.</summary>
    [AppWide]
    public bool AdvancedOn { get => _wide.AdvancedOn; set => _wide.AdvancedOn = value; }

    /// <summary>The cards of this instance on the Server Metrics page that the user resumed. They begin paused, so they take nothing.</summary>
    public List<string> FollowedMetrics { get; set; } = [];

    /// <summary>The section of this instance on the Server Metrics page is folded in.</summary>
    public bool MetricsFolded { get; set; }

    /// <summary>The cards for all instances together that are paused. The storage at first: that reads the size of every file.</summary>
    [AppWide]
    public List<string> PausedMetrics { get => _wide.PausedMetrics; set => _wide.PausedMetrics = value; }

    /// <summary>
    /// The activity and server console colours: true (the default) for white text on black, false for the usual
    /// black text on white. Set with the Dark console box under the console.
    /// </summary>
    [AppWide]
    public bool DarkConsole { get => _wide.DarkConsole; set => _wide.DarkConsole = value; }
    /// <summary>The log viewer has the newest lines at the top, not at the bottom.</summary>
    [AppWide]
    public bool LogNewestFirst { get => _wide.LogNewestFirst; set => _wide.LogNewestFirst = value; }
    /// <summary>The look of BDS Manager, by the name of the theme (see OreThemes).</summary>
    [AppWide]
    public string Theme { get => _wide.Theme; set => _wide.Theme = value; }

    /// <summary>The theme the console was last made dark or light for: a dark theme has a dark console, a light theme a light one.</summary>
    [AppWide]
    public string ConsoleTheme { get => _wide.ConsoleTheme; set => _wide.ConsoleTheme = value; }

    /// <summary>A day's log is deleted for good, not moved to the Recycle Bin: the tick in the question, as it was last left.</summary>
    [AppWide]
    public bool LogDeleteForGood { get => _wide.LogDeleteForGood; set => _wide.LogDeleteForGood = value; }
    /// <summary>Messages sent from the Console page are also posted on Discord, in the channels that have them switched on.</summary>
    [AppWide]
    public bool ConsoleToDiscord { get => _wide.ConsoleToDiscord; set => _wide.ConsoleToDiscord = value; }

    public DateTime? LastBackup { get; set; }

    /// <summary>Public UDP port range last applied to server.properties, e.g. "19135-19155".</summary>
    public string? UdpPorts { get; set; }

    /// <summary>Local UDP port range, if different from <see cref="UdpPorts"/>; null means the same.</summary>
    public string? LocalUdpPorts { get; set; }

    /// <summary>
    /// "Keep the public IP up to date automatically" on the Network Settings page: when on, the public IP is looked up each
    /// time BDS Manager starts and every 24 hours, and server-public-ip is updated silently if it changed.
    /// On by default; when off, server-public-ip is never changed automatically (the About page still looks the IP up to show it).
    /// </summary>
    public bool AutoUpdatePublicIp { get; set; } = true;

    /// <summary>Whether the public IP on the Network Settings page is IPv6 rather than IPv4 (the default). server-public-ip holds one address.</summary>
    public bool PublicIpV6 { get; set; }

    /// <summary>The network adapter chosen for this instance (its GUID): the only one players can join through. Null for the one Windows uses, and players can join through all of them.</summary>
    public string? NetworkAdapter { get; set; }

    /// <summary>What that adapter was called, for when it isn't in the PC any more.</summary>
    public string? NetworkAdapterName { get; set; }

    /// <summary>The address that adapter last had: if it gets another one, the router needs to know.</summary>
    public string? NetworkAdapterIp { get; set; }

    /// <summary>When the public IP was last looked up automatically: once for all instances.</summary>
    [AppWide]
    public DateTime? LastPublicIpCheck { get => _wide.LastPublicIpCheck; set => _wide.LastPublicIpCheck = value; }

    /// <summary>The instances whose servers ran when BDS Manager closed to update itself: they are started again.</summary>
    [AppWide]
    public List<string> StartAfterUpdate { get => _wide.StartAfterUpdate; set => _wide.StartAfterUpdate = value; }

    /// <summary>
    /// The instances whose servers run under BDS Manager now; emptied when it is closed as usual. Still there at the next start, it
    /// ended without that, such as in a crash or when Windows went down: with Auto start, those servers are started again.
    /// </summary>
    [AppWide]
    public List<string> RunningNow { get => _wide.RunningNow; set => _wide.RunningNow = value; }

    /// <summary>The folders of other copies of BDS Manager whose servers this one goes on using: not asked about again (see <see cref="AppMove"/>).</summary>
    [AppWide]
    public List<string> UsesServersOf { get => _wide.UsesServersOf; set => _wide.UsesServersOf = value; }

    /// <summary>Every instance has Auto start, also one that is added later. Each has it as <see cref="RestartAfterCrash"/>.</summary>
    [AppWide]
    public bool AutoStartAll { get => _wide.AutoStartAll; set => _wide.AutoStartAll = value; }

    /// <summary>Show the ports of a server each time the user starts it.</summary>
    [AppWide]
    public bool ShowPortsAtStart { get => _wide.ShowPortsAtStart; set => _wide.ShowPortsAtStart = value; }

    /// <summary>World backups also have the network settings of their instance (see <see cref="InstanceNetwork"/>), and a restore offers to bring them back. Off by default.</summary>
    [AppWide]
    public bool BackupNetworkSettings { get => _wide.BackupNetworkSettings; set => _wide.BackupNetworkSettings = value; }

    /// <summary>How many world backups run at the same time, for all instances together: 1 to 3. The others wait their turn (see <see cref="BackupQueue"/>).</summary>
    [AppWide]
    public int BackupsAtOnce { get => _wide.BackupsAtOnce; set => _wide.BackupsAtOnce = value; }

    /// <summary>World backups are on, for all instances: on by default. While they are off, no backup is made by itself.</summary>
    [AppWide]
    public bool BackupsOn { get => !_wide.BackupsOff; set => _wide.BackupsOff = !value; }

    /// <summary>"Default (No backup)" was made the default strategy once. The user can choose another default afterwards.</summary>
    [AppWide]
    public bool DefaultNoneMadeDefault { get => _wide.DefaultNoneMadeDefault; set => _wide.DefaultNoneMadeDefault = value; }

    /// <summary>Instances can have a network interface of their own. If not, all use the default one. Null is off.</summary>
    [AppWide]
    public bool? SeveralAdapters { get => _wide.SeveralAdapters; set => _wide.SeveralAdapters = value; }

    /// <summary>How worlds are backed up: the first is the default one. Null until version 4 has made it from the settings before it.</summary>
    [AppWide]
    public List<BackupStrategy>? BackupStrategies { get => _wide.BackupStrategies; set => _wide.BackupStrategies = value; }

    /// <summary>The folder that holds "world_backups" with the backups of all instances. Null for the Data folder.</summary>
    [AppWide]
    public string? BackupsFolder { get => _wide.BackupsFolder; set => _wide.BackupsFolder = value; }

    /// <summary>Single-Instance Mode or Multi-Instance Mode; null until it was chosen, at the first start.</summary>
    [AppWide]
    public BdsMode? Mode { get => _wide.Mode; set => _wide.Mode = Enum.IsDefined(value ?? BdsMode.Multi) ? value : null; }

    /// <summary>"Enable Module" of the Discord Webhook Integration: off, nothing is posted for any instance.</summary>
    [AppWide]
    public bool DiscordModule { get => _wide.DiscordModule; set => _wide.DiscordModule = value; }

    /// <summary>The version of BDS Manager last posted about as available, so each is mentioned once.</summary>
    [AppWide]
    public string? DiscordAppUpdatePosted { get => _wide.DiscordAppUpdatePosted; set => _wide.DiscordAppUpdatePosted = value; }

    /// <summary>The main switch of the Email Notification Configuration: off, no emails are sent.</summary>
    [AppWide]
    public bool EmailModule { get => _wide.EmailModule; set => _wide.EmailModule = value; }

    /// <summary>What emails are sent about: names of <see cref="DiscordEvent"/>. Nothing until it is chosen.</summary>
    [AppWide]
    public List<string> EmailTriggers { get => _wide.EmailTriggers; set => _wide.EmailTriggers = value ?? []; }

    /// <summary>The version of BDS Manager last emailed about as available, so each is mentioned once.</summary>
    [AppWide]
    public string? EmailAppUpdateSent { get => _wide.EmailAppUpdateSent; set => _wide.EmailAppUpdateSent = value; }

    /// <summary>The mail server emails are sent through: the one for all instances.</summary>
    [AppWide]
    public SmtpSettings Smtp { get => _wide.Smtp ??= new(); set => _wide.Smtp = value; }

    /// <summary>Whether each instance can have a mail server of its own (<see cref="OwnSmtp"/>) in place of <see cref="Smtp"/>.</summary>
    [AppWide]
    public bool SmtpPerInstance { get => _wide.SmtpPerInstance; set => _wide.SmtpPerInstance = value; }

    /// <summary>The mail server of this instance, used while <see cref="SmtpPerInstance"/> is on; null for the one for all instances.</summary>
    public SmtpSettings? OwnSmtp { get; set; }

    /// <summary>The version of the Bedrock server last emailed about as available for this instance, so each is mentioned once.</summary>
    public string? EmailServerUpdateSent { get; set; }

    /// <summary>The addresses the emails go to; empty for the sender's own.</summary>
    [AppWide]
    public List<string> EmailRecipients { get => _wide.EmailRecipients; set => _wide.EmailRecipients = value ?? []; }

    /// <summary>The emails also go to the accounts of the Web Management UI that have an email address. Off by default.</summary>
    [AppWide]
    public bool EmailWebUsers { get => _wide.EmailWebUsers; set => _wide.EmailWebUsers = value; }

    /// <summary>What the subject of each email begins with, before the event it is about.</summary>
    [AppWide]
    public string EmailSubjectPrefix { get => _wide.EmailSubjectPrefix; set => _wide.EmailSubjectPrefix = value ?? ""; }

    /// <summary>The firewall rules BDS Manager last made for this instance.</summary>
    public FirewallSet? Firewall { get; set; }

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

    /// <summary>What the console shows in place of the server's own banner when a world loads. See <see cref="BdsManager.ConsoleBanner"/>.</summary>
    public ConsoleBannerKind ConsoleBanner { get => _consoleBanner; set => _consoleBanner = Enum.IsDefined(value) ? value : ConsoleBannerKind.Original; }
    private ConsoleBannerKind _consoleBanner;

    /// <summary>The banner typed for <see cref="ConsoleBannerKind.Custom"/>, kept while another one is chosen.</summary>
    public string? ConsoleBannerText { get; set; }

    /// <summary>The banner has the colour of the instance.</summary>
    public bool ConsoleBannerColoured { get; set; } = true;

    /// <summary>Each world has its own allowlist and permissions, instead of one set for all worlds.</summary>
    public bool PlayersPerWorld { get; set; }

    /// <summary>The allowlist and permissions of the worlds that aren't loaded, by the full path of their folder.</summary>
    public Dictionary<string, WorldPlayers> WorldPlayers { get; set; } = [];

    /// <summary>XUIDs of the players who joined each world while BDS Manager ran it, by the full path of the world's folder.</summary>
    public Dictionary<string, List<string>> WorldJoined { get; set; } = [];

    /// <summary>Where BDS Manager keeps its data when the exe's folder can't be written to: %LOCALAPPDATA%\BDS Manager.</summary>
    public static string FallbackDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BDS Manager");

    /// <summary>What happened when the data folder was chosen at start-up, for the activity log; null if nothing to report.</summary>
    public static string? DataFolderNote { get; private set; }

    /// <summary>
    /// Everything BDS Manager keeps (settings, downloads, install backups, file hashes) lives in a "Data" folder next to
    /// BDS-Manager.exe. If the exe's folder can't be written to (Program Files, say), %LOCALAPPDATA%\BDS Manager is used.
    /// </summary>
    public static string AppDataDirectory { get; } = ChooseDataDirectory();

    /// <summary>False when the folder of BDS-Manager.exe can't be written to, so the data is in the Windows user's own profile.</summary>
    internal static bool DataBesideExe => AppDataDirectory != FallbackDataDirectory;

    private static string ChooseDataDirectory()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "Data");
        var chosen = portable;
        if (!CanWriteTo(portable))
        {
            DataFolderNote = $"The folder BDS-Manager.exe runs from can't be written to, so its data is kept in {FallbackDataDirectory} instead.";
            chosen = FallbackDataDirectory;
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

    public void Save()
    {
        if (_main == null) Store.Save(this);
        else Store.SaveBeside(this, _main);
    }
}
