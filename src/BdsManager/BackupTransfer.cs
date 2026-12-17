using System.IO.Compression;

namespace BdsManager;

/// <summary>A full backup with every incremental backup built on it, as found in a folder: they are only of use together.</summary>
/// <param name="World">The world's name.</param>
/// <param name="Folder">The folder the backups are in.</param>
/// <param name="Backups">The backups that can be restored, the full one first and then in the order they were made.</param>
/// <param name="Broken">How many can't be restored, because a backup they are built on is missing or they can't be read.</param>
/// <param name="From">When the first one was made (of the broken ones, if there are no others).</param>
public sealed record BackupSet(string World, string Folder, IReadOnlyList<WorldBackupInfo> Backups, int Broken, DateTime From, DateTime To)
{
    public long Size => Backups.Sum(b => b.Size);
    public int Incrementals => Backups.Count(b => b.Type == BackupType.Incremental);
}

/// <param name="World">The name it goes under at its destination.</param>
/// <param name="Present">How many of its backups are there already.</param>
public sealed record BackupTransferPlan(BackupSet Set, string World, int Present)
{
    public bool Complete => Present == Set.Backups.Count;
}

/// <param name="Added">How many backups were copied.</param>
/// <param name="Problems">The backups that weren't copied, each with the reason.</param>
public sealed record BackupTransferResult(int Added, int Present, IReadOnlyList<string> Worlds, IReadOnlyList<(string Backup, string Reason)> Problems, bool Cancelled);

/// <summary>Copies saved backups from or to another place: a USB stick, a network share or another PC's backups folder.</summary>
public static class BackupTransfer
{
    /// <summary>Deep enough for a folder that holds BDS Manager's own: "…\BDS-Manager\Data\world_backups\Instance\World".</summary>
    private const int MaxDepth = 5;

    // ───────────────────────────── Finding ─────────────────────────────

