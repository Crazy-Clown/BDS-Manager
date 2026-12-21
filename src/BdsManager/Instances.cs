namespace BdsManager;

/// <summary>
/// One server BDS Manager manages: a folder with bedrock_server.exe in it, under a name. Its settings and the copies of its
/// settings files are in Data\instances\&lt;name&gt;.
/// </summary>
public sealed class Instance
{
    /// <summary>Unique, and fit for a folder name.</summary>
    public string Name { get; set; } = "";

    public string Folder { get; set; } = "";

    /// <summary>The folder for its world backups, inside "world_backups".</summary>
    public string BackupFolder { get; set; } = "";

    public DateTime? Created { get; set; }

    public DateTime? LastOpened { get; set; }

    /// <summary>Finds the folder again after it was moved; see <see cref="FolderTracker"/>.</summary>
    public string? FolderId { get; set; }

    /// <summary>The number of its colour in <see cref="InstanceColours"/>, to recognize it by. Null until it gets one.</summary>
    public int? Colour { get; set; }

    /// <summary>Labels of the user's own, to find and recognize it by.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>The name of its backup strategy; null for the default one. See <see cref="BackupStrategies"/>.</summary>
    public string? Strategy { get; set; }
}

/// <summary>The list of instances: names, folders, and what can be one.</summary>
public static class Instances
{
    /// <summary>The folder for new instances, next to BDS-Manager.exe.</summary>
    public const string FolderName = "Instances";

    public static bool HasServer(string folder) => File.Exists(Path.Combine(folder, ServerInstaller.ServerExe));

    public static Instance? Find(IEnumerable<Instance> all, string? folder) =>
        string.IsNullOrWhiteSpace(folder) ? null : all.FirstOrDefault(i => Same(i.Folder, folder));

