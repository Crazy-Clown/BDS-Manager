using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>Where a setting is listed under Advanced Server Configurations.</summary>
internal enum OptionKind { Players, Network, Performance, Checks, Logs, Scripts, Other }

internal enum OptionType { Switch, Number, Decimal, Choice, Text }

/// <summary>A setting of server.properties that has no place of its own elsewhere in BDS Manager.</summary>
/// <param name="Default">What the server uses if it isn't set; "" if it does without then, null if that isn't known.</param>
internal sealed record ServerOption(string Id, OptionKind Kind, string Name, string Description, OptionType Type, string? Default)
{
    public long Minimum { get; init; }
    public long Maximum { get; init; } = int.MaxValue;
    /// <summary>The highest decimal number; null if there is none.</summary>
    public double? Highest { get; init; }
    public IReadOnlyList<string> Choices { get; init; } = [];
    /// <summary>A word that can be used in place of a number, such as "unlimited".</summary>
    public string? Word { get; init; }
    /// <summary>The server's own file has it commented out, with this after the equals sign. Back to the default means commented out again.</summary>
    public string? Sample { get; init; }
    /// <summary>Not to be written in the log.</summary>
    public bool Secret { get; init; }
    /// <summary>What is wrong with a text, or null.</summary>
    public Func<string, string?>? Check { get; init; }

    /// <summary>The value it has with these properties: what is set, otherwise the default.</summary>
    public string In(IReadOnlyDictionary<string, string> properties) =>
        properties.TryGetValue(Id, out var value) && value.Trim() is { Length: > 0 } set ? set : Default ?? "";

    public bool IsSet(IReadOnlyDictionary<string, string> properties) => properties.TryGetValue(Id, out var value) && value.Trim().Length > 0;

    public bool IsChanged(IReadOnlyDictionary<string, string> properties) => Default != null && !Same(In(properties), Default);

    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
        double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && x == y;

    /// <summary>Why the server wouldn't take this value, or null if it would.</summary>
    public string? Problem(string value)
    {
        if (value.IndexOfAny(['\r', '\n']) >= 0) return T("Type it on one line.");
        if (Word != null && value.Equals(Word, StringComparison.OrdinalIgnoreCase)) return null;
        switch (Type)
        {
            case OptionType.Switch: return value is "true" or "false" ? null : T("Choose true or false.");
            case OptionType.Choice: return Choices.Contains(value) ? null : T("Choose one from the list.");
            case OptionType.Number:
                return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= Minimum && number <= Maximum ? null
                    : T($"Type a whole number from {Minimum} to {Maximum}.");
            case OptionType.Decimal:
                if (double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount >= 0 && !(amount > Highest)) return null;
                var highest = (Highest ?? 0).ToString(CultureInfo.InvariantCulture);
                return Highest == null ? T("Type a number of 0 or more, with a point for decimals, such as 0.5.") : T($"Type a number from 0 to {highest}, with a point for decimals, such as 0.5.");
            default: return value.Length == 0 ? null : Check?.Invoke(value);
        }
    }
}

/// <summary>The settings of server.properties that are listed under Advanced Server Configurations on the Server page.</summary>
internal static partial class ServerOptions
{
    /// <summary>Those with a place of their own: the New World window, Edit World, or the Network Settings page (which keeps the firewall rules right).</summary>
    public static readonly IReadOnlySet<string> Elsewhere = new HashSet<string>(WorldSettings.Keys, StringComparer.OrdinalIgnoreCase)
    {
        ServerProperties.LevelName, ServerProperties.LevelSeed, NewWorldDialog.AllowList, NewWorldDialog.ServerName, NewWorldDialog.MaxPlayers,
        ServerProperties.ServerPort, InstancePorts.PortV6, ServerProperties.ServerPublicIp, ServerProperties.ServerUdpPorts,
    };

