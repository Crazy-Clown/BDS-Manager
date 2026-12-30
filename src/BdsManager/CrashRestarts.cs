namespace BdsManager;

/// <summary>
/// Decides whether a server that stopped unexpectedly is started again: at most <see cref="MaxPerHour"/> times within
/// an hour, waiting a little longer each time, so a server that can't run isn't started over and over.
/// </summary>
public sealed class CrashRestarts
{
    public const int MaxPerHour = 3;
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    private readonly List<DateTime> _restarts = [];

    /// <summary>How often the server was started again within the last hour, as of the last crash.</summary>
    public int Count => _restarts.Count;

    /// <summary>The server stopped unexpectedly: how long to wait before starting it again, or null to leave it stopped.</summary>
    public TimeSpan? Next(DateTime now)
    {
        _restarts.RemoveAll(at => now - at >= Window);
        if (_restarts.Count >= MaxPerHour) return null;
        _restarts.Add(now);
        return Waits[_restarts.Count - 1];
    }

    internal IReadOnlyList<DateTime> Times => _restarts;

    /// <summary>Goes on from what another BDS Manager counted.</summary>
    internal void Continue(IEnumerable<DateTime> times)
    {
        _restarts.Clear();
        _restarts.AddRange(times);
    }

    /// <summary>Starts counting again: the user started the server, or another instance was opened.</summary>
    public void Reset() => _restarts.Clear();
}
