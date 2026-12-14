using BdsManager;

namespace BdsManager.Tests;

/// <summary>Reading the firewall rules back from Windows, and the About tab's formatting.</summary>
public sealed class FirewallCheckTests
{
    private const string Exe = @"D:\MinecraftServer\bedrock_server.exe";
    private static readonly UdpPortRange Udp = new(19135, 19160);

    private static FirewallRuleInfo Rule(string protocol, string port, bool allow = true, bool enabled = true,
        bool inbound = true, string? program = Exe, string name = "Rule") =>
        new(name, "BDS Manager", enabled, inbound, allow, protocol, port, program);

    [Theory]
    [InlineData("Any", 19132, true)]
    [InlineData("19132", 19132, true)]
    [InlineData("19132", 19133, false)]
    [InlineData("19135-19160", 19135, true)]
    [InlineData("19135-19160", 19160, true)]
    [InlineData("19135-19160", 19161, false)]
    [InlineData("80, 19130-19140", 19132, true)]
    [InlineData("", 19132, false)]
    [InlineData("RPC", 19132, false)]
    public void Covers_reads_ports_ranges_lists_and_any(string localPort, int port, bool expected) =>
        Assert.Equal(expected, FirewallRules.Covers(localPort, port));

    [Fact]
    public void BDS_Updater_rules_for_the_server_allow_it()
    {
        var check = FirewallRules.Check([Rule("TCP", "19132"), Rule("UDP", "19135-19160")], Exe, 19132, Udp);

        Assert.Equal(FirewallState.Allowed, check.State);
        Assert.Contains("TCP 19132 and UDP 19135-19160", check.Summary);
    }

    [Fact]
    public void Windows_own_rules_for_any_port_count_and_the_path_is_compared_without_case()
    {
        var rules = new[] { Rule("TCP", "Any", program: @"d:\minecraftserver\BEDROCK_SERVER.EXE"), Rule("UDP", "Any", program: @"d:\minecraftserver\bedrock_server.exe") };

        Assert.Equal(FirewallState.Allowed, FirewallRules.Check(rules, Exe, 19132, Udp).State);
    }

    [Fact]
    public void No_rules_is_not_found()
    {
        Assert.Equal(FirewallState.NotFound, FirewallRules.Check([], Exe, 19132, Udp).State);
    }

    [Fact]
    public void A_missing_UDP_rule_is_reported()
    {
        var check = FirewallRules.Check([Rule("TCP", "19132")], Exe, 19132, Udp);

        Assert.Equal(FirewallState.Incomplete, check.State);
        Assert.Contains("UDP", check.Summary);
        Assert.DoesNotContain("TCP", check.Summary);
    }

    [Fact]
    public void No_UDP_range_only_needs_TCP()
    {
        Assert.Equal(FirewallState.Allowed, FirewallRules.Check([Rule("TCP", "19132")], Exe, 19132, null).State);
    }

    [Fact]
    public void Rules_for_an_old_port_or_another_program_or_turned_off_do_not_count()
    {
        Assert.Equal(FirewallState.Incomplete, FirewallRules.Check([Rule("TCP", "19132")], Exe, 25000, null).State);
        Assert.Equal(FirewallState.Incomplete,
            FirewallRules.Check([Rule("TCP", "19132", program: @"C:\Old\bedrock_server.exe")], Exe, 19132, null).State);
        var off = FirewallRules.Check([Rule("TCP", "19132", enabled: false)], Exe, 19132, null);
        Assert.Equal(FirewallState.Incomplete, off.State);
        Assert.Contains("turned off", off.Summary);
        Assert.Equal(FirewallState.Incomplete, FirewallRules.Check([Rule("TCP", "19132", inbound: false)], Exe, 19132, null).State);
    }

    [Fact]
    public void A_block_rule_wins_over_allow_rules()
    {
        // What Windows makes when its firewall prompt is cancelled.
        var rules = new[] { Rule("TCP", "19132"), Rule("UDP", "19135-19160"), Rule("UDP", "Any", allow: false, name: "bedrock_server") };

        var check = FirewallRules.Check(rules, Exe, 19132, Udp);

        Assert.Equal(FirewallState.Blocked, check.State);
        Assert.Contains("\"bedrock_server\"", check.Summary);
    }

    [Fact]
    public void Parses_what_the_query_script_prints()
    {
        var rules = FirewallRules.ParseQuery(
            """[{"Name":"Bedrock Dedicated Server TCP","Group":"BDS Manager","Enabled":true,"Inbound":true,"Allow":true,"Protocol":"TCP","LocalPort":"19132","Program":"D:\\MinecraftServer\\bedrock_server.exe"}]""");

        var rule = Assert.Single(rules!);
        Assert.Equal("Bedrock Dedicated Server TCP", rule.Name);
        Assert.Equal("19132", rule.LocalPort);
        Assert.Equal(@"D:\MinecraftServer\bedrock_server.exe", rule.Program);
        Assert.Empty(FirewallRules.ParseQuery("[]")!);
        Assert.Empty(FirewallRules.ParseQuery("")!);
        Assert.Null(FirewallRules.ParseQuery("Get-NetFirewallRule : not recognised"));
    }

    [Fact]
    public void The_query_script_only_reads_rules_and_quotes_the_path()
    {
        var script = FirewallRules.BuildQueryScript(@"D:\Steve's Server\bedrock_server.exe");

        Assert.Contains(@"-Program 'D:\Steve''s Server\bedrock_server.exe'", script);
        Assert.Contains("-Group 'BDS Manager'", script);
        Assert.DoesNotContain("New-NetFirewallRule", script);
        Assert.DoesNotContain("Remove-NetFirewallRule", script);
        Assert.DoesNotContain("Set-NetFirewallRule", script);
    }

    [Fact]
    public async Task The_query_runs_in_Windows_PowerShell_without_administrator_rights()
    {
        var rules = await FirewallRules.QueryAsync(@"C:\No Such Folder\bedrock_server.exe");

        Assert.NotNull(rules); // a list (BDS Manager's own rules may be in it), not a failure
    }
}

public sealed class SystemSummaryTests
{
    [Theory]
    [InlineData(45, "45 s")]
    [InlineData(12 * 60, "12 min")]
    [InlineData(3 * 3600 + 5 * 60, "3 h 5 min")]
    [InlineData(86400 + 3600, "1 day 1 h")]
    [InlineData(2 * 86400 + 4 * 3600, "2 days 4 h")]
    [InlineData(-5, "0 s")]
    public void Durations_are_short_and_readable(int seconds, string expected) =>
        Assert.Equal(expected, SystemSummary.FormatDuration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Facts_about_this_PC_are_read()
    {
        Assert.StartsWith("Windows", SystemSummary.WindowsVersion());
        Assert.Contains("logical processors", SystemSummary.Processor());
        var memory = SystemSummary.Memory();
        Assert.NotNull(memory);
        Assert.True(memory!.Value.Total > memory.Value.Available && memory.Value.Available > 0);
    }

    [Fact]
    public void Folder_size_counts_files_in_subfolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "db"));
            File.WriteAllBytes(Path.Combine(root, "level.dat"), new byte[100]);
            File.WriteAllBytes(Path.Combine(root, "db", "000001.ldb"), new byte[2000]);

            Assert.Equal(2100, SystemSummary.FolderSize(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

public sealed class TextEditorTests
{
    [Fact]
    public void Finds_whether_an_extension_has_a_program()
    {
        Assert.True(TextEditor.HasOpenCommand(".txt")); // Windows always has one for .txt (Notepad)
        Assert.False(TextEditor.HasOpenCommand(".bdsupdater-no-such-extension"));
    }
}