    /// <summary>Every known setting, in the order of the page, in the chosen language.</summary>
    public static IReadOnlyList<ServerOption> All() =>
    [
        Switch("online-mode", OptionKind.Players, T("Xbox Live Sign-in"), T("Players must be signed in to Xbox Live. Leave this on if people can join over the internet: without it, anyone can use somebody else's name."), true),
        Number("player-idle-timeout", OptionKind.Players, T("Idle Timeout"), T("Players who do nothing for this many minutes are kicked. 0 means never."), 30),
        Choice("chat-restriction", OptionKind.Players, T("Chat Restriction"), T("None: everyone can chat. Dropped: messages are not sent, and players are told that the chat is off. Disabled: only operators see the chat."), "None", "None", "Dropped", "Disabled"),
        Switch("disable-custom-skins", OptionKind.Players, T("Block Custom Skins"), T("Players can't use skins that were made outside Minecraft, some of which may be offensive."), false),
        Switch("disable-persona", OptionKind.Players, T("Block Character Creator Skins"), T("Minecraft's own file says this is for internal use only, so it is best left as it is."), false),
        Switch("disable-player-interaction", OptionKind.Players, T("Ignore Other Players"), T("Tells players' games to ignore other players when they use or hit something in the world. The server itself doesn't enforce it."), false),
        Switch("allow-player-joining", OptionKind.Players, T("Allow Joining"), T("Off: nobody can join, unless a script in an add-on lets them in."), true, "true"),

        Switch(InstancePorts.LanVisibility, OptionKind.Network, T("Show on the Local Network"), T("The server is listed for players on the same network. It listens on port 7551 for this, which only one server on this PC can do."), true),
        Text("server-ip", OptionKind.Network, T("Sign-in Address"), T("The address of this PC that the server listens on for the first contact of a player (TCP). Blank means all of them. It doesn't choose the network for the game itself."), "",
            v => IPAddress.TryParse(v.Trim('[', ']'), out _) ? null : T("Type an IP address, such as 192.168.1.50, or leave it blank.")),
        Number("compression-threshold", OptionKind.Network, T("Compression Threshold"), T("Network data smaller than this many bytes isn't compressed."), 1, 0, 65535),
        Choice("compression-algorithm", OptionKind.Network, T("Compression Method"), T("zlib makes the data smaller; snappy is easier on the processor."), "zlib", "zlib", "snappy"),
        Switch("block-network-ids-are-hashes", OptionKind.Network, T("Stable Block IDs"), T("Blocks are sent with IDs that stay the same when other blocks change."), true),

        Number("max-threads", OptionKind.Performance, T("Max Threads"), T("The most processor threads the server tries to use. 0 means as many as possible."), 8, 0, 1024),
        Switch("client-side-chunk-generation-enabled", OptionKind.Performance, T("Client-side Chunk Generation"), T("Players' own devices may generate the distant part of what they see, which is less work for the server."), true),
        Decimal("server-build-radius-ratio", OptionKind.Performance, T("Server Build Radius Ratio"), T("How much of a player's view the server generates itself, from 0 to 1. Disabled: the server works it out. It only matters while Client-side Chunk Generation is on."), "Disabled", 1) with { Word = "Disabled" },
        Number("server-performance-warning-threshold-ms", OptionKind.Performance, T("Slow Server Warning"), T("Warns all players when one tick of the server takes longer than this many milliseconds. 0 turns the warning off."), 125),
        Number("server-performance-warning-cooldown-minutes", OptionKind.Performance, T("Time Between Slow Server Warnings"), T("At least this many minutes go by between two of these warnings. 0 allows one for every slow tick."), 2),
        Number("persistent-ticking-area-max-count", OptionKind.Performance, T("Max Ticking Areas"), T("How many permanent ticking areas there can be in all dimensions together. Areas that exist already stay."), 10, 1) with { Word = "unlimited" },
        Number("persistent-ticking-area-max-chunks", OptionKind.Performance, T("Max Ticking Area Size"), T("How many chunks a new permanent ticking area can have. Areas that exist already stay."), 100, 1) with { Word = "unlimited" },
        Number("transient-ticking-area-max-chunks", OptionKind.Performance, T("Max Temporary Ticking Chunks"), T("How many chunks each behavior pack can keep active for a while. High numbers can slow the server down and use much memory."), 300, 1) with { Word = "unlimited" },
        Switch("disable-client-vibrant-visuals", OptionKind.Performance, T("Block Vibrant Visuals"), T("Players' games use the next best graphics instead of Vibrant Visuals."), false, "true"),

        Switch("server-authoritative-movement-strict", OptionKind.Checks, T("Strict Movement"), T("The server is stricter about where players are and corrects them more often. Players with a slow connection notice it around moving blocks."), false),
        Switch("server-authoritative-dismount-strict", OptionKind.Checks, T("Strict Dismounting"), T("The server is stricter about where players end up when they get off something. With a slow connection, they may be moved."), false),
        Switch("server-authoritative-entity-interactions-strict", OptionKind.Checks, T("Strict Entity Interactions"), T("The server is stricter when players use or hit mobs and each other. Players with a slow connection notice it."), false),
        Choice("server-authoritative-entity-attack-request-validation", OptionKind.Checks, T("Attack Type Check"), T("Checks that an attack fits the item it is made with."), "disabled", "disabled", "observe", "enforce"),
        Choice("server-authoritative-entity-attack-range-validation", OptionKind.Checks, T("Attack Range Check"), T("Checks that the target of an attack is within reach."), "disabled", "disabled", "observe", "enforce"),
        Decimal("server-authoritative-entity-attack-range-tolerance", OptionKind.Checks, T("Attack Range Tolerance"), T("How many blocks beyond the normal reach are still accepted."), "0.5"),
        Decimal("player-position-acceptance-threshold", OptionKind.Checks, T("Position Tolerance"), T("How far a player's position may differ from the server's before it is corrected. Above 1.0, cheating gets easier."), "0.5"),
        Decimal("player-movement-action-direction-threshold", OptionKind.Checks, T("Attack Direction Tolerance"), T("How well the direction of an attack must match where the player looks: 1 means exactly, 0 allows up to 90 degrees."), "0.85", 1),
        Decimal("server-authoritative-block-breaking-pick-range-scalar", OptionKind.Checks, T("Block Breaking Range"), T("Multiplies how far away a block may be when the server checks that a player can break it."), "1.5"),

        Switch("content-log-file-enabled", OptionKind.Logs, T("Content Log File"), T("Writes errors in add-ons to a file in the server folder."), false),
        Switch("content-log-console-output-enabled", OptionKind.Logs, T("Content Log in the Console"), T("Shows errors in add-ons on the Console page."), false),
        Choice("content-log-level", OptionKind.Logs, T("Content Log Level"), T("The least important messages that are still logged. error logs the least, verbose the most."), "info", "error", "warning", "info", "verbose"),
        Switch("diagnostics-capture-auto-start", OptionKind.Logs, T("Start Diagnostics with the World"), T("Records diagnostics as soon as the world is loaded."), false, "false"),
        Number("diagnostics-capture-max-files", OptionKind.Logs, T("Max Diagnostics Files"), T("How many files of recorded diagnostics are kept before the oldest is replaced."), 5, 1, sample: "5"),
        Number("diagnostics-capture-max-file-size", OptionKind.Logs, T("Max Diagnostics File Size"), T("How many bytes a file of recorded diagnostics can have before a new one is started. 2097152 is 2 MB."), 2097152, 1, sample: "2097152"),
        Number("sentry-rate-limit-window", OptionKind.Logs, T("Error Report Period"), T("The number of seconds for which script errors reported to Sentry, a service that collects errors, are counted. 0 means no limit."), 60, sample: "60"),
        Number("sentry-max-events-per-window", OptionKind.Logs, T("Max Error Reports"), T("How many script errors can be reported to Sentry in that time. 0 reports none."), 10, sample: "10"),

        Switch("allow-outbound-script-debugging", OptionKind.Scripts, T("Allow Connecting to a Debugger"), T("The server may connect to a script debugger. For people who write add-ons."), false),
        Switch("allow-inbound-script-debugging", OptionKind.Scripts, T("Allow a Debugger to Connect"), T("A script debugger may connect to the server. For people who write add-ons; leave it off otherwise."), false),
        Number("force-inbound-debug-port", OptionKind.Scripts, T("Debugger Port"), T("The port on which the server waits for a script debugger."), 19144, 1, 65535, "19144"),
        Text("script-debugger-listen-address", OptionKind.Scripts, T("Debugger Address"), T("The address on which the server waits for a script debugger. 127.0.0.1 is only this PC. Any other lets the network in, and needs a passcode."), "127.0.0.1",
            v => IPAddress.TryParse(v.Trim('[', ']'), out _) ? null : T("Type an IP address, such as 127.0.0.1.")),
        Choice("script-debugger-auto-attach", OptionKind.Scripts, T("Debugger at Startup"), T("disabled: none. connect: the server connects to a debugger when the world loads. listen: it waits for one. Connecting must be allowed above."), "disabled", "disabled", "connect", "listen"),
        Text("script-debugger-auto-attach-connect-address", OptionKind.Scripts, T("Debugger to Connect to"), T("Where the debugger is that the server connects to at startup, with its port, such as localhost:19144."), "",
            v => HostAndPort().IsMatch(v) ? null : T("Type an address and a port, such as localhost:19144."), "localhost:19144"),
        Number("script-debugger-auto-attach-timeout", OptionKind.Scripts, T("Debugger Waiting Time"), T("How long the server waits for a debugger when the world loads."), 0, sample: "0"),
        Text("script-debugger-passcode", OptionKind.Scripts, T("Debugger Passcode"), T("What has to be typed in Visual Studio Code to connect. It is saved in server.properties as it is."), "", null) with { Secret = true },
        Switch("script-watchdog-enable", OptionKind.Scripts, T("Script Watchdog"), T("Watches over scripts in add-ons that hang, are slow or use too much memory."), true, "true"),
        Switch("script-watchdog-enable-exception-handling", OptionKind.Scripts, T("Watchdog Events"), T("Add-ons are told before the watchdog stops them, and can react."), true, "true"),
        Switch("script-watchdog-enable-shutdown", OptionKind.Scripts, T("Watchdog Can Stop the Server"), T("The server shuts down if the watchdog finds a serious problem that nothing deals with."), true, "true"),
        Switch("script-watchdog-hang-exception", OptionKind.Scripts, T("Stop Hanging Scripts"), T("A script that hangs is interrupted."), true, "true"),
        Number("script-watchdog-hang-threshold", OptionKind.Scripts, T("Hang Threshold"), T("A script hangs if one tick takes it this many milliseconds."), 10000, sample: "10000"),
        Number("script-watchdog-spike-threshold", OptionKind.Scripts, T("Spike Threshold"), T("Warns if a script takes this many milliseconds in one tick. There is no warning while it isn't set."), null, sample: "100"),
        Number("script-watchdog-slow-threshold", OptionKind.Scripts, T("Slow Script Threshold"), T("Warns if a script takes this many milliseconds over several ticks. There is no warning while it isn't set."), null, sample: "10"),
        Number("script-watchdog-memory-warning", OptionKind.Scripts, T("Script Memory Warning"), T("Warns if all scripts together use more than this many megabytes. 0 turns the warning off."), 100, 0, 2000, "100"),
        Number("script-watchdog-memory-limit", OptionKind.Scripts, T("Script Memory Limit"), T("Saves the world and shuts the server down if all scripts together use more than this many megabytes. 0 means no limit."), 250, 0, 2000, "250"),
        Switch("enable-profiler", OptionKind.Scripts, T("Profiler"), T("Lets developers measure how fast the server and its scripts are."), false, "true"),
        Switch("enable-editor-network-metrics", OptionKind.Scripts, T("Network Figures in the Debugger"), T("Collects figures about the network, to be shown live in the debugger."), false, "true"),
        Switch("convert-world-to-editor-project", OptionKind.Scripts, T("Convert to an Editor Project"), T("Turns the world into a project of the Bedrock Editor when it loads. Only if the server was started with Editor=true."), false, "false"),
    ];

