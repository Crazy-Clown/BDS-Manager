using BdsManager;

namespace BdsManager.Tests;

public sealed class NewWorldsTests : IDisposable
{
    private readonly string _worlds = Path.Combine(Path.GetTempPath(), "bds-new-worlds-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_worlds)) Directory.Delete(_worlds, recursive: true); }

    [Fact]
    public void Any_number_of_new_worlds_wait_until_the_server_creates_them()
    {
        var waiting = new Dictionary<string, NewWorld>();
        NewWorlds.Add(waiting, Path.Combine(_worlds, "Island"), new NewWorld { Seed = "42" });
        NewWorlds.Add(waiting, Path.Combine(_worlds, "Castle"), new NewWorld());
        NewWorlds.Add(waiting, Path.Combine(_worlds, "..", "another-server", "Desert"), new NewWorld());
        Assert.Equal(["Castle", "Island"], NewWorlds.Names(waiting, _worlds).Order());
        Assert.Equal("42", NewWorlds.Find(waiting, Path.Combine(_worlds, "ISLAND"))!.Seed);

        AddonPacks.CreateWorldLists(Path.Combine(_worlds, "Island")); // only pack lists: still waiting
        Assert.False(NewWorlds.RemoveCreated(waiting));
        File.WriteAllText(Path.Combine(_worlds, "Island", "level.dat"), "");
        Assert.True(NewWorlds.RemoveCreated(waiting));
        Assert.Equal(["Castle"], NewWorlds.Names(waiting, _worlds));

        Assert.True(NewWorlds.Remove(waiting, Path.Combine(_worlds, "castle")));
        Assert.Empty(NewWorlds.Names(waiting, _worlds));
    }

    [Fact]
    public void Only_shared_settings_that_were_changed_wait_with_the_world()
    {
        var current = new Dictionary<string, string> { ["server-name"] = "Home", ["max-players"] = "10", ["gamemode"] = "survival" };
        var chosen = new Dictionary<string, string> { ["server-name"] = "Home", ["max-players"] = "20", ["gamemode"] = "creative", ["level-seed"] = "1" };
        Assert.Equal(new Dictionary<string, string> { ["max-players"] = "20" }, NewWorlds.SharedChanges(chosen, current));
    }

    [Fact]
    public void Waiting_worlds_survive_a_restart()
    {
        var settings = new AppSettings();
        NewWorlds.Add(settings.NewWorlds, Path.Combine(_worlds, "Island"), new NewWorld { Seed = "42", Shared = { ["max-players"] = "20" }, UdpPorts = "19135-19155" });
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        var world = NewWorlds.Find(back.NewWorlds, Path.Combine(_worlds, "Island"))!;
        Assert.Equal(("42", "20", "19135-19155"), (world.Seed, world.Shared["max-players"], world.UdpPorts));
    }
}
