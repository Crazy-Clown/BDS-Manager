using System.Text;

namespace BdsManager;

/// <summary>
/// What goes on with one instance while BDS Manager runs, whether it is the open one or not: its server, who is online,
/// its console, and what is planned for it.
/// </summary>
internal sealed class InstanceRun(Instance? instance) : IDisposable
{
    private const int MaxConsoleChars = 200_000;
    private readonly StringBuilder _console = new();

    /// <summary>Null for the time no instance is open.</summary>
    public Instance? Instance { get; } = instance;

    public ServerController Server { get; } = new();
    public PlayerActivity Players { get; } = new(DateTime.Now);

    /// <summary>The settings of an instance that isn't open, once they are needed. (The window has those of the open one.)</summary>
    public AppSettings? Settings { get; set; }

    public (string Path, DateTime Written, Dictionary<string, string> Values)? Properties { get; set; }
    public IReadOnlyDictionary<string, string>? StartedWith { get; set; } // server.properties when the server was started
    public bool AdvancedChanged { get; set; }      // advanced settings were changed, and the user wasn't asked about a restart yet
    public NetworkFields? Net { get; set; }        // on the Network Settings page

    public MetricHistory Metrics { get; } = new();          // on the Server Metrics page
    public MetricReader MetricReader { get; } = new();
    public MetricsPanel? MetricsPanel { get; set; }
    public OreSection? MetricsSection { get; set; }
    public (StorageUse? Use, DateTime At)? Storage { get; set; }

    public bool Restarting { get; set; }           // Restart was clicked, and the server isn't up again yet
    public bool VersionLookedUp { get; set; }      // the version of a server that was never opened
    public bool Busy { get; set; }

    /// <summary>The process in the log of BDS Manager itself (AppLog) that keeps it busy, if it has one.</summary>
    public int? AppProcess { get; set; }
    public BackupActivity? Backup { get; set; }    // the backup that keeps it busy; others can be opened meanwhile
    public bool StartChecking { get; set; }        // the firewall is checked before a start
    public bool RunningOnce { get; set; }          // the server runs only to create its files
    public string? LoadedWorld { get; set; }       // from its "Level Name: …" line; null when it isn't running
    public (int? Id, DateTime? Started)? External { get; set; } // a server in its folder that BDS Manager didn't start
    public (DateTime Written, int? Max) MaxPlayers { get; set; }

    public CrashRestarts CrashRestarts { get; } = new();
    public DateTime? CrashRestartAt { get; set; }
    public RestartSchedule? RestartSchedule { get; set; }
    public DateTime? NextBackup { get; set; }
    public int? BackupEvery { get; set; }          // the minutes NextBackup was reckoned with

    public ServerRelease? Latest { get; set; }
    public PendingInstall? Pending { get; set; }
    public bool InstallStarted { get; set; }
    public ServerRelease? AutoInstallTarget { get; set; }
    public bool AutoInstallRunning { get; set; }
    public DateTime AutoInstallNotBefore { get; set; }
    public bool ExternalServerNoted { get; set; }
    public bool UpdateOfferWaiting { get; set; }
    public (Version Version, DateTime At)? LastOffer { get; set; }
    public DateTime? LastAutoCheckAttempt { get; set; }
    public bool AutoCheckRunning { get; set; }
    public bool StartupCheckOwed { get; set; }     // the check at start-up hasn't had an answer yet
    public int StartupCheckFailures { get; set; }

    public PlayerHistory? History { get; set; }
    public bool HistoryProblemLogged { get; set; }
    public string? WaitingProblem { get; set; }
    public EmptyAllowlistBanner EmptyAllowlist { get; } = new();
    public bool AskingEmptyAllowlist { get; set; }
    public bool WarningsIgnored { get; set; }
    public bool FirewallRepairWaiting { get; set; }
    public bool AdapterLost { get; set; }          // told the user that its network interface has no connection

    public string? DiscordOnline { get; set; }     // the world that is online according to Discord
    public bool DiscordBackSoon { get; set; }

    /// <summary>True while it needs looking after: its server runs, or is started again in a moment.</summary>
    public bool Active => Server.IsRunning || CrashRestartAt != null || Busy;

    public string Console => _console.ToString();
    public BannerFilter Banner { get; } = new(); // finds the server's banner among its lines

    public void AddToConsole(string line)
    {
        if (_console.Length > MaxConsoleChars) _console.Remove(0, MaxConsoleChars / 2);
        _console.AppendLine(line);
    }

    public void Dispose()
    {
        Server.Dispose();
        MetricsSection?.Dispose();
    }
}

/// <summary>A server that is downloaded but not installed yet.</summary>
internal sealed record PendingInstall(ServerRelease Release, string ZipPath);
