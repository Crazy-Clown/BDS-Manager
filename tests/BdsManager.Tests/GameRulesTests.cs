using BdsManager;

namespace BdsManager.Tests;

public sealed class GameRulesTests
{
    private static GameRule Rule(string id) => GameRules.All().Single(r => r.Id == id);

    [Fact]
    public void Every_rule_is_listed_once_and_its_values_fit()
    {
        var rules = GameRules.All();
        Assert.Equal(40, rules.Count);
        Assert.Equal(rules.Count, rules.Select(r => r.Id).Distinct().Count());
        Assert.All(rules, r =>
        {
            Assert.Equal(r.Id.ToLowerInvariant(), r.Id); // as level.dat has them
            Assert.InRange(r.Default!.Value, r.Minimum, r.Maximum);
            Assert.All(r.Presets, p => Assert.InRange(p.Value, r.Minimum, r.Maximum));
        });
    }

    [Theory]
    [InlineData("pvp", 0, "gamerule pvp false")]
    [InlineData("pvp", 1, "gamerule pvp true")]
    [InlineData("randomtickspeed", 20, "gamerule randomtickspeed 20")]
    [InlineData("playerwaypoints", 1, "gamerule playerwaypoints everyone")] // it takes no numbers
    [InlineData("playerwaypoints", 0, "gamerule playerwaypoints off")]
    public void Commands_are_as_the_server_takes_them(string id, long value, string command) => Assert.Equal(command, Rule(id).Command(value));

    [Fact]
    public void The_list_of_values_is_read()
    {
        var reply = GameRules.Parse("[2026-12-16 12:00:00:000 INFO] pvp = true, doFireTick = false, randomtickspeed = 3, somethingnew = 12", out var values, out var rule);
        Assert.Equal(RuleReply.Values, reply);
        Assert.Null(rule);
        Assert.Equal(new Dictionary<string, long> { ["pvp"] = 1, ["dofiretick"] = 0, ["randomtickspeed"] = 3, ["somethingnew"] = 12 }, values);
    }

    /// <summary>What server 1.26.71.1 answered to "gamerule" in a new world: every rule is known, with the right default.</summary>
    [Fact]
    public void The_real_list_has_the_rules_and_defaults_of_the_page()
    {
        GameRules.Parse("[2026-12-16 15:40:00:000 INFO] commandBlockOutput = true, doDayLightCycle = true, doEntityDrops = true, doFireTick = true, recipesUnlock = true, " +
            "doLimitedCrafting = false, doMobLoot = true, doMobSpawning = true, doTileDrops = true, doWeatherCycle = true, drowningDamage = true, fallDamage = true, " +
            "fireDamage = true, keepInventory = false, mobGriefing = true, pvp = true, showCoordinates = false, playerWaypoints = everyone, locatorbar = true, " +
            "showDaysPlayed = false, naturalRegeneration = true, tntExplodes = true, sendCommandFeedback = true, maxCommandChainLength = 65535, doInsomnia = true, " +
            "commandBlocksEnabled = true, randomTickSpeed = 1, doImmediateRespawn = false, showDeathMessages = true, functionCommandLimit = 10000, spawnRadius = 10, " +
            "showTags = true, freezeDamage = true, respawnBlocksExplode = true, showBorderEffect = true, showRecipeMessages = true, playersSleepingPercentage = 100, " +
            "projectilesCanBreakBlocks = true, tntExplosionDropDecay = false, invisibleArmor = false", out var values, out _);
        Assert.Equal(GameRules.All().ToDictionary(r => r.Id, r => r.Default!.Value).OrderBy(r => r.Key), values.OrderBy(v => v.Key));
    }

    [Fact]
    public void An_update_gives_the_new_value()
    {
        Assert.Equal(RuleReply.Updated, GameRules.Parse("Game rule keepInventory has been updated to true", out var values, out var rule));
        Assert.Equal("keepinventory", rule);
        Assert.Equal(1, values["keepinventory"]);
    }

