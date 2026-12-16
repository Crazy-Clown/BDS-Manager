using BdsManager;

namespace BdsManager.Tests;

public sealed class PlayerTransferTests : IDisposable
{
    private static readonly Dictionary<string, string> Nobody = [];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));

    public PlayerTransferTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void An_export_reads_back_the_same()
    {
        TransferredPlayer[] players =
        [
            new("Alex", "2535400000000001", "operator", true, true),
            new("Noor", "2535400000000004", "visitor", false),
            new("Efe", null, PlayerTransfer.Default, true),
            new(null, "2535400000000009", "member", null),
        ];
        var path = Path.Combine(_root, "players.json");
        File.WriteAllBytes(path, PlayerTransfer.Content(players));
        var (read, skipped) = PlayerTransfer.Read(path);
        Assert.Equal(players, read);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void The_servers_own_two_files_are_read_and_put_together()
    {
        var permissions = Write("permissions.json", """[{"permission":"operator","xuid":"2535400000000001"},{"permission":"member","xuid":"2535400000000005"}]""");
        var allowlist = Write("allowlist.json", """[{"ignoresPlayerLimit":true,"name":"Alex","xuid":"2535400000000001"},{"ignoresPlayerLimit":false,"name":"Efe"}]""");
        // In either order.
        foreach (var files in new[] { new[] { permissions, allowlist }, [allowlist, permissions] })
        {
            var players = PlayerTransfer.Combine([.. files.SelectMany(f => PlayerTransfer.Read(f).Players)], Nobody);
            Assert.Equal(3, players.Count);
            Assert.Contains(new TransferredPlayer("Alex", "2535400000000001", "operator", true, true), players);
            Assert.Contains(new TransferredPlayer(null, "2535400000000005", "member", null), players); // not said to be off the allowlist
            Assert.Contains(new TransferredPlayer("Efe", null, null, true), players);                   // no permission said either
        }
    }

    [Fact]
    public void A_player_known_here_gets_their_xuid()
    {
        var known = new Dictionary<string, string> { ["2535400000000003"] = "Efe" };
        var player = Assert.Single(PlayerTransfer.Combine([new("efe", null, "visitor", true)], known));
        Assert.Equal(("Efe", "2535400000000003"), (player.Name, player.Xuid));
    }

    [Fact]
    public void Entries_that_name_nobody_or_say_nothing_are_skipped()
    {
        var path = Write("odd.json", """[{"permission":"operator"},{"xuid":"12ab","permission":"member"},{"name":"Alex","permission":"emperor"},{"name":"a\"b"},7,{"name":"Noor","permission":"VISITOR"}]""");
        var (players, skipped) = PlayerTransfer.Read(path);
        Assert.Equal(new TransferredPlayer("Noor", null, "visitor", null), Assert.Single(players));
        Assert.Equal(5, skipped);
    }

    [Fact]
    public void A_file_that_isnt_a_list_is_refused() =>
        Assert.Throws<InvalidDataException>(() => PlayerTransfer.Read(Write("settings.json", "{\"a\":1}")));

    [Fact]
    public void The_servers_own_files_are_recognized()
    {
        Assert.True(PlayerTransfer.IsServerFile(Path.Combine(_root, "Permissions.json"), _root));
        Assert.False(PlayerTransfer.IsServerFile(Path.Combine(_root, "players.json"), _root));
        Assert.False(PlayerTransfer.IsServerFile(Path.Combine(_root, "old", "permissions.json"), _root));
    }

    [Fact]
    public void Other_worlds_keep_the_shared_lists_and_the_loaded_one_is_left_out()
    {
        string World(string name) => Path.Combine(_root, "worlds", name);
        var shared = new WorldPlayers { Allowlist = [new("Alex", null, false)], Permissions = [new("2535400000000001", "operator")], AllowListOn = "true" };
        var worlds = new Dictionary<string, WorldPlayers>();
        WorldPlayers.Keep(worlds, World("Own"), new WorldPlayers { Allowlist = [new("Noor", null, false)] });

        WorldPlayers.KeepForOthers(worlds, [World("Loaded"), World("Other"), World("Own")], World("loaded"), shared);

        Assert.Null(WorldPlayers.Find(worlds, World("Loaded")));
        var other = WorldPlayers.Find(worlds, World("Other"))!;
        Assert.Equal((shared.Allowlist[0], shared.Permissions[0], "true"), (other.Allowlist[0], other.Permissions[0], other.AllowListOn));
        Assert.NotSame(shared.Allowlist, other.Allowlist);
        Assert.Equal("Noor", WorldPlayers.Find(worlds, World("Own"))!.Allowlist[0].Name); // from before
    }
}
