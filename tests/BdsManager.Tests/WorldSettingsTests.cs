using BdsManager;

namespace BdsManager.Tests;

public sealed class WorldSettingsTests
{
    private static readonly string Island = Path.Combine(Path.GetTempPath(), "worlds", "Island");
    private static readonly string Castle = Path.Combine(Path.GetTempPath(), "worlds", "Castle");

    [Fact]
    public void Each_world_gets_its_own_settings_back_and_the_rest_is_shared()
    {
        var worlds = new Dictionary<string, Dictionary<string, string>>();
        WorldSettings.Remember(worlds, Island, new Dictionary<string, string>
            { ["gamemode"] = "creative", ["allow-cheats"] = "true", ["difficulty"] = "hard", ["server-port"] = "19140", ["max-players"] = "5", ["allow-list"] = "true" });
        WorldSettings.Remember(worlds, Castle, new Dictionary<string, string> { ["gamemode"] = "survival" });

        var own = WorldSettings.Recall(worlds, Island)!;
        Assert.Equal(["allow-cheats", "difficulty", "gamemode"], own.Keys.Order());
        Assert.Equal("creative", own["gamemode"]);
        Assert.Equal("survival", WorldSettings.Recall(worlds, Castle)!["gamemode"]);
    }

    [Fact]
    public void A_world_is_found_whatever_the_case_of_its_name_and_noted_once()
    {
        var worlds = new Dictionary<string, Dictionary<string, string>>();
        Assert.True(WorldSettings.Remember(worlds, Island, new Dictionary<string, string> { ["gamemode"] = "creative" }));
        Assert.False(WorldSettings.Remember(worlds, Island.ToUpperInvariant(), new Dictionary<string, string> { ["gamemode"] = "creative" }));
        Assert.True(WorldSettings.Remember(worlds, Island.ToUpperInvariant(), new Dictionary<string, string> { ["gamemode"] = "adventure" }));
        Assert.Single(worlds);
        Assert.Equal("adventure", WorldSettings.Recall(worlds, Island)!["gamemode"]);
    }

    [Fact]
    public void A_world_never_noted_has_no_settings_and_unusable_values_are_left_out()
    {
        var worlds = new Dictionary<string, Dictionary<string, string>>();
        Assert.Null(WorldSettings.Recall(worlds, Island));
        Assert.False(WorldSettings.Remember(worlds, Island, new Dictionary<string, string> { ["gamemode"] = " ", ["server-port"] = "1" }));
        worlds[Island] = new() { ["gamemode"] = "creative\nserver-port=1", ["server-port"] = "1" };
        Assert.Null(WorldSettings.Recall(worlds, Island));
    }

    [Fact]
    public void They_are_saved_with_the_settings_of_the_app()
    {
        var settings = new AppSettings();
        WorldSettings.Remember(settings.WorldSettings, Island, new Dictionary<string, string> { ["difficulty"] = "hard" });
        var read = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Assert.Equal("hard", WorldSettings.Recall(read.WorldSettings, Island)!["difficulty"]);
        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.WorldSettings); // settings of an older version
    }
}
