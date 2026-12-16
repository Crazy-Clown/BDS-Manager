using System.IO.Compression;
using System.Text;

namespace BdsManager;

/// <summary>
/// Exports a world as a .mcworld file (a ZIP file with the world's files at the top), which Minecraft imports when it's
/// opened on another PC.
/// </summary>
public static class WorldExport
{
    public const string Extension = ".mcworld";

    /// <summary>
    /// Writes the world to <paramref name="target"/>, replacing a file there once the new one is complete. Packs the world
    /// uses that are only in the server's pack folders go in too, so the world has everything it needs. The server must not have
    /// the world open: its database changes while it does.
    /// </summary>
    public static void Write(string worldsDirectory, string world, string? serverFolder, string target,
        IProgress<BackupProgress>? progress = null, CancellationToken cancel = default)
    {
        var worldFolder = Path.Combine(Path.GetFullPath(worldsDirectory), world);
        var files = FilesOf(worldFolder, "").ToList();

        // The name and the pack lists are written below; unfinished work of BDS Manager and the database's lock stay here.
        files.RemoveAll(f => f.Name.Equals(WorldImport.LevelNameFile, StringComparison.OrdinalIgnoreCase) ||
                             f.Name.Equals("db/LOCK", StringComparison.OrdinalIgnoreCase) ||
                             f.Name.Split('/').SkipLast(1).Any(folder => folder.StartsWith('.')));
        files.RemoveAll(f => Lists.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        if (serverFolder != null) files.AddRange(PacksElsewhere(worldFolder, [serverFolder], files.Select(f => f.Name)));

        var total = files.Sum(f => new FileInfo(f.Source).Length);
        var step = T($"Exporting \"{world}\"");
        long done = 0;
        var partial = target + ".partial";
        try
        {
            using (var zip = new ZipArchive(new FileStream(partial, FileMode.Create, FileAccess.ReadWrite), ZipArchiveMode.Create))
            {
                foreach (var (source, name) in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    entry.LastWriteTime = WorldBackup.ZipTime(File.GetLastWriteTimeUtc(source));
                    using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read); // fails if something still writes to it
                    using var output = entry.Open();
                    AddonPacks.CopyStream(input, output, bytes => progress?.Report(new BackupProgress(step, done += bytes, total, name)), cancel);
                }
                AddText(zip, WorldImport.LevelNameFile, world);
                // Packs that are disabled are commented out in the server's lists; the game gets a list without them.
                foreach (var kind in new[] { PackKind.Behavior, PackKind.Resource })
                    AddText(zip, AddonPacks.ListFileName(kind), AddonPacks.FormatList([.. AddonPacks.ReadList(worldFolder, kind).Where(p => p.Enabled)]));
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(partial); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static readonly string[] Lists = [AddonPacks.ListFileName(PackKind.Resource), AddonPacks.ListFileName(PackKind.Behavior)];

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        output.Write(Encoding.UTF8.GetBytes(text));
    }

    private static IEnumerable<(string Source, string Name)> FilesOf(string folder, string prefix) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => (f, prefix + Path.GetRelativePath(folder, f).Replace('\\', '/')));

    /// <summary>
    /// The files of the packs the world uses but doesn't hold itself, with their names inside the world. They are looked for
    /// in the resource_packs and behavior_packs folders of <paramref name="folders"/>, in that order.
    /// </summary>
    internal static List<(string Source, string Name)> PacksElsewhere(string worldFolder, IReadOnlyList<string> folders, IEnumerable<string> present)
    {
        var used = present.Select(n => string.Join('/', n.Split('/').Take(2))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string, string)>();
        var own = Path.GetFullPath(worldFolder) + Path.DirectorySeparatorChar;
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in new[] { PackKind.Resource, PackKind.Behavior })
        {
            foreach (var pack in folders.SelectMany(f => AddonPacks.ListPacks(worldFolder, f, kind)))
            {
                if (!pack.Enabled || pack.Folder is not { } folder || Path.GetFullPath(folder).StartsWith(own, StringComparison.OrdinalIgnoreCase) || !added.Add(pack.PackId)) continue;
                var name = WorldImport.FreeName(Path.GetFileName(folder), n => used.Contains($"{AddonPacks.FolderName(kind)}/{n}"));
                used.Add($"{AddonPacks.FolderName(kind)}/{name}");
                files.AddRange(FilesOf(folder, $"{AddonPacks.FolderName(kind)}/{name}/"));
            }
        }
        return files;
    }
}
