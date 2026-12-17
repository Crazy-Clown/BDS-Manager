using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BdsManager;

/// <summary>A single UDP port or a range, written the way server.properties expects: "19135" or "19135-19140".</summary>
public readonly record struct UdpPortRange(int Start, int End)
{
    public override string ToString() => Start == End ? $"{Start}" : $"{Start}-{End}";

    public static bool TryParse(string? text, out UdpPortRange range, out string? error)
    {
        range = default;
        var parts = (text ?? "").Replace(" ", "").Split('-');
        if (parts.Length is < 1 or > 2 || parts.Any(p => p.Length == 0))
        {
            error = T("Enter a UDP port range such as 19135-19140, or a single port.");
            return false;
        }
        if (!int.TryParse(parts[0], out var start) || !int.TryParse(parts[^1], out var end) ||
            start is < 1 or > 65535 || end is < 1 or > 65535)
        {
            error = T("UDP ports must be numbers from 1 to 65535.");
            return false;
        }
        if (end < start)
        {
            error = T("The first port of the range must not be higher than the last.");
            return false;
        }
        range = new UdpPortRange(start, end);
        error = null;
        return true;
    }
}

/// <summary>
/// The public address and UDP ports in server.properties: the IP in server-public-ip, and only ports in
/// server-udp-ports ("19135-19155", or "public:local" when the router maps to different ports). Servers before
/// 1.26.70 took the IP in front of the ports ("203.0.113.10:19135-19155:19135-19155"); that is still read, and
/// moved to server-public-ip when the ports or the IP are next written. The server refuses to start if both are
/// set to different addresses.
/// </summary>
public static class UdpPortsSetting
{
    public static string Format(UdpPortRange publicPorts, UdpPortRange localPorts) =>
        publicPorts.Equals(localPorts) ? publicPorts.ToString() : $"{publicPorts}:{localPorts}";

    /// <summary>The public IP in server.properties: server-public-ip, else one in front of server-udp-ports. Null if neither.</summary>
    public static string? PublicIp(IReadOnlyDictionary<string, string> properties)
    {
        if (properties.TryGetValue(ServerProperties.ServerPublicIp, out var ip) && !string.IsNullOrWhiteSpace(ip)) return ip.Trim();
        return Parse(UdpPorts(properties)).Ip;
    }

    /// <summary>What to write for new ports. An IP in front of the old ports is kept, by moving it to server-public-ip.</summary>
    public static Dictionary<string, string> PortChanges(IReadOnlyDictionary<string, string> properties,
        UdpPortRange publicPorts, UdpPortRange localPorts)
    {
        var changes = new Dictionary<string, string>();
        if (Parse(UdpPorts(properties)).Ip != null && PublicIp(properties) is { } ip) changes[ServerProperties.ServerPublicIp] = ip;
        changes[ServerProperties.ServerUdpPorts] = Format(publicPorts, localPorts);
        return changes;
    }

    /// <summary>
    /// What to write for a new public IP: server-public-ip, and server-udp-ports without its IP if it has one in front
    /// (the ports themselves are kept exactly as written). Empty when the file already says this.
    /// </summary>
    public static Dictionary<string, string> IpChanges(IReadOnlyDictionary<string, string> properties, IPAddress publicIp)
    {
        var changes = new Dictionary<string, string>();
        properties.TryGetValue(ServerProperties.ServerPublicIp, out var current);
        if (!SameIp(current, publicIp.ToString())) changes[ServerProperties.ServerPublicIp] = publicIp.ToString();
        var (oldIp, ports) = SplitIp(UdpPorts(properties)?.Trim() ?? "");
        if (oldIp != null) changes[ServerProperties.ServerUdpPorts] = ports;
        return changes;
    }

    /// <summary>True if server.properties already has these ports, in the current or the older format.</summary>
    public static bool HasPorts(IReadOnlyDictionary<string, string> properties, UdpPortRange publicPorts, UdpPortRange localPorts)
    {
        var (_, udp, local) = Parse(UdpPorts(properties));
        return udp == publicPorts.ToString() && (local ?? udp) == localPorts.ToString();
    }

    private static string? UdpPorts(IReadOnlyDictionary<string, string> properties) =>
        properties.TryGetValue(ServerProperties.ServerUdpPorts, out var value) ? value : null;

