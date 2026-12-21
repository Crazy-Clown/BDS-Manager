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
//                              reply      the answer to a request
//   web server → BDS Manager   request    start, stop, restart or a console command, for an instance, by a signed-in account
//
// BDS Manager keeps the state and decides: the web server only shows what it is told and passes requests on. Every request
// is checked again in BDS Manager (WebRequests) before anything is done, and logged with the account that made it.

/// <summary>One instance as the web pages show it.</summary>
public sealed record WebInstance(string Name, string Colour, string State, bool Running, bool CanStart, bool CanStop, bool CanRestart,
    string? Players, string? World, string? Version, string Tags);

/// <summary>One message between BDS Manager and its web server. <see cref="Type"/> says which fields are used.</summary>
public sealed record WebMessage(string Type)
{
    public const string Instances = "instances", Console = "console", Reply = "reply", Request = "request", Settings = "settings";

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
    public const string Start = "start", Stop = "stop", Restart = "restart", Command = "command";

    public static readonly IReadOnlySet<string> Actions = new HashSet<string>(StringComparer.Ordinal) { Start, Stop, Restart, Command };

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
