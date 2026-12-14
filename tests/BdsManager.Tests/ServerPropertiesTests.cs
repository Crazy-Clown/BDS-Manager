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
}
