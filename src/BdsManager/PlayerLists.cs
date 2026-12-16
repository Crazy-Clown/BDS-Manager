using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>A player on the allowlist. BDS fills in the XUID the first time the player joins.</summary>
public sealed record AllowlistEntry(string Name, string? Xuid, bool IgnoresPlayerLimit);

/// <summary>A permission level from permissions.json. Players are identified by XUID only.</summary>
public sealed record PermissionEntry(string Xuid, string Permission);

/// <summary>Reads and writes allowlist.json and permissions.json in the server folder.</summary>
public static partial class PlayerLists
{
    public const string AllowlistFile = "allowlist.json";
    public const string PermissionsFile = "permissions.json";

    public const string Visitor = "visitor";
    public const string Member = "member";
    public const string Operator = "operator";
    public static readonly IReadOnlyList<string> PermissionLevels = [Visitor, Member, Operator];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // ───────────────────────────── allowlist.json ─────────────────────────────

    /// <summary>Reads allowlist.json. A missing or empty file is an empty list; a damaged one throws InvalidDataException.</summary>
    public static List<AllowlistEntry> ReadAllowlist(string path)
    {
        var list = new List<AllowlistEntry>();
        foreach (var item in ReadArray(path))
        {
            if (item is not JsonObject obj) continue;
            var name = Text(obj, "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            var xuid = Text(obj, "xuid");
            var ignores = obj["ignoresPlayerLimit"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            list.Add(new AllowlistEntry(name, string.IsNullOrWhiteSpace(xuid) ? null : xuid, ignores));
        }
        return list;
    }

    /// <summary>Writes allowlist.json in the layout BDS uses, keeping a copy of the previous file in <paramref name="backupDir"/>.</summary>
    public static void WriteAllowlist(string path, IEnumerable<AllowlistEntry> entries, string? backupDir) =>
        WriteContent(path, AllowlistContent(entries), backupDir);

    public static byte[] AllowlistContent(IEnumerable<AllowlistEntry> entries)
    {
        var array = new JsonArray();
        foreach (var e in entries)
        {
            var obj = new JsonObject { ["ignoresPlayerLimit"] = e.IgnoresPlayerLimit, ["name"] = e.Name };
            if (!string.IsNullOrWhiteSpace(e.Xuid)) obj["xuid"] = e.Xuid;
            array.Add(obj);
        }
        return Content(array);
    }

    /// <summary>Checks a gamertag typed by the user. Returns a problem to show, or null if it's fine.</summary>
    public static string? ValidateGamertag(string name, IEnumerable<AllowlistEntry> existing)
    {
        if (name.Length == 0) return T("Type the player's Xbox gamertag.");
        if (name.Length > 32) return T("That's too long for a gamertag.");
        if (name.Any(c => char.IsControl(c) || c is '"' or '\\' or ',')) return T("A gamertag can't contain quotes, commas or backslashes.");
        if (existing.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return T($"{name} is already on the allowlist.");
        return null;
    }

    // ───────────────────────────── permissions.json ─────────────────────────────

    public static List<PermissionEntry> ReadPermissions(string path)
    {
        var list = new List<PermissionEntry>();
        foreach (var item in ReadArray(path))
        {
            if (item is not JsonObject obj) continue;
            var xuid = Text(obj, "xuid");
            var permission = Text(obj, "permission")?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(xuid) || permission is null) continue;
            list.Add(new PermissionEntry(xuid, permission));
        }
        return list;
    }

    public static void WritePermissions(string path, IEnumerable<PermissionEntry> entries, string? backupDir) =>
        WriteContent(path, PermissionsContent(entries), backupDir);

    public static byte[] PermissionsContent(IEnumerable<PermissionEntry> entries)
    {
        var array = new JsonArray();
        foreach (var e in entries) array.Add(new JsonObject { ["permission"] = e.Permission, ["xuid"] = e.Xuid });
        return Content(array);
    }

    /// <summary>An XUID is the player's Xbox user ID: digits only.</summary>
    public static bool IsXuid(string text) => text.Length is >= 5 and <= 20 && text.All(char.IsAsciiDigit);

    /// <summary>
    /// The reason as it is sent: on one line (it goes to the console as typed, so a line break would start another
    /// command), with runs of spaces collapsed.
    /// </summary>
    public static string KickReason(string reason) =>
        string.Join(' ', reason.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The console command that kicks a player: kick "Player Name" reason (no reason: kick "Player Name").</summary>
    public static string KickCommand(string player, string reason)
    {
        var why = KickReason(reason);
        return $"kick \"{player.Replace("\"", "")}\"" + (why.Length > 0 ? " " + why : "");
    }

    // ───────────────────────────── Several players at once ─────────────────────────────

    /// <summary>Gives each of these players (by XUID) a new level, or none of their own for null. False if nothing changed.</summary>
    public static bool ChangePermissions(List<PermissionEntry> entries, IReadOnlyDictionary<string, string?> changes)
    {
        var changed = false;
        foreach (var (xuid, level) in changes)
        {
            if (level == null)
            {
                changed |= entries.RemoveAll(e => e.Xuid == xuid) > 0;
                continue;
            }
            var i = entries.FindIndex(e => e.Xuid == xuid);
            if (i >= 0 && entries[i].Permission == level) continue;
            if (i >= 0) entries[i] = entries[i] with { Permission = level };
            else entries.Add(new PermissionEntry(xuid, level));
            changed = true;
        }
        return changed;
    }

    /// <summary>Adds these players (by gamertag), sets whether they ignore the player limit, or removes them for null. False if nothing changed.</summary>
    public static bool ChangeAllowlist(List<AllowlistEntry> entries, IReadOnlyDictionary<string, AllowlistEntry?> changes)
    {
        var changed = false;
        foreach (var (name, entry) in changes)
        {
            var i = entries.FindIndex(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                if (i < 0) continue;
                entries.RemoveAt(i);
            }
            else if (i < 0) entries.Add(entry);
            else if (entries[i].IgnoresPlayerLimit != entry.IgnoresPlayerLimit) entries[i] = entries[i] with { IgnoresPlayerLimit = entry.IgnoresPlayerLimit };
            else continue;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Turns "ignores player limit" on for these players, or off if all of them have it. Returns what it is now, or null if
    /// none of them is on the list.
    /// </summary>
    public static bool? ToggleIgnoresLimit(List<AllowlistEntry> entries, IReadOnlyCollection<string> names)
    {
        var at = Enumerable.Range(0, entries.Count).Where(i => names.Contains(entries[i].Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (at.Count == 0) return null;
        var on = at.Any(i => !entries[i].IgnoresPlayerLimit);
        foreach (var i in at) entries[i] = entries[i] with { IgnoresPlayerLimit = on };
        return on;
    }

    /// <summary>"Alex, Steve, Noor", or "Alex, Steve and 12 more" for a long list.</summary>
    public static string NameList(IReadOnlyList<string> names, int most = 10)
    {
        if (names.Count <= most) return string.Join(", ", names);
        var first = string.Join(", ", names.Take(most - 1));
        return T($"{first} and {names.Count - most + 1} more");
    }

    // ───────────────────────────── Players seen by the server ─────────────────────────────

    [GeneratedRegex(@"Player (?:connected|disconnected|Spawned):\s*(?<name>.+?),?\s+xuid:\s*(?<xuid>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlayerLine();

    /// <summary>Reads "Player connected: Steve, xuid: 2535…" (and similar) from the server's console output.</summary>
    public static (string Name, string Xuid)? ParsePlayerLine(string line)
    {
        var m = PlayerLine().Match(line);
        return m.Success ? (m.Groups["name"].Value.Trim(), m.Groups["xuid"].Value) : null;
    }

    // ───────────────────────────── Helpers ─────────────────────────────

    private static JsonArray ReadArray(string path)
    {
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonArray
                   ?? throw new InvalidDataException(T($"{Path.GetFileName(path)} should contain a list ([ … ])."));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(T($"{Path.GetFileName(path)} isn't valid JSON: {ex.Message}"), ex);
        }
    }

    private static byte[] Content(JsonArray array) => System.Text.Encoding.UTF8.GetBytes(array.ToJsonString(Indented) + Environment.NewLine);

    private static void WriteContent(string path, byte[] content, string? backupDir)
    {
        if (backupDir != null && File.Exists(path))
        {
            Directory.CreateDirectory(backupDir);
            File.Copy(path, Path.Combine(backupDir, Path.GetFileName(path)), overwrite: true);
        }
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, content);
        File.Move(temp, path, overwrite: true);
    }

    private static string? Text(JsonObject obj, string key) =>
        obj[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString().Trim('"')) : null;
}
