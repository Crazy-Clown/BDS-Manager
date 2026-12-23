using System.Text.Json;
using System.Text.Json.Serialization;

namespace BdsManager;

// What BDS Manager and its web server tell each other. This file is part of both programs (BdsManager.Web links it in), so
// it uses nothing of Windows or Windows Forms, and no translated text.
//
// The channel is the web server's own standard input and output, which only these two processes have: nothing else on the
// PC can connect to it. Each message is one line, "bdsm " and JSON; the other lines are what they were before (the
// certificate's password first, "certificate <password>" for a renewal, and the web server's log).
//
//   BDS Manager → web server   settings   the theme (as CSS colours), its font and the language, whenever they change
//                              instances  every instance and what it is doing, whenever that changes
//                              console    new lines of an instance's console (Reset: these are all of them, from the start)
//                              page       the sections of a page of an instance (its Server page), whenever they change
//                              worlds     the worlds of an instance, whenever they change
//                              players    the players of an instance (online, and offline on the allowlist), whenever that changes
//                              playerlog  today's visits of players to an instance, whenever that changes
//                              reply      the answer to a request
//   web server → BDS Manager   request    start, stop, restart or a console command, for an instance, by a signed-in account
//
// BDS Manager keeps the state and decides: the web server only shows what it is told and passes requests on. Every request
// is checked again in BDS Manager (WebRequests) before anything is done, and logged with the account that made it.

/// <summary>One instance as the web pages show it: what its card in Instance Management shows.</summary>
public sealed record WebInstance(string Name, string Colour, string State, bool Running, bool CanStart, bool CanStop, bool CanRestart,
    string? Players, string? World, string? Version, string Tags)
{
    public int ColourIndex { get; init; }
    public string? Tcp { get; init; }
    public string? Udp { get; init; }
    /// <summary>"Auto start" on the card: Auto Start Instance on BDS Manager Launch.</summary>
    public bool AutoStart { get; init; }
    /// <summary>The version an update would install; null if none is known.</summary>
    public string? Update { get; init; }
    public bool UpToDate { get; init; }
    public bool CanUpdate { get; init; }
    public bool Starting { get; init; }
    public bool Restarting { get; init; }
    /// <summary>The players who are online, for the console's "To:" list and the names after an "@".</summary>
    public IReadOnlyList<string>? Online { get; init; }
}

/// <summary>
/// One world of an instance, as a tile of the Worlds page shows it. Status is BDS Manager's word for it ("Running", "Loaded",
/// "Not loaded yet") or empty; Rows are its facts (seed, last played, backups). Both in BDS Manager's language.
/// </summary>
public sealed record WebWorld(string Name, string Status, bool Active, bool Running, bool Exists, IReadOnlyList<WebRow> Rows);

/// <summary>
/// A player of an instance, as the Players page lists them: online, or offline but on the allowlist (only while the allowlist
/// is on). Status ("Online", "Offline") and Rows (permission, world, last online, total time) are in BDS Manager's language.
/// </summary>
public sealed record WebPlayer(string Name, bool Online, string Status, IReadOnlyList<WebRow> Rows);

/// <summary>
/// One visit of a player, as the Player Logs page lists it. At is when they joined (milliseconds since 1970), to put the
/// visits of several instances in order; Status and Rows (world, joined, left, time online) are in BDS Manager's language.
/// </summary>
public sealed record WebVisit(string Name, bool Online, long At, string Status, IReadOnlyList<WebRow> Rows);

/// <summary>Today's visits to an instance, the newest first. Day is the date as BDS Manager writes it; Kept is false while its player history is turned off.</summary>
public sealed record WebPlayerLog(string Day, bool Kept, IReadOnlyList<WebVisit> Visits);

/// <summary>A kind of console input (WebBridge.Kinds): its name, what it does, the box's hint, and whether it has a "To:" and a colour.</summary>
public sealed record WebCommandKind(string Key, string Name, string About, string Placeholder, bool HasTo, bool HasColour);

/// <summary>
/// What the console's box needs, in BDS Manager's language: the kinds of input, Minecraft's 16 colours (Index is the code's
/// number, 0-15), the suggestions while typing a command, a few words ("everyone", "to", …) and whether the console is dark.
/// </summary>
public sealed record WebConsoleHelp(IReadOnlyList<WebCommandKind> Kinds, IReadOnlyList<WebColour> Colours, IReadOnlyList<string> Suggestions,
    IReadOnlyDictionary<string, string> Words, bool Dark);

/// <summary>One line of a section: a label and its value, as BDS Manager shows them (in its language).</summary>
/// <param name="Tone">null, or "green", "orange", "red": the value's colour.</param>
public sealed record WebRow(string Label, string Value, string? Tone = null);

/// <summary>A choice of a drop-down.</summary>
public sealed record WebOption(string Value, string Label);

/// <summary>A colour of the palette: its number (saved with the instance), the colour and its name.</summary>
public sealed record WebColour(int Index, string Hex, string Name);

/// <summary>
/// One control of a section, as BDS Manager has it: what the page draws and what it sends back.
/// Kind: "switch" (Value "true"/"false"), "choice" (Value is one of Options), "duration" (Value "5 minutes": a number and a
/// unit from Options), or "button" (an action; Value "primary"/"danger" for its colour). Changes go back as "set" with Key
/// and the new Value; a button as "do" with Key.
/// </summary>
public sealed record WebField(string Key, string Kind, string Label, string? Value = null, bool Enabled = true)
{
    public IReadOnlyList<WebOption>? Options { get; init; }
    /// <summary>duration: the least number of minutes.</summary>
    public int? Min { get; init; }
    /// <summary>A line under it.</summary>
    public string? Note { get; init; }
    /// <summary>button: asks the browser first, with this text, when players are online.</summary>
    public bool ConfirmPlayers { get; init; }
}

