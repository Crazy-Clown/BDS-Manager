namespace BdsManager;

/// <summary>
/// Remembers the gameplay settings of each world. The server has one server.properties for all worlds, so the values of
/// the world being left are noted before another one is loaded, and put back when that world is loaded again.
/// Everything else in server.properties (server name, ports and so on) is shared by all worlds. The allowlist and
/// permissions are too, unless the user wants them for each world: see <see cref="WorldPlayers"/>.
/// </summary>
public static class WorldSettings
{
    /// <summary>The settings each world has for itself, in the order they're shown.</summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        NewWorldDialog.GameMode,
        NewWorldDialog.ForceGameMode,
        NewWorldDialog.Difficulty,
        NewWorldDialog.AllowCheats,
        NewWorldDialog.DefaultPermission,
        NewWorldDialog.ForceTexturePacks,
        NewWorldDialog.ViewDistance,
        NewWorldDialog.TickDistance,
    ];

    /// <summary>Notes the world's own settings from server.properties. True if anything changed.</summary>
    public static bool Remember(Dictionary<string, Dictionary<string, string>> worlds, string worldFolder,
        IReadOnlyDictionary<string, string> properties)
    {
        var own = Pick(properties);
        if (own.Count == 0) return false;
        var known = Find(worlds, worldFolder);
        if (known != null && worlds[known].Count == own.Count &&
            own.All(kv => worlds[known].TryGetValue(kv.Key, out var value) && value == kv.Value)) return false;
        if (known != null) worlds.Remove(known);
        worlds[Path.GetFullPath(worldFolder)] = own;
        return true;
    }

    /// <summary>The settings noted for a world, or null if it has none yet.</summary>
    public static IReadOnlyDictionary<string, string>? Recall(Dictionary<string, Dictionary<string, string>> worlds, string worldFolder) =>
        Find(worlds, worldFolder) is { } known && worlds[known] is { } noted && Pick(noted) is { Count: > 0 } own ? own : null;

    /// <summary>Only the settings a world has for itself.</summary>
    public static Dictionary<string, string> Pick(IReadOnlyDictionary<string, string> properties)
    {
        var own = new Dictionary<string, string>();
        foreach (var key in Keys)
            if (properties.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) && value.IndexOfAny(['\r', '\n']) < 0)
                own[key] = value.Trim();
        return own;
    }

    /// <summary>A setting as shown to the user: "Game mode: Creative".</summary>
    public static string Describe(string key, string value) => $"{NameOf(key)}: {ValueOf(value)}";

    public static string NameOf(string key) => key switch
    {
        NewWorldDialog.GameMode => T("Game mode"),
        NewWorldDialog.ForceGameMode => T("Force game mode"),
        NewWorldDialog.Difficulty => T("Difficulty"),
        NewWorldDialog.AllowCheats => T("Cheats"),
        NewWorldDialog.DefaultPermission => T("Default Player Permission"),
        NewWorldDialog.ForceTexturePacks => T("Force texture packs"),
        NewWorldDialog.ViewDistance => T("View distance"),
        NewWorldDialog.TickDistance => T("Tick distance"),
        NewWorldDialog.ServerName => T("Server name"),
        NewWorldDialog.MaxPlayers => T("Max players"),
        NewWorldDialog.AllowList => T("Allow list"),
        _ => key,
    };

    public static string ValueOf(string value) => value switch
    {
        "" => "—",
        "true" => T("Yes"),
        "false" => T("No"),
        "survival" or "creative" or "adventure" or "peaceful" or "easy" or "normal" or "hard" or
            PlayerLists.Visitor or PlayerLists.Member or PlayerLists.Operator => Lang.Value(value),
        _ => value,
    };

    private static string? Find(Dictionary<string, Dictionary<string, string>> worlds, string worldFolder)
    {
        var path = Path.GetFullPath(worldFolder);
        return worlds.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
