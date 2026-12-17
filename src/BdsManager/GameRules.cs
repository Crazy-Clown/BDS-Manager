using System.Globalization;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>Where a rule is listed on the Game Rules page.</summary>
internal enum RuleKind { Players, Mobs, World, Display, Commands, Other }

/// <summary>A game rule of Bedrock. Switches have the values 0 and 1, which is also how level.dat has them.</summary>
/// <param name="Presets">Useful numbers, each with a short explanation.</param>
internal sealed record GameRule(string Id, RuleKind Kind, string Name, string Description, long? Default, bool IsNumber = false,
    long Minimum = 0, long Maximum = 1, params (long Value, string Meaning)[] Presets)
{
    /// <summary>The words for the two values of a switch.</summary>
    public (string On, string Off) Words { get; init; } = ("true", "false");

    /// <summary>The value as the server writes it.</summary>
    public string Text(long value) => IsNumber ? value.ToString(CultureInfo.InvariantCulture) : value != 0 ? Words.On : Words.Off;

    /// <summary>The command that sets the rule.</summary>
    public string Command(long value) => $"gamerule {Id} {Text(value)}";
}

/// <summary>What a line of the server says about game rules.</summary>
internal enum RuleReply { None, Values, Updated, Refused, NoSuchRule, CheatsOff }

/// <summary>The game rules the app knows, and the server's answers to the "gamerule" command.</summary>
internal static partial class GameRules
{
    /// <summary>Every known rule, in the order of the page, in the chosen language.</summary>
    public static IReadOnlyList<GameRule> All() =>
    [
        new("keepinventory", RuleKind.Players, T("Keep Inventory"), T("Players keep their items and experience when they die."), 0),
        new("pvp", RuleKind.Players, T("Player vs Player (PvP)"), T("Players can fight and hurt each other."), 1),
        new("naturalregeneration", RuleKind.Players, T("Natural Regeneration"), T("Players regain health by themselves while their hunger bar is full enough."), 1),
        new("doimmediaterespawn", RuleKind.Players, T("Immediate Respawn"), T("Players respawn at once, without the death screen."), 0),
        new("falldamage", RuleKind.Players, T("Fall Damage"), T("Players take damage when they fall."), 1),
        new("firedamage", RuleKind.Players, T("Fire & Lava Damage"), T("Players take damage in fire, lava and campfires, and on magma blocks."), 1),
        new("freezedamage", RuleKind.Players, T("Freeze Damage"), T("Players take damage inside powder snow."), 1),
        new("drowningdamage", RuleKind.Players, T("Drowning Damage"), T("Players take damage when they run out of air under water."), 1),
        new("playerssleepingpercentage", RuleKind.Players, T("Players Sleeping Percentage"),
            T("How many of the players must sleep to skip the night, in percent. 0 means one player is enough; above 100 the night can't be skipped."),
            100, true, 0, 101, (0, T("1 Player")), (50, T("Half")), (100, T("All")), (101, T("Off"))),
        new("spawnradius", RuleKind.Players, T("Spawn Radius"),
            T("How many blocks away from the world spawn players can appear when they first join, or die without a bed."),
            10, true, 0, 128, (0, T("Exact")), (10, T("Default"))),
        new("dolimitedcrafting", RuleKind.Players, T("Limited Crafting"), T("Players can only craft recipes they have unlocked."), 0),
        new("recipesunlock", RuleKind.Players, T("Unlock Recipes"), T("Recipes appear in the recipe book only after they are unlocked by collecting ingredients."), 1),

        new("domobspawning", RuleKind.Mobs, T("Mob Spawning"), T("Mobs spawn naturally."), 1),
        new("domobloot", RuleKind.Mobs, T("Mob Loot"), T("Mobs drop items and experience orbs."), 1),
        new("mobgriefing", RuleKind.Mobs, T("Mob Griefing"),
            T("Mobs such as creepers, endermen, zombies, ghasts, withers, sheep, rabbits and villagers can change blocks and pick up items."), 1),
        new("doinsomnia", RuleKind.Mobs, T("Phantoms (Insomnia)"), T("Phantoms can spawn at night."), 1),

        new("dodaylightcycle", RuleKind.World, T("Daylight Cycle"), T("The time of day and the moon's phases move on."), 1),
        new("doweathercycle", RuleKind.World, T("Weather Cycle"), T("The weather changes by itself."), 1),
        new("dofiretick", RuleKind.World, T("Fire Spread & Tick"), T("Fire spreads, and goes out by itself."), 1),
        new("randomtickspeed", RuleKind.World, T("Random Tick Speed"),
            T("How often random block changes happen, such as plants growing and leaves decaying. High numbers can slow the server down."),
            1, true, 0, 4096, (0, T("Freeze")), (1, T("Default")), (3, T("Fast")), (20, T("Turbo"))),
        new("tntexplodes", RuleKind.World, T("TNT Explodes"), T("TNT can be lit and explodes."), 1),
        new("tntexplosiondropdecay", RuleKind.World, T("TNT Drop Decay"), T("Some of the blocks destroyed by TNT drop nothing."), 0),
        new("respawnblocksexplode", RuleKind.World, T("Beds & Respawn Anchors Explode"), T("Beds and respawn anchors explode when they are used in the wrong dimension."), 1),
        new("projectilescanbreakblocks", RuleKind.World, T("Projectiles Break Blocks"), T("Projectiles can break blocks such as chorus flowers and pointed dripstone."), 1),
        new("dotiledrops", RuleKind.World, T("Block Drops"), T("Blocks drop items when they are broken."), 1),
        new("doentitydrops", RuleKind.World, T("Entity Drops"), T("Things that aren't mobs, such as minecarts and item frames, drop items when they are broken."), 1),

        new("showcoordinates", RuleKind.Display, T("Show Coordinates"), T("Players see their coordinates on the screen."), 0),
        new("showdaysplayed", RuleKind.Display, T("Show Days Played"), T("Players see how many in-game days have been played."), 0),
        new(LocatorBar, RuleKind.Display, T("Locator Bar"), T("Players see the locator bar, which shows where the others are."), 1),
        new(PlayerWaypoints, RuleKind.Display, T("Player Waypoints"), T("All other players are shown on the locator bar."), 1) { Words = ("everyone", "off") },
        new("invisiblearmor", RuleKind.Players, T("Invisible Armor"), T("Players can hide the armor they are wearing with the eye button in their inventory. It shows again for 5 seconds after they take damage. Elytra, mob heads and carved pumpkins always stay visible."), 0),
        new("showdeathmessages", RuleKind.Display, T("Death Messages"), T("The chat says when and how a player died."), 1),
        new("showrecipemessages", RuleKind.Display, T("Recipe Messages"), T("Players get a message when they unlock new recipes."), 1),
        new("showtags", RuleKind.Display, T("Item Tags"), T("Items show their \"Can place on\" and \"Can destroy\" lists."), 1),
        new("showbordereffect", RuleKind.Display, T("Border Effect"), T("Border blocks give off red particles."), 1),

        new("commandblocksenabled", RuleKind.Commands, T("Command Blocks"), T("Command blocks work in this world."), 1),
        new("commandblockoutput", RuleKind.Commands, T("Command Block Output"), T("Operators are told when a command block runs a command."), 1),
        new("sendcommandfeedback", RuleKind.Commands, T("Command Feedback"), T("The result of a player's command is shown in the chat."), 1),
        new("functioncommandlimit", RuleKind.Commands, T("Function Command Limit"), T("The most commands one /function can run. 10000 is the highest."), 10000, true, 0, 10000, (10000, T("Default"))),
        new("maxcommandchainlength", RuleKind.Commands, T("Command Chain Length"), T("The longest chain of command blocks that can run in one tick."), 65535, true, 0, int.MaxValue, (65535, T("Default"))),
    ];

