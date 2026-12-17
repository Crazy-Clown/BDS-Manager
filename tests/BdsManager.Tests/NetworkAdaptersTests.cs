namespace BdsManager.Tests;

public class NetworkAdaptersTests
{
    private static NetworkAdapter Adapter(string id = "{A}", string ip = "192.168.1.20", IpSettings? configured = null, bool up = true, string? gateway = "192.168.1.1") =>
        new(id, "Ethernet " + id, "Card", "00-11-22-33-44-55", up, 1_000_000_000, configured ?? new IpSettings(true, [], null, []),
            [new IpAndMask(ip, "255.255.255.0")], gateway, ["192.168.1.1"], 0, 0);

    private static (IpSettings? Settings, string? Problem) Typed(string ip = "192.168.1.50", string mask = "255.255.255.0", string gateway = "192.168.1.1", string dns = "1.1.1.1", string dns2 = "",
        NetworkAdapter? adapter = null) => IpSettings.Read(false, ip, mask, gateway, dns, dns2, adapter ?? Adapter(), [Adapter("{B}", "192.168.1.60")]);

    [Theory]
    [InlineData("255.255.255.0", "255.255.255.0")]
    [InlineData("/24", "255.255.255.0")]
    [InlineData("22", "255.255.252.0")]
    [InlineData("255.255.0.255", null)]
    [InlineData("0.0.0.0", null)]
    [InlineData("33", null)]
    [InlineData("", null)]
    public void ReadsMasks(string text, string? mask) => Assert.Equal(mask, IpSettings.ParseMask(text));

    [Fact]
    public void ReadsStaticSettings()
    {
        var (settings, problem) = Typed(mask: "/24", dns2: "8.8.8.8");
        Assert.Null(problem);
        Assert.True(settings!.Same(new IpSettings(false, [new IpAndMask("192.168.1.50", "255.255.255.0")], "192.168.1.1", ["1.1.1.1", "8.8.8.8"])));
        Assert.NotNull(Typed(gateway: "", dns: "").Settings); // a network without internet
    }

    [Fact]
    public void RefusesSettingsThatCantWork()
    {
        foreach (var wrong in new[]
                 {
                     Typed(ip: "192.168.1"), Typed(ip: "192.168.1.0"), Typed(ip: "192.168.1.255"), Typed(ip: "127.0.0.1"), Typed(ip: "169.254.3.4"), Typed(ip: "224.0.0.1"), Typed(ip: "192.168.1.60"),
                     Typed(mask: "255.0.255.0"), Typed(gateway: "192.168.2.1"), Typed(gateway: "192.168.1.50"), Typed(gateway: "router"), Typed(dns: ""), Typed(dns: "dns"),
                 })
        {
            Assert.Null(wrong.Settings);
            Assert.NotNull(wrong.Problem);
        }
    }

    [Fact]
    public void KeepsWhatCantBeTyped()
    {
        var second = new IpAndMask("10.0.0.5", "255.0.0.0");
        var adapter = Adapter(configured: new IpSettings(false, [new IpAndMask("192.168.1.20", "255.255.255.0"), second], "192.168.1.1", ["1.1.1.1", "8.8.8.8", "9.9.9.9"]));
        var settings = Typed(dns2: "8.8.8.8", adapter: adapter).Settings!;
        Assert.Equal([new IpAndMask("192.168.1.50", "255.255.255.0"), second], settings.Addresses);
        Assert.Equal(["1.1.1.1", "8.8.8.8", "9.9.9.9"], settings.Dns);
    }

    [Fact]
    public void PrimaryAdapterIsTheDefault()
    {
        var (a, b) = (Adapter(), Adapter("{B}", "10.0.0.9"));
        Assert.Same(b, NetworkAdapters.Primary([a, b], "10.0.0.9"));
        Assert.Same(a, NetworkAdapters.Primary([Adapter("{C}", up: false), Adapter("{D}", gateway: null), a], null)); // offline
        Assert.Null(NetworkAdapters.Primary([], null));
        Assert.Same(b, NetworkAdapters.For(null, [a, b], b));
        Assert.Same(a, NetworkAdapters.For("{A}", [a, b], b));
        Assert.Null(NetworkAdapters.For("{gone}", [a, b], b));
    }

    [Fact]
    public void ReadsTheAdaptersOfThisPc()
    {
        foreach (var adapter in NetworkAdapters.Read())
        {
            Assert.True(Guid.TryParse(adapter.Id, out _));
            Assert.All(adapter.Addresses, a => Assert.True(UdpPortsSetting.IsIPv4(a.Ip)));
        }
    }

    [Fact]
    public void ScriptSetsAndPutsBack()
    {
        var old = new IpSettings(false, [new IpAndMask("10.0.0.2", "255.0.0.0"), new IpAndMask("10.0.0.3", "255.0.0.0")], null, ["10.0.0.1", "10.0.0.4"]);
        var script = IpChange.BuildScript("{it's}", old, new IpSettings(true, [], null, []), @"C:\x\it's");
        Assert.Contains("$file = 'C:\\x\\it''s'; $id = '{it''s}'", script);
        Assert.Contains("\"name=$i\" source=dhcp", script);
        Assert.Contains("Net set dnsservers \"name=$i\" source=dhcp", script);
        Assert.Contains("Net set address \"name=$i\" source=static 'address=10.0.0.2' 'mask=255.0.0.0' 'gateway=none'", script);
        Assert.Contains("Net add address \"name=$i\" 'address=10.0.0.3' 'mask=255.0.0.0'", script);
        Assert.Contains("Net set dnsservers \"name=$i\" source=static 'address=10.0.0.1' register=primary validate=no", script);
        Assert.Contains("Net add dnsservers \"name=$i\" 'address=10.0.0.4' index=2 validate=no", script);
        Assert.True(Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)).Length < 30_000); // the longest command line of Windows
    }

    [Fact]
    public void RecognizesDnsAnswers()
    {
        var question = ConnectionTest.Question("a.bc", 0x1234);
        Assert.Equal([0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1, (byte)'a', 2, (byte)'b', (byte)'c', 0, 0, 1, 0, 1], question);
        byte[] answer = [0x12, 0x34, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0];
        Assert.True(ConnectionTest.IsAnswer(answer, question));
        Assert.False(ConnectionTest.IsAnswer([0x12, 0x35, .. answer[2..]], question)); // to something else
        Assert.False(ConnectionTest.IsAnswer([0x12, 0x34, 0x81, 0x83, .. answer[4..]], question)); // no such name
        Assert.False(ConnectionTest.IsAnswer(question, question));
    }

    [Theory]
    [InlineData(0, "0 bps")]
    [InlineData(12_300, "12 kbps")]
    [InlineData(1_000_000_000, "1 Gbps")]
    public void WritesRates(double rate, string text) => Assert.Equal(text, NetworkAdapters.Rate(rate));
}
