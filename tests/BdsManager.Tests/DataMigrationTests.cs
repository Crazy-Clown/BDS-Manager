using BdsManager;

namespace BdsManager.Tests;

public sealed class DataMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string Old => Path.Combine(_root, "LocalAppData", "BDS Manager");
    private string New => Path.Combine(_root, "App", "Data");

    public DataMigrationTests()
    {
        Directory.CreateDirectory(Path.Combine(Old, "downloads"));
        Directory.CreateDirectory(Path.Combine(Old, "backups", "20261213-101010"));
        File.WriteAllText(Path.Combine(Old, "settings.json"), "{\"ServerDirectory\":\"D:\\\\MinecraftServer\"}");
        File.WriteAllText(Path.Combine(Old, "downloads", "bedrock-server-1.26.70.3.zip"), "zip");
        File.WriteAllText(Path.Combine(Old, "backups", "20261213-101010", "server.properties"), "level-name=Test2");
        File.WriteAllText(Path.Combine(Old, "settings.json.tmp"), "half-written");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Copies_every_file_and_folder_and_leaves_the_old_folder_alone()
    {
        var copied = DataMigration.CopyMissing(Old, New);

        Assert.Equal(3, copied);
        Assert.Equal("{\"ServerDirectory\":\"D:\\\\MinecraftServer\"}", File.ReadAllText(Path.Combine(New, "settings.json")));
        Assert.True(File.Exists(Path.Combine(New, "downloads", "bedrock-server-1.26.70.3.zip")));
        Assert.Equal("level-name=Test2", File.ReadAllText(Path.Combine(New, "backups", "20261213-101010", "server.properties")));
        Assert.False(File.Exists(Path.Combine(New, "settings.json.tmp")));
        Assert.True(File.Exists(Path.Combine(Old, "settings.json"))); // the old folder is untouched
    }

    [Fact]
    public void Never_overwrites_a_file_already_in_the_new_folder()
    {
        Directory.CreateDirectory(New);
        File.WriteAllText(Path.Combine(New, "settings.json"), "newer");

        var copied = DataMigration.CopyMissing(Old, New);

        Assert.Equal(2, copied);
        Assert.Equal("newer", File.ReadAllText(Path.Combine(New, "settings.json")));
    }

    [Fact]
    public void Does_nothing_when_there_is_no_old_folder_or_it_is_the_same_folder()
    {
        Assert.Equal(0, DataMigration.CopyMissing(Path.Combine(_root, "missing"), New));
        Assert.Equal(0, DataMigration.CopyMissing(Old, Old + "\\"));
    }
}
