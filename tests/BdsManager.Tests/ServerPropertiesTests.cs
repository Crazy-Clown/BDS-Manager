using BdsManager;

namespace BdsManager.Tests;

public sealed class ServerPropertiesTests
{
    private static readonly Dictionary<string, string> NewWorld = new()
    {
        ["level-name"] = "Island Run",
        ["level-seed"] = "-123456789",
    };

    [Fact]
    public void Replaces_values_and_keeps_comments_order_and_crlf()
    {
        var original = "server-name=My Server\r\n# The world folder\r\nlevel-name=Bedrock level\r\n" +
                       "    # Allowed values: Any string\r\nlevel-seed=\r\nmax-players=10\r\n";

        var result = ServerProperties.Apply(original, NewWorld);

        Assert.Equal("server-name=My Server\r\n# The world folder\r\nlevel-name=Island Run\r\n" +
                     "    # Allowed values: Any string\r\nlevel-seed=-123456789\r\nmax-players=10\r\n", result);
    }

    [Fact]
    public void Appends_missing_keys_with_file_line_endings()
    {
        var result = ServerProperties.Apply("server-name=My Server\n", NewWorld);

        Assert.Equal("server-name=My Server\nlevel-name=Island Run\nlevel-seed=-123456789\n", result);
    }

    [Fact]
    public void Commented_out_keys_are_not_treated_as_settings()
    {
        var result = ServerProperties.Apply("#level-name=Old\nlevel-name=Current\n", NewWorld);

        Assert.StartsWith("#level-name=Old\nlevel-name=Island Run\n", result);
    }

    [Fact]
    public void Blank_seed_is_written_as_empty_value()
    {
        var values = new Dictionary<string, string> { ["level-seed"] = "" };

        Assert.Equal("level-seed=\n", ServerProperties.Apply("level-seed=42\n", values));
    }

    [Fact]
    public void Update_backs_up_then_writes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "server.properties");
            File.WriteAllText(path, "level-name=Bedrock level\nlevel-seed=\n");

            var backup = ServerProperties.Update(path, NewWorld, Path.Combine(dir, "backup"));

            Assert.Equal("level-name=Bedrock level\nlevel-seed=\n", File.ReadAllText(backup));
            var values = ServerProperties.Read(path);
            Assert.Equal("Island Run", values["level-name"]);
            Assert.Equal("-123456789", values["level-seed"]);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Update_never_overwrites_an_existing_backup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "server.properties");
            var backups = Path.Combine(dir, "backup");
            File.WriteAllText(path, "server-udp-ports=1.1.1.1:19135-19155\n");
            var first = ServerProperties.Update(path, new Dictionary<string, string> { ["server-udp-ports"] = "2.2.2.2:19135-19155" }, backups);
            var second = ServerProperties.Update(path, new Dictionary<string, string> { ["server-udp-ports"] = "3.3.3.3:19135-19155" }, backups);

            Assert.NotEqual(first, second);
            Assert.Equal("server-udp-ports=1.1.1.1:19135-19155\n", File.ReadAllText(first));
            Assert.Equal("server-udp-ports=2.2.2.2:19135-19155\n", File.ReadAllText(second));
            Assert.Equal("server (2).properties", Path.GetFileName(second));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Island Run", true)]
    [InlineData("My World 2", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(" leading", false)]
    [InlineData("trailing.", false)]
    [InlineData("a/b", false)]
    [InlineData("what?", false)]
    [InlineData("CON", false)]
    public void World_name_validation(string name, bool valid) =>
        Assert.Equal(valid, WorldNames.Validate(name) == null);

    [Theory]
    [InlineData("", true)]
    [InlineData("-123456789", true)]
    [InlineData("glacier", true)]
    [InlineData("two\nlines", false)]
    public void Seed_validation(string seed, bool valid) =>
        Assert.Equal(valid, WorldNames.ValidateSeed(seed) == null);

    [Fact]
    public void Merge_takes_the_new_file_and_puts_the_users_settings_back()
    {
        const string mine = "# Old comment\nserver-name=My Server\nmax-players=25\nserver-public-ip=203.0.113.10\nold-setting=1\n";
        const string shipped = "server-name=Dedicated Server\n# New comment\n\nmax-players=10\n# server-public-ip=\n# Behind NAT.\nnew-feature=true\n";

        var merge = ServerProperties.Merge(mine, shipped)!;

        Assert.Equal("server-name=My Server\n# New comment\n\nmax-players=25\nserver-public-ip=203.0.113.10\n# Behind NAT.\nnew-feature=true\n\n" +
                     PropertiesMerge.KeptHeading + "\nold-setting=1\n", merge.Content);
        Assert.Equal(["new-feature=true"], merge.Added);
        Assert.Equal(["old-setting"], merge.NotInNewVersion);
        Assert.Equal(["server-name=My Server (default Dedicated Server)", "max-players=25 (default 10)"], merge.DifferentFromDefault);
    }

    [Fact]
    public void Merging_again_changes_nothing()
    {
        const string shipped = "a=1\r\n# b=\r\nc=3\r\n";
        var once = ServerProperties.Merge("a=9\nb=2\nz=0\n", shipped)!;

        Assert.Equal("a=9\r\nb=2\r\nc=3\r\n\r\n" + PropertiesMerge.KeptHeading + "\r\nz=0\r\n", once.Content);
        Assert.Equal(once.Content, ServerProperties.Merge(once.Content, shipped)!.Content);
    }

    [Fact]
    public void Merge_keeps_every_line_of_a_repeated_setting_and_blank_values() =>
        Assert.Equal("level-seed=\nserver-udp-ports=19135\nserver-udp-ports=19136\n",
            ServerProperties.Merge("server-udp-ports=19135\nserver-udp-ports=19136\nlevel-seed=\n", "level-seed=5\nserver-udp-ports=1\n")!.Content);

    [Fact]
    public void BDS_Manager_can_still_edit_a_merged_file()
    {
        var merged = ServerProperties.Merge("server-port=19140\n", "server-port=19132\n# server-public-ip=\nnew-feature=true\n")!.Content;

        Assert.Equal("server-port=19140\nserver-public-ip=203.0.113.10\nnew-feature=true\n",
            ServerProperties.Apply(merged, new Dictionary<string, string> { ["server-public-ip"] = "203.0.113.10" }));
    }

    [Theory]
    [InlineData("", "a=1\n")]
    [InlineData("just text\n", "a=1\n")]
    [InlineData("a=1\n", "")]
    public void Nothing_is_merged_when_a_file_has_no_settings(string mine, string shipped) =>
        Assert.Null(ServerProperties.Merge(mine, shipped));
}
