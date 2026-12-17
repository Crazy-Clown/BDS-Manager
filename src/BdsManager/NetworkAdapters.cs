using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BdsManager;

/// <summary>An IPv4 address with its subnet mask.</summary>
public sealed record IpAndMask(string Ip, string Mask);

/// <summary>How an adapter gets its IPv4 address, as set in Windows. An empty <see cref="Dns"/>: the router says which DNS servers to use.</summary>
public sealed record IpSettings(bool Dhcp, IReadOnlyList<IpAndMask> Addresses, string? Gateway, IReadOnlyList<string> Dns)
{
    public bool Same(IpSettings other) =>
        Dhcp == other.Dhcp && Dns.SequenceEqual(other.Dns) && (Dhcp || Addresses.SequenceEqual(other.Addresses) && Gateway == other.Gateway);

    /// <summary>A subnet mask written as 255.255.255.0, /24 or 24. Null if it is none.</summary>
    public static string? ParseMask(string text)
    {
        text = text.Trim().TrimStart('/');
        if (int.TryParse(text, out var length) && length is >= 1 and <= 32) return ToText(uint.MaxValue << (32 - length));
        if (!UdpPortsSetting.IsIPv4(text)) return null;
        var mask = ToNumber(text);
        var rest = ~mask;
        return mask != 0 && (rest & (rest + 1)) == 0 ? ToText(mask) : null; // ones, then only zeros
    }

    public static int PrefixLength(string mask) => System.Numerics.BitOperations.PopCount(ToNumber(mask));

    public static bool SameSubnet(string a, string b, string mask) => (ToNumber(a) & ToNumber(mask)) == (ToNumber(b) & ToNumber(mask));

    /// <summary>
    /// Checks what was typed for an adapter. Either the settings or what is wrong with them.
    /// </summary>
    /// <param name="adapter">The adapter they are for: what can't be typed, such as a second address, stays as it is.</param>
    /// <param name="others">The other adapters: an address can be used once.</param>
    public static (IpSettings? Settings, string? Problem) Read(bool dhcp, string ip, string mask, string gateway, string dns1, string dns2,
        NetworkAdapter adapter, IEnumerable<NetworkAdapter> others)
    {
        (ip, mask, gateway) = (ip.Trim(), mask.Trim(), gateway.Trim());
        var dns = new[] { dns1.Trim(), dns2.Trim() }.Where(d => d.Length > 0).Distinct().ToList();
        if (dns.Find(d => !UdpPortsSetting.IsIPv4(d)) is { } wrong) return (null, T($"{wrong} is not an address for a DNS server. Type it like 192.168.1.1."));
        var before = adapter.Configured;
        if (dns.SequenceEqual(before.Dns.Take(2))) dns = [.. before.Dns]; // a third one stays
        if (dhcp) return (new IpSettings(true, [], null, dns), null);

        if (!UdpPortsSetting.IsIPv4(ip)) return (null, T("Type the IP address like 192.168.1.50."));
        var number = ToNumber(ip);
        if (number >> 24 is 0 or 127 or >= 224 || number >> 16 == 0xA9FE) return (null, T($"{ip} can't be used as the address of a PC."));
        if (ParseMask(mask) is not { } subnet) return (null, T("Type the subnet mask like 255.255.255.0."));
        var rest = ~ToNumber(subnet);
        if (rest > 1 && (number & rest) is var host && (host == 0 || host == rest))
            return (null, T($"{ip} is the first or the last address of its network. Those can't be used for a PC."));
        if (gateway.Length > 0)
        {
            if (!UdpPortsSetting.IsIPv4(gateway)) return (null, T("Type the gateway like 192.168.1.1. It is the address of your router."));
            if (gateway == ip) return (null, T("The gateway is your router, so it can't have the same address as this PC."));
            if (!SameSubnet(ip, gateway, subnet)) return (null, T($"The gateway {gateway} is not in the same network as {ip}, so it couldn't be reached."));
            if (dns.Count == 0) return (null, T("Type at least one DNS server. Your router's address often works."));
        }
        if (others.FirstOrDefault(o => o.Id != adapter.Id && o.Addresses.Any(a => a.Ip == ip)) is { } taken)
            return (null, T($"{ip} is used by another adapter of this PC: {taken.Name}."));
        var more = before.Dhcp ? [] : before.Addresses.Skip(1).Where(a => a.Ip != ip);
        return (new IpSettings(false, [new IpAndMask(ip, subnet), .. more], gateway.Length > 0 ? gateway : null, dns), null);
    }

