using BdsManager;

namespace BdsManager.Tests;

[Collection("Language")]
public sealed class SettingsBackupsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bds-copies-").FullName;
    private string Server => Path.Combine(_root, "server");
    private string Copies => Path.Combine(_root, "backups");
    private static readonly Dictionary<string, string> Names = new() { ["2535400000000001"] = "Alex" };

    public SettingsBackupsTests() => Directory.CreateDirectory(Server);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Now(string file, string text) => File.WriteAllText(Path.Combine(Server, file), text);

    private void Save(string folder, string file, string text)
    {
        var path = Path.Combine(Copies, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static IEnumerable<(string, string, string)> Shown(SettingsRestorePlan plan) => plan.Changes.Select(c => (c.What, c.Now, c.After));

    private SettingsRestorePlan PlanFor(string folder, params string[] only) =>
        SettingsBackups.Plan(SettingsBackups.List(Copies).Single(b => Path.GetFileName(b.Folder) == folder), Server, Names, only.Length == 0 ? null : only.ToHashSet());

    [Fact]
    public void Copies_are_listed_newest_first_with_what_they_were_made_for()
    {
        Save("20261213-101627", "server.properties", "a=1");
        Save("20261213-101627", "permissions.json", "[]");
        Save("20261214-122612-permissions", "permissions.json", "[]");
        Save("20261215-000000-new-world", "other.txt", "no settings in it");
        Save("my own folder", "server.properties", "a=1");

        var list = SettingsBackups.List(Copies);

        Assert.Equal(["permissions", null], list.Select(b => b.Reason));
        Assert.Equal(new DateTime(2026, 12, 14, 12, 26, 12), list[0].Saved);
        Assert.Equal(["server.properties", "permissions.json"], list[1].Files);
        Assert.Empty(SettingsBackups.List(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void Server_settings_come_back_but_the_world_the_address_and_new_options_stay()
    {
        Now("server.properties", "# v2\ngamemode=creative\nlevel-name=Castle\nserver-port=19140\n# server-public-ip=\nnew-option=5\nmax-players=10\n");
        Save("20261214-000000-edit-world", "server.properties", "# v1\ngamemode=survival\nlevel-name=Island\nserver-port=19132\nserver-public-ip=203.0.113.10\nmax-players=10\n");

        var plan = PlanFor("20261214-000000-edit-world");

        Assert.Equal([("Game mode", "Creative", "Survival")], Shown(plan));
        Assert.Equal("Island", plan.World);
        Assert.True(plan.ServerMustStop);
        Assert.Equal("# v2\ngamemode=survival\nlevel-name=Castle\nserver-port=19140\n# server-public-ip=\nnew-option=5\nmax-players=10\n",
            System.Text.Encoding.UTF8.GetString(plan.Contents["server.properties"]));
    }

    [Fact]
    public void Players_are_named_and_the_server_can_stay_on()
    {
        Now("allowlist.json", """[{"name":"Steve","ignoresPlayerLimit":false},{"name":"Alex","ignoresPlayerLimit":true}]""");
        Now("permissions.json", """[{"xuid":"2535400000000001","permission":"operator"}]""");
        Save("20261214-000000", "allowlist.json", """[{"name":"Alex","ignoresPlayerLimit":false},{"name":"Noor"}]""");
        Save("20261214-000000", "permissions.json", """[{"xuid":"2535400000000002","permission":"visitor"}]""");

        var plan = PlanFor("20261214-000000");

        Assert.Equal(
        [
            ("Alex (permission)", "Operator", "Default"), ("XUID 2535400000000002 (permission)", "Default", "Visitor"),
            ("Alex (allowlist)", "On the list, ignores player limit", "On the list"), ("Noor (allowlist)", "Not on the list", "On the list"),
            ("Steve (allowlist)", "On the list", "Not on the list"),
        ], Shown(plan));
        Assert.False(plan.ServerMustStop);
    }

    [Fact]
    public void A_copy_that_is_the_same_or_damaged_has_nothing_to_restore_but_a_damaged_current_file_can_be_replaced()
    {
        Now("allowlist.json", "[ ]");
        Now("permissions.json", "{ oops");
        Now("packetlimitconfig.json", "limits");
        Save("20261214-000000", "allowlist.json", "[]");
        Save("20261214-000000", "packetlimitconfig.json", "limits");
        Assert.Empty(PlanFor("20261214-000000").Contents);

        Save("20261214-000001", "allowlist.json", "{ oops");
        Save("20261214-000001", "server.properties", "");
        Save("20261214-000001", "permissions.json", "[]");
        Save("20261214-000001", "packetlimitconfig.json", "other limits");
        Assert.Equal(["packetlimitconfig.json", "permissions.json"], PlanFor("20261214-000001").Contents.Keys.Order());
    }

    [Fact]
    public void Old_updates_keep_only_their_settings_and_the_oldest_copies_go()
    {
        for (var i = 1; i <= 4; i++)
        {
            Save($"2026121{i}-000000", "server.properties", "a=1");
            Save($"2026121{i}-000000", "bedrock_server.exe", "big");
            Save($"2026121{i}-000000", "behavior_packs/vanilla/manifest.json", "big");
            Save($"2026121{i}-000001-permissions", "permissions.json", "[]");
        }
        Save("my own folder", "big.bin", "mine");

        SettingsBackups.Prune(Copies, keepCopies: 6, keepUpdates: 2);

        Assert.Equal(6, SettingsBackups.List(Copies).Count);
        Assert.False(Directory.Exists(Path.Combine(Copies, "20261211-000001-permissions")));
        Assert.Equal(["server.properties"], Directory.GetFileSystemEntries(Path.Combine(Copies, "20261212-000000")).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(Copies, "20261213-000000", "behavior_packs", "vanilla", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(Copies, "my own folder", "big.bin")));
    }

    [Fact]
    public void Only_the_ticked_changes_are_made()
    {
        Now("server.properties", "gamemode=creative\ndifficulty=easy\nmax-players=10\n");
        Now("allowlist.json", """[{"name":"Steve"},{"name":"Alex","xuid":"2535400000000001","ignoresPlayerLimit":true}]""");
        Now("permissions.json", """[{"xuid":"2535400000000001","permission":"operator"},{"xuid":"2535400000000003","permission":"member"}]""");
        Save("20261214-000000", "server.properties", "gamemode=survival\ndifficulty=hard\nmax-players=20\nold-option=1\n");
        Save("20261214-000000", "allowlist.json", """[{"name":"Alex"},{"name":"Noor"}]""");
        Save("20261214-000000", "permissions.json", """[{"xuid":"2535400000000002","permission":"visitor"}]""");
        Assert.Equal(10, PlanFor("20261214-000000").Changes.Count);
        Assert.Equal(10, PlanFor("20261214-000000").Changes.DistinctBy(c => c.Id).Count());

        var plan = PlanFor("20261214-000000", "server.properties|difficulty", "allowlist.json|alex", "permissions.json|2535400000000001");

        Assert.Equal(["Alex (allowlist)", "Alex (permission)", "Difficulty"], plan.Changes.Select(c => c.What).Order());
        Assert.Equal("gamemode=creative\ndifficulty=hard\nmax-players=10\n", System.Text.Encoding.UTF8.GetString(plan.Contents["server.properties"]));
        Now("allowlist.json", System.Text.Encoding.UTF8.GetString(plan.Contents["allowlist.json"]));
        Now("permissions.json", System.Text.Encoding.UTF8.GetString(plan.Contents["permissions.json"]));
        Assert.Equal([new AllowlistEntry("Steve", null, false), new("Alex", "2535400000000001", false)], PlayerLists.ReadAllowlist(Path.Combine(Server, "allowlist.json")));
        Assert.Equal([new PermissionEntry("2535400000000003", "member")], PlayerLists.ReadPermissions(Path.Combine(Server, "permissions.json")));

        // Without a server setting ticked, the server can stay on.
        var players = PlanFor("20261214-000000", "allowlist.json|noor");
        Assert.Equal(["allowlist.json"], players.Contents.Keys);
        Assert.False(players.ServerMustStop);
    }
}
