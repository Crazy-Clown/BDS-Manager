using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>
/// Follows who is on the server from its console output ("Player connected" / "Player disconnected"), to tell how
/// long it has been since anyone was online. Before BDS Manager has watched for a while it can't know who was on,
/// so the quiet time counts from when tracking started, never from earlier.
/// </summary>
public sealed partial class PlayerActivity
{
    private readonly Dictionary<string, string> _online = new(StringComparer.Ordinal); // XUID → name

    public PlayerActivity(DateTime startedWatching) => NoPlayersSince = startedWatching;

    /// <summary>Players online now, by XUID.</summary>
    public int OnlineCount => _online.Count;

    /// <summary>The names of the players online now, in alphabetical order.</summary>
    public IReadOnlyList<string> OnlineNames => _online.Values.Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The players online now, XUID → name (a copy).</summary>
    public IReadOnlyDictionary<string, string> OnlinePlayers => new Dictionary<string, string>(_online, StringComparer.Ordinal);

    /// <summary>Since when nobody has been online; null while someone is.</summary>
    public DateTime? NoPlayersSince { get; private set; }

    /// <summary>How long nobody has been online (zero while someone is).</summary>
    public TimeSpan QuietFor(DateTime now) =>
        _online.Count == 0 && NoPlayersSince is { } since && now > since ? now - since : TimeSpan.Zero;

    /// <summary>Reads one line of console output. Returns true if it changed who is online.</summary>
    public bool OnLine(string line, DateTime now)
    {
        if (PlayerLists.ParsePlayerLine(line) is not { } player) return false;
        if (line.Contains("disconnected", StringComparison.OrdinalIgnoreCase))
        {
            if (!_online.Remove(player.Xuid)) return false;
            if (_online.Count == 0) NoPlayersSince = now;
            return true;
        }
        // "Player connected" or "Player Spawned"
        if (!_online.TryAdd(player.Xuid, player.Name)) return false;
        NoPlayersSince = null;
        return true;
    }

    /// <summary>The server stopped: nobody can be on it any more.</summary>
    public void ServerStopped(DateTime now)
    {
        if (_online.Count == 0) return;
        _online.Clear();
        NoPlayersSince = now;
    }

    /// <summary>Goes on from what another BDS Manager knew about the running server.</summary>
    internal void Continue(IReadOnlyDictionary<string, string> online, DateTime? noPlayersSince)
    {
        _online.Clear();
        foreach (var (xuid, name) in online) _online[xuid] = name;
        NoPlayersSince = _online.Count > 0 ? null : noPlayersSince ?? NoPlayersSince;
    }

    /// <summary>
    /// The server's own count (from the "list" command) says players are on that BDS Manager didn't see join:
    /// the quiet time starts again from now.
    /// </summary>
    public void PlayersReported(int count, DateTime now)
    {
        if (count > 0 && _online.Count == 0) NoPlayersSince = now;
    }

    [GeneratedRegex(@"There are (?<n>\d+)/(?<max>\d+) players online", RegexOptions.IgnoreCase)]
    private static partial Regex ListLine();

    /// <summary>The player count in the reply to "list": "There are 0/10 players online:". Null for any other line.</summary>
    public static int? ParseListCount(string line) =>
        ListLine().Match(line) is { Success: true } m && int.TryParse(m.Groups["n"].Value, out var n) ? n : null;
}
