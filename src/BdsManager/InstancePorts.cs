namespace BdsManager;

/// <summary>The ports a server uses, from its server.properties.</summary>
/// <param name="V6">server-portv6, which servers opened before they had server-udp-ports. Null for the ones since then.</param>
/// <param name="Udp">The public range that players connect to. Null if it isn't set.</param>
/// <param name="Local">The range on this PC, which differs from <paramref name="Udp"/> only if the router maps to other ports.</param>
/// <param name="Lan">The server shows itself on the local network, for which it opens ports 19132 and 19133 as well.</param>
public sealed record InstancePorts(int Tcp, int? V6, UdpPortRange? Udp, UdpPortRange? Local, bool Lan)
{
    private const int Default = 19132, DefaultV6 = 19133;

    /// <summary>New instances get a block of UDP ports from here up: a port and the 100 after it, such as 19194-19294.</summary>
    public const int FirstUdp = 19194, UdpAfterFirst = 100;

    /// <summary>Where the ports begin that Windows gives out itself.</summary>
    private const int LastPort = 49151;

    public const string PortV6 = "server-portv6", LanVisibility = "enable-lan-visibility";

    public static InstancePorts Of(IReadOnlyDictionary<string, string> properties)
    {
        int Port(string key, int otherwise) => properties.TryGetValue(key, out var text) && int.TryParse(text, out var port) && port is >= 1 and <= 65535 ? port : otherwise;
        properties.TryGetValue(ServerProperties.ServerUdpPorts, out var setting);
        var (_, udp, local) = UdpPortsSetting.Parse(setting);
        UdpPortRange? Range(string? text) => UdpPortRange.TryParse(text, out var range, out _) ? range : null;
        return new InstancePorts(Port(ServerProperties.ServerPort, Default), UsesV6(properties) ? Port(PortV6, DefaultV6) : null, Range(udp), Range(local) ?? Range(udp),
            !properties.TryGetValue(LanVisibility, out var lan) || !lan.Trim().Equals("false", StringComparison.OrdinalIgnoreCase));
    }

    private static bool Overlap(UdpPortRange? a, UdpPortRange? b) => a is { } x && b is { } y && x.Start <= y.End && y.Start <= x.End;

    public static string ShownOnLan => T("showing on the local network (enable-lan-visibility)");

    /// <summary>The ports both would use at the same time, as text for the user. Empty if they can run together.</summary>
    public IReadOnlyList<string> ClashesWith(InstancePorts other)
    {
        var clashes = new List<string>();
        if (Tcp == other.Tcp) clashes.Add(T($"TCP {Tcp}"));
        if (V6 != null && V6 == other.V6) clashes.Add(T($"IPv6 port {V6}"));
        if (Overlap(Local, other.Local))
        {
            var both = new UdpPortRange(Math.Max(Local!.Value.Start, other.Local!.Value.Start), Math.Min(Local.Value.End, other.Local.Value.End));
            clashes.Add(T($"UDP {both}"));
        }
        else if (Overlap(Udp, other.Udp)) // the router can send a port to one server only
        {
            var both = new UdpPortRange(Math.Max(Udp!.Value.Start, other.Udp!.Value.Start), Math.Min(Udp.Value.End, other.Udp.Value.End));
            clashes.Add(T($"UDP {both}"));
        }
        if (Lan && other.Lan) clashes.Add(ShownOnLan);
        return clashes;
    }

    /// <summary>True if both would use the same TCP or IPv6 port.</summary>
    public bool SharesPortWith(InstancePorts other) => Tcp == other.Tcp || V6 != null && V6 == other.V6;

    /// <summary>True if their ranges of UDP ports overlap.</summary>
    public bool SharesRangeWith(InstancePorts other) => Overlap(Local, other.Local) || Overlap(Udp, other.Udp);

    private static bool UsesV6(IReadOnlyDictionary<string, string> properties) => properties.ContainsKey(PortV6) && !properties.ContainsKey(ServerProperties.ServerUdpPorts);

    /// <summary>True if the server has a TCP port and a range of UDP ports it can use. If not, it would take any ports, which no firewall or router rule is for.</summary>
    public static bool AreSet(IReadOnlyDictionary<string, string> properties)
    {
        if (!properties.TryGetValue(ServerProperties.ServerPort, out var text) || !int.TryParse(text, out var port) || port is < 1 or > 65535) return false;
        if (UsesV6(properties)) return true; // one from before there were UDP ranges
        properties.TryGetValue(ServerProperties.ServerUdpPorts, out var setting);
        var (_, udp, local) = UdpPortsSetting.Parse(setting);
        return UdpPortRange.TryParse(udp, out _, out _) && (local == null || UdpPortRange.TryParse(local, out _, out _));
    }

