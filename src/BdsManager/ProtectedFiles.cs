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

    public static bool IsProtected(string fileName) =>
        All.Contains(fileName, StringComparer.OrdinalIgnoreCase);
}
