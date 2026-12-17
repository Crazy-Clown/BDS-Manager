using System.Text.Json;

namespace BdsManager;

/// <summary>
/// The network settings of an instance that BDS Manager keeps itself, for the backups. The ports and the public address
/// the server uses are in server.properties, which backups have too.
/// </summary>
public sealed record InstanceNetwork(string? Adapter, string? AdapterName, bool PublicIpV6, bool AutoUpdatePublicIp, string? UdpPorts, string? LocalUdpPorts)
{
    /// <summary>Its name in a backup, beside the server's settings files. It is never written to the server folder.</summary>
    public const string FileName = "instance-network.json";

    public static InstanceNetwork Of(AppSettings settings) =>
        new(settings.NetworkAdapter, settings.NetworkAdapterName, settings.PublicIpV6, settings.AutoUpdatePublicIp, settings.UdpPorts, settings.LocalUdpPorts);

    /// <summary>The ports and the public address in a server.properties.</summary>
    public static Dictionary<string, string> PortsIn(string properties)
    {
        var saved = ServerProperties.Parse(properties);
        string[] keys = [ServerProperties.ServerPort, "server-portv6", ServerProperties.ServerPublicIp, ServerProperties.ServerUdpPorts];
        return keys.Where(k => !string.IsNullOrWhiteSpace(saved.GetValueOrDefault(k))).ToDictionary(k => k, k => saved[k].Trim());
    }

    public string ToText() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Null if it can't be read.</summary>
    public static InstanceNetwork? Parse(string? text)
    {
        try { return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<InstanceNetwork>(text); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Puts them back. The adapter is found by its name if Windows gave it a new identity; one that isn't in this PC is
    /// left out, and the choice there is now stays.
    /// </summary>
    /// <returns>False if the adapter was left out.</returns>
    public bool ApplyTo(AppSettings settings, IReadOnlyList<NetworkAdapter> adapters)
    {
        (settings.PublicIpV6, settings.AutoUpdatePublicIp, settings.UdpPorts, settings.LocalUdpPorts) = (PublicIpV6, AutoUpdatePublicIp, UdpPorts, LocalUdpPorts);
        var found = Adapter == null ? null : adapters.FirstOrDefault(a => a.Id == Adapter) ?? adapters.FirstOrDefault(a => a.Name.Equals(AdapterName, StringComparison.OrdinalIgnoreCase));
        if (Adapter != null && found == null) return false;
        if (settings.NetworkAdapter != found?.Id) settings.NetworkAdapterIp = found?.Ip;
        (settings.NetworkAdapter, settings.NetworkAdapterName) = (found?.Id, found?.Name);
        return true;
    }
}
