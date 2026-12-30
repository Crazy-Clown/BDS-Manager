namespace BdsManager;

// Several instances at once. The pages show the open instance, but every instance has a server of its own that keeps
// running, with its players, restarts, updates and backups, when another one is opened.
//
// The rest of MainForm is written for "the instance at hand": _server, _players, _settings and so on are those of Here.
// That is the open instance, unless the code was started for another one with For(run, …); it stays with that one through
// every await. What only belongs on the pages is skipped while Elsewhere is true.
public sealed partial class MainForm
{
    private readonly AppSettings _main = AppSettings.Load(); // BDS Manager's own settings, and those of the open instance
    private readonly Dictionary<Instance, InstanceRun> _runs = [];
    private readonly InstanceRun _none = new(null);
    private static readonly AsyncLocal<InstanceRun?> AtHand = new();

    private InstanceRun Open => RunOf(_main.CurrentInstance);

    private InstanceRun Here => AtHand.Value ?? Open;

    /// <summary>True while this is about an instance that the pages don't show.</summary>
    private bool Elsewhere => AtHand.Value is { } run && run != Open;

    private AppSettings _settings => Here is { Instance: { } instance } run && run != Open ? run.Settings ??= Store.ReadInstance(instance).For(instance, _main) : _main;

    private ServerController _server => Here.Server;
    private PlayerActivity _players => Here.Players;
    private string HereName => Here.Instance?.Name ?? "";

    private bool _busy { get => Here.Busy; set => Here.Busy = value; }
    private bool _startChecking { get => Here.StartChecking; set => Here.StartChecking = value; }
    private bool _runningOnce { get => Here.RunningOnce; set => Here.RunningOnce = value; }
    private string? _loadedWorld { get => Here.LoadedWorld; set => Here.LoadedWorld = value; }
    private (int? Id, DateTime? Started)? _external { get => Here.External; set => Here.External = value; }
    private (DateTime Written, int? Max) _maxPlayers { get => Here.MaxPlayers; set => Here.MaxPlayers = value; }
    private CrashRestarts _crashRestarts => Here.CrashRestarts;
    private DateTime? _crashRestartAt { get => Here.CrashRestartAt; set => Here.CrashRestartAt = value; }
    private RestartSchedule? _restartSchedule { get => Here.RestartSchedule; set => Here.RestartSchedule = value; }
    private ServerRelease? _latest
    {
        get => Here.Latest;
        set
        {
            Here.Latest = value;
            if (value != null) NoteRelease(value); // another instance of the same kind can use it too
        }
    }
    private PendingInstall? _pending { get => Here.Pending; set => Here.Pending = value; }
    private bool _installStarted { get => Here.InstallStarted; set => Here.InstallStarted = value; }
    private ServerRelease? _autoInstallTarget { get => Here.AutoInstallTarget; set => Here.AutoInstallTarget = value; }
    private bool _autoInstallRunning { get => Here.AutoInstallRunning; set => Here.AutoInstallRunning = value; }
    private DateTime _autoInstallNotBefore { get => Here.AutoInstallNotBefore; set => Here.AutoInstallNotBefore = value; }
    private bool _externalServerNoted { get => Here.ExternalServerNoted; set => Here.ExternalServerNoted = value; }
    private bool _updateOfferWaiting { get => Here.UpdateOfferWaiting; set => Here.UpdateOfferWaiting = value; }
    private (Version Version, DateTime At)? _lastOffer { get => Here.LastOffer; set => Here.LastOffer = value; }
    private DateTime? _lastAutoCheckAttempt { get => Here.LastAutoCheckAttempt; set => Here.LastAutoCheckAttempt = value; }
    private bool _autoCheckRunning { get => Here.AutoCheckRunning; set => Here.AutoCheckRunning = value; }
    private PlayerHistory? _history { get => Here.History; set => Here.History = value; }
    private bool _historyProblemLogged { get => Here.HistoryProblemLogged; set => Here.HistoryProblemLogged = value; }
    private string? _waitingProblem { get => Here.WaitingProblem; set => Here.WaitingProblem = value; }
    private EmptyAllowlistBanner _emptyAllowlist => Here.EmptyAllowlist;
    private bool _askingEmptyAllowlist { get => Here.AskingEmptyAllowlist; set => Here.AskingEmptyAllowlist = value; }
    private bool _warningsIgnored { get => Here.WarningsIgnored; set => Here.WarningsIgnored = value; }
    private bool _firewallRepairWaiting { get => Here.FirewallRepairWaiting; set => Here.FirewallRepairWaiting = value; }
    private string? _discordOnline { get => Here.DiscordOnline; set => Here.DiscordOnline = value; }
    private bool _discordBackSoon { get => Here.DiscordBackSoon; set => Here.DiscordBackSoon = value; }

