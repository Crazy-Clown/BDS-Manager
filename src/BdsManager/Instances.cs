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
    public static bool Discover(List<Instance> all, string instancesFolder)
    {
        var before = all.Count;
        try
        {
            if (Directory.Exists(instancesFolder))
                foreach (var folder in Directory.GetDirectories(instancesFolder))
                    if (HasServer(folder)) Add(all, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return all.Count > before;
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

    /// <summary>Why a new instance can't have this name in this place, or null if it can. The name is trimmed already.</summary>
    /// <param name="instancesFolder">New instances are always welcome here, even if BDS-Manager.exe is in a server folder itself.</param>
    public static string? Problem(IReadOnlyCollection<Instance> all, string place, string name, string instancesFolder)
    {
        if (name.Length == 0) return T("Enter a name for the instance.");
        if (name.StartsWith('.') || WorldNames.Validate(name) != null) // the same rules as for a world's folder
            return T("The name can't be used, because the folder gets it too. It can't contain \\ / : * ? \" < > | or start or end with a full stop.");
        if (Named(all, name) != null) return T($"There is already an instance called \"{name}\". Enter another name.");
        var folder = Path.Combine(place, name);
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            return T($"\"{name}\" already exists there and isn't empty. Enter another name, so nothing is replaced.");
        foreach (var other in all)
            if (Same(other.Folder, folder) || Inside(other.Folder, folder) || Inside(folder, other.Folder) && !Same(place, instancesFolder))
                return T($"That folder is inside the instance \"{other.Name}\", or holds it. Choose another place.");
        return null;
    }
}
