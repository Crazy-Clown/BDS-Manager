namespace BdsManager;

/// <summary>
/// A world made with New World that hasn't been loaded yet. server.properties describes one world at a time, so what was
/// chosen waits here until the world is loaded. Its gameplay settings are in <see cref="AppSettings.WorldSettings"/>,
/// like those of any other world.
/// </summary>
public sealed class NewWorld
{
    /// <summary>The seed, or empty for a random one.</summary>
    public string Seed { get; set; } = "";

    /// <summary>Settings shared by all worlds (server name, ports and so on) that were changed in the form.</summary>
    public Dictionary<string, string> Shared { get; set; } = [];

    /// <summary>The port boxes of the form, if they were changed: the Network Settings page follows when the world is loaded.</summary>
    public string? UdpPorts { get; set; }

    public string? LocalPorts { get; set; }
}

/// <summary>The worlds waiting for the server to create them, by the full path of their folder.</summary>
public static class NewWorlds
{
    public static void Add(Dictionary<string, NewWorld> waiting, string worldFolder, NewWorld world)
    {
        Remove(waiting, worldFolder);
        waiting[Path.GetFullPath(worldFolder)] = world;
    }

    public static NewWorld? Find(Dictionary<string, NewWorld> waiting, string worldFolder) =>
        KeyOf(waiting, worldFolder) is { } key ? waiting[key] : null;

    public static bool Remove(Dictionary<string, NewWorld> waiting, string worldFolder) =>
        KeyOf(waiting, worldFolder) is { } key && waiting.Remove(key);

    /// <summary>The names of the waiting worlds that belong in this worlds folder.</summary>
    public static IReadOnlyList<string> Names(Dictionary<string, NewWorld> waiting, string worldsDirectory)
    {
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldsDirectory));
        return [.. waiting.Keys.Where(k => parent.Equals(Path.GetDirectoryName(k), StringComparison.OrdinalIgnoreCase)).Select(k => Path.GetFileName(k))];
    }

    /// <summary>Forgets the worlds the server has created by now. True if there were any.</summary>
    public static bool RemoveCreated(Dictionary<string, NewWorld> waiting)
    {
        var created = waiting.Keys.Where(LevelDat.IsCreated).ToList();
        foreach (var key in created) waiting.Remove(key);
        return created.Count > 0;
    }

    /// <summary>What the form changes for all worlds: not the world's own settings, and only what differs from now.</summary>
    public static Dictionary<string, string> SharedChanges(IReadOnlyDictionary<string, string> chosen, IReadOnlyDictionary<string, string> current) =>
        chosen.Where(kv => kv.Key is not (ServerProperties.LevelName or ServerProperties.LevelSeed) && !WorldSettings.Keys.Contains(kv.Key) &&
                           (current.TryGetValue(kv.Key, out var now) ? now.Trim() : "") != kv.Value)
            .ToDictionary(kv => kv.Key, kv => kv.Value);

    private static string? KeyOf(Dictionary<string, NewWorld> waiting, string worldFolder)
    {
        var path = Path.GetFullPath(worldFolder);
        return waiting.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
