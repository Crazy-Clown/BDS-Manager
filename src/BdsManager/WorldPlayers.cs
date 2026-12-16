namespace BdsManager;

/// <summary>
/// The allowlist and permissions of one world, for when each world has its own (<see cref="AppSettings.PlayersPerWorld"/>).
/// The server has one allowlist.json and one permissions.json, which are always those of the loaded world; the lists of
/// the others wait here until they are loaded.
/// </summary>
public sealed class WorldPlayers
{
    public List<AllowlistEntry> Allowlist { get; set; } = [];

    public List<PermissionEntry> Permissions { get; set; } = [];

    /// <summary>allow-list in server.properties, or null if it wasn't there.</summary>
    public string? AllowListOn { get; set; }

    /// <summary>Permissions for players who haven't joined yet. See <see cref="WaitingPermissions"/>.</summary>
    public Dictionary<string, string> Waiting { get; set; } = [];

    /// <summary>Reads the lists in use now. Throws if one can't be read, so that a damaged file isn't taken for an empty one.</summary>
    public static WorldPlayers Read(string serverDirectory, IReadOnlyDictionary<string, string> properties, IReadOnlyDictionary<string, string> waiting) => new()
    {
        Allowlist = PlayerLists.ReadAllowlist(Path.Combine(serverDirectory, PlayerLists.AllowlistFile)),
        Permissions = PlayerLists.ReadPermissions(Path.Combine(serverDirectory, PlayerLists.PermissionsFile)),
        AllowListOn = properties.TryGetValue(NewWorldDialog.AllowList, out var on) && on.Trim().ToLowerInvariant() is "true" or "false" ? on.Trim().ToLowerInvariant() : null,
        Waiting = new Dictionary<string, string>(waiting),
    };

    /// <summary>
    /// Puts these lists in the server folder, with copies of the previous ones in <paramref name="backupDirectory"/>.
    /// Both are replaced or neither. Returns what puts the previous ones back.
    /// </summary>
    public Action Write(string serverDirectory, string backupDirectory)
    {
        var allowlist = Path.Combine(serverDirectory, PlayerLists.AllowlistFile);
        var permissions = Path.Combine(serverDirectory, PlayerLists.PermissionsFile);
        var previous = new[] { allowlist, permissions }.Select(path => (path, content: File.Exists(path) ? File.ReadAllBytes(path) : null)).ToList();
        void PutBack()
        {
            foreach (var (path, content) in previous)
                if (content != null) File.WriteAllBytes(path, content);
                else File.Delete(path);
        }
        try
        {
            PlayerLists.WriteAllowlist(allowlist, Allowlist, backupDirectory);
            PlayerLists.WritePermissions(permissions, Permissions, backupDirectory);
        }
        catch
        {
            PutBack();
            throw;
        }
        return PutBack;
    }

    // ───────────────────────────── All worlds, by the full path of their folder ─────────────────────────────

    public static WorldPlayers? Find(Dictionary<string, WorldPlayers> worlds, string worldFolder) =>
        KeyOf(worlds, worldFolder) is { } key ? worlds[key] : null;

    public static void Keep(Dictionary<string, WorldPlayers> worlds, string worldFolder, WorldPlayers players)
    {
        Remove(worlds, worldFolder);
        worlds[Path.GetFullPath(worldFolder)] = players;
    }

    /// <summary>Notes these lists for every world but the loaded one, unless it has lists of its own from before.</summary>
    public static void KeepForOthers(Dictionary<string, WorldPlayers> worlds, IEnumerable<string> folders, string? loaded, WorldPlayers players)
    {
        foreach (var folder in folders)
        {
            if (loaded != null && Path.GetFullPath(folder).Equals(Path.GetFullPath(loaded), StringComparison.OrdinalIgnoreCase)) continue;
            if (Find(worlds, folder) != null) continue;
            Keep(worlds, folder, new WorldPlayers
            {
                Allowlist = [.. players.Allowlist], Permissions = [.. players.Permissions],
                AllowListOn = players.AllowListOn, Waiting = new Dictionary<string, string>(players.Waiting),
            });
        }
    }

    /// <summary>Forgets the world's lists, or who joined it.</summary>
    public static bool Remove<T>(Dictionary<string, T> worlds, string worldFolder) =>
        KeyOf(worlds, worldFolder) is { } key && worlds.Remove(key);

    /// <summary>Notes that a player joined this world. False if that was known.</summary>
    public static bool NoteJoined(Dictionary<string, List<string>> joined, string worldFolder, string xuid)
    {
        if (KeyOf(joined, worldFolder) is not { } key) joined[key = Path.GetFullPath(worldFolder)] = [];
        if (joined[key].Contains(xuid)) return false;
        joined[key].Add(xuid);
        return true;
    }

    public static void ForgetJoined(Dictionary<string, List<string>> joined, string worldFolder, string xuid)
    {
        if (KeyOf(joined, worldFolder) is { } key) joined[key].Remove(xuid);
    }

    public static IReadOnlySet<string> JoinedIn(Dictionary<string, List<string>> joined, string worldFolder) =>
        KeyOf(joined, worldFolder) is { } key ? joined[key].ToHashSet() : new HashSet<string>();

    /// <summary>True if another world than this one has the player on its lists, or they joined it.</summary>
    public static bool KnownElsewhere(Dictionary<string, WorldPlayers> worlds, Dictionary<string, List<string>> joined, string? worldFolder, string xuid)
    {
        var (here, hereJoined) = worldFolder == null ? (null, null) : (KeyOf(worlds, worldFolder), KeyOf(joined, worldFolder));
        return joined.Any(j => j.Key != hereJoined && j.Value.Contains(xuid)) ||
               worlds.Any(w => w.Key != here && (w.Value.Allowlist.Any(a => a.Xuid == xuid) || w.Value.Permissions.Any(p => p.Xuid == xuid)));
    }

    private static string? KeyOf<T>(Dictionary<string, T> worlds, string worldFolder)
    {
        var path = Path.GetFullPath(worldFolder);
        return worlds.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
