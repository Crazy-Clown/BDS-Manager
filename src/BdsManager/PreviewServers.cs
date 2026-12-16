namespace BdsManager;

/// <summary>
/// The server folders that hold the Preview version of the Bedrock Dedicated Server. They get their updates from the
/// Preview downloads: a full release installed over one would stop its worlds from loading.
/// </summary>
public static class PreviewServers
{
    public static bool Contains(IEnumerable<string> folders, string? folder) => folder != null && folders.Any(f => Same(f, folder));

    /// <summary>The list with this folder added, or taken out.</summary>
    public static List<string> With(IEnumerable<string> folders, string folder, bool preview)
    {
        var list = folders.Where(f => !Same(f, folder)).ToList();
        if (preview) list.Add(Full(folder));
        return list;
    }

    private static bool Same(string a, string b) => Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase);

    private static string Full(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
}
