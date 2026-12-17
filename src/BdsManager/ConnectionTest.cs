using System.Net;
using System.Net.Sockets;

namespace BdsManager;

public enum StepState { Waiting, Running, Passed, Failed, Skipped }

/// <summary>
/// Tests the connection of one network adapter, whichever adapter Windows itself would use: everything is sent from its own address.
/// </summary>
public static class ConnectionTest
{
    private const string Name = "www.minecraft.net";

    // Two well-known servers that always answer, by address so that DNS isn't needed: Cloudflare and Google.
    private static readonly string[] Internet = ["1.1.1.1", "8.8.8.8"];

    public static string[] Steps() =>
    [
        T("The adapter is connected and has its IP address"), T("The router answers"), T("The internet can be reached"), T("The DNS servers answer"), T("The adapter Windows uses for the internet"),
    ];

    /// <param name="expected">The address it should have; null if any will do.</param>
    /// <returns>True if nothing failed.</returns>
    public static async Task<bool> RunAsync(string id, string? expected, Action<int, StepState, string> show, CancellationToken cancel)
    {
        void SkipFrom(int step, string why)
        {
            for (var i = step; i < Steps().Length; i++) show(i, StepState.Skipped, i == step ? why : "");
        }

        show(0, StepState.Running, "");
        NetworkAdapter? adapter = null;
        string? ip = null;
        IReadOnlyList<NetworkAdapter> all = [];
        for (var tries = 0; tries < 20; tries++) // a new address takes Windows some seconds
        {
            all = await Task.Run(NetworkAdapters.Read, cancel);
            adapter = all.FirstOrDefault(a => a.Id == id);
            ip = adapter?.Ip is { } found && !found.StartsWith("169.254.") && (expected == null || found == expected) ? found : null;
            if (adapter is { Up: true } && ip != null && CanSendFrom(ip)) break;
            ip = null;
            if (adapter is null || !adapter.Up && tries >= 8) break;
            await Task.Delay(1000, cancel);
        }
        if (adapter == null || ip == null)
        {
            show(0, StepState.Failed, adapter is { Up: true } ? expected == null ? T("It got no address. Is it connected to a router?") : T($"It didn't get the address {expected}. Another device may be using it.") : T("It isn't connected."));
            SkipFrom(1, "");
            return false;
        }
        show(0, StepState.Passed, $"{ip} ({(adapter.Configured.Dhcp ? "DHCP" : T("Static"))})");

        if (adapter.Gateway is not { } gateway)
        {
            SkipFrom(1, T("No gateway is set, so this adapter only reaches its own network."));
            return true;
        }
        show(1, StepState.Running, "");
        var router = await Task.Run(() => NetworkAdapters.AskForDevice(gateway, ip) ?? NetworkAdapters.AskForDevice(gateway, ip), cancel).WaitAsync(cancel);
        show(1, router != null ? StepState.Passed : StepState.Failed, router != null ? gateway : T($"There is no answer from {gateway}. Check the gateway and the subnet mask."));

        show(2, StepState.Running, "");
        string? reached = null;
        for (var tries = 0; tries < 3 && reached == null; tries++)
        {
            if (tries > 0) await Task.Delay(2000, cancel);
            foreach (var server in Internet)
                if (reached == null && await ConnectsAsync(ip, server, cancel)) reached = server;
            // A firewall in the network may block those two, so Minecraft's own site counts as well.
            if (reached == null && await AddressAsync(Name, cancel) is { } site && await ConnectsAsync(ip, site, cancel)) reached = Name;
        }
        show(2, reached != null ? StepState.Passed : StepState.Failed, reached != null ? T($"{reached} answers through this adapter") : T("Nothing on the internet answers through this adapter. A firewall in your network can also block this test."));

        show(3, StepState.Running, "");
        var dns = new List<(string Server, bool Answers)>();
        foreach (var server in adapter.Dns.Distinct().Take(4)) dns.Add((server, await AnswersAsync(ip, server, cancel)));
        var named = dns.Any(d => d.Answers);
        show(3, named ? StepState.Passed : StepState.Failed, dns.Count == 0 ? T("No DNS server is set.") :
            string.Join(", ", dns.Select(d => d.Answers ? d.Server : T($"{d.Server} (no answer)"))));

        // Not a fault: with several adapters Windows uses one of them for the internet.
        var used = NetworkAdapters.Primary(all, NetworkInfo.GetLocalIPv4()?.ToString());
        show(4, used?.Id == id ? StepState.Passed : StepState.Skipped, used == null ? "" : used.Id == id ? T($"{used.Name}: this one") : T($"{used.Name}, not this one"));
        return router != null && reached != null && named;
    }

    /// <summary>Whether the address can be used yet: Windows first asks the network if another device has it.</summary>
    private static bool CanSendFrom(string ip)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(IPAddress.Parse(ip), 0));
            return true;
        }
        catch (SocketException) { return false; }
    }

    private static async Task<bool> ConnectsAsync(string from, string server, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(server), 443), timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancel.IsCancellationRequested) { return false; }
    }

    private static async Task<string?> AddressAsync(string name, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try { return (await Dns.GetHostAddressesAsync(name, AddressFamily.InterNetwork, timeout.Token)).FirstOrDefault()?.ToString(); }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancel.IsCancellationRequested) { return null; }
    }

    private static async Task<bool> AnswersAsync(string from, string server, CancellationToken cancel)
    {
        var to = IPAddress.Parse(server);
        var question = Question(Name, (ushort)Random.Shared.Next(1, 65536));
        for (var tries = 0; tries < 2; tries++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                using var socket = new Socket(to.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                // A DNS server on this PC itself, and one with an IPv6 address, can't be asked from this address.
                if (to.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(to)) socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
                await socket.ConnectAsync(new IPEndPoint(to, 53), timeout.Token);
                await socket.SendAsync(question, timeout.Token);
                var answer = new byte[1500];
                var length = await socket.ReceiveAsync(answer, timeout.Token);
                if (IsAnswer(answer.AsSpan(0, length), question)) return true;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancel.IsCancellationRequested) { }
        }
        return false;
    }

    /// <summary>A DNS question for the IPv4 address of a name.</summary>
    internal static byte[] Question(string name, ushort id)
    {
        var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var part in name.Split('.'))
        {
            bytes.Add((byte)part.Length);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(part));
        }
        bytes.AddRange([0, 0, 1, 0, 1]);
        return [.. bytes];
    }

    /// <summary>An answer to this question that holds at least one record and no error.</summary>
    internal static bool IsAnswer(ReadOnlySpan<byte> answer, ReadOnlySpan<byte> question) =>
        answer.Length >= 12 && answer[..2].SequenceEqual(question[..2]) && (answer[2] & 0x80) != 0 && (answer[3] & 0x0F) == 0 && (answer[6] << 8 | answer[7]) > 0;
}
