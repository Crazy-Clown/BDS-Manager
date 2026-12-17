using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>A copy of one or more settings files, made just before BDS Manager changed them.</summary>
/// <param name="Reason">What was about to change, from the folder's name ("permissions", "new-world"); null for a server update.</param>
/// <param name="Files">The settings files in it.</param>
public sealed record SettingsBackup(string Folder, DateTime Saved, string? Reason, IReadOnlyList<string> Files);

/// <summary>One thing that restoring a copy would change. The user can choose which of them to restore.</summary>
/// <param name="Id">The same each time the same copy is compared: the file, with the setting or player in it.</param>
public sealed record SettingsChange(string Id, string What, string Now, string After);

/// <summary>What restoring a copy does: the files to write (only those that really change) and the changes, for the user.</summary>
public sealed record SettingsRestorePlan(IReadOnlyDictionary<string, byte[]> Contents, IReadOnlyList<SettingsChange> Changes, string? World)
{
    /// <summary>The server reads these only when it starts; it can reload the allowlist and the permissions while it runs.</summary>
    public bool ServerMustStop => Contents.Keys.Any(f => f is not (PlayerLists.AllowlistFile or PlayerLists.PermissionsFile));
}

/// <summary>Lists the copies of settings files in Data\backups, says what restoring one would change, and tidies old ones.</summary>
public static partial class SettingsBackups
{
    public const int KeepCopies = 50;
    public const int KeepUpdates = 5;

    [GeneratedRegex(@"^(?<when>\d{8}-\d{6})(?:-(?<reason>.+))?$")]
    private static partial Regex FolderName();

    /// <summary>The copies, newest first. Folders BDS Manager didn't make, or without settings files, are left out.</summary>
    public static IReadOnlyList<SettingsBackup> List(string root) =>
        [.. Folders(root)
            .Select(f => new SettingsBackup(f.Folder, f.Saved, f.Reason, [.. ProtectedFiles.All.Where(n => File.Exists(Path.Combine(f.Folder, n)))]))
            .Where(b => b.Files.Count > 0)];