    private static uint ToNumber(string ip)
    {
        var b = IPAddress.Parse(ip).GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static string ToText(uint number) => $"{number >> 24}.{number >> 16 & 255}.{number >> 8 & 255}.{number & 255}";
}

/// <summary>A network adapter of this PC, and what it is doing.</summary>
/// <param name="Id">The GUID Windows gives it. It stays the same when the adapter is renamed or gets another address.</param>
/// <param name="Configured">What is set in Windows.</param>
/// <param name="Addresses">The IPv4 addresses in use now.</param>
/// <param name="Received">Bytes since Windows started.</param>
public sealed record NetworkAdapter(string Id, string Name, string Description, string Mac, bool Up, long Speed, IpSettings Configured,
    IReadOnlyList<IpAndMask> Addresses, string? Gateway, IReadOnlyList<string> Dns, long Received, long Sent)
{
    /// <summary>Its address, unless it is one Windows made up because no router answered.</summary>
    public string? Ip => Addresses.FirstOrDefault(a => !a.Ip.StartsWith("169.254."))?.Ip ?? Addresses.FirstOrDefault()?.Ip;
}

/// <summary>NoAddress: no router gave it one.</summary>
public enum AdapterProblem { None, Missing, NotConnected, NoAddress }

/// <summary>Whether two adapters reach the internet through the same connection.</summary>
public enum InternetPath { Unknown, Same, Separate }

/// <summary>Reads the network adapters of this PC. Needs no special rights.</summary>
public static class NetworkAdapters
{
    private const string Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";

