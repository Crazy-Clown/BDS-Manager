using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BdsManager;

// What BDS Manager and its Windows service (src/BdsManager.Service) say to each other, one line of JSON at a time, over a
// named pipe. The service owns the Minecraft servers; one BDS Manager at a time looks after them.

/// <summary>One line of a server's console, with its number: 1 is the first line since the server was started.</summary>
public sealed record ServiceLine(long Number, string Text);

/// <summary>A server the service runs, or one that ended and that no BDS Manager has dealt with yet.</summary>
/// <param name="Folder">Its server folder, which is what it is known by.</param>
/// <param name="ExitCode">Null while it runs.</param>
/// <param name="Stopping">It was told to stop, so its end is no crash.</param>
/// <param name="Handled">The number of the last line a BDS Manager dealt with: those up to it are only for the console.</param>
/// <param name="State">What the last BDS Manager knew about it (see <see cref="ServerState"/>), or null.</param>
public sealed record ServiceServer(string Folder, int ProcessId, DateTime StartedAt, int? ExitCode, bool HasStarted, bool QuitCorrectly, bool Stopping,
    long Handled, string? State, IReadOnlyList<ServiceLine> Lines);

/// <summary>A message, either way. Which of the values are there depends on its kind.</summary>
public sealed record ServiceMessage(string Kind)
{
    /// <summary>Counted up when something changes that the other side has to know about.</summary>
    public const int Protocol = 1;

    // From BDS Manager
    public const string Hello = "hello";       // Number: Protocol, Headless, TakeOver, Text: the Windows user
    public const string Start = "start";       // Id, Folder → Reply
    public const string Send = "send";         // Folder, Text
    public const string Kill = "kill";         // Folder
    public const string State = "state";       // Folder, Number: the last line dealt with, Text: ServerState
    public const string Forget = "forget";     // Folder: its end was dealt with
    public const string Ready = "ready";       // the servers that start with the service were started
    public const string Busy = "busy";         // Text: what has to finish before it can leave
    public const string Bye = "bye";           // Text: ByeClosing or ByeUpdating

    // From the service
    public const string Granted = "granted";   // Servers, First, Text: the version of the service
    public const string Wait = "wait";         // Text: what the other BDS Manager still has to finish
    public const string Refused = "refused";   // Text: RefusedInUse, RefusedProtocol …, User
    public const string Reply = "reply";       // Id, Text: what went wrong or null, ProcessId, StartedAt
    public const string Line = "line";         // Folder, Number, Text
    public const string Exited = "exited";     // Folder, ProcessId, Code, Stopping
    public const string Leave = "leave";       // Text: LeaveTakeover, LeaveStopped or LeaveShutdown
    public const string StoppingNow = "stopping"; // the service is stopping, and stops the servers

    public const string ByeClosing = "closing", ByeUpdating = "updating";
    public const string RefusedInUse = "in-use", RefusedProtocol = "protocol", RefusedStopping = "stopping", RefusedNoAnswer = "no-answer";
    public const string LeaveTakeover = "takeover", LeaveStopped = "stopped", LeaveShutdown = "shutdown";

    public int? Id { get; init; }
    public string? Folder { get; init; }
    public string? Text { get; init; }
    public string? User { get; init; }
    public long? Number { get; init; }
    public int? ProcessId { get; init; }
    public int? Code { get; init; }
    public DateTime? StartedAt { get; init; }
    public bool Headless { get; init; }
    public bool TakeOver { get; init; }
    public bool First { get; init; }
    public bool Stopping { get; init; }
    public IReadOnlyList<ServiceServer>? Servers { get; init; }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    /// <summary>One line of text without line breaks: JSON writes those as \n.</summary>
    public string Encode() => JsonSerializer.Serialize(this, Json);

    /// <summary>The message, or null if the line isn't one.</summary>
    public static ServiceMessage? Decode(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        try { return JsonSerializer.Deserialize<ServiceMessage>(line, Json) is { Kind.Length: > 0 } message ? message : null; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }
}

/// <summary>
/// The names that belong to one copy of BDS Manager. They come from its folder, so a second copy on the same PC (another
/// folder) has a service of its own.
/// </summary>
public static class ServiceNames
{
    public const string ExeName = "BDS-Manager-Service.exe";

    /// <summary>For the start of the service: a BDS Manager with a window connects in a moment.</summary>
    public const string HoldArgument = "hold";

    /// <summary>The service, and the pipe it listens on.</summary>
    public static string For(string appFolder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder)).ToUpperInvariant();
        return "BDSManager-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..8];
    }

    /// <summary>The Windows account of a service, "NT SERVICE\name". Windows makes it with the service, and it has no password.</summary>
    public static string Account(string service) => @"NT SERVICE\" + service;

    /// <summary>
    /// The account's identity. Windows works it out from the name in the same way, so it is known before the service is there.
    /// </summary>
    public static SecurityIdentifier Sid(string service)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(service.ToUpperInvariant()));
        var parts = Enumerable.Range(0, 5).Select(i => BitConverter.ToUInt32(hash, i * 4));
        return new SecurityIdentifier("S-1-5-80-" + string.Join('-', parts));
    }

    /// <summary>What a server is known by: its folder, written the same way every time.</summary>
    public static string Key(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant();
}
