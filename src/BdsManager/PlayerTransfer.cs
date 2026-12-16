using System.Text.Json.Nodes;

namespace BdsManager;

/// <summary>
/// A player in an exported list. Permission: a level, <see cref="PlayerTransfer.Default"/>, or null if the file doesn't say.
/// Allowlisted: null if the file doesn't say.
/// </summary>
public sealed record TransferredPlayer(string? Name, string? Xuid, string? Permission, bool? Allowlisted, bool IgnoresPlayerLimit = false);

/// <summary>
/// Player permissions and the allowlist in one file. It is a list like the server's own permissions.json and allowlist.json,
/// with the same names for the same things, so those two files can be read as well.
/// </summary>
public static class PlayerTransfer
{
    /// <summary>In place of a level: the player has the server's default permission.</summary>
    public const string Default = "default";

    public static byte[] Content(IEnumerable<TransferredPlayer> players)
    {
        var array = new JsonArray();
        foreach (var p in players)
        {
            var obj = new JsonObject();
            if (p.Name != null) obj["name"] = p.Name;
            if (p.Xuid != null) obj["xuid"] = p.Xuid;
            if (p.Permission != null) obj["permission"] = p.Permission;
            if (p.Allowlisted is { } on) obj["allowlist"] = on;
            if (p.Allowlisted == true) obj["ignoresPlayerLimit"] = p.IgnoresPlayerLimit;
            array.Add(obj);
        }
        return PlayerLists.Content(array);
    }

    /// <summary>
    /// Reads an exported list, permissions.json or allowlist.json. Skipped: entries that name no player or say nothing
    /// that can be used. Throws InvalidDataException if the file isn't a list at all.
    /// </summary>
    public static (List<TransferredPlayer> Players, int Skipped) Read(string path)
    {
        var players = new List<TransferredPlayer>();
        var skipped = 0;
        foreach (var item in PlayerLists.ReadArray(path))
        {
            if (item is JsonObject obj && ReadPlayer(obj) is { } player) players.Add(player);
            else skipped++;
        }
        return (players, skipped);
    }

    private static TransferredPlayer? ReadPlayer(JsonObject obj)
    {
        var name = PlayerLists.Text(obj, "name")?.Trim();
        if (name != null && (PlayerLists.ValidateGamertag(name, []) != null || name.IndexOfAny(['(', ')', '@']) >= 0)) name = null;
        var xuid = PlayerLists.Text(obj, "xuid")?.Trim();
        if (xuid != null && !PlayerLists.IsXuid(xuid)) xuid = null;
        if (name == null && xuid == null) return null;

        var written = PlayerLists.Text(obj, "permission")?.Trim().ToLowerInvariant();
        var permission = written == Default || PlayerLists.PermissionLevels.Contains(written) ? written : null;
        // allowlist.json doesn't say that its players are on the allowlist: there it has no permission either.
        var allowlisted = Flag(obj, "allowlist") ?? (written == null ? true : null);
        if (name == null) allowlisted = null; // the allowlist is by gamertag
        return permission == null && allowlisted == null ? null
            : new TransferredPlayer(name, xuid, permission, allowlisted, allowlisted == true && Flag(obj, "ignoresPlayerLimit") == true);
    }

    private static bool? Flag(JsonObject obj, string key) => obj[key] is JsonValue v && v.TryGetValue<bool>(out var on) ? on : null;

    /// <summary>
    /// One entry for each player, by XUID or else gamertag, from what may be several files: permissions.json only has the
    /// XUID, and allowlist.json the gamertag with it. What is said last counts. <paramref name="known"/> is XUID → gamertag.
    /// </summary>
    public static List<TransferredPlayer> Combine(IReadOnlyList<TransferredPlayer> players, IReadOnlyDictionary<string, string> known)
    {
        var names = new Dictionary<string, string>(); // XUID → gamertag
        foreach (var p in players)
            if (p is { Xuid: { } x, Name: { } n }) names[x] = n;
        foreach (var (x, n) in known) names[x] = n;
        string? XuidOf(string name) => names.FirstOrDefault(n => n.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;

        var combined = new Dictionary<string, TransferredPlayer>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in players)
        {
            var xuid = p.Xuid ?? XuidOf(p.Name!);
            var player = p with { Xuid = xuid, Name = xuid != null ? names.GetValueOrDefault(xuid) ?? p.Name : p.Name };
            var key = xuid ?? "@" + p.Name;
            combined[key] = !combined.TryGetValue(key, out var before) ? player : player with
            {
                Permission = player.Permission ?? before.Permission,
                Allowlisted = player.Allowlisted ?? before.Allowlisted,
                IgnoresPlayerLimit = player.Allowlisted == null ? before.IgnoresPlayerLimit : player.IgnoresPlayerLimit,
            };
        }
        return [.. combined.Values];
    }

    /// <summary>True for the server's own list files, which an export mustn't replace: the server can't read it.</summary>
    public static bool IsServerFile(string path, string serverDirectory) =>
        new[] { PlayerLists.AllowlistFile, PlayerLists.PermissionsFile }.Any(file =>
            Path.GetFullPath(path).Equals(Path.GetFullPath(Path.Combine(serverDirectory, file)), StringComparison.OrdinalIgnoreCase));
}