    /// <summary>
    /// Took the place of "locatorbar" in newer servers, so it is only shown where the server or the world has it. Server 1.26.71
    /// still lists "locatorbar", but doesn't take it as a command any more.
    /// </summary>
    public const string PlayerWaypoints = "playerwaypoints", LocatorBar = "locatorbar";

    /// <summary>Rules that aren't in every version of the server.</summary>
    public static bool IsNew(string id) => id is PlayerWaypoints or "invisiblearmor";

    /// <summary>
    /// The rules whose value isn't the default. "sendcommandfeedback" comes first: while it is off, the server changes rules
    /// without confirming it.
    /// </summary>
    public static IEnumerable<GameRule> Changed(IEnumerable<GameRule> rules, IReadOnlyDictionary<string, long> values) =>
        rules.Where(r => r.Default is { } normal && values.TryGetValue(r.Id, out var value) && value != normal).OrderBy(r => r.Id != "sendcommandfeedback");

    /// <summary>A rule this version of BDS Manager doesn't know, as the server listed it.</summary>
    public static GameRule Unknown(string id, bool isNumber) =>
        new(id, RuleKind.Other, id, T("BDS Manager has no description for this game rule."), null, isNumber, isNumber ? int.MinValue : 0, isNumber ? int.MaxValue : 1);

    /// <summary>
    /// The rules that have every word of the search in their name, id or description: those with it in the name first, then the id.
    /// The order stays the same otherwise.
    /// </summary>
    public static IEnumerable<GameRule> Search(IEnumerable<GameRule> rules, string search) => Search(rules, search, r => (r.Name, r.Id, r.Description));

    /// <summary>The same for anything with a name, an id and a description.</summary>
    public static IEnumerable<TItem> Search<TItem>(IEnumerable<TItem> rules, string search, Func<TItem, (string Name, string Id, string Description)> about)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return rules;
        return rules.Select(rule => (Rule: rule, Place: Place(rule))).Where(r => r.Place >= 0).OrderBy(r => r.Place).Select(r => r.Rule);

