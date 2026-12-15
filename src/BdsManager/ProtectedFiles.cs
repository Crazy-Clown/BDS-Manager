namespace BdsManager;

/// <summary>Configuration files that are kept during an update unless the user ticks them to be overwritten.</summary>
public static class ProtectedFiles
{
    public static readonly IReadOnlyList<string> All =
    [
        "server.properties",
        "permissions.json",
        "allowlist.json",
        "packetlimitconfig.json",
        "profanity_filter.wlist",
    ];

    /// <summary>
    /// Lists Mojang maintains and most people never edit: updated with the server as long as they still are exactly
    /// what an earlier version shipped.
    /// </summary>
    public static bool UpdatesWhenUnchanged(string fileName) =>
        fileName.Equals("packetlimitconfig.json", StringComparison.OrdinalIgnoreCase) ||
        fileName.Equals("profanity_filter.wlist", StringComparison.OrdinalIgnoreCase);

    public static bool IsProtected(string fileName) =>
        All.Contains(fileName, StringComparer.OrdinalIgnoreCase);
}
