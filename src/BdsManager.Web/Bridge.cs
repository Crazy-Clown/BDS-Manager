using System.Collections.Concurrent;
using BdsManager;

namespace BdsManager.Web;

/// <summary>
/// The web server's side of the channel to BDS Manager (see WebBridge): what BDS Manager last said about the instances and
/// their consoles, and the requests sent to it, each waiting for its reply. The pages read from here; nothing is decided here.
/// </summary>
internal sealed class Bridge(TextWriter toBdsManager, ILogger<Bridge> log)
{
    /// <summary>How many console lines of each instance are kept for the pages.</summary>
    public const int ConsoleLines = 500;

    /// <summary>How long a request waits for BDS Manager. A stop saves the world first, which can take a while.</summary>
    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromMinutes(2);

    private readonly object _lock = new();
    private readonly Dictionary<string, List<string>> _consoles = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<WebMessage>> _waiting = new();
    private IReadOnlyList<WebInstance> _instances = [];
    private int _nextId;

    /// <summary>Whether BDS Manager has said anything yet (it sends the instances first, right after starting this server).</summary>
    public bool Connected { get; private set; }

    /// <summary>A console line arrived: the instance and the line. For pages that show the console live.</summary>
    public event Action<string, string>? ConsoleLine;

    /// <summary>The instances changed.</summary>
    public event Action? InstancesChanged;

    /// <summary>The theme or the language changed.</summary>
    public event Action? SettingsChanged;

    /// <summary>A page of an instance changed: the instance and the page ("server").</summary>
    public event Action<string, string>? PageChanged;

    private readonly Dictionary<(string Instance, string Page), IReadOnlyList<WebSection>> _pages = new(new PageKey());
    private readonly Dictionary<string, IReadOnlyList<WebWorld>> _worlds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<WebPlayer>> _players = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The players of an instance changed: its name.</summary>
    public event Action<string>? PlayersChanged;

    /// <summary>The players of every instance, as BDS Manager last sent them, in the order of the instances.</summary>
    public IReadOnlyList<(string Instance, IReadOnlyList<WebPlayer> Players)> Players()
    {
        lock (_lock) return [.. _instances.Select(i => (i.Name, _players.TryGetValue(i.Name, out var p) ? p : (IReadOnlyList<WebPlayer>)[]))];
    }

    private readonly Dictionary<string, WebPlayerLog> _playerLogs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Today's visits to an instance changed: its name.</summary>
    public event Action<string>? PlayerLogsChanged;

    /// <summary>Today's visits to every instance BDS Manager has sent them for, in the order of the instances.</summary>
    public IReadOnlyList<(string Instance, WebPlayerLog Log)> PlayerLogs()
    {
        lock (_lock) return [.. _instances.Where(i => _playerLogs.ContainsKey(i.Name)).Select(i => (i.Name, _playerLogs[i.Name]))];
    }

    /// <summary>The worlds of an instance changed: its name.</summary>
    public event Action<string>? WorldsChanged;

    /// <summary>The worlds of every instance, as BDS Manager last sent them, in the order of the instances.</summary>
    public IReadOnlyList<(string Instance, IReadOnlyList<WebWorld> Worlds)> Worlds()
    {
        lock (_lock) return [.. _instances.Select(i => (i.Name, _worlds.TryGetValue(i.Name, out var w) ? w : (IReadOnlyList<WebWorld>)[]))];
    }

    /// <summary>The sections of a page of an instance, as BDS Manager last sent them; empty if it hasn't yet.</summary>
    public IReadOnlyList<WebSection> Page(string instance, string page)
    {
        lock (_lock) return _pages.TryGetValue((instance, page), out var sections) ? sections : [];
    }

    private sealed class PageKey : IEqualityComparer<(string Instance, string Page)>
    {
        public bool Equals((string Instance, string Page) a, (string Instance, string Page) b) =>
            string.Equals(a.Instance, b.Instance, StringComparison.OrdinalIgnoreCase) && a.Page == b.Page;
        public int GetHashCode((string Instance, string Page) k) => HashCode.Combine(k.Instance.ToUpperInvariant(), k.Page);
    }

    /// <summary>The last "settings" message: the theme as CSS, its font, the language. Null until BDS Manager sent one.</summary>
    public WebMessage? Settings { get; private set; }

