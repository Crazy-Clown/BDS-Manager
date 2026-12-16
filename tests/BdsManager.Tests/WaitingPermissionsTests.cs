namespace BdsManager.Tests;

public class WaitingPermissionsTests
{
    private const string Server = @"C:\Servers\One";

    [Fact]
    public void Levels_wait_per_server_and_ignore_case()
    {
        var all = new Dictionary<string, Dictionary<string, string>>();
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["Alex"] = "visitor", ["Steve"] = "operator" });
        WaitingPermissions.Change(all, @"c:\servers\one\", new Dictionary<string, string?> { ["ALEX"] = "member" });

        Assert.Single(all);
        var levels = WaitingPermissions.Get(all, Server);
        Assert.Equal(2, levels.Count);
        Assert.Equal("member", levels["alex"]);
        Assert.Empty(WaitingPermissions.Get(all, @"C:\Servers\Two"));
    }

    [Fact]
    public void Removing_the_last_one_leaves_nothing_behind()
    {
        var all = new Dictionary<string, Dictionary<string, string>>();
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["Alex"] = "visitor" });
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["alex"] = null, ["Nobody"] = null });
        Assert.Empty(all);
        Assert.False(WaitingPermissions.Clear(all, Server));
    }

    [Fact]
    public void A_level_that_does_not_exist_is_ignored()
    {
        var all = new Dictionary<string, Dictionary<string, string>> { [Server] = new() { ["Alex"] = "king", ["Steve"] = "member" } };
        Assert.Equal(["Steve"], WaitingPermissions.Get(all, Server).Keys);
    }

    [Fact]
    public void A_player_can_stay_listed_without_a_permission()
    {
        var all = new Dictionary<string, Dictionary<string, string>>();
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["Alex"] = WaitingPermissions.ListedOnly });
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["Steve"] = "member" }); // keeps the others
        Assert.Equal(WaitingPermissions.ListedOnly, WaitingPermissions.Get(all, Server)["alex"]);
        WaitingPermissions.Change(all, Server, new Dictionary<string, string?> { ["ALEX"] = null });
        Assert.Equal(["Steve"], WaitingPermissions.Get(all, Server).Keys);
    }

    [Fact]
    public void Only_players_whose_xuid_is_known_have_joined()
    {
        var waiting = new Dictionary<string, string> { ["alex"] = "visitor", ["Steve"] = "operator" };
        var known = new Dictionary<string, string> { ["2535400000000001"] = "Alex", ["2535400000000003"] = "Noor" };
        Assert.Equal([("alex", "2535400000000001", "visitor")], WaitingPermissions.Joined(waiting, known));
    }
}
