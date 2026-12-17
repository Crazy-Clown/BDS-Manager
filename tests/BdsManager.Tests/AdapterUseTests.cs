using BdsManager;

namespace BdsManager.Tests;

public sealed class AdapterUseTests : IDisposable
{
    private const string Exe = @"D:\Servers\One\bedrock_server.exe";
    private static readonly UdpPortRange Udp = new(19135, 19155);
    private readonly string _root = Directory.CreateTempSubdirectory("bds-adapter-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private static NetworkAdapter Adapter(string id, string name, string? ip = "192.168.1.50", bool up = true) =>
        new(id, name, "Demo", "", up, 0, new IpSettings(true, [], null, []), ip == null ? [] : [new IpAndMask(ip, "255.255.255.0")], "192.168.1.1", [], 0, 0);

    private static FirewallRuleInfo Rule(string protocol, string ports, string? on, bool allow = true, string group = FirewallRules.GroupName) =>
        new(protocol == "TCP" ? FirewallRules.TcpRuleName("One") : FirewallRules.UdpRuleName("One"), group, true, true, allow, protocol, ports, Exe, on);

    private static FirewallState Check(string? adapter, params FirewallRuleInfo[] rules) => FirewallRules.Check(rules, Exe, 19132, Udp, "One", adapter).State;

    [Theory]
    [InlineData("AA", "AA", null, null, InternetPath.Same)]
    [InlineData("AA", "AA", "203.0.113.1", "203.0.113.2", InternetPath.Same)]
    [InlineData("AA", "BB", "203.0.113.1", "203.0.113.1", InternetPath.Same)]
    [InlineData("AA", "BB", "203.0.113.1", "203.0.113.2", InternetPath.Separate)]
    [InlineData(null, null, "203.0.113.1", "203.0.113.2", InternetPath.Separate)]
    [InlineData("AA", "BB", null, "203.0.113.2", InternetPath.Unknown)]
    [InlineData(null, null, null, null, InternetPath.Unknown)]
    public void Only_another_router_with_another_public_address_is_a_separate_connection(string? router, string? other, string? ip, string? otherIp, InternetPath path) =>
        Assert.Equal(path, NetworkAdapters.ComparePaths(router, other, ip, otherIp));

    // ───────────────────────────── The rules ─────────────────────────────

    [Fact]
    public void Rules_for_an_adapter_are_made_for_it_only_and_replace_the_old_ones_last()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("One", Exe, 19132, Udp, "LAN's [2]")], [], "err.txt");
        Assert.Equal(2, script.Split("-InterfaceAlias ([Management.Automation.WildcardPattern]::Escape('LAN''s [2]'))").Length - 1);
        Assert.True(script.LastIndexOf("New-NetFirewallRule", StringComparison.Ordinal) < script.IndexOf("Remove-NetFirewallRule", StringComparison.Ordinal));
        Assert.Contains("Disable-NetFirewallRule", script);
    }

    [Fact]
    public void Without_an_adapter_nothing_is_limited_or_turned_off()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("One", Exe, 19132, Udp)], [], "err.txt");
        Assert.DoesNotContain("-InterfaceAlias", script);
        Assert.DoesNotContain("Disable-NetFirewallRule", script);
    }

    [Fact]
    public void Rules_for_the_chosen_adapter_are_fine() =>
        Assert.Equal(FirewallState.Allowed, Check("LAN", Rule("TCP", "19132", "LAN"), Rule("UDP", "19135-19155", "lan")));

    [Theory]
    [InlineData(null)]
    [InlineData("Any")]
    [InlineData("Wi-Fi")]
    [InlineData("LAN|Wi-Fi")]
    public void Rules_that_let_players_in_elsewhere_are_not(string? on) =>
        Assert.Equal(FirewallState.WrongAdapter, Check("LAN", Rule("TCP", "19132", "LAN"), Rule("UDP", "19135-19155", on)));

    [Fact]
    public void A_rule_of_windows_for_every_adapter_is_found_beside_the_right_ones() =>
        Assert.Equal(FirewallState.WrongAdapter, Check("LAN", Rule("TCP", "19132", "LAN"), Rule("UDP", "19135-19155", "LAN"), Rule("UDP", "Any", "Any", group: "")));

    [Fact]
    public void A_missing_rule_is_still_a_missing_rule() => Assert.Equal(FirewallState.Incomplete, Check("LAN", Rule("TCP", "19132", "LAN")));

    [Fact]
    public void Without_a_choice_the_rules_have_to_be_for_every_adapter()
    {
        Assert.Equal(FirewallState.WrongAdapter, Check(null, Rule("TCP", "19132", "LAN"), Rule("UDP", "19135-19155", "LAN")));
        Assert.Equal(FirewallState.Allowed, Check(null, Rule("TCP", "19132", "Any"), Rule("UDP", "19135-19155", null)));
    }

    [Fact]
    public void A_blocking_rule_counts_only_on_the_chosen_adapter()
    {
        FirewallRuleInfo[] right = [Rule("TCP", "19132", "LAN"), Rule("UDP", "19135-19155", "LAN")];
        Assert.Equal(FirewallState.Blocked, Check("LAN", [.. right, Rule("UDP", "Any", "Any", allow: false)]));
        Assert.Equal(FirewallState.Allowed, Check("LAN", [.. right, Rule("UDP", "Any", "Wi-Fi", allow: false)]));
    }

    [Fact]
    public void The_adapter_is_read_from_windows()
    {
        var rule = Assert.Single(FirewallRules.ParseQuery("""[{"Name":"A","Group":"","Enabled":true,"Inbound":true,"Allow":true,"Protocol":"TCP","LocalPort":"1","Program":"x","Interface":"LAN"}]""")!);
        Assert.True(rule.IsFor("LAN"));
        Assert.Contains("Get-NetFirewallInterfaceFilter", FirewallRules.BuildQueryScript(Exe));
    }

    // ───────────────────────────── The connection ─────────────────────────────

    [Fact]
    public void A_server_can_only_use_an_adapter_that_is_there_connected_and_has_an_address()
    {
        Assert.Equal(AdapterProblem.None, NetworkAdapters.ProblemOf("a", [Adapter("a", "LAN")]));
        Assert.Equal(AdapterProblem.Missing, NetworkAdapters.ProblemOf("b", [Adapter("a", "LAN")]));
        Assert.Equal(AdapterProblem.NotConnected, NetworkAdapters.ProblemOf("a", [Adapter("a", "LAN", up: false)]));
        Assert.Equal(AdapterProblem.NoAddress, NetworkAdapters.ProblemOf("a", [Adapter("a", "LAN", ip: null)]));
        Assert.Equal(AdapterProblem.NoAddress, NetworkAdapters.ProblemOf("a", [Adapter("a", "LAN", ip: "169.254.3.4")]));
    }

    // ───────────────────────────── Backups ─────────────────────────────

    [Fact]
    public void The_network_settings_come_back_from_their_text()
    {
        var saved = InstanceNetwork.Of(new AppSettings { NetworkAdapter = "a", NetworkAdapterName = "LAN", PublicIpV6 = true, AutoUpdatePublicIp = false, UdpPorts = "1-2", LocalUdpPorts = "3-4" });
        var settings = new AppSettings();
        Assert.True(InstanceNetwork.Parse(saved.ToText())!.ApplyTo(settings, [Adapter("a", "LAN")]));
        Assert.Equal(saved, InstanceNetwork.Of(settings));
        Assert.Equal("192.168.1.50", settings.NetworkAdapterIp);
    }

    [Fact]
    public void An_adapter_with_a_new_identity_is_found_by_name_and_one_that_is_gone_is_left_out()
    {
        var saved = new InstanceNetwork("old", "LAN", false, true, null, null);
        var settings = new AppSettings { NetworkAdapter = "b", NetworkAdapterName = "Wi-Fi" };
        Assert.False(saved.ApplyTo(settings, [Adapter("b", "Wi-Fi")]));
        Assert.Equal("b", settings.NetworkAdapter);
        Assert.True(saved.ApplyTo(settings, [Adapter("new", "LAN")]));
        Assert.Equal("new", settings.NetworkAdapter);
    }

    [Fact]
    public void The_ports_and_the_public_address_come_from_the_saved_properties() =>
        Assert.Equal(["server-port=19140", "server-udp-ports=19135-19155"],
            InstanceNetwork.PortsIn("server-name=x\nserver-port=19140\nserver-public-ip=\nserver-udp-ports=19135-19155\nallow-list=true").Select(p => $"{p.Key}={p.Value}"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{broken")]
    public void Damaged_network_settings_are_left_out(string? text) => Assert.Null(InstanceNetwork.Parse(text));

    [Fact]
    public void Backups_have_the_network_settings_and_a_restore_never_writes_them_to_the_server_folder()
    {
        var (server, backups) = (Path.Combine(_root, "server"), Path.Combine(_root, "world_backups"));
        var worlds = Path.Combine(server, "worlds");
        Directory.CreateDirectory(Path.Combine(worlds, "Demo", "db"));
        File.WriteAllText(Path.Combine(worlds, "Demo", "level.dat"), "x");
        File.WriteAllText(Path.Combine(server, "server.properties"), "server-port=19132");
        var text = new InstanceNetwork("a", "LAN", false, true, null, null).ToText();
        WorldBackup.CreateBackup(new BackupJob { WorldsDirectory = worlds, WorldName = "Demo", BackupsRoot = backups, ConfigDirectory = server, NetworkSettings = text });

        var backup = Assert.Single(WorldBackup.ListAllBackups(backups));
        Assert.Equal([InstanceNetwork.FileName, "server.properties"], WorldBackup.ConfigFilesIn(backup));
        Assert.Equal(text, WorldBackup.ReadConfigFile(backup, InstanceNetwork.FileName));

        var result = WorldBackup.Restore(backup, worlds, backups, restoreConfig: true, networkSettings: "{}");
        Assert.Equal(["server.properties"], result.ConfigFilesRestored);
        Assert.False(File.Exists(Path.Combine(server, InstanceNetwork.FileName)));
        var before = WorldBackup.ListAllBackups(backups).First(b => b.Note == WorldBackup.BeforeRestoreNote);
        Assert.Equal("{}", WorldBackup.ReadConfigFile(before, InstanceNetwork.FileName));
    }
}
