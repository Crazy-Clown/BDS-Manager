using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BdsManager;

/// <summary>One visit of a player to the server. Times are UTC; <see cref="Left"/> is null while they are online.</summary>
public sealed record Visit(string Xuid, string Name, string World, DateTime Joined, DateTime? Left)
{
    public TimeSpan Length(DateTime now) => (Left ?? now) is var end && end > Joined ? end - Joined : TimeSpan.Zero;
}

/// <summary>What the list of players shows about one of them.</summary>
public sealed record PlayerTimes(DateTime LastSeen, TimeSpan Total, bool Online);

/// <summary>
/// The visits of players to the server of one instance, kept in its data folder. Finished visits are added to
/// player-history.jsonl, one per line. Those going on are in player-history-online.json, written again every minute, so
/// that little is lost when BDS Manager is cut off: they then end when they were last written.
/// </summary>
public sealed class PlayerHistory
{
    public const string FileName = "player-history.jsonl";
    public const string OnlineFileName = "player-history-online.json";

    /// <summary>The same visit can be read twice (from the log files, or after being cut off): the times differ by less than this.</summary>
    private static readonly TimeSpan SameVisit = TimeSpan.FromSeconds(10);

    private sealed record OnlineFile(DateTime Seen, List<Visit> Visits);

    private string _folder;
    private readonly List<Visit> _visits = [];
    private readonly Dictionary<string, Visit> _online = new(StringComparer.Ordinal);
    private readonly List<Visit> _cutOff = []; // online when BDS Manager last closed: ended for now

    /// <summary>Reads the history, without visits that ended more than <paramref name="keepDays"/> days ago (0 keeps all).</summary>
    public PlayerHistory(string folder, DateTime now, int keepDays)
    {
        _folder = folder;
        Try(() =>
        {
            if (!File.Exists(HistoryPath)) return;
            foreach (var line in File.ReadLines(HistoryPath))
                if (Parse(line) is { } visit) _visits.Add(visit);
        });
        Try(() =>
        {
            if (!File.Exists(OnlinePath)) return;
            OnlineFile? cutOff = null;
            try { cutOff = JsonSerializer.Deserialize<OnlineFile>(File.ReadAllText(OnlinePath)); }
            catch (JsonException) { } // damaged: those visits can't be told any more
            foreach (var visit in cutOff?.Visits ?? [])
                if (visit is { Xuid: not null, Name: not null, World: not null } && !Known(visit))
                {
                    var ended = visit with { Left = cutOff!.Seen > visit.Joined ? cutOff.Seen : visit.Joined };
                    Add(ended);
                    _cutOff.Add(ended);
                }
            File.Delete(OnlinePath);
        });
        Prune(now, keepDays);
    }

    /// <summary>The instance was renamed, and its data folder with it.</summary>
    public void MovedTo(string folder) => _folder = folder;

    private string HistoryPath => Path.Combine(_folder, FileName);
    private string OnlinePath => Path.Combine(_folder, OnlineFileName);

    /// <summary>Why the history couldn't be read or saved, the first time that happens.</summary>
    public string? Problem { get; private set; }

    /// <summary>Every visit, the newest first.</summary>
    public IReadOnlyList<Visit> Visits => [.. _online.Values.Concat(_visits).OrderByDescending(v => v.Joined)];

    public void Joined(string xuid, string name, string world, DateTime now)
    {
        if (_online.TryAdd(xuid, new Visit(xuid, name, world, now, null))) SaveOnline(now);
    }

    public void Left(string xuid, DateTime now)
    {
        if (!_online.Remove(xuid, out var visit)) return;
        Add(visit with { Left = now });
        SaveOnline(now);
    }

    /// <summary>Nobody is on the server any more.</summary>
    public void EveryoneLeft(DateTime now)
    {
        if (_online.Count == 0) return;
        foreach (var visit in _online.Values) Add(visit with { Left = now });
        _online.Clear();
        SaveOnline(now);
    }

    /// <summary>
    /// The server went on running while one BDS Manager took over from another, and these players are still on it: their visits
    /// go on as if nothing had happened.
    /// </summary>
    public void Continue(IEnumerable<string> xuids, DateTime now)
    {
        var again = _cutOff.Where(v => xuids.Contains(v.Xuid) && _visits.Contains(v)).ToList();
        _cutOff.Clear();
        foreach (var visit in again)
        {
            _visits.Remove(visit);
            _online[visit.Xuid] = visit with { Left = null };
        }
        if (again.Count == 0) return;
        SaveAll();
        SaveOnline(now);
    }

    /// <summary>Every minute: notes that those online still are.</summary>
    public void StillOnline(DateTime now)
    {
        if (_online.Count > 0) SaveOnline(now);
    }

    /// <summary>Adds finished visits from elsewhere, leaving out those already here. Returns how many were added.</summary>
    public int Import(IEnumerable<Visit> visits)
    {
        var added = 0;
        foreach (var visit in visits)
        {
            if (visit.Left == null || Known(visit)) continue;
            _visits.Add(visit);
            added++;
        }
        if (added > 0) SaveAll();
        return added;
    }