    private static ServerOption Switch(string id, OptionKind kind, string name, string description, bool normal, string? sample = null) =>
        new(id, kind, name, description, OptionType.Switch, normal ? "true" : "false") { Sample = sample };

    private static ServerOption Number(string id, OptionKind kind, string name, string description, long? normal, long minimum = 0, long maximum = int.MaxValue, string? sample = null) =>
        new(id, kind, name, description, OptionType.Number, normal?.ToString(CultureInfo.InvariantCulture) ?? "") { Minimum = minimum, Maximum = maximum, Sample = sample };

    private static ServerOption Decimal(string id, OptionKind kind, string name, string description, string normal, double? highest = null) =>
        new(id, kind, name, description, OptionType.Decimal, normal) { Highest = highest };

    private static ServerOption Choice(string id, OptionKind kind, string name, string description, string normal, params string[] choices) =>
        new(id, kind, name, description, OptionType.Choice, normal) { Choices = choices };

    private static ServerOption Text(string id, OptionKind kind, string name, string description, string normal, Func<string, string?>? check, string? sample = null) =>
        new(id, kind, name, description, OptionType.Text, normal) { Check = check, Sample = sample ?? normal };

    /// <summary>
    /// The settings a server.properties has, also commented out, that BDS Manager neither knows nor has elsewhere: those of a
    /// newer or older server. They are described with the comment in the file.
    /// </summary>
    public static IReadOnlyList<ServerOption> Unknown(string content, IEnumerable<string> known)
    {
        var seen = new HashSet<string>(known.Concat(Elsewhere), StringComparer.OrdinalIgnoreCase);
        var found = new List<ServerOption>();
        var lines = content.Split('\n').Select(l => l.Trim('\r', ' ', '\t')).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (SettingLine().Match(lines[i]) is not { Success: true } setting || !seen.Add(setting.Groups["key"].Value)) continue;
            var about = lines.Skip(i + 1).TakeWhile(l => l.StartsWith('#') && !SettingLine().IsMatch(l)).Select(l => l.TrimStart('#').Trim());
            var (id, value, commented) = (setting.Groups["key"].Value, setting.Groups["value"].Value.Trim(), setting.Groups["off"].Success);
            var text = string.Join(" ", about);
            found.Add(new(id, OptionKind.Other, id, text.Length > 0 ? text : T("BDS Manager has no description for this setting."),
                value is "true" or "false" ? OptionType.Switch : OptionType.Text, commented ? "" : null) { Sample = commented ? value : null });
        }
        return found;
    }

    // Commented out, only without anything after the value: the examples in the comments have an explanation, or are indented.
    [GeneratedRegex(@"^(?:(?<off>#) ?(?<key>[a-z0-9]+(?:-[a-z0-9]+)+)=(?<value>\S*)|(?<key>[A-Za-z0-9][\w.-]*)\s*=(?<value>.*))$")]
    private static partial Regex SettingLine();

    [GeneratedRegex(@"^(\[[0-9a-fA-F:.]+\]|[\w.-]+):\d{1,5}$")]
    private static partial Regex HostAndPort();
}
