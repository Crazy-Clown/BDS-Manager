using BdsManager;

namespace BdsManager.Tests;

public sealed class FirewallRulesTests
{
    private static readonly UdpPortRange Udp = new(19135, 19155);

    [Fact]
    public void Creates_named_tcp_and_udp_rules_for_all_profiles()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("Survival", @"D:\MinecraftServer\bedrock_server.exe", 19132, Udp)], [], @"C:\temp\err.txt");

        Assert.Contains("-DisplayName 'Bedrock Dedicated Server (Survival) TCP'", script);
        Assert.Contains("-Protocol TCP -LocalPort 19132", script);
        Assert.Contains("-DisplayName 'Bedrock Dedicated Server (Survival) UDP'", script);
        Assert.Contains("-Protocol UDP -LocalPort '19135-19155'", script);
        Assert.Equal(2, CountOf(script, "-Profile Domain,Private,Public"));
        Assert.Equal(2, CountOf(script, @"-Program 'D:\MinecraftServer\bedrock_server.exe'"));
        Assert.All(new[] { "-Direction Inbound", "-Action Allow" }, s => Assert.Equal(2, CountOf(script, s)));
    }

    [Fact]
    public void Replaces_existing_rules_before_creating_new_ones()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("Survival", @"D:\MinecraftServer\bedrock_server.exe", 19132, Udp)], [], @"C:\temp\err.txt");

        var removeByGroup = script.IndexOf("Get-NetFirewallRule -Group 'BDS Manager'", StringComparison.Ordinal);
        var create = script.IndexOf("New-NetFirewallRule", StringComparison.Ordinal);
        var remove = script.IndexOf("Remove-NetFirewallRule", StringComparison.Ordinal);
        Assert.True(removeByGroup >= 0 && removeByGroup < create); // the earlier rules are looked up first
        Assert.True(remove > create); // and taken away last, so they are still there if the new ones can't be made
    }

    [Fact]
    public void Without_udp_ports_only_the_tcp_rule_is_created()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("Survival", @"D:\MinecraftServer\bedrock_server.exe", 25000, null)], [], @"C:\temp\err.txt");

        Assert.Equal(1, CountOf(script, "New-NetFirewallRule"));
        Assert.Contains("-Protocol TCP -LocalPort 25000", script);
    }

    [Fact]
    public void Quotes_paths_containing_apostrophes()
    {
        var script = FirewallRules.BuildScript([new FirewallEntry("Survival", @"D:\Steve's Server\bedrock_server.exe", 19132, Udp)], [], @"C:\temp\err.txt");

        Assert.Contains(@"-Program 'D:\Steve''s Server\bedrock_server.exe'", script);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    [Fact]
    public void The_rule_of_an_instance_is_found_by_its_name_or_its_program()
    {
        FirewallRuleInfo Rule(string name, string protocol, string program, bool inbound = true) => new(name, null, true, inbound, true, protocol, "19132", program);
        var rules = new[]
        {
            Rule("Minecraft", "Any", @"C:\a\bedrock_server.exe"), Rule(FirewallRules.TcpRuleName("A"), "TCP", @"C:\a\bedrock_server.exe"),
            Rule(FirewallRules.UdpRuleName("A"), "UDP", @"C:\a\bedrock_server.exe"), Rule(FirewallRules.TcpRuleName("B"), "TCP", @"C:\b\bedrock_server.exe"),
            Rule("Out", "TCP", @"C:\a\bedrock_server.exe", inbound: false), Rule("Everyone", "TCP", ""),
        };
        Assert.Equal([FirewallRules.TcpRuleName("A"), "Minecraft"], FirewallRules.Of(rules, "A", @"C:\a\bedrock_server.exe", "TCP").Select(r => r.Name));
        Assert.Equal([FirewallRules.UdpRuleName("A"), "Minecraft"], FirewallRules.Of(rules, "A", @"C:\a\bedrock_server.exe", "UDP").Select(r => r.Name));
        Assert.Empty(FirewallRules.Of(rules, "C", @"C:\c\bedrock_server.exe", "TCP"));
    }
}