    public IReadOnlyList<WebInstance> Instances { get { lock (_lock) return _instances; } }

    public WebInstance? Find(string name) => Instances.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The last console lines of an instance, oldest first.</summary>
    public IReadOnlyList<string> Console(string instance)
    {
        lock (_lock) return _consoles.TryGetValue(instance, out var lines) ? [.. lines] : [];
    }

    /// <summary>A message from BDS Manager.</summary>
    public void Receive(WebMessage message)
    {
        switch (message.Type)
        {
            case WebMessage.Instances:
                lock (_lock)
                {
                    _instances = message.List ?? [];
                    Connected = true;
                    // The consoles of instances that are gone (deleted, renamed) are forgotten.
                    foreach (var gone in _consoles.Keys.Where(k => _instances.All(i => !string.Equals(i.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
                        _consoles.Remove(gone);
                    foreach (var gone in _worlds.Keys.Where(k => _instances.All(i => !string.Equals(i.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
                        _worlds.Remove(gone);
                    foreach (var gone in _players.Keys.Where(k => _instances.All(i => !string.Equals(i.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
                        _players.Remove(gone);
                    foreach (var gone in _playerLogs.Keys.Where(k => _instances.All(i => !string.Equals(i.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
                        _playerLogs.Remove(gone);
                }
                InstancesChanged?.Invoke();
                break;
            case WebMessage.Console when message.Instance is { } instance:
                lock (_lock)
                {
                    if (!_consoles.TryGetValue(instance, out var lines) || message.Reset) _consoles[instance] = lines = [];
                    lines.AddRange(message.Lines ?? []);
                    if (lines.Count > ConsoleLines) lines.RemoveRange(0, lines.Count - ConsoleLines);
                }
                foreach (var line in message.Lines ?? []) ConsoleLine?.Invoke(instance, line);
                break;
            case WebMessage.Page when message.Instance is { } of && message.PageName is { } name:
                lock (_lock) _pages[(of, name)] = message.Sections ?? [];
                PageChanged?.Invoke(of, name);
                break;
            case WebMessage.Worlds when message.Instance is { } owner:
                lock (_lock) _worlds[owner] = message.WorldList ?? [];
                WorldsChanged?.Invoke(owner);
                break;
            case WebMessage.Players when message.Instance is { } of2:
                lock (_lock) _players[of2] = message.PlayerList ?? [];
                PlayersChanged?.Invoke(of2);
                break;
            case WebMessage.PlayerLogs when message is { Instance: { } of3, PlayerLog: { } playerLog }:
                lock (_lock) _playerLogs[of3] = playerLog;
                PlayerLogsChanged?.Invoke(of3);
                break;
            case WebMessage.Settings:
                lock (_lock) Settings = message;
                SettingsChanged?.Invoke();
                break;
            case WebMessage.Reply:
                if (_waiting.TryRemove(message.Id, out var waiting)) waiting.TrySetResult(message);
                break;
            default:
                log.LogWarning("BDS Manager sent a message this web server doesn't know: {Type}.", message.Type);
                break;
        }
    }

    /// <summary>
    /// Asks BDS Manager to do something, and waits for its answer. The account is the one signed in; BDS Manager checks the
    /// request again before doing anything.
    /// </summary>
    public async Task<WebMessage> AskAsync(string user, string action, string instance, string? command = null, CancellationToken ct = default,
        string? key = null, string? value = null, string? to = null)
    {
        var id = Interlocked.Increment(ref _nextId);
        var waiting = new TaskCompletionSource<WebMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = waiting;
        try
        {
            var line = WebBridge.Encode(new WebMessage(WebMessage.Request) { Id = id, User = user, Action = action, Instance = instance, Command = command, Key = key, Value = value, To = to });
            lock (toBdsManager) { toBdsManager.WriteLine(line); toBdsManager.Flush(); }
            return await waiting.Task.WaitAsync(ReplyTimeout, ct);
        }
        catch (TimeoutException)
        {
            return new WebMessage(WebMessage.Reply) { Id = id, Error = "BDS Manager didn't answer in time. Look on the PC." };
        }
        finally { _waiting.TryRemove(id, out _); }
    }
}
