using BdsManager;

namespace BdsManager.Tests;

public sealed class FirewallRulesTests
{
    private static readonly UdpPortRange Udp = new(19135, 19155);

    [Fact]
    public void Creates_named_tcp_and_udp_rules_for_all_profiles()
    {
        var script = FirewallRules.BuildScript(@"D:\MinecraftServer\bedrock_server.exe", 19132, Udp, @"C:\temp\err.txt");

        Assert.Contains("-DisplayName 'Bedrock Dedicated Server TCP'", script);
        Assert.Contains("-Protocol TCP -LocalPort 19132", script);
        Assert.Contains("-DisplayName 'Bedrock Dedicated Server UDP'", script);
        Assert.Contains("-Protocol UDP -LocalPort '19135-19155'", script);
        Assert.Equal(2, CountOf(script, "-Profile Domain,Private,Public"));
        Assert.Equal(2, CountOf(script, @"-Program 'D:\MinecraftServer\bedrock_server.exe'"));
        Assert.All(new[] { "-Direction Inbound", "-Action Allow" }, s => Assert.Equal(2, CountOf(script, s)));
    }

    [Fact]
    public void Replaces_existing_rules_before_creating_new_ones()
    {
        var script = FirewallRules.BuildScript(@"D:\MinecraftServer\bedrock_server.exe", 19132, Udp, @"C:\temp\err.txt");

        var removeByName = script.IndexOf("Get-NetFirewallRule -DisplayName 'Bedrock Dedicated Server TCP','Bedrock Dedicated Server UDP'", StringComparison.Ordinal);
        var removeByGroup = script.IndexOf("Get-NetFirewallRule -Group 'BDS Manager'", StringComparison.Ordinal);
        var create = script.IndexOf("New-NetFirewallRule", StringComparison.Ordinal);
        Assert.True(removeByName >= 0 && removeByGroup >= 0);
        Assert.True(removeByName < create && removeByGroup < create);
    }

    [Fact]
    public void Without_udp_ports_only_the_tcp_rule_is_created()
    {
        var script = FirewallRules.BuildScript(@"D:\MinecraftServer\bedrock_server.exe", 25000, null, @"C:\temp\err.txt");

        Assert.Equal(1, CountOf(script, "New-NetFirewallRule"));
        Assert.Contains("-Protocol TCP -LocalPort 25000", script);
    }

    [Fact]
    public void Quotes_paths_containing_apostrophes()
    {
        var script = FirewallRules.BuildScript(@"D:\Steve's Server\bedrock_server.exe", 19132, Udp, @"C:\temp\err.txt");

        Assert.Contains(@"-Program 'D:\Steve''s Server\bedrock_server.exe'", script);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
