using System.Globalization;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>One of the daily log files.</summary>
public sealed record LogDay(DateTime Day, string Path, long Size);

/// <summary>Which lines of a log file are shown, in the order of the drop-down.</summary>
public enum LogFilter
{
    Everything,
    Server,
    Players,
    Manager,
    Problems,
}

/// <summary>Reads the daily log files (see <see cref="ActivityLog"/>), in which the lines of the server and of BDS Manager are mixed.</summary>
public static partial class LogFiles
{
    /// <summary>The daily files in the folder, the newest first.</summary>
    public static IReadOnlyList<LogDay> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var days = new List<LogDay>();
        foreach (var path in Directory.GetFiles(folder, "*.log"))
        {
            if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            // Asked of the open file: the folder has an old size for the one being written.
            using var file = Open(path);
            days.Add(new LogDay(day, path, file.Length));
        }
        return [.. days.OrderByDescending(d => d.Day)];
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Reads a file that may be written to at the same time.</summary>
    public static string[] Read(string path)
    {
        using var reader = new StreamReader(Open(path));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return [.. lines];
    }

    /// <summary>
    /// The time BDS Manager puts before its own lines: "[16:44:26] ", with the name of the instance in front if there are
    /// several. The server's have the date too, or no time at all.
    /// </summary>
    [GeneratedRegex(@"^(?:\[(?<instance>[^\[\]]+)\] )?\[(?<time>\d\d:\d\d:\d\d)\] ")]
    private static partial Regex ManagerLine();

    [GeneratedRegex(@"\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d(?::\d+)? (?:WARN|WARNING|ERROR|FATAL)\]")]
    private static partial Regex ServerProblemLine();

    [GeneratedRegex(@"\b(?:fail(?:ed|s|ure)?|errors?|could not|couldn't|didn't stop|unexpectedly|force-closed)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ManagerProblem();

    [GeneratedRegex(@"^\[(?!\d\d:\d\d:\d\d\]|\d{4}-\d\d-\d\d )[^\[\]]+\] \[(?:\d\d:\d\d:\d\d\]|\d{4}-\d\d-\d\d )")]
    private static partial Regex InstanceLine();

    /// <summary>The line says which instance it is of.</summary>
    internal static bool NamesInstance(string line) => InstanceLine().IsMatch(line);

    /// <summary>What a line of BDS Manager says after the time; null for a line of the server.</summary>
    internal static string? ManagerText(string line) => ManagerLine().Match(line) is { Success: true } own ? line[own.Length..] : null;

    /// <summary>The world the server says it loads in this line, or null.</summary>
    internal static string? WorldIn(string line) => LevelName().Match(line) is { Success: true } level ? level.Groups["name"].Value : null;

    /// <summary>The lines to show: of the kind chosen, and with the text searched for in them.</summary>
    public static IEnumerable<string> Filter(IEnumerable<string> lines, LogFilter filter, string search) => lines.Where(line =>
        (filter switch
        {
            LogFilter.Server => !ManagerLine().IsMatch(line),
            LogFilter.Manager => ManagerLine().IsMatch(line),
            LogFilter.Problems => ManagerLine().IsMatch(line) ? ManagerProblem().IsMatch(line) : ServerProblemLine().IsMatch(line),
            LogFilter.Players => PlayerLists.ParsePlayerLine(line) != null || ManagerLine().Match(line) is { Success: true } m && line[m.Length..].StartsWith("Kicked ", StringComparison.Ordinal),
            _ => true,
        }) && (search.Length == 0 || line.Contains(search, StringComparison.CurrentCultureIgnoreCase)));

    // ───────────────────────────── Visits of players ─────────────────────────────

    [GeneratedRegex(@"\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)")]
    private static partial Regex ServerTime();

    [GeneratedRegex(@"Level Name:\s*(?<name>.+?)\s*$")]
    private static partial Regex LevelName();

    /// <summary>
    /// The visits in the log files, the days in order, up to <paramref name="until"/> (local time). One that has no end in
    /// them, because BDS Manager was cut off, ends at the last line before the server started again. The world is empty if
    /// it isn't known.
    /// </summary>
    public static IReadOnlyList<Visit> Visits(IEnumerable<(DateTime Day, IEnumerable<string> Lines)> days, DateTime until)
    {
        var visits = new List<Visit>();
        var online = new Dictionary<string, Visit>(StringComparer.Ordinal);
        var world = "";
        DateTime? last = null;

        void EveryoneLeft(DateTime? at)
        {
            foreach (var visit in online.Values) visits.Add(visit with { Left = at is { } end ? Utc(end) : visit.Joined });
            online.Clear();
        }

        foreach (var (day, lines) in days)
            foreach (var line in lines)
            {
                var own = ManagerLine().Match(line);
                DateTime? at = null;
                if (own.Success)
                {
                    if (TimeSpan.TryParse(own.Groups["time"].Value, CultureInfo.InvariantCulture, out var time)) at = day.Date + time;
                }
                else if (ServerTime().Match(line) is { Success: true } m && DateTime.TryParseExact(m.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss",
                             CultureInfo.InvariantCulture, DateTimeStyles.None, out var full)) at = full;
                if (at >= until) continue;

                if (own.Success)
                {
                    var text = line[own.Length..];
                    if (text.StartsWith("Server stopped (", StringComparison.Ordinal)) EveryoneLeft(at);
                    else if (text.StartsWith("Server started (", StringComparison.Ordinal) ||
                             text.StartsWith("BDS Manager ", StringComparison.Ordinal) && text.EndsWith(" started.", StringComparison.Ordinal))
                    {
                        EveryoneLeft(last);
                        world = "";
                    }
                }
                else if (LevelName().Match(line) is { Success: true } level) world = level.Groups["name"].Value;
                else if (at is { } now && PlayerLists.ParsePlayerLine(line) is { } player)
                {
                    if (!line.Contains("disconnected", StringComparison.OrdinalIgnoreCase))
                        online.TryAdd(player.Xuid, new Visit(player.Xuid, player.Name, world, Utc(now), null));
                    else if (online.Remove(player.Xuid, out var visit)) visits.Add(visit with { Left = Utc(now) });
                }
                last = at ?? last;
            }
        EveryoneLeft(last);
        return visits;
    }

    private static DateTime Utc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

    /// <summary>
    /// The visits of one instance. The log files are shared and older ones don't say which instance ran, so with several
    /// instances only visits to a world that just one of them has can be told apart.
    /// </summary>
    public static IReadOnlyList<Visit> Of(int instance, IReadOnlyList<Visit> visits, IReadOnlyList<IReadOnlyCollection<string>> worldsOfInstances)
    {
        if (worldsOfInstances.Count == 1) return visits;
        bool Has(int i, Visit v) => worldsOfInstances[i].Contains(v.World, StringComparer.OrdinalIgnoreCase);
        return [.. visits.Where(v => Enumerable.Range(0, worldsOfInstances.Count).Where(i => Has(i, v)).ToList() is [var only] && only == instance)];
    }
}