        int Place(TItem item)
        {
            var rule = about(item);
            if (words.All(w => Has(rule.Name, w))) return rule.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) ? 0 : 1;
            if (words.All(w => Has(rule.Name, w) || Has(rule.Id, w))) return 2;
            return words.All(w => Has(rule.Name, w) || Has(rule.Id, w) || Has(rule.Description, w)) ? 3 : -1;
        }
        // Without accents and capitals: "regeneration" finds "Régénération".
        static bool Has(string text, string word) =>
            CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    // ───────────────────────────── The server's answers ─────────────────────────────

    /// <summary>
    /// Reads a line of the server's console. "Game rule pvp has been updated to false" is an update; "pvp = true, showtags = true, …"
    /// are values; the rest are refusals, with the rule they are about if the line names it ("The number you have entered (129) is too big,
    /// it must be at most 128" doesn't).
    /// </summary>
    public static RuleReply Parse(string line, out IReadOnlyDictionary<string, long> values, out string? rule)
    {
        values = new Dictionary<string, long>();
        rule = null;
        if (UpdatedLine().Match(line) is { Success: true } updated)
        {
            rule = updated.Groups["id"].Value.ToLowerInvariant();
            if (Number(updated.Groups["value"].Value) is { } value) values = new Dictionary<string, long> { [rule] = value };
            return RuleReply.Updated;
        }
        if (RefusedLine().Match(line) is { Success: true } refused)
        {
            rule = refused.Groups["id"].Value.ToLowerInvariant();
            return refused.Groups["cheats"].Success ? RuleReply.CheatsOff : refused.Groups["none"].Success ? RuleReply.NoSuchRule : RuleReply.Refused;
        }
        if (line.Contains("Invalid value for playerWaypoints", StringComparison.OrdinalIgnoreCase))
        {
            rule = PlayerWaypoints;
            return RuleReply.Refused;
        }
        if (RefusedValueLine().IsMatch(line)) return RuleReply.Refused;
        if (line.Contains("Cheats aren't enabled in this world", StringComparison.OrdinalIgnoreCase)) return RuleReply.CheatsOff;

        var found = new Dictionary<string, long>();
        foreach (Match pair in ValuePair().Matches(line))
            if (Number(pair.Groups["value"].Value) is { } value) found[pair.Groups["id"].Value.ToLowerInvariant()] = value;
        if (!found.Keys.Any(KnownIds.Contains)) return RuleReply.None; // another line with an "=" in it
        values = found;
        return RuleReply.Values;
    }

    /// <summary>True if the line gives this rule as true or false.</summary>
    public static bool IsSwitch(string line, string id) => Regex.IsMatch(line, $@"\b{id}\s*=\s*(true|false)\b", RegexOptions.IgnoreCase);

    /// <summary>The server's own words, without the time in front.</summary>
    public static string Message(string line) => LinePrefix().Replace(line, "").Trim();

    /// <summary>The rules as they are stored in a world's level.dat; empty if the world hasn't got one yet or it can't be read.</summary>
    public static Dictionary<string, long> FromWorld(string worldDirectory)
    {
        try
        {
            using var stream = File.Open(Path.Combine(worldDirectory, "level.dat"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return LevelDat.ReadValues(stream).Where(v => v.Value is long && KnownIds.Contains(v.Key)).ToDictionary(v => v.Key, v => (long)v.Value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return [];
        }
    }

    private static readonly HashSet<string> KnownIds = All().Select(r => r.Id).ToHashSet();

    private static long? Number(string value) => value.ToLowerInvariant() switch
    {
        "true" or "everyone" => 1,
        "false" or "off" => 0,
        var text => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null,
    };

    [GeneratedRegex(@"Game rule '?(?<id>\w+)'? has been updated to '?(?<value>-?\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex UpdatedLine();

    [GeneratedRegex(@"Invalid type used for game rule '(?<id>\w+)'|Game rule '(?<id>\w+)' can only be used if (?<cheats>cheats)|" +
                    @"Only server owners can change '(?<id>\w+)'|(?<none>No game rule called) '(?<id>\w+)'", RegexOptions.IgnoreCase)]
    private static partial Regex RefusedLine();

    [GeneratedRegex(@"The number you have entered \(|' is not a valid number|Syntax error: ", RegexOptions.IgnoreCase)]
    private static partial Regex RefusedValueLine();

    [GeneratedRegex(@"\b(?<id>[A-Za-z]\w*)\s*=\s*(?<value>true|false|everyone|off|-?\d+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ValuePair();

    [GeneratedRegex(@"^(NO LOG FILE! - )?\s*\[[^\]]*\]\s*")]
    private static partial Regex LinePrefix();
}
