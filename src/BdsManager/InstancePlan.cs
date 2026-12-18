namespace BdsManager;

/// <summary>A player to let in from the start.</summary>
/// <param name="Permission">A level of <see cref="PlayerLists.PermissionLevels"/>; null for the default permission.</param>
/// <param name="Allowlisted">False for a player from an imported file who only has a permission.</param>
/// <param name="Xuid">Known for a player from an imported file.</param>
public sealed record PlannedPlayer(string Name, string? Permission, bool Allowlisted = true, string? Xuid = null);

/// <summary>Everything that was chosen for a new instance before it is created.</summary>
/// <param name="Settings">For server.properties: the settings of the world and the server, without its name, its seed and the ports.</param>
/// <param name="Ports">The TCP and UDP ports.</param>
/// <param name="Firewall">Add the rules for its ports to the Windows Firewall.</param>
/// <param name="Strategy">The backup strategy; null for the default one.</param>
/// <param name="OwnStrategy">A new backup strategy made for this instance, instead.</param>
/// <param name="Colour">Its number in <see cref="InstanceColours.All"/>; null for the next one that isn't used.</param>
/// <param name="OwnDefault">The new backup strategy becomes the default one.</param>
internal sealed record InstancePlan(string Name, string Folder, bool Preview, string World, string Seed, IReadOnlyDictionary<string, string> Settings,
    IReadOnlyList<PlannedPlayer> Players, NetworkAdapter? Adapter, InstancePorts Ports, bool Firewall, string? Strategy, BackupStrategy? OwnStrategy, int? Colour = null, bool OwnDefault = false)
{
    /// <summary>What goes into server.properties, except for the ports.</summary>
    public Dictionary<string, string> Properties() =>
        new(Settings) { [ServerProperties.LevelName] = World, [ServerProperties.LevelSeed] = Seed };

    /// <summary>
    /// The players for the allowlist. With it off they are on it all the same, so switching it on later doesn't lock them out.
    /// </summary>
    public List<AllowlistEntry> Allowlist() => [.. Players.Where(p => p.Allowlisted).Select(p => new AllowlistEntry(p.Name, p.Xuid, false))];

    /// <summary>Permissions other than the default one. They are set as soon as the player joins, since only then their XUID is known.</summary>
    public Dictionary<string, string?> Permissions()
    {
        var normal = Settings.GetValueOrDefault(NewWorldDialog.DefaultPermission, PlayerLists.Member);
        return Players.Where(p => p.Permission != null && p.Permission != normal).ToDictionary(p => p.Name, p => (string?)p.Permission, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The chosen ports, with what else the new server has in its server.properties.</summary>
    /// <param name="free">Free ports for this server, which also say whether it can show itself on the local network.</param>
    public InstancePorts PortsFrom(InstancePorts free) =>
        free with { Tcp = Ports.Tcp, V6 = free.V6 == null ? null : Math.Min(65535, Ports.Tcp + 1), Udp = Ports.Udp, Local = Ports.Local };
}