    /// <summary>
    /// The backups in <paramref name="folder"/>, newest set first. It can be one world's folder, a whole "world_backups"
    /// folder, or a folder that has one of those inside it.
    /// </summary>
    public static IReadOnlyList<BackupSet> Find(string folder, CancellationToken cancel = default)
    {
        var sets = new List<BackupSet>();
        Scan(Path.GetFullPath(folder), 0);
        return sets.OrderByDescending(s => s.To).ThenBy(s => s.World, StringComparer.CurrentCultureIgnoreCase).ToList();

        void Scan(string directory, int depth)
        {
            cancel.ThrowIfCancellationRequested();
            string[] inside;
            HashSet<string> own;
            try
            {
                var backups = WorldBackup.ListBackups(directory, "");
                own = backups.Select(b => b.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (backups.Count > 0) sets.AddRange(Group(directory, backups, cancel));
                if (depth == MaxDepth) return;
                inside = Directory.GetDirectories(directory, "*", new EnumerationOptions
                {
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden,
                });
            }
            catch (Exception ex) when (depth > 0 && ex is IOException or UnauthorizedAccessException)
            {
                return; // a folder that can't be read has nothing to offer; only the chosen one must be readable
            }
            foreach (var sub in inside)
                if (!Path.GetFileName(sub).StartsWith('.') && !own.Contains(sub)) Scan(sub, depth + 1);
        }
    }

    /// <summary>Every set in a "world_backups" folder, under the names the worlds' folders have.</summary>
    public static IReadOnlyList<BackupSet> FindOwn(string backupsRoot, CancellationToken cancel = default) =>
        !Directory.Exists(backupsRoot) ? [] :
        Directory.GetDirectories(backupsRoot)
            .Where(d => !Path.GetFileName(d).StartsWith('.'))
            .SelectMany(d => Group(d, WorldBackup.ListBackups(d, Path.GetFileName(d)), cancel, Path.GetFileName(d)))
            .OrderByDescending(s => s.To).ThenBy(s => s.World, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static List<BackupSet> Group(string directory, IReadOnlyList<WorldBackupInfo> newestFirst, CancellationToken cancel, string? world = null)
    {
        var names = newestFirst.Select(b => Path.GetFileName(b.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, (List<WorldBackupInfo> Good, List<WorldBackupInfo> Broken)>(StringComparer.OrdinalIgnoreCase);
        string? savedName = null;
        foreach (var backup in newestFirst.Reverse())
        {
            cancel.ThrowIfCancellationRequested();
            var name = Path.GetFileName(backup.Path);
            var key = name;
            var good = true;
            if (backup.Type is BackupType.Full or BackupType.Incremental)
            {
                var manifest = ReadManifest(backup.Path);
                // Every backup it needs must be one of those listed here, so a manifest can't point anywhere else.
                good = manifest != null && manifest.Archive.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                       manifest.RequiredArchives.All(names.Contains);
                if (manifest != null)
                {
                    if (manifest.Base.Length > 0) key = manifest.Base;
                    if (WorldNames.Validate(manifest.World) == null) savedName = manifest.World;
                }
            }
            if (!groups.TryGetValue(key, out var group)) groups[key] = group = ([], []);
            (good ? group.Good : group.Broken).Add(backup);
        }
        world ??= NameOf(directory, savedName);
        return groups.Values.Select(g =>
        {
            var dated = g.Good.Count > 0 ? g.Good : g.Broken;
            return new BackupSet(world, directory, g.Good.Select(b => b with { World = world }).ToList(), g.Broken.Count, dated.Min(b => b.Created), dated.Max(b => b.Created));
        }).ToList();
    }

    /// <summary>The manifest, or null if the backup can't be read or its manifest isn't a proper one.</summary>
    private static BackupManifest? ReadManifest(string zip) =>
        WorldBackup.TryReadManifest(zip) is { Files: not null, Archive: not null, Base: not null, World: not null } manifest &&
        manifest.Files.All(f => f is { Path: not null, Source: not null, Sha256: not null, Length: >= 0 }) ? manifest : null;

    /// <summary>
    /// In a "world_backups" folder each world's folder has its name (which a rename or an import can have changed since the
    /// backup was made). A copy of the folder can be called anything, so there the name saved in the backups counts.
    /// </summary>
    private static string NameOf(string directory, string? saved)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
        if (name.Length > 0 && Above(directory).Any(IsBackupsFolder)) return name;
        if (saved != null) return name.StartsWith(saved, StringComparison.OrdinalIgnoreCase) && WorldNames.Validate(name) == null ? name : saved;
        return WorldNames.Validate(name) == null ? name : "World";
    }

    /// <summary>The names of the two folders a world's folder is in: the instance and "world_backups", or just the latter in an export.</summary>
    private static IEnumerable<string> Above(string worldFolder)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(worldFolder));
        return [Path.GetFileName(parent) ?? "", Path.GetFileName(Path.GetDirectoryName(parent)) ?? ""];
    }

    internal static bool IsBackupsFolder(string name) =>
        name.Equals(WorldBackup.FolderName, StringComparison.OrdinalIgnoreCase) || name.Equals(WorldBackup.PreviewFolderName, StringComparison.OrdinalIgnoreCase) || name.Equals(WorldBackup.LegacyFolderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the world in a set is one of Minecraft Preview: the set comes from the backups folder of a Preview server, or the
    /// world says that Preview last opened it.
    /// </summary>
    public static bool IsPreview(BackupSet set) =>
        Above(set.Folder).Contains(WorldBackup.PreviewFolderName, StringComparer.OrdinalIgnoreCase) ||
        set.Backups.LastOrDefault() is { } newest && WorldBackup.OpenedWith(newest) is { Preview: true };

    // ───────────────────────────── Planning ─────────────────────────────

    /// <summary>
    /// Where each set goes in this server's backups. A world whose name is in use here goes under a name of its own,
    /// "Survival (imported)", so the backups of two different worlds don't end up in one list; unless the backups here
    /// already include some of the same ones (then it is the same world), or <paramref name="combine"/> says to add them.
    /// </summary>
    public static IReadOnlyList<BackupTransferPlan> PlanImport(IReadOnlyList<BackupSet> sets, string backupsRoot, string? worldsDirectory, bool combine)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // source folder → name here
        foreach (var source in sets.GroupBy(s => s.Folder, StringComparer.OrdinalIgnoreCase))
        {
            var world = source.First().World;
            var files = source.SelectMany(s => s.Backups).ToList();
            for (var n = 0; ; n++)
            {
                var name = n == 0 ? world : n == 1 ? $"{world} (imported)" : $"{world} (imported {n})";
                var folder = Path.Combine(backupsRoot, name);
                var earlier = names.Where(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList();
                var taken = earlier.Count > 0 || HasBackups(folder) || worldsDirectory != null && Directory.Exists(Path.Combine(worldsDirectory, name));
                if (!combine && taken && !files.Any(f => IsPresent(f, folder) || earlier.Any(e => IsPresent(f, e)))) continue;
                names[source.Key] = name;
                break;
            }
        }
        return sets.Select(s => Plan(s, names[s.Folder], backupsRoot)).ToList();
    }

    /// <summary>Exported backups keep their world's name: exporting again to the same place adds the ones it doesn't have.</summary>
    public static IReadOnlyList<BackupTransferPlan> PlanExport(IReadOnlyList<BackupSet> sets, string backupsRoot) =>
        sets.Select(s => Plan(s, s.World, backupsRoot)).ToList();

    private static BackupTransferPlan Plan(BackupSet set, string world, string root) =>
        new(set, world, set.Backups.Count(b => IsPresent(b, Path.Combine(root, world))));

    private static bool HasBackups(string folder) => WorldBackup.ListBackups(folder, "").Count > 0;

    /// <summary>The same backup: its name is the second it was made in, so the same name and size is the same backup.</summary>
    private static bool IsPresent(WorldBackupInfo backup, string folder)
    {
        var target = Path.Combine(folder, Path.GetFileName(backup.Path));
        return backup.IsZip ? new FileInfo(target) is { Exists: true } file && file.Length == backup.Size
            : Directory.Exists(target) && new DirectoryInfo(target).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) == backup.Size;
    }

    /// <summary>The "world_backups" folder (or the one for Preview) in a chosen folder, which may be that folder itself.</summary>
    public static string RootIn(string chosen, string folderName = WorldBackup.FolderName)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen));
        if (name.Equals(folderName, StringComparison.OrdinalIgnoreCase)) return chosen;
        // The folder of the other kind was chosen: this one goes next to it.
        if (IsBackupsFolder(name) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(chosen)) is { } parent) return Path.Combine(parent, folderName);
        return Path.Combine(chosen, folderName);
    }

    // ───────────────────────────── Copying ─────────────────────────────

    /// <summary>
    /// Copies the sets to <paramref name="backupsRoot"/>. Each backup is copied under a temporary name, checked, and then
    /// given its own, the full one first, so a set is never there without what it is built on. One that can't be read is
    /// left out with those built on it. Cancelling removes what the set in hand had added and keeps the finished ones.
    /// </summary>
    /// <param name="keep">Marks them as imported, so the clean-up of old backups leaves them alone.</param>
    public static BackupTransferResult Copy(IReadOnlyList<BackupTransferPlan> plans, string backupsRoot, bool keep,
        IProgress<BackupProgress>? progress = null, CancellationToken cancel = default)
    {
        var pending = plans.SelectMany(p => p.Set.Backups.Where(b => !IsPresent(b, Path.Combine(backupsRoot, p.World)))).ToList();
        var total = pending.Sum(b => b.Size);
        Directory.CreateDirectory(backupsRoot);
        CheckSpace(backupsRoot, total);

        long done = 0;
        int added = 0, present = 0;
        var worlds = new List<string>();
        var problems = new List<(string, string)>();
        foreach (var plan in plans)
        {
            var folder = Path.Combine(backupsRoot, plan.World);
            var isNew = !Directory.Exists(folder);
            var copied = new List<string>();
            var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var backup in plan.Set.Backups)
                {
                    cancel.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(backup.Path);
                    var label = $"{plan.Set.World}  {backup.Created:g}";
                    if (IsPresent(backup, folder)) { present++; continue; }
                    var target = Path.Combine(folder, name);
                    var before = done;
                    try
                    {
                        if (File.Exists(target) || Directory.Exists(target))
                            throw new IOException(T("A different backup made at the same moment is already there."));
                        if (failed.Count > 0 && ReadManifest(backup.Path) is { } needs && needs.RequiredArchives.Any(failed.Contains))
                            throw new InvalidDataException(T("It is built on a backup that couldn't be copied."));
                        Directory.CreateDirectory(folder);
                        if (keep) WorldBackup.MarkImported(folder, name);
                        CopyOne(backup, target, label, n => progress?.Report(new BackupProgress(T("Copying backups"), done += n, total, label)),
                            () => progress?.Report(new BackupProgress(T("Checking the copy"), done, total, label)), cancel);
                        copied.Add(target);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        failed.Add(name);
                        problems.Add((label, ex.Message));
                    }
                    done = before + backup.Size; // also when it was left out part-way
                }
            }
            catch (OperationCanceledException)
            {
                foreach (var target in Enumerable.Reverse(copied)) Remove(target);
                RemoveIfEmpty(folder, isNew);
                return new BackupTransferResult(added, present, worlds, problems, Cancelled: true);
            }
            added += copied.Count;
            if (copied.Count > 0 && !worlds.Contains(plan.World, StringComparer.OrdinalIgnoreCase)) worlds.Add(plan.World);
            RemoveIfEmpty(folder, isNew);
        }
        return new BackupTransferResult(added, present, worlds, problems, Cancelled: false);
    }

    private static void CopyOne(WorldBackupInfo backup, string target, string label, Action<long> advanced, Action checking, CancellationToken cancel)
    {
        var partial = target + WorldBackup.PartialExtension;
        Remove(partial);
        try
        {
            if (!backup.IsZip)
            {
                foreach (var file in Directory.EnumerateFiles(backup.Path, "*", SearchOption.AllDirectories))
                {
                    var copy = Path.Combine(partial, Path.GetRelativePath(backup.Path, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    CopyFile(file, copy, advanced, cancel);
                }
                Directory.Move(partial, target);
                return;
            }
            CopyFile(backup.Path, partial, advanced, cancel);
            checking();
            Check(partial, backup, cancel);
            File.Move(partial, target);
            try { if (backup.Type == BackupType.Full) File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly); } // locked, as it was
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // not every drive can
        }
        catch
        {
            Remove(partial);
            throw;
        }
    }

    private static void CopyFile(string source, string target, Action<long> advanced, CancellationToken cancel)
    {
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
        using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
            AddonPacks.CopyStream(input, output, advanced, cancel);
        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
    }

    /// <summary>Reads the copy back: each of its own files must have the hash that the manifest gives for it.</summary>
    private static void Check(string copy, WorldBackupInfo backup, CancellationToken cancel)
    {
        try
        {
            using var zip = ZipFile.OpenRead(copy);
            if (backup.Type == BackupType.Legacy) // from before there were manifests: at least every file must unpack
            {
                if (zip.Entries.Count == 0) throw new InvalidDataException();
                foreach (var entry in zip.Entries)
                {
                    using var input = entry.Open();
                    AddonPacks.CopyStream(input, Stream.Null, null, cancel);
                }
                return;
            }
            var manifest = WorldBackup.TryReadManifest(zip) ?? throw new InvalidDataException();
            foreach (var file in manifest.Files.Where(f => f.Source.Equals(manifest.Archive, StringComparison.OrdinalIgnoreCase)))
            {
                cancel.ThrowIfCancellationRequested();
                using var input = (zip.GetEntry(file.Path) ?? throw new InvalidDataException()).Open();
                if (!WorldBackup.HashBytes(input, file.Length, cancel).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException(T("It is damaged: its contents don't match what was saved."));
        }
    }

    internal static void CheckSpace(string folder, long needed)
    {
        DriveInfo drive;
        try { drive = new DriveInfo(Path.GetFullPath(folder)); }
        catch (ArgumentException) { return; } // a network share: Windows reports it when it's full
        if (!drive.IsReady || drive.AvailableFreeSpace >= needed) return;
        var (name, size, free) = (drive.Name.TrimEnd('\\'), BackupProgressForm.FormatBytes(needed), BackupProgressForm.FormatBytes(drive.AvailableFreeSpace));
        throw new IOException(T($"There isn't enough free space on {name}: {size} needed, {free} free."));
    }

    private static void Remove(string path)
    {
        try
        {
            if (File.Exists(path)) WorldBackup.DeleteArchive(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Nothing was copied into a folder made for it: it goes again.</summary>
    private static void RemoveIfEmpty(string folder, bool isNew)
    {
        if (!isNew || !Directory.Exists(folder)) return;
        if (Directory.EnumerateFileSystemEntries(folder).All(e => Path.GetFileName(e) == WorldBackup.ImportedList)) Remove(folder);
    }
}