    /// <summary>The adapters that can have an IPv4 address: those in Windows' list of network connections, without the ones only Windows itself uses.</summary>
    public static IReadOnlyList<NetworkAdapter> Read()
    {
        var adapters = new List<NetworkAdapter>();
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return adapters; }
        foreach (var card in all)
        {
            // Names with a * are Windows' own, such as those for a mobile hotspot: nobody can give an adapter such a name.
            if (card.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel || card.Name.Contains('*')) continue;
            try
            {
                var ip = card.GetIPProperties();
                if (ip.GetIPv4Properties() == null) continue;
                var statistics = card.GetIPStatistics();
                var configured = Configured(card.Id);
                var addresses = ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Duplicate)
                    .Select(a => new IpAndMask(a.Address.ToString(), a.IPv4Mask.ToString())).ToList();
                var up = card.OperationalStatus == OperationalStatus.Up;
                if (!up) addresses = [.. configured.Addresses]; // what it gets once it is connected; Windows may still have an old one
                var gateway = ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any))?.ToString();
                var dns = ip.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()).ToList();
                if (dns.Count == 0) dns = [.. ip.DnsAddresses.Where(d => !d.IsIPv6SiteLocal).Select(d => d.ToString())];
                adapters.Add(new NetworkAdapter(card.Id, card.Name, card.Description, string.Join("-", card.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                    up, up ? card.Speed : 0, configured, addresses, gateway ?? (up ? null : configured.Gateway), dns.Count > 0 || up ? dns : configured.Dns,
                    statistics.BytesReceived, statistics.BytesSent));
            }
            catch (NetworkInformationException) { } // it has no IPv4, such as one that only serves a virtual switch
        }
        return [.. adapters.OrderByDescending(a => a.Up).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>What is set for an adapter in Windows, whether it is connected or not.</summary>
    private static IpSettings Configured(string id)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(Interfaces + id);
            if (key == null) return new IpSettings(true, [], null, []);
            static string[] List(object? value) => value switch
            {
                string[] many => [.. many.Where(v => v.Length > 0 && v != "0.0.0.0")],
                string one => one.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries),
                _ => [],
            };
            var dns = List(key.GetValue("NameServer"));
            if (key.GetValue("EnableDHCP") is not 0) return new IpSettings(true, [], null, dns);
            return new IpSettings(false, [.. List(key.GetValue("IPAddress")).Zip(List(key.GetValue("SubnetMask")), (ip, mask) => new IpAndMask(ip, mask))],
                List(key.GetValue("DefaultGateway")).FirstOrDefault(), dns);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new IpSettings(true, [], null, []); }
    }

    /// <summary>The adapter Windows uses for the internet; without one, the first that is connected.</summary>
    public static NetworkAdapter? Primary(IReadOnlyList<NetworkAdapter> adapters, string? internetAddress) =>
        adapters.FirstOrDefault(a => internetAddress != null && a.Addresses.Any(i => i.Ip == internetAddress))
        ?? adapters.FirstOrDefault(a => a is { Up: true, Gateway: not null }) ?? adapters.FirstOrDefault(a => a.Up) ?? adapters.FirstOrDefault();

    /// <summary>The adapter for an instance: the one chosen for it, else the primary one. Null if the chosen one isn't in this PC any more.</summary>
    public static NetworkAdapter? For(string? chosen, IReadOnlyList<NetworkAdapter> adapters, NetworkAdapter? primary) =>
        chosen == null ? primary : adapters.FirstOrDefault(a => a.Id == chosen);

    /// <summary>Why a server can't use the adapter chosen for it.</summary>
    public static AdapterProblem ProblemOf(string id, IReadOnlyList<NetworkAdapter> adapters) =>
        adapters.FirstOrDefault(a => a.Id == id) is not { } adapter ? AdapterProblem.Missing
        : !adapter.Up ? AdapterProblem.NotConnected
        : adapter.Ip is null || adapter.Ip.StartsWith("169.254.") ? AdapterProblem.NoAddress : AdapterProblem.None;

    /// <summary>
    /// The same router means the same connection. Two can still share one, such as two networks of one router: then the public
    /// address is the same. Addresses in the local network say nothing: many routers are 192.168.1.1.
    /// </summary>
    /// <param name="router">The hardware address of the router of one adapter; null if it isn't known.</param>
    /// <param name="publicIp">The public address seen through that adapter; null if it isn't known.</param>
    public static InternetPath ComparePaths(string? router, string? otherRouter, string? publicIp, string? otherPublicIp) =>
        router != null && router == otherRouter ? InternetPath.Same
        : publicIp == null || otherPublicIp == null ? InternetPath.Unknown
        : publicIp == otherPublicIp ? InternetPath.Same : InternetPath.Separate;

    /// <summary>The address of an adapter on the internet over IPv6. Null if it has none.</summary>
    public static IPAddress? PublicIpv6Of(string id)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == id)?.GetIPProperties().UnicastAddresses.Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6 && (a.GetAddressBytes()[0] & 0xE0) == 0x20);
        }
        catch (NetworkInformationException) { return null; }
    }

    /// <summary>A speed in bits per second, as network speeds are given.</summary>
    public static string Rate(double bitsPerSecond) => bitsPerSecond switch
    {
        >= 1e9 => $"{bitsPerSecond / 1e9:0.#} Gbps",
        >= 1e6 => $"{bitsPerSecond / 1e6:0.#} Mbps",
        >= 1e3 => $"{bitsPerSecond / 1e3:0} kbps",
        _ => $"{bitsPerSecond:0} bps",
    };

    /// <summary>The hardware address of the device with an IPv4 address in the network of this PC, or null if none answers. Can take some seconds.</summary>
    public static string? AskForDevice(string ip, string fromIp)
    {
        var mac = new byte[6];
        var length = mac.Length;
        return SendARP(ToArp(ip), ToArp(fromIp), mac, ref length) == 0 && length > 0 ? string.Join("-", mac.Take(length).Select(b => b.ToString("X2"))) : null;
        static uint ToArp(string address) => BitConverter.ToUInt32(IPAddress.Parse(address).GetAddressBytes());
    }

    [DllImport("iphlpapi.dll")]
    private static extern int SendARP(uint destination, uint source, byte[] mac, ref int length);
}