    public static bool Same(string a, string b) => Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase);

    public static bool Inside(string folder, string outer) =>
        Full(folder).StartsWith(Path.TrimEndingDirectorySeparator(Full(outer)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static string Full(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>Adds a folder to the list, under its own name or the one given; "(2)" is added to a name in use. Returns the one there is if it's listed already.</summary>
    public static Instance Add(List<Instance> all, string folder, string? name = null, Func<string, bool>? backupsTaken = null)
    {
        if (Find(all, folder) is { } known) return known;
        folder = Full(folder);
        name ??= Path.GetFileName(folder);
        if (WorldNames.Validate(name) != null) name = "Bedrock Server"; // the top of a drive
        name = WorldImport.FreeName(name, n => Named(all, n) != null);
        var backups = WorldImport.FreeName(name, n => all.Any(i => i.BackupFolder.Equals(n, StringComparison.OrdinalIgnoreCase)) || backupsTaken?.Invoke(n) == true);
        var instance = new Instance { Name = name, Folder = folder, BackupFolder = backups, Created = CreatedAt(folder) ?? DateTime.Now };
        all.Add(instance);
        return instance;
    }

    public static Instance? Named(IEnumerable<Instance> all, string name) => all.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static DateTime? CreatedAt(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetCreationTime(folder) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Adds the servers in the Instances folder that aren't listed yet, such as one copied there. True if there were any.</summary>
    /// <param name="hidden">Folders that were taken off the list.</param>
    public static bool Discover(List<Instance> all, string instancesFolder, IReadOnlyCollection<string>? hidden = null)
    {
        var before = all.Count;
        try
        {
            if (Directory.Exists(instancesFolder))
                foreach (var folder in Directory.GetDirectories(instancesFolder))
                    if (HasServer(folder) && hidden?.Any(h => Same(h, folder)) != true) Add(all, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return all.Count > before;
    }

    /// <summary>
    /// A folder directly in <paramref name="instancesFolder"/> that looks like the missing one, moved there: it has the same
    /// name, or was created at the same moment (moving a folder on a drive keeps that). Null if there isn't just one.
    /// A folder that is another instance's doesn't count, unless that one was only found there and never used.
    /// </summary>
    public static string? LooksMoved(Instance missing, IReadOnlyCollection<Instance> all, string instancesFolder)
    {
        try
        {
            if (!Directory.Exists(instancesFolder)) return null;
            var servers = Directory.GetDirectories(instancesFolder).Where(f => HasServer(f) &&
                (Find(all, f) is not { } other || other.LastOpened == null && other.Name.StartsWith(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))).ToList();
            if (servers.Find(f => Path.GetFileName(f).Equals(Path.GetFileName(Full(missing.Folder)), StringComparison.OrdinalIgnoreCase)) is { } sameName) return sameName;
            var sameTime = servers.Where(f => missing.Created is { } created && Math.Abs((CreatedAt(f)!.Value - created).TotalSeconds) < 1).ToList();
            return sameTime is [var only] ? only : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// What to delete to delete the server in a folder: the folder, or what is in it except for anything that is, or holds,
    /// one of <paramref name="keep"/>. Null if the folder is more than a server folder, such as a drive or the desktop.
    /// </summary>
    public static IReadOnlyList<string>? ToDelete(string folder, IEnumerable<string> keep)
    {
        folder = Full(folder);
        if (Path.GetDirectoryName(folder) == null || SystemFolders().Any(s => Same(s, folder) || Inside(s, folder))) return null;
        var kept = keep.Where(k => Exists(k) && (Same(k, folder) || Inside(k, folder))).ToList();
        if (kept.Any(k => Same(k, folder))) return null;
        return kept.Count == 0 ? [folder] : [.. Directory.EnumerateFileSystemEntries(folder).Where(e => !kept.Any(k => Same(k, e) || Inside(k, e)))];
    }

    private static IEnumerable<string> SystemFolders()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.CommonDocuments, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
        }.Select(Environment.GetFolderPath).Append(profile).Append(Path.Combine(profile, "Downloads")).Where(Path.IsPathFullyQualified);
    }

    /// <summary>"Instance 1", or the next number for which there is no instance and nothing in the folder.</summary>
    public static string SuggestName(IReadOnlyCollection<Instance> all, string place)
    {
        for (var n = 1; ; n++)
        {
            var name = T($"Instance {n}");
            if (Named(all, name) == null && !Exists(Path.Combine(place, name))) return name;
        }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>The server folder someone means by a folder: that one, or the only one directly inside it with a server. Null if there is none.</summary>
    public static string? Locate(string folder)
    {
        if (HasServer(folder)) return folder;
        try { return Directory.Exists(folder) && Directory.GetDirectories(folder).Where(HasServer).Take(2).ToList() is [var only] ? only : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Why an instance can't be called this, or null if it can. The name is trimmed already.</summary>
    /// <param name="renaming">The instance that gets the name; it may keep its own, or change only its capitals.</param>
    public static string? NameProblem(IEnumerable<Instance> all, string name, Instance? renaming = null)
    {
        if (name.Length == 0) return T("Enter a name for the instance.");
        if (name.StartsWith('.') || WorldNames.Validate(name) != null) // the same rules as for a world's folder
            return T("The name can't be used, because the folder gets it too. It can't contain \\ / : * ? \" < > | or start or end with a full stop.");
        return Named(all, name) is { } other && other != renaming ? T($"There is already an instance called \"{name}\". Enter another name.") : null;
    }

    /// <summary>"Survival - Copy", with a number if there is such an instance or folder already.</summary>
    public static string SuggestCopyName(IReadOnlyCollection<Instance> all, string name, string place) =>
        WorldImport.FreeName(T($"{name} - Copy"), n => Named(all, n) != null || Exists(Path.Combine(place, n)));

    /// <summary>For a server imported from elsewhere: the name of its folder, made free; a name that can't be a folder's becomes "Instance n".</summary>
    public static string SuggestImportName(IReadOnlyCollection<Instance> all, string name, string place) =>
        name.Length == 0 || name.StartsWith('.') || WorldNames.Validate(name) != null ? SuggestName(all, place)
            : WorldImport.FreeName(name, n => Named(all, n) != null || Exists(Path.Combine(place, n)));

    /// <summary>Why a new instance can't have this name in this place, or null if it can. The name is trimmed already.</summary>
    /// <param name="instancesFolder">New instances are always welcome here, even if BDS-Manager.exe is in a server folder itself.</param>
    public static string? Problem(IReadOnlyCollection<Instance> all, string place, string name, string instancesFolder)
    {
        if (NameProblem(all, name) is { } problem) return problem;
        var folder = Path.Combine(place, name);
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            return T($"\"{name}\" already exists there and isn't empty. Enter another name, so nothing is replaced.");
        foreach (var other in all)
            if (Same(other.Folder, folder) || Inside(other.Folder, folder) || Inside(folder, other.Folder) && !Same(place, instancesFolder))
                return T($"That folder is inside the instance \"{other.Name}\", or holds it. Choose another place.");
        return null;
    }
}
