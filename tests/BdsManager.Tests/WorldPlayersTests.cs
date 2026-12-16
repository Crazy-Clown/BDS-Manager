using System.Text.Json;

namespace BdsManager.Tests;

public sealed class WorldPlayersTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bds-players-").FullName;
    private string Allowlist => Path.Combine(_dir, PlayerLists.AllowlistFile);
    private string Permissions => Path.Combine(_dir, PlayerLists.PermissionsFile);
    private string Backup => Path.Combine(_dir, "backup");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Lists_survive_being_kept_in_the_settings_and_written_back()
    {
        PlayerLists.WriteAllowlist(Allowlist, [new("Alex", "2535400000000001", true), new("Steve", null, false)], null);
        PlayerLists.WritePermissions(Permissions, [new("2535400000000001", "operator")], null);
        var read = WorldPlayers.Read(_dir, new Dictionary<string, string> { ["allow-list"] = " TRUE " }, new Dictionary<string, string> { ["Steve"] = "visitor" });

        var kept = JsonSerializer.Deserialize<WorldPlayers>(JsonSerializer.Serialize(read))!;
        File.WriteAllText(Allowlist, "[]");
        File.WriteAllText(Permissions, "[]");
        kept.Write(_dir, Backup);

        Assert.Equal([new("Alex", "2535400000000001", true), new("Steve", null, false)], PlayerLists.ReadAllowlist(Allowlist));
        Assert.Equal([new("2535400000000001", "operator")], PlayerLists.ReadPermissions(Permissions));
        Assert.Equal("true", kept.AllowListOn);
        Assert.Equal("visitor", kept.Waiting["Steve"]);
        Assert.Equal("[]", File.ReadAllText(Path.Combine(Backup, PlayerLists.AllowlistFile)));
    }

    [Fact]
    public void The_previous_lists_can_be_put_back()
    {
        File.WriteAllText(Allowlist, "[{\"name\":\"Alex\"}]"); // and no permissions.json
        var putBack = new WorldPlayers { Permissions = [new("2535400000000001", "visitor")] }.Write(_dir, Backup);
        Assert.Empty(PlayerLists.ReadAllowlist(Allowlist));

        putBack();
        Assert.Equal("[{\"name\":\"Alex\"}]", File.ReadAllText(Allowlist));
        Assert.False(File.Exists(Permissions));
    }

    [Fact]
    public void If_one_list_cannot_be_written_the_other_is_not_replaced()
    {
        File.WriteAllText(Allowlist, "[{\"name\":\"Alex\"}]");
        File.WriteAllText(Permissions, "[]");
        Directory.CreateDirectory(Permissions + ".tmp"); // in the way of the new file
        Assert.ThrowsAny<Exception>(() => new WorldPlayers().Write(_dir, Backup));
        Assert.Equal("[{\"name\":\"Alex\"}]", File.ReadAllText(Allowlist));
    }

    [Fact]
    public void A_damaged_list_is_not_taken_for_an_empty_one()
    {
        File.WriteAllText(Allowlist, "[{");
        Assert.Throws<InvalidDataException>(() => WorldPlayers.Read(_dir, new Dictionary<string, string>(), new Dictionary<string, string>()));
    }

    [Fact]
    public void Players_are_noted_once_for_the_world_they_joined()
    {
        var joined = new Dictionary<string, List<string>>();
        Assert.True(WorldPlayers.NoteJoined(joined, @"C:\Server\worlds\One", "2535400000000001"));
        Assert.False(WorldPlayers.NoteJoined(joined, @"c:\server\worlds\one", "2535400000000001"));
        Assert.True(WorldPlayers.NoteJoined(joined, @"C:\Server\worlds\Two", "2535400000000001"));
        Assert.Equal(["2535400000000001"], WorldPlayers.JoinedIn(joined, @"C:\Server\worlds\ONE"));
        Assert.Empty(WorldPlayers.JoinedIn(joined, @"C:\Server\worlds\Three"));
    }

    [Fact]
    public void A_player_is_known_elsewhere_from_the_lists_or_joins_of_other_worlds_only()
    {
        const string here = @"C:\Server\worlds\One", other = @"C:\Server\worlds\Two";
        var worlds = new Dictionary<string, WorldPlayers>
        {
            [here] = new() { Permissions = [new("11111", "member")] },
            [other] = new() { Permissions = [new("22222", "member")], Allowlist = [new("Alex", "33333", false)] },
        };
        var joined = new Dictionary<string, List<string>> { [here] = ["11111", "44444"], [other] = ["44444"] };

        Assert.False(WorldPlayers.KnownElsewhere(worlds, joined, here, "11111"));
        foreach (var xuid in new[] { "22222", "33333", "44444" }) Assert.True(WorldPlayers.KnownElsewhere(worlds, joined, here, xuid));
        WorldPlayers.ForgetJoined(joined, other, "44444");
        Assert.False(WorldPlayers.KnownElsewhere(worlds, joined, here, "44444"));
    }

    [Fact]
    public void Worlds_are_found_by_folder_whatever_the_case()
    {
        var worlds = new Dictionary<string, WorldPlayers>();
        var first = new WorldPlayers();
        var second = new WorldPlayers();
        WorldPlayers.Keep(worlds, @"C:\Server\worlds\One", first);
        WorldPlayers.Keep(worlds, @"c:\server\worlds\ONE", second);
        Assert.Single(worlds);
        Assert.Same(second, WorldPlayers.Find(worlds, @"C:\Server\worlds\One"));
        Assert.Null(WorldPlayers.Find(worlds, @"C:\Server\worlds\Two"));
        Assert.True(WorldPlayers.Remove(worlds, @"C:\Server\worlds\one"));
        Assert.Empty(worlds);
    }
}
