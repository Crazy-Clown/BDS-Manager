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

    /// <summary>The folder a new server goes into if the user chooses this one: itself if it is empty, otherwise a new one inside it.</summary>
    public static string PlaceIn(string chosen) =>
        Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any() ? FreeIn(chosen) : chosen;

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
