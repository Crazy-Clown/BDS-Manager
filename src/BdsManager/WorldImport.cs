using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace BdsManager;

/// <summary>What a world file holds, read before anything is imported.</summary>
/// <param name="Name">The world's name, made fit for a folder name.</param>
/// <param name="Root">Where the world is in the archive: empty, or a folder ending in "/".</param>
/// <param name="Nested">The .mcworld file inside the archive that holds the world, or null.</param>
/// <param name="Settings">Its game mode, difficulty and cheats, as in server.properties.</param>
public sealed record WorldArchive(string Name, string Root, string? Nested, long? Seed, DateTime? LastPlayed,
    IReadOnlyDictionary<string, string> Settings, IReadOnlyList<PackManifest> Packs, long Size)
{
    /// <summary>The packs it uses that a dedicated server can't: they are encrypted or from the Marketplace.</summary>
    public IReadOnlyList<AddonPacks.LinkedPack> Unusable { get; init; } = [];

    /// <summary>The version of Minecraft that last opened it, and whether that was Minecraft Preview. Null if it isn't noted.</summary>
    public (string Version, bool Preview)? OpenedWith { get; init; }
}

/// <summary>A file of a world, in an archive or a folder. Its name is relative to the world.</summary>
internal sealed record WorldFile(string Name, long Length, DateTime Written, Func<Stream> Open);

/// <summary>
/// Imports worlds from .mcworld files (which are ZIP files), .zip files, and the folders Minecraft keeps its worlds in.
/// What a file is, is decided by its contents.
/// </summary>
public static class WorldImport
{
    private const string LevelDatName = "level.dat";
    internal const string LevelNameFile = "levelname.txt";
    private const long MaxLevelDat = 64 << 20;

    // ───────────────────────────── Reading the file ─────────────────────────────