    /// <summary>Splits an existing value back into IP, public ports and local ports; any part may be missing.</summary>
    public static (string? Ip, string? PublicPorts, string? LocalPorts) Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, null, null);
        var (ip, rest) = SplitIp(value.Trim());
        var parts = rest.Length == 0 ? [] : rest.Split(':').Select(p => p.Trim()).ToList();
        return parts.Count switch
        {
            0 => (ip, null, null),
            1 => (ip, Blank(parts[0]), null),
            2 => (ip, Blank(parts[0]), Blank(parts[1])),
            _ => (ip, Blank(string.Join(":", parts)), null), // not a shape we write: show it as it is
        };

        static string? Blank(string s) => s.Length > 0 ? s : null;
    }

    /// <summary>Takes the IP off the front of an older value: "203.0.113.10:…" or "[2001:db8::1]:…".</summary>
    private static (string? Ip, string Ports) SplitIp(string value)
    {
        var end = value.StartsWith('[') ? value.IndexOf(']') + 1 : value.IndexOf(':');
        var first = (end <= 0 ? value : value[..end]).Trim();
        if (ParseIp(first) is not { } ip) return (null, value);
        return (ip.ToString(), end <= 0 ? "" : value[end..].Trim().TrimStart(':').Trim());
    }

    /// <summary>
    /// An address as server-public-ip takes it: dotted IPv4, or IPv6 with or without [brackets]. Null for anything else,
    /// including IPv6 addresses that only work inside the network or on this PC.
    /// </summary>
    public static IPAddress? ParseIp(string? text)
    {
        text = text?.Trim() ?? "";
        if (IsIPv4(text)) return IPAddress.Parse(text);
        if (text.StartsWith('[') != text.EndsWith(']')) return null;
        text = text.Trim('[', ']');
        return text.Contains(':') && !text.Contains('%') && IPAddress.TryParse(text, out var ip) &&
               ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.IsIPv4MappedToIPv6 && !ip.IsIPv6LinkLocal &&
               !ip.IsIPv6UniqueLocal && !ip.IsIPv6Multicast && !ip.Equals(IPAddress.IPv6Loopback) && !ip.Equals(IPAddress.IPv6Any)
            ? ip : null;
    }

    public static bool IsIPv6(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetworkV6;

    /// <summary>True if both are the same address, however it is written (IPv6 can be written in several ways).</summary>
    public static bool SameIp(string? a, string? b) => ParseIp(a) is { } first && first.Equals(ParseIp(b));

    /// <summary>
    /// True only for a dotted address such as 203.0.113.10. (IPAddress.TryParse also accepts forms like "29489",
    /// which is a port number here, not an address.)
    /// </summary>
    public static bool IsIPv4(string text) =>
        text.Count(c => c == '.') == 3 &&
        IPAddress.TryParse(text, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork;
}

public static class NetworkInfo
{
    // Plain-text "what is my IP" services, tried in order.
    private static readonly string[] PublicIpServices =
    [
        "https://api.ipify.org",
        "https://checkip.amazonaws.com",
        "https://ipv4.icanhazip.com",
    ];

    // The same for IPv6: these names only have IPv6 addresses, so they can only be reached (and answer) over IPv6.
    private static readonly string[] PublicIPv6Services =
    [
        "https://api6.ipify.org",
        "https://ipv6.icanhazip.com",
        "https://v6.ident.me",
    ];

    /// <summary>The public address of the connection of one adapter, which has the address <paramref name="from"/>.</summary>
    public static async Task<IPAddress> GetPublicIpThroughAsync(IPAddress from, CancellationToken ct = default)
    {
        using var http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, cancel) =>
            {
                var socket = new Socket(from.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    socket.Bind(new IPEndPoint(from, 0)); // Windows then sends through the adapter that has this address
                    await socket.ConnectAsync(context.DnsEndPoint, cancel);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        }) { Timeout = TimeSpan.FromSeconds(20) };
        return await GetPublicIpAsync(http, from.AddressFamily == AddressFamily.InterNetworkV6, ct);
    }

    /// <summary>This connection's public address. Over IPv6 that is this PC's own address: there is usually no sharing by the router.</summary>
    public static async Task<IPAddress> GetPublicIpAsync(HttpClient http, bool ipv6, CancellationToken ct = default)
    {
        var problems = new List<string>();
        foreach (var url in ipv6 ? PublicIPv6Services : PublicIpServices)
        {
            try
            {
                var text = (await http.GetStringAsync(url, ct)).Trim();
                if (UdpPortsSetting.ParseIp(text) is { } ip && UdpPortsSetting.IsIPv6(ip) == ipv6) return ip;
                problems.Add(T($"{new Uri(url).Host}: unexpected answer"));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                problems.Add($"{new Uri(url).Host}: {ex.Message}");
            }
        }
        throw new InvalidOperationException((ipv6
            ? T("No public IPv6 address found.\n\nYour internet provider may not offer IPv6. Choose IPv4 instead.")
            : T("No public IPv4 address found.\n\nCheck your internet connection and try again.")),
            new HttpRequestException(string.Join("; ", problems))); // the technical details, for the log
    }

    /// <summary>This PC's address on the local network (the one a router forwards ports to).</summary>
    /// <summary>The router: the IPv4 gateway of the network this PC uses. Null if there is none.</summary>
    public static IPAddress? Gateway()
    {
        try
        {
            if (GetLocalIPv4() is not { } own) return null;
            return NetworkInterface.GetAllNetworkInterfaces().Select(n => n.GetIPProperties())
                .FirstOrDefault(p => p.UnicastAddresses.Any(a => a.Address.Equals(own)))?.GatewayAddresses.Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        }
        catch (NetworkInformationException) { return null; }
    }

    public static IPAddress? GetLocalIPv4()
    {
        try
        {
            // Connecting a UDP socket sends nothing; it only picks the interface that would be used.
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 65530);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}
