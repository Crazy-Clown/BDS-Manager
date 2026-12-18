using System.Text;

namespace BdsManager;

/// <summary>Archived log files of a deleted instance: those of one of its worlds, or with null those without a world.</summary>
internal sealed record LogArchive(string Instance, string? World, string Folder);

/// <summary>
/// Takes the lines of one instance out of the daily log files, which all instances share: "[Survival] [16:44:26] …".
/// They are deleted, or archived in logs\content\archive\&lt;instance&gt;\&lt;world&gt;\&lt;date&gt;.log. Lines from while no world was
/// loaded, or from before its name was known, go into the folder of the instance itself.
/// </summary>
internal static class InstanceLogs
{
    public const string ArchiveFolder = "archive";

    /// <summary>The folder in the logs folder with the logs of the instances and their worlds (the daily files and the archive).</summary>
    public const string ContentFolder = "content";

    /// <summary>
    /// Moves the daily files and the archive that versions before 4.2.1 kept in the logs folder itself into its
    /// <see cref="ContentFolder"/>. A day that is in both is joined, the older lines first. The number of files moved.
    /// </summary>
    public static int MoveIntoContent(string logs)
    {
        if (!Directory.Exists(logs)) return 0;
        var content = Path.Combine(logs, ContentFolder);
        var moved = 0;
        void Move(string file, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (File.Exists(to))
            {
                File.WriteAllText(to, File.ReadAllText(file) + File.ReadAllText(to));
                File.Delete(file);
            }
            else File.Move(file, to);
            moved++;
        }
        foreach (var file in Directory.GetFiles(logs, "*.log"))
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _))
                Move(file, Path.Combine(content, Path.GetFileName(file)));
        var archive = Path.Combine(logs, ArchiveFolder);
        if (Directory.Exists(archive))
        {
            foreach (var file in Directory.GetFiles(archive, "*", SearchOption.AllDirectories))
                Move(file, Path.Combine(content, ArchiveFolder, Path.GetRelativePath(archive, file)));
            Directory.Delete(archive, recursive: true);
        }
        return moved;
    }

    /// <summary>The folder the lines of an instance are archived in. A new one if there is one with that name from an earlier instance.</summary>
    public static string ArchiveFor(string logs, string instance)
    {
        var archive = Path.Combine(logs, ArchiveFolder);
        return Path.Combine(archive, WorldImport.FreeName(FolderName(instance), n => Directory.Exists(Path.Combine(archive, n))));
    }

    /// <summary>The archives that have log files, sorted by instance and world.</summary>
    public static IReadOnlyList<LogArchive> Archives(string logs)
    {
        var archive = Path.Combine(logs, ArchiveFolder);
        if (!Directory.Exists(archive)) return [];
        var found = new List<LogArchive>();
        foreach (var instance in Directory.GetDirectories(archive).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            found.Add(new LogArchive(Path.GetFileName(instance), null, instance));
            found.AddRange(Directory.GetDirectories(instance).Order(StringComparer.CurrentCultureIgnoreCase).Select(world => new LogArchive(Path.GetFileName(instance), Path.GetFileName(world), world)));
        }
        return [.. found.Where(f => Directory.EnumerateFiles(f.Folder, "*.log").Any())];
    }

    /// <param name="only">It is the only instance: lines that don't say whose they are count as its own.</param>
    /// <param name="archive">The folder to move the lines to; null to delete them.</param>
    /// <returns>How many lines were taken out.</returns>
    public static int Take(ActivityLog log, string instance, bool only, string? archive)
    {
        var count = 0;
        string? world = null; // that its server has loaded
        foreach (var (_, path, _) in LogFiles.List(log.Directory).Reverse())
        {
            // Nothing may be written meanwhile to today's file. The others are finished.
            if (path.Equals(log.TodayPath, StringComparison.OrdinalIgnoreCase)) log.WhileClosed(() => count += TakeFrom(path, instance, only, archive, ref world));
            else count += TakeFrom(path, instance, only, archive, ref world);
        }
        return count;
    }

    private static int TakeFrom(string path, string instance, bool only, string? archive, ref string? world)
    {
        var (own, rest) = Split(LogFiles.Read(path), instance, only);
        if (own.Count == 0) return 0;
        if (archive != null)
            foreach (var (place, lines) in ByWorld(own, ref world))
            {
                var folder = place == null ? archive : Path.Combine(archive, FolderName(place));
                Directory.CreateDirectory(folder);
                File.AppendAllLines(Path.Combine(folder, Path.GetFileName(path)), lines);
            }
        if (rest.Count == 0)
        {
            File.Delete(path);
            return own.Count;
        }
        var part = path + ".part";
        File.WriteAllLines(part, rest, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(part, path, overwrite: true);
        return own.Count;
    }

    /// <summary>The lines of the instance, without its name in front, and all others.</summary>
    internal static (List<string> Own, List<string> Others) Split(IEnumerable<string> lines, string instance, bool only)
    {
        var mark = $"[{instance}] ";
        List<string> own = [], rest = [];
        var last = false;
        foreach (var line in lines)
        {
            var marked = line.StartsWith(mark, StringComparison.Ordinal);
            // A message of more than one line has the name only in front of the first.
            last = marked || (only ? !LogFiles.NamesInstance(line) : last && !line.StartsWith('['));
            if (last) own.Add(marked ? line[mark.Length..] : line);
            else rest.Add(line);
        }
        return (own, rest);
    }

    /// <summary>Sorts the lines of a day by the world that was loaded; null for those without one.</summary>
    internal static IReadOnlyList<(string? World, List<string> Lines)> ByWorld(IEnumerable<string> lines, ref string? world)
    {
        var sorted = new List<(string? World, List<string> Lines)>();
        List<string>? starting = null; // since the server started, until it says which world it loads
        void Add(string? place, IEnumerable<string> more)
        {
            var i = sorted.FindIndex(s => s.World == place);
            if (i < 0) sorted.Add((place, [.. more]));
            else sorted[i].Lines.AddRange(more);
        }
        foreach (var line in lines)
        {
            var text = LogFiles.ManagerText(line);
            if (text?.StartsWith("Server started (", StringComparison.Ordinal) == true)
            {
                if (starting != null) Add(null, starting);
                (starting, world) = ([], null);
            }
            if (text == null && LogFiles.WorldIn(line) is { } name)
            {
                world = name;
                if (starting != null) Add(world, starting);
                starting = null;
            }
            if (starting != null) starting.Add(line);
            else Add(world, [line]);
            if (text?.StartsWith("Server stopped (", StringComparison.Ordinal) == true) world = null;
        }
        if (starting != null) Add(null, starting);
        return sorted;
    }

    private static string FolderName(string name)
    {
        var clean = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return clean.Length == 0 ? "_" : clean;
    }
}
