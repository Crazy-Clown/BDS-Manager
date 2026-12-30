namespace BdsManager.Tests;

/// <summary>BDS Manager was copied to another folder, and the old one is still there.</summary>
public sealed class AppMoveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"bdsm-move-{Guid.NewGuid():N}");
    private readonly DateTime _then = DateTime.UtcNow.AddHours(-2);
    private string Old => Path.Combine(_root, "old");
    private string New => Path.Combine(_root, "new");

    public AppMoveTests()
    {
        foreach (var app in new[] { Old, New })
        {
            var server = Path.Combine(app, "Instances", "BDS");
            Directory.CreateDirectory(Path.Combine(server, "worlds", "My World", "db"));
            File.WriteAllText(Path.Combine(app, "BDS-Manager.exe"), "");
            foreach (var file in new[] { ServerInstaller.ServerExe, "server.properties", @"worlds\My World\db\1.ldb" })
            {
                File.WriteAllText(Path.Combine(server, file), "copied");
                File.SetLastWriteTimeUtc(Path.Combine(server, file), _then);
            }
        }
    }

    public void Dispose() => Directory.Delete(_root, true);

    private Instance Bds => new() { Name = "BDS", Folder = Path.Combine(Old, "Instances", "BDS"), LastOpened = DateTime.Now };

    private static string World(string app) => Path.Combine(app, "Instances", "BDS", "worlds", "My World", "db", "1.ldb");

    [Fact]
    public void A_copy_that_still_uses_the_old_folder_is_noticed()
    {
        var found = AppMove.Find([Bds, new Instance { Name = "BDS (2)", Folder = Path.Combine(New, "Instances", "BDS") }], New, []);
        Assert.Equal(Old, found!.Value.Old, ignoreCase: true);
        var server = Assert.Single(found.Value.Servers);
        Assert.Equal(Path.Combine(New, "Instances", "BDS"), server.Here);
        Assert.False(server.OldIsNewer);

        File.WriteAllText(World(Old), "played");
        Assert.True(AppMove.Find([Bds], New, [])!.Value.Servers[0].OldIsNewer);
    }

    [Fact]
    public void What_is_no_copy_is_left_alone()
    {
        Assert.Null(AppMove.Find([Bds], Old, []));  // it is in its own folder
        Assert.Null(AppMove.Find([Bds], New, [Old])); // the user said so
        Assert.Null(AppMove.Find([Bds, new Instance { Name = "Other", Folder = Path.Combine(New, "Instances", "BDS"), LastOpened = DateTime.Now }], New, [])); // a server of its own
        File.Delete(Path.Combine(New, "Instances", "BDS", ServerInstaller.ServerExe));
        Assert.Null(AppMove.Find([Bds], New, [])); // it didn't come along
        Assert.Null(AppMove.Find([new Instance { Name = "x", Folder = Path.Combine(_root, "elsewhere", "x") }], New, []));
    }

    [Fact]
    public void The_newer_world_is_brought_over_and_both_others_are_kept()
    {
        File.WriteAllText(World(Old), "played");
        var server = AppMove.Find([Bds], New, [])!.Value.Servers[0];
        var kept = AppMove.BringOver(server, Path.Combine(New, "Data", "replaced-servers"), null, CancellationToken.None);
        Assert.Equal("played", File.ReadAllText(World(New)));
        Assert.Equal("played", File.ReadAllText(World(Old)));
        Assert.Equal("copied", File.ReadAllText(Path.Combine(kept, "worlds", "My World", "db", "1.ldb")));
        Assert.Equal(["BDS"], Directory.GetDirectories(Path.Combine(New, "Instances")).Select(Path.GetFileName));
        Assert.False(AppMove.Find([Bds], New, [])!.Value.Servers[0].OldIsNewer);
    }

    [Fact]
    public void A_copy_that_is_cancelled_or_fails_changes_nothing()
    {
        File.WriteAllText(World(Old), "played");
        var server = AppMove.Find([Bds], New, [])!.Value.Servers[0];
        var aside = Path.Combine(New, "Data", "replaced-servers");
        Assert.ThrowsAny<OperationCanceledException>(() => AppMove.BringOver(server, aside, null, new CancellationToken(true)));
        using (new FileStream(World(Old), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // still in use
            Assert.Throws<IOException>(() => AppMove.BringOver(server, aside, null, CancellationToken.None));
        Assert.Equal("copied", File.ReadAllText(World(New)));
        Assert.False(Directory.Exists(aside));
        Assert.Equal(["BDS"], Directory.GetDirectories(Path.Combine(New, "Instances")).Select(Path.GetFileName));
    }
}
