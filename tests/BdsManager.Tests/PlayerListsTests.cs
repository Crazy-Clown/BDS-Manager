using BdsManager;

namespace BdsManager.Tests;

public sealed class PlayerListsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));

    public PlayerListsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string File(string name, string? content = null)
    {
        var path = Path.Combine(_root, name);
        if (content != null) System.IO.File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Reads_the_allowlist_bds_writes()
    {
        var path = File("allowlist.json", """
            [
              { "ignoresPlayerLimit": false, "name": "Steve", "xuid": "2535412345678901" },
              { "ignoresPlayerLimit": true, "name": "Alex" }
            ]
            """);

        var list = PlayerLists.ReadAllowlist(path);

        Assert.Equal([new AllowlistEntry("Steve", "2535412345678901", false), new AllowlistEntry("Alex", null, true)], list);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("  \n")]
    public void Missing_or_empty_allowlist_is_an_empty_list(string? content) =>
        Assert.Empty(PlayerLists.ReadAllowlist(File("allowlist.json", content)));

    [Fact]
    public void Damaged_file_is_reported_not_overwritten()
    {
        var path = File("allowlist.json", "[ { \"name\": ");

        Assert.Throws<InvalidDataException>(() => PlayerLists.ReadAllowlist(path));
    }

    [Fact]
    public void Writes_the_allowlist_in_bds_layout_and_backs_up_the_old_file()
    {
        var path = File("allowlist.json", "[]");
        var backup = Path.Combine(_root, "backup");

        PlayerLists.WriteAllowlist(path, [new AllowlistEntry("Steve", "123456789", false), new AllowlistEntry("Alex", null, true)], backup);

        var text = System.IO.File.ReadAllText(path);
        Assert.Contains("\"ignoresPlayerLimit\": false", text);
        Assert.Contains("\"name\": \"Steve\"", text);
        Assert.Contains("\"xuid\": \"123456789\"", text);
        Assert.DoesNotContain("null", text); // no xuid written for Alex
        Assert.Equal([new AllowlistEntry("Steve", "123456789", false), new AllowlistEntry("Alex", null, true)], PlayerLists.ReadAllowlist(path));
        Assert.Equal("[]", System.IO.File.ReadAllText(Path.Combine(backup, "allowlist.json")));
    }

    [Theory]
    [InlineData("", "Type the player's Xbox gamertag.")]
    [InlineData("steve", "steve is already on the allowlist.")]
    [InlineData("Bad\"Name", "A gamertag can't contain quotes, commas or backslashes.")]
    [InlineData("New Player 42", null)]
    public void Validates_gamertags(string name, string? problem) =>
        Assert.Equal(problem, PlayerLists.ValidateGamertag(name, [new AllowlistEntry("Steve", null, false)]));

    [Fact]
    public void Reads_and_writes_permissions()
    {
        var path = File("permissions.json", """
            [ { "permission": "operator", "xuid": "2535412345678901" }, { "permission": "Member", "xuid": "42424242" } ]
            """);

        var list = PlayerLists.ReadPermissions(path);
        Assert.Equal([new PermissionEntry("2535412345678901", "operator"), new PermissionEntry("42424242", "member")], list);

        list.Add(new PermissionEntry("99999", "visitor"));
        PlayerLists.WritePermissions(path, list, backupDir: null);

        Assert.Equal(3, PlayerLists.ReadPermissions(path).Count);
        Assert.Contains("\"permission\": \"visitor\"", System.IO.File.ReadAllText(path));
    }

    [Theory]
    [InlineData("[2026-12-13 10:00:00:123 INFO] Player connected: Steve, xuid: 2535412345678901", "Steve", "2535412345678901")]
    [InlineData("[2026-12-13 10:00:05:456 INFO] Player Spawned: Big Alex xuid: 2535499999999999, pfid: abc123", "Big Alex", "2535499999999999")]
    [InlineData("[2026-12-13 10:30:00:000 INFO] Player disconnected: Steve, xuid: 2535412345678901, pfid: abc", "Steve", "2535412345678901")]
    public void Recognises_players_in_server_output(string line, string name, string xuid) =>
        Assert.Equal((name, xuid), PlayerLists.ParsePlayerLine(line));

    [Fact]
    public void Ignores_other_output() => Assert.Null(PlayerLists.ParsePlayerLine("[INFO] Server started."));

    [Theory]
    [InlineData("2535412345678901", true)]
    [InlineData("12ab", false)]
    [InlineData("Steve", false)]
    public void Recognises_xuids(string text, bool expected) => Assert.Equal(expected, PlayerLists.IsXuid(text));

    [Theory]
    [InlineData("Steve", "Breaking server rules", "kick \"Steve\" Breaking server rules")]
    [InlineData("Player Name", "Breaking server rules", "kick \"Player Name\" Breaking server rules")]
    [InlineData("Steve", "", "kick \"Steve\"")]
    [InlineData("Steve", "   ", "kick \"Steve\"")]
    [InlineData("Steve", "  Griefing\r\nlist  spam ", "kick \"Steve\" Griefing list spam")]
    [InlineData("Ste\"ve", "x", "kick \"Steve\" x")]
    public void Builds_kick_commands(string player, string reason, string expected) =>
        Assert.Equal(expected, PlayerLists.KickCommand(player, reason));

    [Fact]
    public void Permissions_of_several_players_are_changed_at_once()
    {
        var entries = new List<PermissionEntry> { new("1", "operator"), new("2", "visitor"), new("8", "operator"), new("9", "visitor") };
        var changes = new Dictionary<string, string?> { ["1"] = PlayerLists.Member, ["2"] = PlayerLists.Member, ["3"] = PlayerLists.Member, ["8"] = null };
        Assert.True(PlayerLists.ChangePermissions(entries, changes));
        Assert.Equal([new("1", "member"), new("2", "member"), new("9", "visitor"), new("3", "member")], entries);
        Assert.False(PlayerLists.ChangePermissions(entries, changes));
    }

    [Fact]
    public void Allowlist_changes_are_made_together_and_keep_what_the_server_filled_in()
    {
        List<AllowlistEntry> entries = [new("Alex", "1", false), new("Steve", "2", false), new("Noor", null, false)];
        var changes = new Dictionary<string, AllowlistEntry?> { ["alex"] = new("Alex", null, true), ["Steve"] = null, ["Efe"] = new("Efe", null, false) };
        Assert.True(PlayerLists.ChangeAllowlist(entries, changes));
        Assert.Equal([new("Alex", "1", true), new("Noor", null, false), new("Efe", null, false)], entries);
        Assert.False(PlayerLists.ChangeAllowlist(entries, changes));
    }

    [Fact]
    public void The_player_limit_is_switched_for_several_players_together()
    {
        List<AllowlistEntry> entries = [new("Alex", null, true), new("Steve", null, false), new("Noor", null, false)];
        Assert.True(PlayerLists.ToggleIgnoresLimit(entries, ["alex", "Steve"])); // one of them doesn't have it: on for both
        Assert.Equal([true, true, false], entries.Select(e => e.IgnoresPlayerLimit));
        Assert.False(PlayerLists.ToggleIgnoresLimit(entries, ["Alex", "Steve"]));
        Assert.Equal([false, false, false], entries.Select(e => e.IgnoresPlayerLimit));
        Assert.Null(PlayerLists.ToggleIgnoresLimit(entries, ["Nobody"]));
    }

    [Fact]
    public void A_long_list_of_names_is_cut_short()
    {
        Assert.Equal("A, B, C", PlayerLists.NameList(["A", "B", "C"], 3));
        Assert.Equal("A, B and 2 more", PlayerLists.NameList(["A", "B", "C", "D"], 3));
    }
}
