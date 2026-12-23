using System.Globalization;

namespace BdsManager;

// The web pages' Players page: for each instance, the players who are online, then (while its allowlist is on) those on
// the allowlist who aren't; and their Player Logs page: today's visits, from the player history of each instance. Only read
// here: nothing about the players is changed from the web.
public sealed partial class MainForm
{
    private readonly Dictionary<string, string> _webPlayersSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The most visits of a day that are sent for an instance.</summary>
    private const int MaxWebVisits = 500;

    /// <summary>The players of every instance, and today's visits, each sent when something about them changed since the last time.</summary>
    private void SendWebPlayers()
    {
        var minute = DateTime.Now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture); // the time online grows
        foreach (var instance in AllInstances)
        {
            var run = RunOf(instance);
            var stamp = For(run, () =>
            {
                var dir = ServerDirectory;
                DateTime Written(string? path) => path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
                return string.Join("#", [.. run.Players.OnlinePlayers.Keys.Order(StringComparer.Ordinal),
                    Written(PropertiesPath).Ticks.ToString(CultureInfo.InvariantCulture),
                    Written(dir == null ? null : Path.Combine(dir, PlayerLists.AllowlistFile)).Ticks.ToString(CultureInfo.InvariantCulture),
                    Written(dir == null ? null : Path.Combine(dir, PlayerLists.PermissionsFile)).Ticks.ToString(CultureInfo.InvariantCulture),
                    Written(Path.Combine(Store.FolderOf(instance), PlayerHistory.FileName)).Ticks.ToString(CultureInfo.InvariantCulture),
                    RunningWorldName() ?? "", _settings.KeepPlayerHistory ? "kept" : "", minute, Lang.Current]);
            });
            if (_webPlayersSeen.TryGetValue(instance.Name, out var seen) && seen == stamp) continue;
            var message = new WebMessage(WebMessage.Players) { Instance = instance.Name, PlayerList = WebPlayersOf(run) };
            var log = new WebMessage(WebMessage.PlayerLogs) { Instance = instance.Name, PlayerLog = WebPlayerLogOf(run) };
            if (_webUi.Send(message) && _webUi.Send(log)) _webPlayersSeen[instance.Name] = stamp;
        }
    }

    /// <summary>What the Player Logs page lists for an instance: today's visits, as the player history on the Logs page has them.</summary>
    private WebPlayerLog WebPlayerLogOf(InstanceRun run) => For(run, () =>
        WebPlayerLogOf(run.History?.Visits ?? PlayerHistory.ReadVisits(Store.FolderOf(run.Instance!)), DateTime.Now, _settings.KeepPlayerHistory));

    internal static WebPlayerLog WebPlayerLogOf(IEnumerable<Visit> visits, DateTime now, bool kept)
    {
        // The time only, or the date too for a visit that began before today.
        string When(DateTime utc) => utc.ToLocalTime() is var at && at.Date == now.Date ? at.ToString("t", CultureInfo.CurrentCulture) : at.ToString("g", CultureInfo.CurrentCulture);
        var list = PlayerHistory.OfDay(visits, now).Take(MaxWebVisits).Select(v =>
        {
            List<WebRow> rows = [new(T("World"), v.World.Length > 0 ? v.World : "—"), new(T("Joined"), When(v.Joined))];
            if (v.Left is { } left) rows.Add(new(T("Left"), When(left)));
            rows.Add(new(T("Time online"), SystemSummary.FormatDuration(v.Length(now.ToUniversalTime()))));
            return new WebVisit(v.Name, v.Left == null, new DateTimeOffset(v.Joined).ToUnixTimeMilliseconds(), v.Left == null ? T("Online now") : T("Left"), rows);
        });
        return new WebPlayerLog(now.ToString("d", CultureInfo.CurrentCulture), kept, [.. list]);
    }

    /// <summary>
    /// Who the Players page lists for an instance: everyone online (with the world, since when, their permission), then,
    /// if the allowlist is on, everyone on it who is offline (when they were last on, and for how long in all).
    /// </summary>
    private List<WebPlayer> WebPlayersOf(InstanceRun run) => For(run, () =>
    {
        var now = DateTime.UtcNow;
        var online = run.Players.OnlinePlayers; // XUID → name
        var dir = ServerDirectory;
        Dictionary<string, string> properties = [];
        List<AllowlistEntry> allowlist = [];
        Dictionary<string, string> permissions = new(StringComparer.Ordinal);
        try
        {
            if (PropertiesPath is { } path && File.Exists(path)) properties = ServerProperties.Read(path);
            if (dir != null && File.Exists(Path.Combine(dir, PlayerLists.AllowlistFile)))
                allowlist = PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile));
            if (dir != null && File.Exists(Path.Combine(dir, PlayerLists.PermissionsFile)))
                foreach (var p in PlayerLists.ReadPermissions(Path.Combine(dir, PlayerLists.PermissionsFile))) permissions[p.Xuid] = p.Permission;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
        var allowListOn = properties.TryGetValue(NewWorldDialog.AllowList, out var on) && on.Equals("true", StringComparison.OrdinalIgnoreCase);
        var normal = properties.TryGetValue(NewWorldDialog.DefaultPermission, out var level) ? level : PlayerLists.Member;
        var visits = run.History?.Visits ?? PlayerHistory.ReadVisits(Store.FolderOf(run.Instance!));
        var times = PlayerHistory.TimesOf(visits, now);
        var knownXuid = visits.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Xuid, StringComparer.OrdinalIgnoreCase);
        var world = RunningWorldName();
        string Permission(string? xuid) => Lang.Value(xuid != null && permissions.TryGetValue(xuid, out var p) ? p : normal);
        string When(DateTime utc) => utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        var list = new List<WebPlayer>();
        foreach (var (xuid, name) in online.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase))
        {
            var joined = visits.Where(v => v.Xuid == xuid && v.Left == null).Select(v => (DateTime?)v.Joined).Max();
            List<WebRow> rows = [new(T("Permission"), Permission(xuid))];
            if (world != null) rows.Add(new(T("World"), world));
            if (joined is { } since) rows.Add(new(T("Joined"), When(since)));
            if (times.TryGetValue(xuid, out var time)) rows.Add(new(T("Total time"), SystemSummary.FormatDuration(time.Total)));
            list.Add(new WebPlayer(name, true, T("Online"), rows));
        }
        if (!allowListOn) return list; // without the allowlist, anyone may join: only who is on now is listed

        foreach (var entry in allowlist.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var xuid = entry.Xuid ?? knownXuid.GetValueOrDefault(entry.Name);
            if ((xuid != null && online.ContainsKey(xuid)) || online.Values.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) continue;
            var time = xuid != null ? times.GetValueOrDefault(xuid) : null;
            List<WebRow> rows =
            [
                new(T("Permission"), Permission(xuid)),
                new(T("Last online"), time == null ? T("Never") : When(time.LastSeen)),
            ];
            if (time != null) rows.Add(new(T("Total time"), SystemSummary.FormatDuration(time.Total)));
            list.Add(new WebPlayer(entry.Name, false, T("Offline"), rows));
        }
        return list;
    });
}
