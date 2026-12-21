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
    public async Task<WebMessage> AskAsync(string user, string action, string instance, string? command = null, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var waiting = new TaskCompletionSource<WebMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = waiting;
        try
        {
            var line = WebBridge.Encode(new WebMessage(WebMessage.Request) { Id = id, User = user, Action = action, Instance = instance, Command = command });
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
