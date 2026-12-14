using System.Net;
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
            error = "Enter a UDP port range such as 19135-19140, or a single port.";
            return false;
        }
        if (!int.TryParse(parts[0], out var start) || !int.TryParse(parts[^1], out var end) ||
            start is < 1 or > 65535 || end is < 1 or > 65535)
        {
            error = "UDP ports must be numbers from 1 to 65535.";
            return false;
        }
        if (end < start)
        {
            error = "The first port of the range must not be higher than the last.";
            return false;
        }
        range = new UdpPortRange(start, end);
        error = null;
        return true;
    }
}

/// <summary>
/// The server-udp-ports value this utility writes: the public IPv4 address, the public UDP port range, then the
/// local UDP port range, separated by colons, e.g. "203.0.113.10:19135-19155:19135-19155".
/// server-public-ip is deliberately never written.
/// </summary>
public static class UdpPortsSetting
{
    public static string Format(IPAddress publicIp, UdpPortRange publicPorts, UdpPortRange localPorts) =>
        $"{publicIp}:{publicPorts}:{localPorts}";

    /// <summary>Splits an existing value back into IP, public ports and local ports; any part may be missing.</summary>
    public static (string? Ip, string? PublicPorts, string? LocalPorts) Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, null, null);
        var parts = value.Trim().Split(':').Select(p => p.Trim()).ToList();
        string? ip = null;
        if (IsIPv4(parts[0]))
        {
            ip = parts[0];
            parts.RemoveAt(0);
        }
        return parts.Count switch
        {
            0 => (ip, null, null),
            1 => (ip, Blank(parts[0]), null),
            2 => (ip, Blank(parts[0]), Blank(parts[1])),
            _ => (ip, Blank(string.Join(":", parts)), null), // not a shape we write: show it as it is
        };

        static string? Blank(string s) => s.Length > 0 ? s : null;
    }

    /// <summary>
    /// The value with its public IP set to <paramref name="publicIp"/> and the ports kept exactly as they are written.
    /// Null when the value has no ports, because then there is nothing to update (ports are never added here).
    /// </summary>
    public static string? WithIp(string? value, IPAddress publicIp)
    {
        var (ip, publicPorts, _) = Parse(value);
        if (publicPorts == null) return null;
        var ports = value!.Trim();
        if (ip != null) ports = ports[(ports.IndexOf(':') + 1)..].Trim();
        return $"{publicIp}:{ports}";
    }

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

    public static async Task<IPAddress> GetPublicIPv4Async(HttpClient http, CancellationToken ct = default)
    {
        var problems = new List<string>();
        foreach (var url in PublicIpServices)
        {
            try
            {
                var text = (await http.GetStringAsync(url, ct)).Trim();
                if (IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) return ip;
                problems.Add($"{new Uri(url).Host}: unexpected answer");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                problems.Add($"{new Uri(url).Host}: {ex.Message}");
            }
        }
        throw new InvalidOperationException("Could not find your public IP address.\n" + string.Join("\n", problems));
    }

    /// <summary>This PC's address on the local network (the one a router forwards ports to).</summary>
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
