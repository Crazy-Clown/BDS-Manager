namespace BdsManager;

/// <summary>Configuration files that are kept during an update. Only SettingsReset replaces them, when the user asks for it.</summary>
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

    /// <summary>What the file holds, as shown to the user.</summary>
    public static string NameOf(string fileName) => fileName.ToLowerInvariant() switch
    {
        "server.properties" => T("Server settings"),
        "permissions.json" => T("Player permissions"),
        "allowlist.json" => T("Allowlist"),
        "packetlimitconfig.json" => T("Network packet limits"),
        "profanity_filter.wlist" => T("Blocked words"),
        _ => fileName,
    };

    public static bool IsProtected(string fileName) =>
        All.Contains(fileName, StringComparer.OrdinalIgnoreCase);
}