    /// <summary>Checks that the file holds one Bedrock world and describes it. Throws InvalidDataException, saying what it is instead, if not.</summary>
    public static WorldArchive Inspect(string archivePath, CancellationToken cancel = default)
    {
        if (Directory.Exists(archivePath)) return Describe(FilesInFolder(archivePath), "", null, Path.GetFileName(archivePath));
        using var zip = Open(archivePath);
        if (FindRoot(zip) is { } root) return DescribeArchive(zip, root, null, archivePath);

        // A .mcworld file that was zipped once more.
        var inside = zip.Entries.Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase) && !IsMacExtra(Normalize(e.FullName))).ToList();
        if (inside.Count > 1) throw SeveralWorlds();
        if (inside.Count == 1)
        {
            using var file = OpenNested(inside[0], cancel);
            using var nested = OpenStream(file);
            if (FindRoot(nested) is { } nestedRoot) return DescribeArchive(nested, nestedRoot, inside[0].FullName, inside[0].Name);
        }
        throw NotAWorld(zip, archivePath);
    }

    private static ZipArchive Open(string path)
    {
        try { return ZipFile.OpenRead(path); }
        catch (InvalidDataException) { throw Damaged(); }
    }

    private static ZipArchive OpenStream(Stream stream)
    {
        try { return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { throw Damaged(); }
    }

    private static InvalidDataException Damaged() => new(T("It isn't a valid .mcworld or .zip file, or it is damaged."));

    private static InvalidDataException SeveralWorlds() =>
        new(T("It holds more than one world. Unpack it and import the worlds one at a time."));

    /// <summary>The folder in the archive that holds level.dat, or null if there is none.</summary>
    private static string? FindRoot(ZipArchive zip)
    {
        var roots = zip.Entries.Select(e => Normalize(e.FullName))
            .Where(n => !IsMacExtra(n) && (n.Equals(LevelDatName, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/" + LevelDatName, StringComparison.OrdinalIgnoreCase)))
            .Select(n => n[..^LevelDatName.Length])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (roots.Count == 0) return null;
        var top = roots.Min(Depth);
        return roots.Where(r => Depth(r) == top).ToList() is [var only] ? only : throw SeveralWorlds();
        static int Depth(string root) => root.Count(c => c == '/');
    }

    private static WorldArchive DescribeArchive(ZipArchive zip, string root, string? nested, string fileName)
    {
        if (WorldBackup.TryReadManifest(zip) is { Type: BackupType.Incremental })
            throw new InvalidDataException(T("It is an incremental backup, which holds only part of a world. Restore it on the Backups page instead."));
        return Describe(FilesIn(zip, root), root, nested, fileName);
    }

    private static WorldArchive Describe(IEnumerable<WorldFile> contents, string root, string? nested, string fileName)
    {
        // First come, first served if a name is in the archive twice; extracting does the same.
        var files = new Dictionary<string, WorldFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in contents) files.TryAdd(file.Name, file);

        if (!files.ContainsKey(LevelDatName)) throw new InvalidDataException(T("There is no Minecraft world in it (no level.dat file)."));
        if (files.Keys.Any(n => n.StartsWith("region/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".mca", StringComparison.OrdinalIgnoreCase)))
            throw JavaWorld();

        var java = false;
        IReadOnlyDictionary<string, object> level;
        try
        {
            var data = ReadSmall(files[LevelDatName], MaxLevelDat);
            java = data is [0x1F, 0x8B, ..]; // Java Edition compresses it
            using var stream = new MemoryStream(data);
            level = LevelDat.ReadValues(stream);
        }
        catch (Exception ex) when (ex is EndOfStreamException or OverflowException or InvalidDataException)
        {
            throw java ? JavaWorld() : new InvalidDataException(T("It isn't a valid world: its level.dat is damaged."));
        }
        if (!level.ContainsKey("RandomSeed") && !level.ContainsKey("LevelName"))
            throw new InvalidDataException(T("It isn't a valid world: its level.dat is damaged."));

        // db\CURRENT names the manifest of the world's database. Without them the server makes a new, empty world.
        if (!files.TryGetValue("db/CURRENT", out var current))
            throw new InvalidDataException(T("It isn't a complete world: the database with its blocks (the db folder) is missing."));
        var manifest = current.Length is > 0 and < 200 ? Encoding.UTF8.GetString(ReadSmall(current, 200)).Trim() : "";
        if (!manifest.StartsWith("MANIFEST-", StringComparison.Ordinal) || !files.ContainsKey("db/" + manifest))
            throw new InvalidDataException(T("Its database (the db folder) can't be read. It is damaged, or a protected world from the Marketplace."));

        var name = NameOf(files.TryGetValue(LevelNameFile, out var nameFile) ? Encoding.UTF8.GetString(ReadSmall(nameFile, 4096)) : "", level, fileName);

        var details = LevelDat.ToDetails(level);
        return new WorldArchive(name, root, nested, details.Seed, details.LastPlayed, Gameplay(level), PacksIn(files), files.Values.Sum(e => e.Length))
        {
            Unusable = UnusablePacksIn(files),
            OpenedWith = LevelDat.OpenedWith(level),
        };
    }

    /// <summary>
    /// The packs in use that only Minecraft itself can read: Marketplace packs, which it notes in the world while their
    /// files stay in its own folders, and encrypted ones inside the world.
    /// </summary>
    private static List<AddonPacks.LinkedPack> UnusablePacksIn(Dictionary<string, WorldFile> files)
    {
        var found = new List<AddonPacks.LinkedPack>();
        foreach (var kind in new[] { PackKind.Resource, PackKind.Behavior })
        {
            if (!files.TryGetValue(AddonPacks.ListFileName(kind), out var list) || list.Length == 0) continue;
            try
            {
                var known = files.TryGetValue(AddonPacks.HistoryFileName(kind), out var history)
                    ? AddonPacks.ParseHistory(Encoding.UTF8.GetString(ReadSmall(history, 16 << 20))) : [];
                var inside = PacksIn(files, kind).ToList();
                foreach (var entry in AddonPacks.ParseList(Encoding.UTF8.GetString(ReadSmall(list, 16 << 20))))
                {
                    if (entry is not { Enabled: true, PackId: { } id }) continue;
                    var noted = known.GetValueOrDefault(id);
                    var own = inside.Find(p => p.Manifest.Uuid.Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (own.Manifest != null ? own.Encrypted : noted.Marketplace)
                        found.Add(new(kind, new WorldPack(id, AddonPacks.ParseVersion(entry.Data["version"]), null, own.Manifest, null, SavedName: noted.Name, Marketplace: true)));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { } // the lists are looked at again once it is imported
        }
        return found;
    }

    /// <summary>The name in levelname.txt, or else level.dat, or else the file's, made fit for a folder name.</summary>
    internal static string NameOf(string levelName, IReadOnlyDictionary<string, object> level, string fileName)
    {
        var name = CleanName(levelName.TrimStart('\uFEFF').Split('\n')[0]);
        if (name.Length == 0 && level.TryGetValue("LevelName", out var inLevel)) name = CleanName(inLevel as string ?? "");
        if (name.Length == 0) name = CleanName(Path.GetFileNameWithoutExtension(fileName));
        return name.Length == 0 ? T("Imported world") : name;
    }

    /// <summary>The resource and behavior packs in the world's own pack folders. One that can't be read is left out.</summary>
    private static List<PackManifest> PacksIn(Dictionary<string, WorldFile> files) =>
        new[] { PackKind.Resource, PackKind.Behavior }.SelectMany(kind => PacksIn(files, kind)).Where(p => !p.Encrypted).Select(p => p.Manifest).ToList();

    private static IEnumerable<(PackManifest Manifest, bool Encrypted)> PacksIn(Dictionary<string, WorldFile> files, PackKind kind)
    {
        foreach (var path in files.Keys.Where(n => n.StartsWith(AddonPacks.FolderName(kind) + "/", StringComparison.OrdinalIgnoreCase) &&
                                                   n.EndsWith("/" + AddonPacks.ManifestName, StringComparison.OrdinalIgnoreCase) &&
                                                   n.Count(c => c == '/') == 2).Order(StringComparer.OrdinalIgnoreCase))
        {
            var folder = path[..^AddonPacks.ManifestName.Length];
            PackManifest manifest;
            try
            {
                manifest = AddonPacks.ParseManifest(Text(files[path]), relative => files.TryGetValue(folder + relative, out var e) ? Text(e) : null,
                    AddonPacks.FolderName(kind));
            }
            catch (InvalidDataException) { continue; }
            yield return (manifest, files.TryGetValue(folder + "contents.json", out var contents) && IsEncrypted(contents));
        }

        static bool IsEncrypted(WorldFile contents)
        {
            using var stream = contents.Open();
            var start = new byte[8];
            return stream.ReadAtLeast(start, 8, throwOnEndOfStream: false) == 8 && AddonPacks.IsEncryptedContents(start);
        }

        static string Text(WorldFile entry)
        {
            using var reader = new StreamReader(new MemoryStream(ReadSmall(entry, 16 << 20)), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
    }

    /// <summary>The settings level.dat has that the server takes from server.properties instead.</summary>
    internal static Dictionary<string, string> Gameplay(IReadOnlyDictionary<string, object> level)
    {
        var settings = new Dictionary<string, string>();
        if (Number("GameType") is { } mode && mode switch { 0 => "survival", 1 => "creative", 2 => "adventure", _ => null } is { } gameMode)
            settings[NewWorldDialog.GameMode] = gameMode;
        if (Number("Difficulty") is { } level0 && level0 switch { 0 => "peaceful", 1 => "easy", 2 => "normal", 3 => "hard", _ => null } is { } difficulty)
            settings[NewWorldDialog.Difficulty] = difficulty;
        if (Number("cheatsEnabled") is { } cheats) settings[NewWorldDialog.AllowCheats] = cheats != 0 || Number("commandsEnabled") is > 0 ? "true" : "false";
        else if (Number("commandsEnabled") is { } commands) settings[NewWorldDialog.AllowCheats] = commands != 0 ? "true" : "false";
        return settings;

        long? Number(string name) => level.TryGetValue(name, out var value) && value is long n ? n : null;
    }

    /// <summary>Says what a file without a world in it is: a pack, an add-on, or something else.</summary>
    private static InvalidDataException NotAWorld(ZipArchive zip, string archivePath)
    {
        var names = zip.Entries.Select(e => Normalize(e.FullName)).ToList();
        if (names.Any(n => n.EndsWith(".mca", StringComparison.OrdinalIgnoreCase))) return JavaWorld();
        if (names.Any(n => n.Split('/')[^1].Equals(AddonPacks.ManifestName, StringComparison.OrdinalIgnoreCase) ||
                           n.EndsWith(".mcpack", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mcaddon", StringComparison.OrdinalIgnoreCase)))
        {
            List<ArchivePack> packs;
            try { packs = AddonPacks.Inspect(archivePath); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { packs = []; }
            var pack = packs.Count > 0 ? packs[0].Manifest : null;
            var kinds = packs.Select(p => p.Manifest.Kind).Distinct().ToList();
            return new InvalidDataException(
                pack == null ? T("It holds a Minecraft pack, not a world.") :
                kinds.Count > 1 ? T($"It is an add-on with resource and behavior packs (\"{pack.Name}\"), not a world. Import it on the Add-ons page instead.") :
                kinds[0] == PackKind.Resource ? T($"It is a resource pack (\"{pack.Name}\"), not a world. Import it on the Add-ons page instead.") :
                T($"It is a behavior pack (\"{pack.Name}\"), not a world. Import it on the Add-ons page instead."));
        }
        return new InvalidDataException(T("There is no Minecraft world in it (no level.dat file)."));
    }

    private static InvalidDataException JavaWorld() =>
        new(T("It is a Minecraft: Java Edition world. The Bedrock server can only open Bedrock worlds."));

    // ───────────────────────────── Names ─────────────────────────────

    /// <summary>A world's name without colour codes (§a) and characters Windows doesn't allow in a folder name. Empty if nothing is left.</summary>
    public static string CleanName(string name)
    {
        name = System.Text.RegularExpressions.Regex.Replace(name, "§.", "");
        var invalid = Path.GetInvalidFileNameChars();
        name = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        name = System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim(' ', '.');
        if (name.Length > 60) name = name[..60].TrimEnd(' ', '.');
        return name.Length > 0 && WorldNames.Validate(name) != null ? "" : name;
    }

    /// <summary>"Test", or "Test (2)", "Test (3)"… if a world has that name already.</summary>
    public static string FreeName(string name, Func<string, bool> taken)
    {
        for (var n = 1; ; n++)
            if ((n == 1 ? name : $"{name} ({n})") is var candidate && !taken(candidate)) return candidate;
    }

    // ───────────────────────────── Import ─────────────────────────────

    /// <summary>
    /// Extracts the world into a new folder of <paramref name="worldsDirectory"/>, names it <paramref name="name"/>, and
    /// copies its packs to the server's resource_packs and behavior_packs folders. Returns the world's folder.
    /// </summary>
    /// <remarks>
    /// The files go into a hidden staging folder first (".name.importing") that is moved into place when it's complete, so
    /// cancelling or a failure leaves nothing behind. An existing world is never replaced.
    /// </remarks>
    public static string Import(string archivePath, WorldArchive world, string name, string serverFolder, string worldsDirectory,
        Action<string> discard, IProgress<BackupProgress>? progress = null, CancellationToken cancel = default)
    {
        if (WorldNames.Validate(name) is { } problem) throw new InvalidDataException(problem);
        var target = Path.Combine(worldsDirectory, name);
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException(T($"There is already a world named \"{name}\"."));
        Directory.CreateDirectory(worldsDirectory);
        if (new DriveInfo(Path.GetFullPath(worldsDirectory)) is { IsReady: true } drive && drive.AvailableFreeSpace < world.Size)
            throw new IOException(T("There isn't enough free space on the server's drive for this world."));

        var staging = Path.Combine(worldsDirectory, $".{name}.importing");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        try
        {
            if (Directory.Exists(archivePath)) Extract(FilesInFolder(archivePath), world, staging, progress, cancel);
            else using (var outer = Open(archivePath))
            {
                if (world.Nested == null) Extract(FilesIn(outer, world.Root), world, staging, progress, cancel);
                else
                {
                    using var file = OpenNested(outer.Entries.First(e => e.FullName == world.Nested), cancel);
                    using var zip = OpenStream(file);
                    Extract(FilesIn(zip, world.Root), world, staging, progress, cancel);
                }
            }
            File.WriteAllText(Path.Combine(staging, LevelNameFile), name, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            AddonPacks.CreateWorldLists(staging);
            NamePackFolders(staging);
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new BackupProgress(T("Copying its packs to the server"), world.Size, world.Size, null));
            AddonPacks.SyncToServer(staging, serverFolder, discard);
            Directory.Move(staging, target);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // a file still open; removed by the next import
            throw;
        }
        try { Directory.SetCreationTime(target, DateTime.Now); } // the list shows when it was imported
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return target;
    }

    /// <summary>
    /// Copies a world folder, with the packs it uses, into an empty folder that exists already. For the worlds of other
    /// Windows users, which are then imported from there.
    /// </summary>
    internal static void CopyFolder(string worldFolder, string target, IProgress<BackupProgress>? progress = null)
    {
        var folder = new DirectoryInfo(target);
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || folder.EnumerateFileSystemInfos().Any())
            throw new IOException("The folder to copy to isn't empty.");
        Extract(FilesInFolder(worldFolder), Inspect(worldFolder), target, progress, CancellationToken.None);
    }

    private static void Extract(IEnumerable<WorldFile> files, WorldArchive world, string target, IProgress<BackupProgress>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(target);
        var fullTarget = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        var step = T($"Copying \"{world.Name}\"");
        long done = 0;
        foreach (var entry in files)
        {
            cancel.ThrowIfCancellationRequested();
            var relative = entry.Name;
            var destination = Path.GetFullPath(Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (relative.Contains(':') || !destination.StartsWith(fullTarget, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T($"The world contains an unsafe path: {relative}"));
            if (File.Exists(destination)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using (var source = entry.Open())
            using (var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                AddonPacks.CopyStream(source, file, bytes => progress?.Report(new BackupProgress(step, done += bytes, world.Size, relative)), cancel);
            File.SetLastWriteTime(destination, entry.Written);
        }
    }

    /// <summary>Exported worlds call their pack folders "rp0" and "bp0"; they are renamed after the pack, as on the Add-ons page.</summary>
    private static void NamePackFolders(string worldFolder)
    {
        foreach (var kind in new[] { PackKind.Resource, PackKind.Behavior })
        {
            var packs = Path.Combine(worldFolder, AddonPacks.FolderName(kind));
            if (!Directory.Exists(packs)) continue;
            foreach (var folder in Directory.GetDirectories(packs))
            {
                var old = Path.GetFileName(folder);
                if (AddonPacks.ReadManifest(folder) is not { } manifest) continue;
                var wanted = AddonPacks.PackFolderName(manifest, old);
                if (wanted.Equals(old, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.Move(folder, Path.Combine(packs, FreeName(wanted, n => Directory.Exists(Path.Combine(packs, n)) || File.Exists(Path.Combine(packs, n)))));
            }
        }
    }

    /// <summary>The packs the world lists that are neither in it nor on the server. None if its lists can't be read.</summary>
    public static IReadOnlyList<AddonPacks.LinkedPack> MissingPacks(string worldFolder, string serverFolder)
    {
        try { return AddonPacks.FindMissing(worldFolder, serverFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return []; }
    }

    // ───────────────────────────── Archive helpers ─────────────────────────────

    private static string Normalize(string entryName) => entryName.Replace('\\', '/').TrimStart('/');

    private static bool IsMacExtra(string name) => name.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<WorldFile> FilesIn(ZipArchive zip, string root)
    {
        foreach (var entry in zip.Entries)
        {
            var name = Normalize(entry.FullName);
            if (name.EndsWith('/') || IsMacExtra(name) || !name.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            yield return new WorldFile(name[root.Length..], entry.Length, entry.LastWriteTime.DateTime, entry.Open);
        }
    }

    /// <summary>The files of a world in a folder, with the packs it uses that Minecraft keeps elsewhere on this PC.</summary>
    private static IEnumerable<WorldFile> FilesInFolder(string folder)
    {
        // Links aren't followed: they can lead anywhere, and this also runs as administrator.
        var files = Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(f => (Source: f, Name: Path.GetRelativePath(folder, f).Replace('\\', '/')))
            .Where(f => !f.Name.Equals("db/LOCK", StringComparison.OrdinalIgnoreCase)).ToList();
        try { files.AddRange(WorldExport.PacksElsewhere(folder, LocalWorlds.PackSources(folder), files.Select(f => f.Name).ToList())); }
        catch (InvalidDataException) { } // a pack list that can't be read: the world is imported with the packs it holds itself
        return files.Select(f => new FileInfo(f.Source)).Zip(files, (info, f) => new WorldFile(f.Name, info.Length, info.LastWriteTime, () => OpenUnused(f.Source)));
    }

    /// <summary>Opens a file of a world on this PC, unless Minecraft is writing to it: a copy of a world in use would be damaged.</summary>
    private static FileStream OpenUnused(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (IOException ex) when (ex.HResult == unchecked((int)0x80070020)) // ERROR_SHARING_VIOLATION
        {
            throw new IOException(T("Minecraft has this world open. Save and quit the world there, then try again."));
        }
    }

    private static byte[] ReadSmall(WorldFile entry, long most)
    {
        if (entry.Length > most) throw new InvalidDataException($"{entry.Name} is too large.");
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>A file inside the archive as a temporary file that deletes itself: a world can be too large for memory.</summary>
    private static FileStream OpenNested(ZipArchiveEntry entry, CancellationToken cancel)
    {
        var file = new FileStream(Path.Combine(Path.GetTempPath(), $"bds-manager-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        try
        {
            using var source = entry.Open();
            AddonPacks.CopyStream(source, file, null, cancel);
            file.Position = 0;
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }
}

/// <summary>When each imported world was imported, by the full path of its folder.</summary>
public static class ImportedWorlds
{
    public static void Add(Dictionary<string, DateTime> imported, string worldFolder, DateTime when)
    {
        Remove(imported, worldFolder);
        imported[Path.GetFullPath(worldFolder)] = when;
    }

    public static bool Contains(Dictionary<string, DateTime> imported, string worldFolder) => KeyOf(imported, worldFolder) != null;

    public static bool Remove(Dictionary<string, DateTime> imported, string worldFolder) =>
        KeyOf(imported, worldFolder) is { } key && imported.Remove(key);

    private static string? KeyOf(Dictionary<string, DateTime> imported, string worldFolder)
    {
        var path = Path.GetFullPath(worldFolder);
        return imported.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