    /// <summary>
    /// Ports for a new instance: the first TCP port from 19132 up and the first block of UDP ports from 19194 up that no other
    /// instance has. Those of an instance that was removed are free again.
    /// </summary>
    /// <param name="tcpInUse">Says whether another program on this PC listens on a TCP port.</param>
    /// <param name="udpInUse">The same for a UDP port.</param>
    public InstancePorts ForNew(IReadOnlyCollection<InstancePorts> others, Func<int, bool>? tcpInUse = null, Func<int, bool>? udpInUse = null)
    {
        var (tcp, v6) = FreeTcp(others, tcpInUse);
        var udp = FreeUdp(others, UdpAfterFirst, udpInUse);
        return new InstancePorts(tcp, v6, udp, udp, Lan && !others.Any(o => o.Lan));
    }

    /// <summary>These ports, with free ones instead of those that another instance or program has.</summary>
    public InstancePorts FreeFrom(IReadOnlyCollection<InstancePorts> others, Func<int, bool>? tcpInUse = null, Func<int, bool>? udpInUse = null)
    {
        bool IsMine(int? port) => port != null && (port == Tcp || port == V6);
        var (tcp, v6) = others.Any(o => IsMine(o.Tcp) || IsMine(o.V6)) || tcpInUse?.Invoke(Tcp) == true ? FreeTcp(others, tcpInUse) : (Tcp, V6);
        var (udp, local) = (Udp, Local);
        if (Udp is { } mine && others.Any(o => Overlap(o.Local, Local) || Overlap(o.Udp, Udp) || Overlap(o.Udp, Local) || Overlap(o.Local, Udp)))
            udp = local = FreeUdp(others, Math.Max(UdpAfterFirst, mine.End - mine.Start), udpInUse);
        return new InstancePorts(tcp, v6, udp, local, Lan && !others.Any(o => o.Lan));
    }

    private (int Tcp, int? V6) FreeTcp(IReadOnlyCollection<InstancePorts> others, Func<int, bool>? inUse)
    {
        bool Taken(int port) => others.Any(o => o.Tcp == port || o.V6 == port) || inUse?.Invoke(port) == true;
        var tcp = Default;
        while (tcp < LastPort && (Taken(tcp) || V6 != null && Taken(tcp + 1))) tcp++;
        return (tcp, V6 == null ? null : tcp + 1);
    }

    private static UdpPortRange FreeUdp(IReadOnlyCollection<InstancePorts> others, int more, Func<int, bool>? inUse)
    {
        var taken = others.SelectMany(o => new[] { o.Udp, o.Local, o.V6 is { } v6 ? new UdpPortRange(Math.Min(o.Tcp, v6), Math.Max(o.Tcp, v6)) : null }).OfType<UdpPortRange>().ToList();
        var start = FirstUdp;
        while (start + more < LastPort)
        {
            var block = new UdpPortRange(start, start + more);
            if (taken.Where(t => Overlap(t, block)).Select(t => (int?)t.End).Max() is { } end) start = end + 1;
            else if (inUse != null && Enumerable.Range(start, more + 1).LastOrDefault(inUse) is > 0 and var busy) start = busy + 1;
            else return block;
        }
        return new UdpPortRange(FirstUdp, FirstUdp + more);
    }

    /// <summary>What to write to server.properties to get from its settings to these.</summary>
    public Dictionary<string, string> ChangesTo(IReadOnlyDictionary<string, string> current)
    {
        var now = Of(current);
        var changes = new Dictionary<string, string>();
        if (Tcp != now.Tcp) changes[ServerProperties.ServerPort] = $"{Tcp}";
        if (V6 is { } v6 && V6 != now.V6) changes[PortV6] = $"{v6}";
        if (Lan != now.Lan) changes[LanVisibility] = Lan ? "true" : "false";
        if (Udp is { } udp && Local is { } local && (Udp != now.Udp || Local != now.Local))
            foreach (var (key, value) in UdpPortsSetting.PortChanges(new Dictionary<string, string>(current), udp, local)) changes[key] = value;
        return changes;
    }
}