    [Theory]
    [InlineData("[2026-12-16 12:00:00:000 ERROR] Invalid type used for game rule 'pvp'", RuleReply.Refused, "pvp")]
    [InlineData("Only server owners can change 'commandblocksenabled'", RuleReply.Refused, "commandblocksenabled")]
    [InlineData("No game rule called 'locatorbar' is available", RuleReply.NoSuchRule, "locatorbar")]
    [InlineData("Game rule 'pvp' can only be used if cheats are enabled in this world.", RuleReply.CheatsOff, "pvp")]
    [InlineData("The number you have entered (4097) is too big, it must be at most 4096", RuleReply.Refused, null)]
    [InlineData("Syntax error: Unexpected \"1\": at \"waypoints >>1<<\"", RuleReply.Refused, null)]
    [InlineData("Invalid value for playerWaypoints.", RuleReply.Refused, "playerwaypoints")]
    [InlineData("Cheats aren't enabled in this world.", RuleReply.CheatsOff, null)]
    public void Refusals_name_the_rule(string line, object reply, string? rule)
    {
        Assert.Equal((RuleReply)reply, GameRules.Parse(line, out var values, out var about));
        Assert.Equal(rule, about);
        Assert.Empty(values);
    }

    [Theory]
    [InlineData("[2026-12-16 12:00:00:000 INFO] Server started.")]
    [InlineData("[2026-12-16 12:00:00:000 INFO] opening worlds/pvp/db")]
    [InlineData("level = 5, other = true")]
    public void Other_lines_say_nothing(string line) => Assert.Equal(RuleReply.None, GameRules.Parse(line, out _, out _));

    [Fact]
    public void A_message_is_shown_without_the_time() =>
        Assert.Equal("No game rule called 'x' is available", GameRules.Message("[2026-12-16 12:00:00:000 ERROR] No game rule called 'x' is available"));

    [Theory]
    [InlineData("fire", "firedamage", "dofiretick")] // both names start with it
    [InlineData("FALL dam", "falldamage", null)]
    [InlineData("sleep", "playerssleepingpercentage", null)]
    [InlineData("tiledrops", "dotiledrops", null)] // by the id
    [InlineData("creeper", "mobgriefing", null)]   // by the description
    public void Search_finds_rules_while_typing(string search, string first, string? second)
    {
        var found = GameRules.Search(GameRules.All(), search).Select(r => r.Id).ToList();
        Assert.Equal(first, found[0]);
        if (second != null) Assert.Equal(second, found[1]);
    }

    [Fact]
    public void Changed_rules_start_with_the_one_that_silences_the_server()
    {
        var values = new Dictionary<string, long> { ["keepinventory"] = 1, ["pvp"] = 1, ["randomtickspeed"] = 3, ["sendcommandfeedback"] = 0, ["new"] = 5 };
        var rules = GameRules.All().Append(GameRules.Unknown("new", isNumber: true));
        Assert.Equal(["sendcommandfeedback", "keepinventory", "randomtickspeed"], GameRules.Changed(rules, values).Select(r => r.Id));
    }

    [Fact]
    public void Search_puts_names_before_descriptions()
    {
        var found = GameRules.Search(GameRules.All(), "damage").Select(r => r.Id).ToList();
        Assert.Equal(["falldamage", "firedamage", "freezedamage", "drowningdamage", "invisiblearmor"], found); // the last one only by its description
        Assert.Equal(GameRules.All().Count, GameRules.Search(GameRules.All(), "  ").Count());
        Assert.Empty(GameRules.Search(GameRules.All(), "xyzzy"));
    }

    [Fact]
    public void A_world_without_a_readable_level_dat_has_no_rules()
    {
        var folder = Directory.CreateTempSubdirectory("bds-rules-").FullName;
        try
        {
            Assert.Empty(GameRules.FromWorld(folder));
            File.WriteAllBytes(Path.Combine(folder, "level.dat"), [1, 2, 3]);
            Assert.Empty(GameRules.FromWorld(folder));

            // 8 bytes of header, then a compound with a byte "pvp" = 0, an int "randomtickspeed" = 3 and a byte "other" = 1.
            byte[] Name(string text) => [(byte)text.Length, 0, .. text.Select(c => (byte)c)];
            byte[] level = [10, 0, 0, 0, 0, 0, 0, 0, 10, 0, 0, 1, .. Name("pvp"), 0, 3, .. Name("randomtickspeed"), 3, 0, 0, 0, 1, .. Name("other"), 1, 0];
            File.WriteAllBytes(Path.Combine(folder, "level.dat"), level);
            Assert.Equal(new Dictionary<string, long> { ["pvp"] = 0, ["randomtickspeed"] = 3 }, GameRules.FromWorld(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
