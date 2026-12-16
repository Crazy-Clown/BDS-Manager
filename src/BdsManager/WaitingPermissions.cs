namespace BdsManager;

/// <summary>
/// Permissions chosen for players who haven't joined yet. permissions.json identifies players by XUID, which is only known
/// once they join, so the choice waits here under their gamertag, for each server (by the full path of its folder).
/// </summary>
public static class WaitingPermissions
{
    /// <summary>
    /// In place of a level: no permission is waiting, but the player stays in the players list, though neither
    /// the allowlist nor a permission names them any more.
    /// </summary>
    public const string ListedOnly = "default";

    /// <summary>Gamertag → level for this server. A copy; gamertags are compared without regard to case.</summary>
    public static Dictionary<string, string> Get(Dictionary<string, Dictionary<string, string>> all, string serverDirectory)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (KeyOf(all, serverDirectory) is { } key)
            foreach (var (name, level) in all[key])
                if (level == ListedOnly || PlayerLists.PermissionLevels.Contains(level)) found[name] = level;
        return found;
    }

    /// <summary>Sets the level waiting for these gamertags, or forgets it for null.</summary>
    public static void Change(Dictionary<string, Dictionary<string, string>> all, string serverDirectory, IReadOnlyDictionary<string, string?> changes)
    {
        var levels = Get(all, serverDirectory);
        foreach (var (name, level) in changes)
        {
            levels.Remove(name);
            if (level != null) levels[name] = level;
        }
        Clear(all, serverDirectory);
        if (levels.Count > 0) all[Path.GetFullPath(serverDirectory)] = levels;
    }

    /// <summary>Forgets everything waiting for this server. False if nothing was.</summary>
    public static bool Clear(Dictionary<string, Dictionary<string, string>> all, string serverDirectory) =>
        KeyOf(all, serverDirectory) is { } key && all.Remove(key);

    /// <summary>Those whose XUID is known by now. <paramref name="known"/> is XUID → gamertag.</summary>
    public static IReadOnlyList<(string Name, string Xuid, string Level)> Joined(IReadOnlyDictionary<string, string> waiting, IReadOnlyDictionary<string, string> known) =>
        [.. from w in waiting
            let xuid = known.FirstOrDefault(k => k.Value.Equals(w.Key, StringComparison.OrdinalIgnoreCase)).Key
            where xuid != null
            select (w.Key, xuid, w.Value)];

    private static string? KeyOf(Dictionary<string, Dictionary<string, string>> all, string serverDirectory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverDirectory));
        return all.Keys.FirstOrDefault(k => path.Equals(Path.TrimEndingDirectorySeparator(k), StringComparison.OrdinalIgnoreCase));
    }
}