/// <summary>A section of a page, as on BDS Manager's Server page: its title, a summary, rows of values and controls.</summary>
public sealed record WebSection(string Key, string Title, string? Summary, IReadOnlyList<WebRow> Rows, IReadOnlyList<WebField> Fields);

/// <summary>One message between BDS Manager and its web server. <see cref="Type"/> says which fields are used.</summary>
public sealed record WebMessage(string Type)
{
    public const string Instances = "instances", Console = "console", Reply = "reply", Request = "request", Settings = "settings", Page = "page", Worlds = "worlds",
        Players = "players", PlayerLogs = "playerlog";

    /// <summary>playerlog: today's visits to the instance (in <see cref="Instance"/>).</summary>
    public WebPlayerLog? PlayerLog { get; init; }

    /// <summary>players: the players of the instance (in <see cref="Instance"/>) to list, online ones first.</summary>
    public IReadOnlyList<WebPlayer>? PlayerList { get; init; }

    /// <summary>worlds: the worlds of the instance (in <see cref="Instance"/>), in the order of its list.</summary>
    public IReadOnlyList<WebWorld>? WorldList { get; init; }

    /// <summary>settings: what the console's box needs.</summary>
    public WebConsoleHelp? ConsoleHelp { get; init; }

    /// <summary>request "command": who a message is for (a player who is online); null for everyone.</summary>
    public string? To { get; init; }

    /// <summary>page: which page of the instance (in <see cref="Instance"/>) these sections are, such as "server".</summary>
    public string? PageName { get; init; }

    /// <summary>page: its sections, in their order.</summary>
    public IReadOnlyList<WebSection>? Sections { get; init; }

    /// <summary>request "set" and "do": the control (WebField.Key). "command": the kind of input (WebBridge.Kinds); none is "console".</summary>
    public string? Key { get; init; }

    /// <summary>request "set": its new value. "command": the colour of a message, a code letter (0-9, a-f). "do": the world, for "startWorld".</summary>
    public string? Value { get; init; }

    /// <summary>reply: done, with something to say, in BDS Manager's language ("Version 1.26.80 is available.").</summary>
    public string? Info { get; init; }

    /// <summary>settings: the colours an instance (or a world) can have, in the order they are offered.</summary>
    public IReadOnlyList<WebColour>? Palette { get; init; }

    /// <summary>settings: the colours of BDS Manager's theme, as CSS custom properties (":root { --page: #313233; … }").</summary>
    public string? Css { get; init; }

    /// <summary>settings: the language chosen in BDS Manager: the name of its file in Data\languages, without .json ("german").</summary>
    public string? Language { get; init; }

    /// <summary>settings: the font file of the theme's pixel texts, from BDS Manager's Fonts ("PixelifySans.ttf", "Monocraft.ttf").</summary>
    public string? Font { get; init; }

    /// <summary>settings: the theme draws flat boxes (the Java themes), not boxes with a lip underneath.</summary>
    public bool Flat { get; init; }

    /// <summary>instances: all of them, in the order of the list in BDS Manager.</summary>
    public IReadOnlyList<WebInstance>? List { get; init; }

    /// <summary>console, request: the name of the instance.</summary>
    public string? Instance { get; init; }

    /// <summary>console: the lines, oldest first.</summary>
    public IReadOnlyList<string>? Lines { get; init; }

    /// <summary>console: the lines are all there is (when the web server starts); otherwise they come after those sent before.</summary>
    public bool Reset { get; init; }

    /// <summary>request, reply: the number that pairs them.</summary>
    public int Id { get; init; }

    /// <summary>request: the signed-in account that asks.</summary>
    public string? User { get; init; }

    /// <summary>request: start, stop, restart or command.</summary>
    public string? Action { get; init; }

    /// <summary>request: the console command, for "command".</summary>
    public string? Command { get; init; }

    /// <summary>reply: it was done (or, for start, it is being done).</summary>
    public bool Ok { get; init; }

    /// <summary>reply: why not, in English.</summary>
    public string? Error { get; init; }

    /// <summary>reply: done, but with something to know, as a code the page shows in its language ("firewall": its rules need repairing on the PC).</summary>
    public string? Warning { get; init; }
}

public static class WebBridge
{
    public const string Prefix = "bdsm ";

    /// <summary>The actions a request can ask for.</summary>
    public const string Start = "start", Stop = "stop", Restart = "restart", Command = "command", Set = "set", Do = "do";

    public static readonly IReadOnlySet<string> Actions = new HashSet<string>(StringComparer.Ordinal) { Start, Stop, Restart, Command, Set, Do };

    /// <summary>The kinds of console input: a command as typed, or a message for the players.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["console", "say", "whisper", "tellraw", "title"];

    /// <summary>The longest console command passed on.</summary>
    public const int MaxCommandLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    /// <summary>The message as one line, without the line break.</summary>
    public static string Encode(WebMessage message) => Prefix + JsonSerializer.Serialize(message, Json);

    /// <summary>A message, if the line is one; null for any other line (a log line, the password, "certificate …").</summary>
    public static WebMessage? Decode(string? line)
    {
        if (line == null || !line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        try { return JsonSerializer.Deserialize<WebMessage>(line.AsSpan(Prefix.Length), Json) is { Type.Length: > 0 } message ? message : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// What is wrong with a console command from the web; null if nothing. One line only: a line break would let a second
    /// command through unseen.
    /// </summary>
    public static string? CommandProblem(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "The command is empty.";
        if (command.Length > MaxCommandLength) return $"The command is longer than {MaxCommandLength} characters.";
        if (command.Any(c => c is '\r' or '\n' or '\0')) return "The command must be one line.";
        return null;
    }
}