    /// <summary>How many visits <see cref="Prune"/> would delete.</summary>
    public int OlderThan(DateTime now, int keepDays) => keepDays <= 0 ? 0 : _visits.Count(v => v.Left < now.AddDays(-keepDays));

    /// <summary>Deletes the visits that ended more than this many days ago (0 keeps all).</summary>
    public void Prune(DateTime now, int keepDays)
    {
        if (OlderThan(now, keepDays) == 0) return;
        _visits.RemoveAll(v => v.Left < now.AddDays(-keepDays));
        SaveAll();
    }

    /// <summary>Deletes every finished visit. Those of players online now stay, as they aren't over.</summary>
    public void Clear()
    {
        _visits.Clear();
        SaveAll();
    }

    /// <summary>
    /// The finished visits in an instance's data folder, read without changing anything there (the constructor also takes
    /// in the visits a running server was cut off in): for the web pages, about instances whose history isn't loaded.
    /// </summary>
    public static IReadOnlyList<Visit> ReadVisits(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try { return File.Exists(path) ? [.. File.ReadLines(path).Select(Parse).OfType<Visit>()] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The visits of a day (local time), the newest first: also one that began before it and wasn't over yet.</summary>
    public static IReadOnlyList<Visit> OfDay(IEnumerable<Visit> visits, DateTime day)
    {
        var (from, until) = (day.Date.ToUniversalTime(), day.Date.AddDays(1).ToUniversalTime());
        return [.. visits.Where(v => v.Joined < until && (v.Left == null || v.Left >= from)).OrderByDescending(v => v.Joined)];
    }

    /// <summary>When each player was last on and for how long in all, by XUID, from visits such as <see cref="ReadVisits"/>'.</summary>
    public static IReadOnlyDictionary<string, PlayerTimes> TimesOf(IEnumerable<Visit> visits, DateTime now) =>
        visits.GroupBy(v => v.Xuid).ToDictionary(g => g.Key, g => new PlayerTimes(
            g.Max(v => v.Left ?? now), g.Aggregate(TimeSpan.Zero, (sum, v) => sum + v.Length(now)), g.Any(v => v.Left == null)));

    /// <summary>When each player was last on and for how long in all, by XUID.</summary>
    public IReadOnlyDictionary<string, PlayerTimes> Times(DateTime now) =>
        _visits.Concat(_online.Values).GroupBy(v => v.Xuid).ToDictionary(g => g.Key, g => new PlayerTimes(
            g.Max(v => v.Left ?? now), g.Aggregate(TimeSpan.Zero, (sum, v) => sum + v.Length(now)), _online.ContainsKey(g.Key)));

    /// <summary>The visits as a table for Excel and other spreadsheets, in local time.</summary>
    public static string Csv(IEnumerable<Visit> visits, DateTime now, char separator)
    {
        var text = new StringBuilder();
        void Row(params string[] cells) => text.AppendJoin(separator, cells.Select(c => Cell(c, separator))).Append("\r\n");
        static string Time(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Row("Player", "XUID", "World", "Joined", "Left", "Minutes");
        foreach (var v in visits)
            Row(v.Name, v.Xuid, v.World, Time(v.Joined), v.Left is { } left ? Time(left) : "",
                ((int)Math.Round(v.Length(now).TotalMinutes)).ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private static string Cell(string value, char separator)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value; // the name of a world is never a formula
        return value.Contains(separator) || value.IndexOfAny(['"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    private bool Known(Visit visit) => _visits.Any(v => v.Xuid == visit.Xuid && (v.Joined - visit.Joined).Duration() < SameVisit);

    private static Visit? Parse(string line)
    {
        try { return JsonSerializer.Deserialize<Visit>(line) is { Xuid: not null, Name: not null, World: not null, Left: not null } visit ? visit : null; }
        catch (JsonException) { return null; } // a line cut off by a power cut
    }

    private void Add(Visit visit)
    {
        _visits.Add(visit);
        Try(() =>
        {
            Directory.CreateDirectory(_folder);
            // On a line of its own, also after one that was cut off.
            var whole = !File.Exists(HistoryPath) || EndsWithNewLine(HistoryPath);
            File.AppendAllText(HistoryPath, (whole ? "" : "\n") + JsonSerializer.Serialize(visit) + "\n");
        });
    }

    private static bool EndsWithNewLine(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length == 0) return true;
        file.Seek(-1, SeekOrigin.End);
        return file.ReadByte() == '\n';
    }

    private void SaveAll() => Try(() =>
    {
        Directory.CreateDirectory(_folder);
        Replace(HistoryPath, string.Concat(_visits.OrderBy(v => v.Joined).Select(v => JsonSerializer.Serialize(v) + "\n")));
    });

    private void SaveOnline(DateTime now) => Try(() =>
    {
        if (_online.Count == 0)
        {
            if (File.Exists(OnlinePath)) File.Delete(OnlinePath);
            return;
        }
        Directory.CreateDirectory(_folder);
        Replace(OnlinePath, JsonSerializer.Serialize(new OnlineFile(now, [.. _online.Values])));
    });

    private static void Replace(string path, string text)
    {
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Problem ??= ex.Message; }
    }
}
