using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BdsManager;

public enum PackKind { Resource, Behavior }

/// <summary>One of a resource pack's optional subpacks (e.g. folder "SP1", name "Full Experience").</summary>
public sealed record Subpack(string Folder, string Name);

/// <summary>What a pack's manifest.json says about it, with its name looked up in its texts\en_US.lang when needed.</summary>
public sealed record PackManifest(string Uuid, int[] Version, string Name, PackKind Kind, IReadOnlyList<Subpack> Subpacks,
    string? MinEngineVersion, IReadOnlyList<string> Dependencies)
{
    public string VersionText => string.Join('.', Version);
    public string KindText => Kind == PackKind.Resource ? T("Resource pack") : T("Behavior pack");
}

/// <summary>A pack found in an add-on file: its manifest, the archives it is nested in, and its folder inside the innermost one.</summary>
public sealed record ArchivePack(PackManifest Manifest, IReadOnlyList<string> Nesting, string Root);

/// <summary>A pack chosen for import, with the subpack to load (null for none).</summary>
public sealed record PackImport(ArchivePack Pack, string? Subpack);

/// <summary>A pack after import: where it went, and whether an older copy of the same pack was replaced.</summary>
public sealed record ImportedPack(PackManifest Manifest, string FolderName, string? Subpack, bool Replaced, int[]? OldVersion);

/// <summary>What importing a pack does to the world.</summary>
public enum ImportAction
{
    /// <summary>The pack isn't in the world yet (or isn't listed): it is extracted and added.</summary>
    Install,
    /// <summary>The world has an older version: it is replaced, keeping its place in the list.</summary>
    Update,
    /// <summary>The world already has this version (or a newer one): nothing is copied.</summary>
    Skip,
}

/// <param name="InstalledVersion">The version already in the world's folder, if any.</param>
/// <param name="CurrentSubpack">The subpack the world's list uses for it now, if any.</param>
public sealed record ImportPlan(ImportAction Action, int[]? InstalledVersion, string? CurrentSubpack);

/// <summary>An entry of a pack list file; a disabled one is commented out, so the server skips it.</summary>
public sealed record PackEntry(JsonObject Data, bool Enabled)
{
    public string? PackId => AddonPacks.PackIdOf(Data);
}

/// <summary>A line of a world's pack list (world_resource_packs.json or world_behavior_packs.json), with its pack if found.</summary>
public sealed record WorldPack(string PackId, int[]? Version, string? Subpack, PackManifest? Manifest, string? Folder, bool Enabled = true,
    string? SavedName = null, bool Marketplace = false)
{
    /// <summary>Its own name or, if its files aren't there, the one Minecraft noted in the world.</summary>
    public string DisplayName => Manifest?.Name ?? SavedName ?? T($"Unknown pack {PackId}");
    public string VersionText => Version is { Length: > 0 } v ? string.Join('.', v) : Manifest?.VersionText ?? "?";
}

/// <summary>
/// Resource and behavior packs ("add-ons") for a world. Imported packs are extracted into the world's resource_packs and
/// behavior_packs folders, listed in world_resource_packs.json / world_behavior_packs.json (the top entry loads first),
/// and copied to the same folders in the server's own folder.
/// </summary>
public static class AddonPacks
{
    public const string ManifestName = "manifest.json";
    public static readonly string[] Extensions = [".mcaddon", ".mcpack", ".zip"];

    public static string FolderName(PackKind kind) => kind == PackKind.Resource ? "resource_packs" : "behavior_packs";
    public static string ListFileName(PackKind kind) => kind == PackKind.Resource ? "world_resource_packs.json" : "world_behavior_packs.json";
    public static string ListPath(string worldFolder, PackKind kind) => Path.Combine(worldFolder, ListFileName(kind));

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // ───────────────────────────── Manifests ─────────────────────────────