    private InstanceRun RunOf(Instance? instance)
    {
        if (instance == null) return _none;
        if (_runs.TryGetValue(instance, out var run)) return run;
        run = new InstanceRun(instance);
        _runs.Add(instance, run);
        run.Server.NumberedOutput += (line, number) => RunOnUi(() => For(run, () =>
        {
            OnServerOutput(line);
            run.Server.Handled = Math.Max(run.Server.Handled, number); // for the service: the next BDS Manager goes on after it
        }));
        run.Server.Crashed += code => RunOnUi(() => For(run, () => { if (!_runningOnce) ServerCrashed(code); }));
        run.Server.Exited += code => RunOnUi(() => For(run, () => ServerExited(code)));
        return run;
    }

    /// <summary>The servers BDS Manager runs, in the order of the list of instances.</summary>
    private List<InstanceRun> RunningRuns => [.. AllInstances.Where(_runs.ContainsKey).Select(i => _runs[i]).Where(r => r.Server.IsRunning)];

    /// <summary>The open instance, and every other that needs looking after.</summary>
    private List<InstanceRun> ActiveRuns => [.. _runs.Values.Where(r => r == Open || r.Active)];

    private bool AnyBusy => _none.Busy || _runs.Values.Any(r => r.Busy);

    /// <summary>
    /// Busy with something other than a backup of one of its worlds. A backup goes on by itself, so what has nothing to do
    /// with the world being backed up (a new instance, the window of a new world, another BDS mode) need not wait for it.
    /// </summary>
    private bool Occupied => Here.Busy && Here.Backup == null;

    private bool AnyOccupied => _none.Busy || _runs.Values.Any(r => r.Busy && r.Backup == null);

    /// <summary>A new instance is being set up while the instance that was open is backed up: the new one is the busy one once it is opened.</summary>
    private bool _besideBackup;

    /// <summary>Does something for one instance, whether it is open or not. Null: for the open one.</summary>
    private static void For(InstanceRun? run, Action action)
    {
        var before = AtHand.Value;
        AtHand.Value = run?.Instance == null ? null : run;
        try { action(); }
        finally { AtHand.Value = before; }
    }

    private static T For<T>(InstanceRun? run, Func<T> read)
    {
        var before = AtHand.Value;
        AtHand.Value = run?.Instance == null ? null : run;
        try { return read(); }
        finally { AtHand.Value = before; }
    }

    private static async Task ForAsync(InstanceRun? run, Func<Task> action)
    {
        AtHand.Value = run?.Instance == null ? null : run; // in an async method, so it is as before for the caller
        await action();
    }

    private static async Task<T> ForAsync<T>(InstanceRun? run, Func<Task<T>> action)
    {
        AtHand.Value = run?.Instance == null ? null : run;
        return await action();
    }

    /// <summary>Does something for each instance that needs looking after, without waiting for one before the next.</summary>
    private void ForActive(Func<Task> action)
    {
        foreach (var run in ActiveRuns) _ = ForAsync(run, action);
    }

    private void ServerExited(int code)
    {
        foreach (var line in Here.Banner.Rest()) ShowConsoleLine(line);
        Log($"Server stopped (exit code {code}).");
        DiscordServerStopped();
        _players.ServerStopped(DateTime.Now);
        EndVisits();
        _loadedWorld = null;
        ReloadPlayersPanel();
        RefreshServerState();
        RefreshWorld();
        _server.EndDealtWith = true;
    }

    /// <summary>The console of the open instance: every instance has its own.</summary>
    private void ShowConsole()
    {
        _logBox.ShowAll(Open.Console);
    }

    /// <summary>Forgets what is kept for instances that aren't listed any more. The settings of the others are read again when they are needed.</summary>
    private void TidyRuns()
    {
        foreach (var run in _runs.Values.ToList())
        {
            run.Settings = null;
            if (_main.Instances?.Contains(run.Instance!) == true || run.Active) continue;
            _runs.Remove(run.Instance!);
            run.Dispose();
        }
    }

    private void ReloadPlayersPanel()
    {
        if (!Elsewhere) _playersPanel?.Reload();
    }
}