    private static List<(string Folder, DateTime Saved, string? Reason)> Folders(string root)
    {
        var found = new List<(string Folder, DateTime Saved, string? Reason)>();
        if (!Directory.Exists(root)) return found;
        foreach (var folder in Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
            if (FolderName().Match(Path.GetFileName(folder)) is { Success: true } m &&
                DateTime.TryParseExact(m.Groups["when"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var saved))
                found.Add((folder, saved, m.Groups["reason"] is { Success: true } reason ? reason.Value : null));
        return found;
    }

    /// <summary>What was about to change, as shown to the user.</summary>
    public static string Describe(string? reason) => reason switch
    {
        null => T("Server update"),
        "permissions" => T("Permission change"),
        "allowlist" => T("Allowlist change"),
        "allow-list" => T("Allowlist turned on or off"),
        "new-world" => T("New world"),
        "edit-world" => T("World settings change"),
        "advanced-settings" => T("Advanced settings change"),
        "switch-world" => T("Loading another world"),
        "server-port" => T("Port change"),
        "reset-settings" => T("Reset to Defaults"),
        "restore-settings" => T("Restoring a backup"),
        _ => reason,
    };

    // ───────────────────────────── Comparing with now ─────────────────────────────

    /// <param name="names">Gamertags by XUID, for permissions.json.</param>
    /// <param name="wanted">The changes to make (their Ids), or null for all of them. The rest stays as it is now.</param>
    public static SettingsRestorePlan Plan(SettingsBackup backup, string serverDirectory, IReadOnlyDictionary<string, string> names,
        IReadOnlySet<string>? wanted = null)
    {
        var contents = new Dictionary<string, byte[]>();
        var changes = new List<SettingsChange>();
        string? world = null;
        foreach (var file in backup.Files)
        {
            var saved = Path.Combine(backup.Folder, file);
            var current = Path.Combine(serverDirectory, file);
            var found = new List<SettingsChange>();
            bool Wanted(string id) => wanted == null || wanted.Contains(id);
            byte[]? content;
            try
            {
                content = file switch
                {
                    ServerProperties.FileName => PlanProperties(saved, current, found, Wanted, out world),
                    PlayerLists.AllowlistFile => PlanAllowlist(saved, current, found, Wanted),
                    PlayerLists.PermissionsFile => PlanPermissions(saved, current, names, found, Wanted),
                    _ => PlanOther(file, saved, current, found),
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                continue; // a copy that can't be read is never put back
            }
            found.RemoveAll(c => !Wanted(c.Id));
            if (content == null || found.Count == 0) continue;
            contents[file] = content;
            changes.AddRange(found);
        }
        return new SettingsRestorePlan(contents, changes, world);
    }

    /// <summary>
    /// The current file with the saved values put back in, so options added by a newer server stay. The loaded world,
    /// the ports and the public address stay too, as for Reset to Defaults.
    /// </summary>
    private static byte[]? PlanProperties(string saved, string current, List<SettingsChange> changes, Func<string, bool> wanted, out string? world)
    {
        var savedText = File.ReadAllText(saved);
        world = ServerProperties.Parse(savedText).GetValueOrDefault(ServerProperties.LevelName)?.Trim() is { Length: > 0 } name ? name : null;
        var currentText = File.Exists(current) ? File.ReadAllText(current) : "";
        var now = ServerProperties.Parse(currentText);
        if (ServerProperties.Parse(savedText).Count == 0) throw new InvalidDataException();

        // With nothing usable in the current file, the whole copy goes back.
        string? Merged(IEnumerable<string> without) => now.Count == 0
            ? savedText
            : ServerProperties.Merge(ServerProperties.Without(savedText, [.. SettingsReset.KeptProperties, .. without]), currentText)?.Content;
        static string Id(string key) => $"{ServerProperties.FileName}|{key.ToLowerInvariant()}";
        var result = Merged([]);
        if (result == null) return null;
        if (now.Count == 0)
        {
            changes.Add(Damaged(ServerProperties.FileName));
            return new UTF8Encoding(false).GetBytes(result);
        }
        var after = ServerProperties.Parse(result);
        var order = WorldSettings.Keys.ToList();
        foreach (var key in after.Keys.Concat(now.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(k => order.IndexOf(k) is >= 0 and var i ? i : int.MaxValue)) // the best-known settings first
        {
            var (a, b) = (now.GetValueOrDefault(key)?.Trim() ?? "", after.GetValueOrDefault(key)?.Trim() ?? "");
            if (a != b) changes.Add(new SettingsChange(Id(key), WorldSettings.NameOf(key), WorldSettings.ValueOf(a), WorldSettings.ValueOf(b)));
        }
        var unwanted = after.Keys.Where(k => !wanted(Id(k))).ToList();
        return (unwanted.Count == 0 ? result : Merged(unwanted)) is { } chosen ? new UTF8Encoding(false).GetBytes(chosen) : null;
    }

    private static byte[] PlanAllowlist(string saved, string current, List<SettingsChange> changes, Func<string, bool> wanted)
    {
        var after = PlayerLists.ReadAllowlist(saved);
        if (ReadOrNull(() => PlayerLists.ReadAllowlist(current)) is not { } now)
        {
            changes.Add(Damaged(PlayerLists.AllowlistFile));
            return File.ReadAllBytes(saved);
        }
        var result = now.ToList();
        foreach (var name in now.Concat(after).Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            AllowlistEntry? In(List<AllowlistEntry> list) => list.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            string Show(AllowlistEntry? e) => e == null ? T("Not on the list") : e.IgnoresPlayerLimit ? T("On the list, ignores player limit") : T("On the list");
            var (a, b) = (In(now), In(after));
            if (a != null && b != null && a.IgnoresPlayerLimit == b.IgnoresPlayerLimit) continue;
            var id = $"{PlayerLists.AllowlistFile}|{name.ToLowerInvariant()}";
            changes.Add(new SettingsChange(id, T($"{name} (allowlist)"), Show(a), Show(b)));
            if (!wanted(id)) continue;
            if (a == null) result.Add(b!);
            else if (b == null) result.Remove(a);
            else result[result.IndexOf(a)] = a with { IgnoresPlayerLimit = b.IgnoresPlayerLimit }; // keeps an XUID learned since
        }
        return PlayerLists.AllowlistContent(result);
    }

    private static byte[] PlanPermissions(string saved, string current, IReadOnlyDictionary<string, string> names, List<SettingsChange> changes, Func<string, bool> wanted)
    {
        var after = PlayerLists.ReadPermissions(saved);
        if (ReadOrNull(() => PlayerLists.ReadPermissions(current)) is not { } now)
        {
            changes.Add(Damaged(PlayerLists.PermissionsFile));
            return File.ReadAllBytes(saved);
        }
        var result = now.ToList();
        foreach (var xuid in now.Concat(after).Select(e => e.Xuid).Distinct())
        {
            string? In(List<PermissionEntry> list) => list.FirstOrDefault(e => e.Xuid == xuid)?.Permission;
            string Show(string? level) => level == null ? T("Default") : Lang.Value(level);
            var (a, b) = (In(now), In(after));
            var player = names.GetValueOrDefault(xuid) ?? T($"XUID {xuid}");
            if (a == b) continue;
            var id = $"{PlayerLists.PermissionsFile}|{xuid}";
            changes.Add(new SettingsChange(id, T($"{player} (permission)"), Show(a), Show(b)));
            if (!wanted(id)) continue;
            var at = result.FindIndex(e => e.Xuid == xuid);
            if (b == null) result.RemoveAll(e => e.Xuid == xuid);
            else if (at < 0) result.Add(new PermissionEntry(xuid, b));
            else result[at] = result[at] with { Permission = b };
        }
        return PlayerLists.PermissionsContent(result);
    }

    private static byte[] PlanOther(string file, string saved, string current, List<SettingsChange> changes)
    {
        var content = File.ReadAllBytes(saved);
        if (!File.Exists(current) || !content.AsSpan().SequenceEqual(File.ReadAllBytes(current)))
            changes.Add(new SettingsChange(file, ProtectedFiles.NameOf(file), T("Current file"), T("Saved file")));
        return content;
    }

    private static SettingsChange Damaged(string file) => new(file, ProtectedFiles.NameOf(file), T("The file is damaged"), T("Saved file"));

    private static List<TEntry>? ReadOrNull<TEntry>(Func<List<TEntry>> read)
    {
        try { return read(); }
        catch (InvalidDataException) { return null; }
    }

    // ───────────────────────────── Tidying ─────────────────────────────

    /// <summary>
    /// Keeps the newest copies. Updates also save every server file they replace, which takes a lot more room: that
    /// part is kept for the last few updates only. Folders BDS Manager didn't make are never touched.
    /// </summary>
    public static void Prune(string root, int keepCopies = KeepCopies, int keepUpdates = KeepUpdates)
    {
        try
        {
            var folders = Folders(root);
            foreach (var (folder, _, _) in folders.Skip(keepCopies)) TryDo(() => Directory.Delete(folder, recursive: true));
            foreach (var (folder, _, _) in folders.Take(keepCopies).Where(f => f.Reason == null).Skip(keepUpdates))
            {
                foreach (var sub in Directory.GetDirectories(folder)) TryDo(() => Directory.Delete(sub, recursive: true));
                foreach (var file in Directory.GetFiles(folder).Where(f => !ProtectedFiles.IsProtected(Path.GetFileName(f)))) TryDo(() => File.Delete(file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDo(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