    /// <summary>
    /// Reads a manifest. <paramref name="readFile"/> returns the text of another file in the pack (a path relative to the
    /// pack's folder, with forward slashes) or null, and is used to look up a translated name such as "pack.name".
    /// <paramref name="folderHint"/> (e.g. "data" or "resources") decides the kind when the modules don't say.
    /// </summary>
    public static PackManifest ParseManifest(string json, Func<string, string?> readFile, string? folderHint = null)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: Lenient); }
        catch (JsonException ex) { throw new InvalidDataException(T($"The {ManifestName} isn't valid JSON: {ex.Message}")); }

        var header = root?["header"] as JsonObject ?? throw new InvalidDataException(T($"The {ManifestName} has no header."));
        var uuid = (header["uuid"] as JsonValue)?.TryGetValue<string>(out var u) == true ? u.Trim() : null;
        if (string.IsNullOrEmpty(uuid) || !Guid.TryParse(uuid, out _))
            throw new InvalidDataException(T($"The {ManifestName} has no valid pack UUID."));
        var version = ParseVersion(header["version"]) ?? throw new InvalidDataException(T($"The {ManifestName} has no valid version."));

        var types = (root!["modules"] as JsonArray ?? [])
            .Select(m => (m?["type"] as JsonValue)?.TryGetValue<string>(out var t) == true ? t.ToLowerInvariant() : "")
            .ToList();
        PackKind kind;
        if (types.Contains("resources")) kind = PackKind.Resource;
        else if (types.Any(t => t is "data" or "script" or "javascript" or "client_data")) kind = PackKind.Behavior;
        else if (types.Any(t => t is "skin_pack" or "world_template"))
            throw new InvalidDataException(types.Contains("skin_pack") ? T("This is a skin pack, not a resource or behavior pack.") : T("This is a world template, not a resource or behavior pack."));
        else kind = IsBehaviorFolder(folderHint) ? PackKind.Behavior : PackKind.Resource; // as the add-on's folders say; resource by default

        var subpacks = (root["subpacks"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(s => (Folder: Text(s["folder_name"]), Name: Text(s["name"])))
            .Where(s => !string.IsNullOrWhiteSpace(s.Folder))
            .Select(s => new Subpack(s.Folder!, string.IsNullOrWhiteSpace(s.Name) ? s.Folder! : s.Name!))
            .ToList();
        var minEngine = header["min_engine_version"] is { } engine ? FormatVersion(engine) : null;
        // Other packs this one needs (by UUID); script modules such as "@minecraft/server" are named instead and skipped.
        var dependencies = (root["dependencies"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(d => Text(d["uuid"])?.Trim().ToLowerInvariant())
            .Where(id => id != null && Guid.TryParse(id, out _))
            .Select(id => id!)
            .Distinct()
            .ToList();

        var name = Text(header["name"])?.Trim();
        if (string.IsNullOrEmpty(name)) name = T("(no name)");
        else if (LooksLikeTranslationKey(name)) name = Translate(name, readFile) ?? name;
        return new PackManifest(uuid.ToLowerInvariant(), version, name, kind, subpacks, minEngine, dependencies);
    }

    private static string? Text(JsonNode? node) => (node as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;

    private static bool IsBehaviorFolder(string? folder) =>
        folder != null && (folder.Equals("data", StringComparison.OrdinalIgnoreCase) || folder.Contains("behavior", StringComparison.OrdinalIgnoreCase) ||
                           folder.Contains("behaviour", StringComparison.OrdinalIgnoreCase) || folder.Equals("bp", StringComparison.OrdinalIgnoreCase));

    /// <summary>A version as [major, minor, patch], from [1, 1, 69] or "1.1.69" (anything after the numbers is ignored).</summary>
    public static int[]? ParseVersion(JsonNode? node)
    {
        switch (node)
        {
            case JsonArray array:
                var parts = new List<int>();
                foreach (var item in array)
                {
                    if (item is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0) parts.Add(n);
                    else return null;
                }
                return parts.Count > 0 ? Pad(parts) : null;
            case JsonValue value when value.TryGetValue<string>(out var text):
                var numbers = new List<int>();
                foreach (var piece in text.Trim().Split('.'))
                {
                    var digits = new string(piece.TakeWhile(char.IsAsciiDigit).ToArray());
                    if (digits.Length == 0 || !int.TryParse(digits, out var n)) break;
                    numbers.Add(n);
                    if (digits.Length != piece.Length) break; // "0-beta": stop at the suffix
                }
                return numbers.Count > 0 ? Pad(numbers) : null;
            default:
                return null;
        }
        static int[] Pad(List<int> parts)
        {
            while (parts.Count < 3) parts.Add(0);
            return [.. parts];
        }
    }

    private static string? FormatVersion(JsonNode node) => ParseVersion(node) is { } v ? string.Join('.', v) : null;

    private static bool LooksLikeTranslationKey(string name) =>
        !name.Contains(' ') && name.Contains('.') && !char.IsAsciiDigit(name[^1]);

    /// <summary>Looks a key up in texts\en_US.lang (or the first language listed), where lines read "key=value\t#comment".</summary>
    private static string? Translate(string key, Func<string, string?> readFile)
    {
        var languages = new List<string> { "en_US" };
        if (readFile("texts/languages.json") is { } list)
        {
            try
            {
                if (JsonNode.Parse(list, documentOptions: Lenient) is JsonArray names)
                    languages.AddRange(names.Select(n => Text(n)).OfType<string>());
            }
            catch (JsonException) { }
        }
        foreach (var language in languages.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (readFile($"texts/{language}.lang") is not { } lang) continue;
            foreach (var raw in lang.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab >= 0) line = line[..tab]; // "\t#" starts a comment
                var eq = line.IndexOf('=');
                if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.Ordinal) && line[(eq + 1)..].Trim() is { Length: > 0 } value)
                    return value;
            }
        }
        return null;
    }

    /// <summary>Reads the manifest of an extracted pack folder, or null if it has none (or it can't be read).</summary>
    public static PackManifest? ReadManifest(string packFolder)
    {
        var path = Path.Combine(packFolder, ManifestName);
        if (!File.Exists(path)) return null;
        try
        {
            return ParseManifest(File.ReadAllText(path), relative =>
            {
                var file = Path.Combine(packFolder, relative.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(file) ? File.ReadAllText(file) : null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // ───────────────────────────── Add-on files ─────────────────────────────

    /// <summary>
    /// The packs in a .mcaddon, .mcpack or .zip: every folder with a manifest.json (in a .mcaddon usually "data" for
    /// the behavior pack and "resources" for the resource pack), including packs in .mcpack files inside it.
    /// </summary>
    public static List<ArchivePack> Inspect(string archivePath)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        var packs = new List<ArchivePack>();
        Inspect(zip, [], packs, depth: 0);
        if (packs.Count == 0)
            throw new InvalidDataException(T("No resource or behavior pack was found in this file (there is no manifest.json in it)."));
        return packs;
    }

    private static void Inspect(ZipArchive zip, IReadOnlyList<string> nesting, List<ArchivePack> packs, int depth)
    {
        var entries = zip.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/')).ToList();
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries) byName.TryAdd(Normalize(e.FullName), e);

        // Pack folders, shallowest first; a manifest inside a pack already found (e.g. in a subpack) isn't another pack.
        var roots = new List<string>();
        foreach (var manifest in byName.Keys
                     .Where(n => n.Equals(ManifestName, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/" + ManifestName, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n.Count(c => c == '/')).ThenBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var root = manifest[..^ManifestName.Length];
            if (roots.Any(r => root.StartsWith(r, StringComparison.OrdinalIgnoreCase))) continue;
            roots.Add(root);
            var hint = root.TrimEnd('/') is { Length: > 0 } folder ? folder[(folder.LastIndexOf('/') + 1)..] : null;
            var parsed = ParseManifest(ReadText(byName[manifest]), relative =>
                byName.TryGetValue(root + relative, out var entry) ? ReadText(entry) : null, hint);
            packs.Add(new ArchivePack(parsed, nesting, root));
        }

        // .mcpack / .zip files inside a .mcaddon, unless they sit inside a pack found above.
        if (depth >= 3) return;
        foreach (var (name, entry) in byName)
        {
            if (!(name.EndsWith(".mcpack", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))) continue;
            if (roots.Any(r => name.StartsWith(r, StringComparison.OrdinalIgnoreCase))) continue;
            using var inner = OpenNested(entry);
            Inspect(inner, [.. nesting, entry.FullName], packs, depth + 1);
        }
    }

    private static string Normalize(string entryName) => entryName.Replace('\\', '/').TrimStart('/');

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static ZipArchive OpenNested(ZipArchiveEntry entry)
    {
        var buffer = new MemoryStream();
        using (var stream = entry.Open()) stream.CopyTo(buffer);
        buffer.Position = 0;
        try { return new ZipArchive(buffer, ZipArchiveMode.Read); }
        catch (InvalidDataException ex) { throw new InvalidDataException(T($"{entry.FullName} inside the add-on isn't a valid pack file: {ex.Message}")); }
    }

    /// <summary>
    /// A folder name from the pack's own name: "Example Mobs 1.0.1 Add-on". Colour codes (§a) and characters Windows
    /// doesn't allow in names are removed. If the pack has no readable name, <paramref name="fallback"/> is used.
    /// </summary>
    public static string PackFolderName(PackManifest manifest, string fallback)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(manifest.Name ?? "", "§.", "");
        var invalid = Path.GetInvalidFileNameChars();
        name = new string(name.Where(c => !invalid.Contains(c) && !char.IsControl(c)).ToArray());
        name = System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim(' ', '.');
        if (name.Length > 60) name = name[..60].TrimEnd(' ', '.');
        var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                               "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        var unreadable = name.Length == 0 || name.Equals("pack.name", StringComparison.OrdinalIgnoreCase) ||
                         reserved.Contains(name, StringComparer.OrdinalIgnoreCase);
        return unreadable ? fallback : name;
    }

    /// <summary>A folder name from the add-on's file name: "mobs.mcaddon" → "mobs". Used when a pack has no readable name.</summary>
    public static string BaseFolderName(string archivePath)
    {
        var name = Path.GetFileNameWithoutExtension(archivePath).Trim();
        var invalid = Path.GetInvalidFileNameChars();
        name = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return name.Length == 0 ? "addon" : name;
    }

    // ───────────────────────────── Import ─────────────────────────────

    /// <summary>
    /// Extracts the chosen packs into the world's resource_packs and behavior_packs folders, adds them to the end of the
    /// world's pack lists (or updates their line if the pack is already listed), and copies them to the same folders in
    /// the server's folder. A pack already in the world (same UUID) is replaced in its folder; the old copy is passed
    /// to <paramref name="discard"/> (the Recycle Bin, in the app).
    /// </summary>
    /// <remarks>
    /// Done in two steps, so that cancelling (or a failure) never leaves half a pack behind. First every pack is
    /// extracted and copied into hidden staging folders (".name.importing") next to where it goes; this is the slow part,
    /// and <paramref name="cancel"/> can stop it, after which all staging folders are deleted and nothing else has
    /// changed. Then the finished folders are moved into place and the lists written, which takes a moment and isn't
    /// interrupted.
    /// </remarks>
    public static List<ImportedPack> Import(string archivePath, IReadOnlyList<PackImport> picks, string worldFolder, string serverFolder,
        Action<string> discard, IProgress<BackupProgress>? progress = null, CancellationToken cancel = default)
    {
        var baseName = BaseFolderName(archivePath);
        var lists = new Dictionary<PackKind, List<PackEntry>>
        {
            [PackKind.Resource] = ReadList(worldFolder, PackKind.Resource),
            [PackKind.Behavior] = ReadList(worldFolder, PackKind.Behavior),
        };
        var usedNames = new Dictionary<PackKind, HashSet<string>> { [PackKind.Resource] = new(StringComparer.OrdinalIgnoreCase), [PackKind.Behavior] = new(StringComparer.OrdinalIgnoreCase) };

        // Step 1: extract and copy into staging folders. Everything made here is removed again if it doesn't finish.
        var staged = new List<StagedPack>();
        var createdFolders = new List<string>();
        void Create(string folder)
        {
            if (Directory.Exists(folder)) return;
            Directory.CreateDirectory(folder);
            createdFolders.Add(folder);
        }
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            // Progress in bytes: each pack is extracted (first half) and then copied to the server's folder (second half).
            var total = picks.Sum(p => PackSize(zip, p.Pack)) * 2;
            long done = 0;
            void Advance(string step, long bytes, string? file)
            {
                done += bytes;
                progress?.Report(new BackupProgress(step, done, total, file));
            }
            foreach (var pick in picks)
            {
                cancel.ThrowIfCancellationRequested();
                var manifest = pick.Pack.Manifest;
                var kind = manifest.Kind;
                var worldPacks = Path.Combine(worldFolder, FolderName(kind));
                var serverPacks = Path.Combine(serverFolder, FolderName(kind));
                Create(worldPacks);
                Create(serverPacks);

                // The folder is named after the pack itself. A pack already in the world under another name (such as
                // the add-on's file name, from earlier versions) moves to the new name.
                var existing = FindPackFolder(worldPacks, manifest.Uuid);
                var folderName = ChooseFolderName(PackFolderName(manifest, baseName), manifest.Uuid, [worldPacks, serverPacks], usedNames[kind]);
                usedNames[kind].Add(folderName);
                // The server's copy follows the world's folder name too, unless a different pack has that name there.
                var oldServerFolder = FindPackFolder(serverPacks, manifest.Uuid);
                var serverName = IsFreeFor(serverPacks, folderName, manifest.Uuid)
                    ? folderName
                    : oldServerFolder ?? ChooseFolderName(folderName, manifest.Uuid, [serverPacks], usedNames[kind]);

                var pack = new StagedPack(pick, existing, folderName, Path.Combine(worldPacks, $".{folderName}.importing"),
                    oldServerFolder, serverName, Path.Combine(serverPacks, $".{serverName}.importing"));
                staged.Add(pack);

                var extracting = kind == PackKind.Resource ? T($"Extracting resource pack \"{manifest.Name}\"") : T($"Extracting behavior pack \"{manifest.Name}\"");
                Advance(extracting, 0, null);
                if (Directory.Exists(pack.WorldStaging)) Directory.Delete(pack.WorldStaging, recursive: true);
                ExtractPack(zip, pick.Pack, pack.WorldStaging, (bytes, file) => Advance(extracting, bytes, file), cancel);
                if (ReadManifest(pack.WorldStaging)?.Uuid != manifest.Uuid)
                    throw new InvalidDataException(T($"\"{manifest.Name}\" could not be read back after extracting it."));

                var copying = T($"Copying \"{manifest.Name}\" to the server's {FolderName(kind)} folder");
                Advance(copying, 0, null);
                if (Directory.Exists(pack.ServerStaging)) Directory.Delete(pack.ServerStaging, recursive: true);
                CopyFolder(pack.WorldStaging, pack.ServerStaging, (bytes, file) => Advance(copying, bytes, file), cancel);
            }
            cancel.ThrowIfCancellationRequested();
        }
        catch
        {
            // Cancelled or failed: take away everything this import made, so the world and the server are as they were.
            foreach (var pack in staged)
                foreach (var folder in new[] { pack.WorldStaging, pack.ServerStaging })
                    TryDeleteFolder(folder);
            foreach (var folder in Enumerable.Reverse(createdFolders))
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) TryDeleteFolder(folder);
            throw;
        }

        // Step 2: put the finished folders in place and write the lists.
        var results = new List<ImportedPack>();
        foreach (var pack in staged)
        {
            var manifest = pack.Pick.Pack.Manifest;
            var kind = manifest.Kind;
            var worldPacks = Path.Combine(worldFolder, FolderName(kind));
            var serverPacks = Path.Combine(serverFolder, FolderName(kind));
            var oldVersion = pack.Existing != null ? ReadManifest(Path.Combine(worldPacks, pack.Existing))?.Version : null;

            ReplaceFolder(pack.WorldStaging, Path.Combine(worldPacks, pack.FolderName), discard);
            if (pack.Existing != null && !pack.Existing.Equals(pack.FolderName, StringComparison.OrdinalIgnoreCase))
                discard(Path.Combine(worldPacks, pack.Existing)); // the old copy, under its old name
            ReplaceFolder(pack.ServerStaging, Path.Combine(serverPacks, pack.ServerName), discard);
            if (pack.OldServerFolder != null && !pack.OldServerFolder.Equals(pack.ServerName, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(serverPacks, pack.OldServerFolder)))
                discard(Path.Combine(serverPacks, pack.OldServerFolder));

            AddToList(lists[kind], manifest, pack.Pick.Subpack);
            results.Add(new ImportedPack(manifest, pack.FolderName, pack.Pick.Subpack, pack.Existing != null, oldVersion));
        }

        // Both lists and both folders are made, so the world is ready for either kind of pack.
        foreach (var kind in new[] { PackKind.Resource, PackKind.Behavior })
        {
            Directory.CreateDirectory(Path.Combine(worldFolder, FolderName(kind)));
            Directory.CreateDirectory(Path.Combine(serverFolder, FolderName(kind)));
            WriteList(worldFolder, kind, lists[kind]);
        }
        SyncToServer(worldFolder, serverFolder, discard);
        return results;
    }

    /// <summary>A pack extracted and copied into its staging folders, waiting to be put in place.</summary>
    private sealed record StagedPack(PackImport Pick, string? Existing, string FolderName, string WorldStaging,
        string? OldServerFolder, string ServerName, string ServerStaging);

    private static void TryDeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // a file still open; left for next time
    }

    /// <summary>Copies a stream in blocks, reporting each block and stopping between blocks if cancelled.</summary>
    internal static void CopyStream(Stream source, Stream target, Action<long>? advanced, CancellationToken cancel)
    {
        var buffer = new byte[1 << 20];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
            advanced?.Invoke(read);
        }
    }

    /// <summary>
    /// Whether importing this pack installs it, updates the world's copy, or is skipped because the world already has
    /// that version (or a newer one) and lists it. A pack whose folder or list line is missing is installed again.
    /// </summary>
    public static ImportPlan PlanImport(string worldFolder, PackManifest manifest)
    {
        var packs = Path.Combine(worldFolder, FolderName(manifest.Kind));
        var folder = Directory.Exists(packs) ? FindPackFolder(packs, manifest.Uuid) : null;
        var installed = folder != null ? ReadManifest(Path.Combine(packs, folder)) : null;
        var entry = ReadList(worldFolder, manifest.Kind)
            .FirstOrDefault(e => e.PackId?.Equals(manifest.Uuid, StringComparison.OrdinalIgnoreCase) == true);
        var subpack = entry != null ? Text(entry.Data["subpack"]) : null;
        if (installed == null || entry == null) return new ImportPlan(ImportAction.Install, installed?.Version, subpack);
        return new ImportPlan(CompareVersions(manifest.Version, installed.Version) > 0 ? ImportAction.Update : ImportAction.Skip,
            installed.Version, subpack);
    }

    /// <summary>Compares two pack versions part by part ([1, 2, 0] &lt; [1, 10, 0]).</summary>
    public static int CompareVersions(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var c = (i < a.Count ? a[i] : 0).CompareTo(i < b.Count ? b[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    /// <summary>
    /// Sets the subpack a listed pack loads (null: none), keeping its place in the list and whether it's enabled.
    /// Returns false if the pack isn't in the list.
    /// </summary>
    public static bool SetSubpack(string worldFolder, PackKind kind, string packId, string? subpack)
    {
        var list = ReadList(worldFolder, kind);
        var index = list.FindIndex(e => e.PackId?.Equals(packId, StringComparison.OrdinalIgnoreCase) == true);
        if (index < 0) return false;
        var entry = list[index].Data;
        // pack_id, subpack, version, then anything else: the order the game itself writes them in.
        var rest = entry.Where(p => p.Key is not ("pack_id" or "subpack" or "version")).Select(p => (p.Key, Value: p.Value?.DeepClone())).ToList();
        var id = entry["pack_id"]?.DeepClone();
        var version = entry["version"]?.DeepClone();
        entry.Clear();
        entry["pack_id"] = id;
        if (subpack != null) entry["subpack"] = subpack;
        if (version != null) entry["version"] = version;
        foreach (var (key, value) in rest) entry[key] = value;
        WriteList(worldFolder, kind, list);
        return true;
    }

    /// <summary>The folder (name) in <paramref name="packsFolder"/> holding the pack with this UUID, or null.</summary>
    public static string? FindPackFolder(string packsFolder, string uuid)
    {
        if (!Directory.Exists(packsFolder)) return null;
        foreach (var dir in Directory.EnumerateDirectories(packsFolder))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.')) continue; // our own unfinished work
            if (ReadManifest(dir)?.Uuid.Equals(uuid, StringComparison.OrdinalIgnoreCase) == true) return name;
        }
        return null;
    }

    /// <summary>"mobs", or "mobs_2", "mobs_3"… if that name holds a different pack in any of the folders.</summary>
    private static string ChooseFolderName(string baseName, string uuid, string[] packsFolders, HashSet<string> used)
    {
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? baseName : $"{baseName}_{n}";
            if (used.Contains(name)) continue;
            if (packsFolders.All(folder => IsFreeFor(folder, name, uuid))) return name;
        }
    }

    /// <summary>True if <paramref name="name"/> in <paramref name="packsFolder"/> is unused, or already holds this pack.</summary>
    private static bool IsFreeFor(string packsFolder, string name, string uuid)
    {
        var path = Path.Combine(packsFolder, name);
        return !Directory.Exists(path) && !File.Exists(path) ||
               ReadManifest(path)?.Uuid.Equals(uuid, StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>
    /// The server's folder for a pack: where it already is (by UUID), else the world's folder name if free there,
    /// else a new name. A different pack in the server's folder (such as "vanilla") is never replaced.
    /// </summary>
    private static string ServerFolderName(string serverPacks, string worldName, string uuid, HashSet<string> used) =>
        FindPackFolder(serverPacks, uuid) ??
        (IsFreeFor(serverPacks, worldName, uuid) ? worldName : ChooseFolderName(worldName, uuid, [serverPacks], used));

    /// <summary>Runs <paramref name="use"/> with the archive that holds the pack (opening .mcpack files inside the add-on).</summary>
    private static T WithPackArchive<T>(ZipArchive outer, ArchivePack pack, Func<ZipArchive, T> use)
    {
        var opened = new List<ZipArchive>();
        try
        {
            var zip = outer;
            foreach (var nested in pack.Nesting)
            {
                var entry = zip.Entries.First(e => e.FullName == nested);
                zip = OpenNested(entry);
                opened.Add(zip);
            }
            return use(zip);
        }
        finally
        {
            foreach (var zip in opened) zip.Dispose();
        }
    }

    /// <summary>The files of a pack inside its archive, with their paths relative to the pack's folder.</summary>
    private static IEnumerable<(ZipArchiveEntry Entry, string Relative)> PackEntries(ZipArchive zip, ArchivePack pack)
    {
        foreach (var entry in zip.Entries)
        {
            var name = Normalize(entry.FullName);
            if (!name.StartsWith(pack.Root, StringComparison.OrdinalIgnoreCase)) continue;
            var relative = name[pack.Root.Length..];
            if (relative.Length > 0) yield return (entry, relative);
        }
    }

    /// <summary>What <see cref="Import"/> counts its progress in for these packs of the file: each pack's bytes, extracted and then copied.</summary>
    public static long ImportSize(string archivePath, IReadOnlyList<PackImport> picks)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        return picks.Sum(p => PackSize(zip, p.Pack)) * 2;
    }

    /// <summary>How many bytes the pack's files take once extracted.</summary>
    private static long PackSize(ZipArchive outer, ArchivePack pack) =>
        WithPackArchive(outer, pack, zip => PackEntries(zip, pack).Where(e => !e.Relative.EndsWith('/')).Sum(e => e.Entry.Length));

    private static void ExtractPack(ZipArchive outer, ArchivePack pack, string target, Action<long, string>? advanced = null,
        CancellationToken cancel = default) =>
        WithPackArchive(outer, pack, zip =>
        {
            Directory.CreateDirectory(target);
            var fullTarget = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
            foreach (var (entry, relative) in PackEntries(zip, pack))
            {
                cancel.ThrowIfCancellationRequested();
                var destination = Path.GetFullPath(Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!destination.StartsWith(fullTarget, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T($"The add-on contains an unsafe path: {entry.FullName}"));
                if (relative.EndsWith('/'))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                // In blocks, so a large file shows its progress and can be cancelled part-way.
                using (var source = entry.Open())
                using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write))
                    CopyStream(source, file, bytes => advanced?.Invoke(bytes, relative), cancel);
                File.SetLastWriteTime(destination, entry.LastWriteTime.DateTime);
            }
            return true;
        });

    /// <summary>Puts <paramref name="staging"/> in place of <paramref name="target"/>; the old folder goes to <paramref name="discard"/>.</summary>
    private static void ReplaceFolder(string staging, string target, Action<string> discard)
    {
        if (Directory.Exists(target))
        {
            var old = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.old");
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            Directory.Move(target, old);
            Directory.Move(staging, target);
            discard(old);
        }
        else
        {
            Directory.Move(staging, target);
        }
    }

    private static void CopyToServer(string source, string target, Action<string> discard, Action<long, string>? advanced = null)
    {
        var staging = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.importing");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        CopyFolder(source, staging, advanced);
        ReplaceFolder(staging, target, discard);
    }

    /// <summary>
    /// Copies the world's pack folders to the server's resource_packs and behavior_packs folders: any pack the server's
    /// folders don't have yet. A server folder with the same name but a different pack is left alone. Encrypted packs
    /// aren't copied: the server can't use them.
    /// </summary>
    public static void SyncToServer(string worldFolder, string serverFolder, Action<string> discard)
    {
        foreach (var kind in new[] { PackKind.Resource, PackKind.Behavior })
        {
            var worldPacks = Path.Combine(worldFolder, FolderName(kind));
            if (!Directory.Exists(worldPacks)) continue;
            var serverPacks = Path.Combine(serverFolder, FolderName(kind));
            Directory.CreateDirectory(serverPacks);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Directory.EnumerateDirectories(worldPacks))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.') || ReadManifest(dir) is not { } manifest) continue;
                if (IsEncrypted(dir) || FindPackFolder(serverPacks, manifest.Uuid) != null) continue; // no use, or the server has it already
                CopyToServer(dir, Path.Combine(serverPacks, ServerFolderName(serverPacks, name, manifest.Uuid, used)), discard);
            }
        }
    }

    private static void CopyFolder(string source, string target, Action<long, string>? advanced = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancel.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var shown = relative.Replace(Path.DirectorySeparatorChar, '/');
            var destination = Path.Combine(target, relative);
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var to = new FileStream(destination, FileMode.Create, FileAccess.Write))
                CopyStream(from, to, bytes => advanced?.Invoke(bytes, shown), cancel);
            File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(file));
        }
    }

    // ───────────────────────────── Pack lists ─────────────────────────────

    /// <summary>
    /// The entries of a world's pack list, in load order (top first), including disabled ones: entries commented out
    /// with "//" lines, which the server skips. A missing file is an empty list; a file that isn't a JSON list is an
    /// error, so it is never overwritten by mistake. Other comments are not kept.
    /// </summary>
    public static List<PackEntry> ReadList(string worldFolder, PackKind kind)
    {
        var path = ListPath(worldFolder, kind);
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            return ParseList(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(T($"{ListFileName(kind)} isn't valid JSON, so it was left as it is: {ex.Message}"));
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{ListFileName(kind)} {ex.Message}");
        }
    }

    /// <summary>Reads a pack list's text: its entries, and the ones commented out (disabled), in order.</summary>
    public static List<PackEntry> ParseList(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text.TrimStart('﻿'));
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true });
        var entries = new List<PackEntry>();
        var comment = new StringBuilder(); // comment lines seen since the last entry
        var inArray = false;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Comment:
                    if (!inArray) break;
                    // Text that can't be the start of an entry (a note such as "// my packs") is dropped.
                    if (!comment.ToString().Trim().TrimStart(',').TrimStart().StartsWith('{')) comment.Clear();
                    comment.Append(reader.GetComment()).Append('\n');
                    if (TryDisabledEntry(comment.ToString()) is { } disabled)
                    {
                        entries.Add(new PackEntry(disabled, Enabled: false));
                        comment.Clear();
                    }
                    break;
                case JsonTokenType.StartArray when !inArray:
                    inArray = true;
                    break;
                case JsonTokenType.StartObject when inArray && reader.CurrentDepth == 1:
                    comment.Clear();
                    var start = (int)reader.TokenStartIndex;
                    reader.Skip();
                    var json = Encoding.UTF8.GetString(bytes, start, (int)reader.BytesConsumed - start);
                    entries.Add(new PackEntry((JsonObject)JsonNode.Parse(json, documentOptions: Lenient)!, Enabled: true));
                    break;
                case JsonTokenType.EndArray when inArray && reader.CurrentDepth == 0:
                    return entries;
                default:
                    throw new InvalidDataException(inArray ? T("has an entry that isn't a pack.") : T("isn't a list of packs."));
            }
        }
        throw new InvalidDataException(T("isn't a list of packs."));
    }

    /// <summary>
    /// A disabled entry from comment text, once the comment holds a whole "{ … }" with a pack_id; null while it
    /// doesn't (yet). Commas before or after it are ignored.
    /// </summary>
    private static JsonObject? TryDisabledEntry(string comment)
    {
        var text = comment.Trim().Trim(',').Trim();
        if (!text.StartsWith('{') || !text.EndsWith('}')) return null;
        try
        {
            return JsonNode.Parse(text, documentOptions: Lenient) is JsonObject o && PackIdOf(o) != null ? o : null;
        }
        catch (JsonException)
        {
            return null; // not complete yet, or not an entry
        }
    }

    /// <summary>
    /// Adds the pack to the end of the list, or updates its version and subpack where it already is. Either way it is
    /// enabled: importing a pack means it should load.
    /// </summary>
    public static void AddToList(List<PackEntry> list, PackManifest manifest, string? subpack)
    {
        var index = list.FindIndex(e => e.PackId?.Equals(manifest.Uuid, StringComparison.OrdinalIgnoreCase) == true);
        var entry = index >= 0 ? list[index].Data : new JsonObject { ["pack_id"] = manifest.Uuid };
        // pack_id, subpack, version: the order the game itself writes them in.
        var keep = entry.Where(p => p.Key is not ("pack_id" or "subpack" or "version")).Select(p => (p.Key, Value: p.Value?.DeepClone())).ToList();
        var id = entry["pack_id"]!.DeepClone();
        entry.Clear();
        entry["pack_id"] = id;
        if (subpack != null) entry["subpack"] = subpack;
        entry["version"] = new JsonArray(manifest.Version.Select(v => (JsonNode)v).ToArray());
        foreach (var (key, value) in keep) entry[key] = value;
        if (index >= 0) list[index] = new PackEntry(entry, Enabled: true);
        else list.Add(new PackEntry(entry, Enabled: true));
    }

    public static string? PackIdOf(JsonObject entry) => Text(entry["pack_id"])?.Trim();

    /// <summary>
    /// Creates the world folder with empty pack lists (world_behavior_packs.json and world_resource_packs.json), so
    /// add-ons can be managed before the server first loads the world. Lists that already exist are kept.
    /// Returns the files created.
    /// </summary>
    public static IReadOnlyList<string> CreateWorldLists(string worldFolder)
    {
        Directory.CreateDirectory(worldFolder);
        var created = new List<string>();
        foreach (var kind in new[] { PackKind.Behavior, PackKind.Resource })
        {
            if (File.Exists(ListPath(worldFolder, kind))) continue;
            WriteList(worldFolder, kind, []);
            created.Add(ListPath(worldFolder, kind));
        }
        return created;
    }

    /// <summary>Writes a pack list as a JSON array, one pack per block, versions on one line: [ 1, 1, 69 ].</summary>
    public static void WriteList(string worldFolder, PackKind kind, IReadOnlyList<PackEntry> list)
    {
        var path = ListPath(worldFolder, kind);
        var temp = path + ".tmp";
        File.WriteAllText(temp, FormatList(list), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// The text of a pack list. Enabled packs are JSON objects with a comma between them and none after the last;
    /// disabled packs keep their place, commented out line by line with "//", so the server skips them.
    /// </summary>
    public static string FormatList(IReadOnlyList<PackEntry> list)
    {
        if (list.Count == 0) return "[]\n";
        var sb = new StringBuilder("[\n");
        var lastEnabled = -1;
        for (var i = 0; i < list.Count; i++) if (list[i].Enabled) lastEnabled = i;
        for (var i = 0; i < list.Count; i++)
        {
            var prefix = list[i].Enabled ? "\t" : "\t// ";
            sb.Append(prefix).Append("{\n");
            var properties = list[i].Data.ToList();
            for (var j = 0; j < properties.Count; j++)
            {
                sb.Append(prefix).Append('\t').Append(JsonSerializer.Serialize(properties[j].Key)).Append(" : ").Append(FormatValue(properties[j].Value));
                sb.Append(j < properties.Count - 1 ? ",\n" : "\n");
            }
            // A comma only between enabled packs: the server sees just those.
            sb.Append(prefix).Append(list[i].Enabled && i < lastEnabled ? "},\n" : "}\n");
        }
        return sb.Append("]\n").ToString();
    }

    private static string FormatValue(JsonNode? value) =>
        value is JsonArray array && array.All(v => v is JsonValue)
            ? array.Count == 0 ? "[]" : "[ " + string.Join(", ", array.Select(v => v!.ToJsonString())) + " ]"
            : value?.ToJsonString() ?? "null";

    /// <summary>The world's packs of one kind in load order, each with its folder and manifest when it can be found.</summary>
    public static List<WorldPack> ListPacks(string worldFolder, string? serverFolder, PackKind kind)
    {
        var known = new Dictionary<string, (PackManifest Manifest, string Folder)>(StringComparer.OrdinalIgnoreCase);
        foreach (var packs in new[] { Path.Combine(worldFolder, FolderName(kind)), serverFolder is null ? null : Path.Combine(serverFolder, FolderName(kind)) })
        {
            if (packs is null || !Directory.Exists(packs)) continue;
            foreach (var dir in Directory.EnumerateDirectories(packs))
            {
                if (Path.GetFileName(dir).StartsWith('.')) continue;
                if (ReadManifest(dir) is { } m) known.TryAdd(m.Uuid, (m, dir));
            }
        }
        var list = ReadList(worldFolder, kind);
        var history = list.All(e => known.ContainsKey(e.PackId ?? "")) ? [] : ReadHistory(worldFolder, kind);
        return list.Select(entry =>
        {
            var id = entry.PackId ?? "";
            var found = known.TryGetValue(id, out var k);
            var noted = found ? default : history.GetValueOrDefault(id);
            return new WorldPack(id, ParseVersion(entry.Data["version"]), Text(entry.Data["subpack"]), found ? k.Manifest : null, found ? k.Folder : null, entry.Enabled,
                noted.Name, found ? IsEncrypted(k.Folder) : noted.Marketplace);
        }).ToList();
    }

    /// <summary>The file in which Minecraft notes the packs a world has used.</summary>
    internal static string HistoryFileName(PackKind kind) =>
        kind == PackKind.Resource ? "world_resource_pack_history.json" : "world_behavior_pack_history.json";

    private static Dictionary<string, (string? Name, bool Marketplace)> ReadHistory(string worldFolder, PackKind kind)
    {
        try
        {
            var path = Path.Combine(worldFolder, HistoryFileName(kind));
            return File.Exists(path) ? ParseHistory(File.ReadAllText(path)) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The packs a world has used, by UUID: their name (one text, or one for each language) and whether they are from the
    /// Marketplace, which Minecraft can download again. Empty if it can't be read.
    /// </summary>
    internal static Dictionary<string, (string? Name, bool Marketplace)> ParseHistory(string text)
    {
        var known = new Dictionary<string, (string?, bool)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (JsonNode.Parse(text.TrimStart('﻿'), null, Lenient) is not JsonObject history || history["packs"] is not JsonArray packs) return known;
            foreach (var pack in packs.OfType<JsonObject>())
            {
                if (Text(pack["uuid"]) is not { } id) continue;
                var name = Text(pack["name"]) ?? (pack["name"] is JsonObject texts ? Text(texts["en_US"]) ?? texts.Select(t => Text(t.Value)).FirstOrDefault(t => t != null) : null);
                name = string.Join(' ', System.Text.RegularExpressions.Regex.Replace(name ?? "", "§.", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (name.Length > 100) name = name[..100];
                known[id.Trim()] = (name.Length > 0 ? name : null, pack["can_be_redownloaded"] is JsonValue v && v.TryGetValue<bool>(out var again) && again);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { }
        return known;
    }

    /// <summary>Whether a pack folder is encrypted, as Marketplace packs are: only Minecraft itself can read them.</summary>
    internal static bool IsEncrypted(string packFolder)
    {
        try
        {
            var path = Path.Combine(packFolder, "contents.json");
            if (!File.Exists(path)) return false;
            using var file = File.OpenRead(path);
            var start = new byte[8];
            return file.ReadAtLeast(start, 8, throwOnEndOfStream: false) == 8 && IsEncryptedContents(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>An encrypted pack's contents.json isn't text: it has this number after its first four bytes.</summary>
    internal static bool IsEncryptedContents(ReadOnlySpan<byte> start) => start is [_, _, _, _, 0xFC, 0xB9, 0xCF, 0x9B, ..];

    /// <summary>The enabled packs of a world whose files are neither    /// <summary>The enabled packs of a world the server can't use: their files aren't there, or they are encrypted.</summary>
    public static List<LinkedPack> FindMissing(string worldFolder, string serverFolder) =>
        new[] { PackKind.Resource, PackKind.Behavior }
            .SelectMany(kind => ListPacks(worldFolder, serverFolder, kind).Where(p => p.Enabled && (p.Manifest == null || p.Marketplace)).Select(p => new LinkedPack(kind, p)))
            .ToList();

    /// <summary>
    /// Takes those packs out of this world's lists. Folders of encrypted ones inside the world are passed to
    /// <paramref name="discard"/>. The server's own pack folders are left alone: other worlds, also the running one, share them.
    /// </summary>
    public static void RemoveMissing(string worldFolder, IReadOnlyList<LinkedPack> missing, Action<string> discard)
    {
        foreach (var packs in missing.GroupBy(m => m.Kind))
        {
            var ids = packs.Select(m => m.Pack.PackId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var list = ReadList(worldFolder, packs.Key);
            list.RemoveAll(e => e.Enabled && ids.Contains(e.PackId ?? ""));
            WriteList(worldFolder, packs.Key, list);
            var own = Path.GetFullPath(Path.Combine(worldFolder, FolderName(packs.Key))) + Path.DirectorySeparatorChar;
            foreach (var folder in packs.Select(m => m.Pack.Folder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                if (Path.GetFullPath(folder).StartsWith(own, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && IsEncrypted(folder)) discard(folder);
        }
    }

    /// <summary>Moves the pack at <paramref name="index"/> up (-1) or down (+1) in the load order. Returns its new index.</summary>
    public static int Move(string worldFolder, PackKind kind, int index, int delta)
    {
        var list = ReadList(worldFolder, kind);
        var to = index + delta;
        if (index < 0 || index >= list.Count || to < 0 || to >= list.Count) return index;
        (list[index], list[to]) = (list[to], list[index]);
        WriteList(worldFolder, kind, list);
        return to;
    }

    /// <summary>
    /// Enables or disables a pack, and every pack linked to it (in either list, following links from pack to pack),
    /// so an add-on's behavior and resource packs are switched together. A disabled pack keeps its line, commented
    /// out, and its folders. Returns the packs whose state changed, the selected one first.
    /// </summary>
    public static List<LinkedPack> SetEnabled(string worldFolder, string? serverFolder, PackKind kind, string packId, bool enabled)
    {
        var targets = new List<(PackKind Kind, string PackId)> { (kind, packId) };
        for (var i = 0; i < targets.Count; i++)
            foreach (var linked in FindLinkedPacks(worldFolder, serverFolder, targets[i].Kind, targets[i].PackId))
                if (!targets.Any(t => t.Kind == linked.Kind && t.PackId.Equals(linked.Pack.PackId, StringComparison.OrdinalIgnoreCase)))
                    targets.Add((linked.Kind, linked.Pack.PackId));

        var changed = new List<LinkedPack>();
        foreach (var listKind in new[] { kind, kind == PackKind.Resource ? PackKind.Behavior : PackKind.Resource })
        {
            var ids = targets.Where(t => t.Kind == listKind).Select(t => t.PackId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (ids.Count == 0) continue;
            var list = ReadList(worldFolder, listKind);
            var packs = ListPacks(worldFolder, serverFolder, listKind);
            var any = false;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].PackId is not { } id || !ids.Contains(id) || list[i].Enabled == enabled) continue;
                list[i] = list[i] with { Enabled = enabled };
                changed.Add(new LinkedPack(listKind, packs[i] with { Enabled = enabled }));
                any = true;
            }
            if (any) WriteList(worldFolder, listKind, list);
        }
        return changed;
    }

    /// <summary>A pack in one of the world's lists, with which list it is in.</summary>
    public sealed record LinkedPack(PackKind Kind, WorldPack Pack);

    /// <summary>
    /// The world's other packs (in either list) linked to <paramref name="packId"/> by their manifests: packs it lists
    /// under "dependencies", and packs that list it. Add-ons usually pair a behavior pack with a resource pack this way,
    /// and each half needs the other. Packs whose folder can't be found are left out, since their links can't be read.
    /// </summary>
    public static List<LinkedPack> FindLinkedPacks(string worldFolder, string? serverFolder, PackKind kind, string packId)
    {
        var all = new List<LinkedPack>();
        foreach (var k in new[] { PackKind.Resource, PackKind.Behavior })
            all.AddRange(ListPacks(worldFolder, serverFolder, k).Select(p => new LinkedPack(k, p)));

        var self = all.FirstOrDefault(p => p.Kind == kind && p.Pack.PackId.Equals(packId, StringComparison.OrdinalIgnoreCase));
        var needs = self?.Pack.Manifest?.Dependencies ?? [];
        return all
            .Where(p => !(p.Kind == kind && p.Pack.PackId.Equals(packId, StringComparison.OrdinalIgnoreCase)))
            .Where(p => p.Pack.Manifest is { } m &&
                        (needs.Contains(m.Uuid, StringComparer.OrdinalIgnoreCase) ||
                         m.Dependencies.Contains(packId, StringComparer.OrdinalIgnoreCase)))
            .DistinctBy(p => (p.Kind, p.Pack.PackId.ToLowerInvariant()))
            .ToList();
    }

    /// <summary>What removing a pack takes away: its line, its folder in the world, and its copy in the server's folder.</summary>
    public sealed record RemovalPlan(string PackId, string? WorldCopy, string? ServerCopy, IReadOnlyList<string> OtherWorldsUsingIt);

    /// <summary>
    /// Plans removing a pack from a world. The server's copy is only removed when no other world in
    /// <paramref name="worldsFolder"/> lists the pack.
    /// </summary>
    public static RemovalPlan PlanRemoval(string worldFolder, string serverFolder, PackKind kind, string packId)
    {
        var worldCopy = FindPackFolder(Path.Combine(worldFolder, FolderName(kind)), packId) is { } w ? Path.Combine(worldFolder, FolderName(kind), w) : null;
        var others = new List<string>();
        var worlds = Path.GetDirectoryName(Path.GetFullPath(worldFolder).TrimEnd(Path.DirectorySeparatorChar))!;
        foreach (var other in Directory.EnumerateDirectories(worlds))
        {
            if (Path.GetFullPath(other).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(worldFolder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (ReadList(other, kind).Any(e => e.PackId?.Equals(packId, StringComparison.OrdinalIgnoreCase) == true))
                    others.Add(Path.GetFileName(other));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                others.Add(Path.GetFileName(other)); // can't tell, so keep the server's copy
            }
        }
        var serverCopy = others.Count == 0 && FindPackFolder(Path.Combine(serverFolder, FolderName(kind)), packId) is { } s
            ? Path.Combine(serverFolder, FolderName(kind), s)
            : null;
        return new RemovalPlan(packId, worldCopy, serverCopy, others);
    }

    /// <summary>Takes the pack out of the world's list, then passes its folders to <paramref name="discard"/>.</summary>
    public static void Remove(string worldFolder, PackKind kind, RemovalPlan plan, Action<string> discard)
    {
        var list = ReadList(worldFolder, kind);
        list.RemoveAll(e => e.PackId?.Equals(plan.PackId, StringComparison.OrdinalIgnoreCase) == true);
        WriteList(worldFolder, kind, list);
        if (plan.WorldCopy != null && Directory.Exists(plan.WorldCopy)) discard(plan.WorldCopy);
        if (plan.ServerCopy != null && Directory.Exists(plan.ServerCopy)) discard(plan.ServerCopy);
    }
}
