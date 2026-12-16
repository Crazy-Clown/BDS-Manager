namespace BdsManager;

/// <summary>
/// The server folders that hold the Preview version of the Bedrock Dedicated Server. They get their updates from the
/// Preview downloads: a full release installed over one would stop its worlds from loading.
/// </summary>
public static class PreviewServers
{
    public const string FolderName = "Bedrock Server Preview";

    public static bool Contains(IEnumerable<string> folders, string? folder) => folder != null && folders.Any(f => Same(f, folder));

    /// <summary>The list with this folder added, or taken out.</summary>
    public static List<string> With(IEnumerable<string> folders, string folder, bool preview)
    {
        var list = folders.Where(f => !Same(f, folder)).ToList();
        if (preview) list.Add(Full(folder));
        return list;
    }

    /// <summary>A free folder for a new Preview server, next to the server there is. Null if that is at the top of a drive.</summary>
    public static string? Suggest(string serverFolder) =>
        Path.GetDirectoryName(Full(serverFolder)) is { } parent ? FreeIn(parent) : null;

    /// <summary>Why a new Preview server can't go in a folder with this name there, or null if it can. The name is trimmed already.</summary>
    public static string? Problem(string place, string name, string currentServer)
    {
        if (name.Length == 0) return T("Enter a name for the folder.");
        if (WorldNames.Validate(name) != null) // the same rules as for a world's folder
            return T("Windows doesn't allow this folder name. It can't contain \\ / : * ? \" < > | or end with a full stop.");
        var folder = Path.Combine(place, name);
        if (Overlap(folder, currentServer)) return T("The Preview server needs a folder of its own, outside the folder of your current server.");
        return File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()
            ? T($"\"{name}\" already exists there and isn't empty. Enter another name, so nothing is replaced.") : null;
    }

    /// <summary>Whether one folder is the other, or is inside it.</summary>
    public static bool Overlap(string a, string b) => Within(a, b) || Within(b, a);

    private static bool Within(string inner, string outer) =>
        Same(inner, outer) || Full(inner).StartsWith(Path.TrimEndingDirectorySeparator(Full(outer)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string FreeIn(string parent) =>
        Path.Combine(parent, WorldImport.FreeName(FolderName, n => File.Exists(Path.Combine(parent, n)) ||
            Directory.Exists(Path.Combine(parent, n)) && Directory.EnumerateFileSystemEntries(Path.Combine(parent, n)).Any()));

    private static bool Same(string a, string b) => Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase);

    private static string Full(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
}
