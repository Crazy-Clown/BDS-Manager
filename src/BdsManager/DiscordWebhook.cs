using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>What can be posted on Discord. Each has its own switch in a channel.</summary>
public enum DiscordEvent
{
    Online, Offline, Joined, Left, FirstTime, Say, RestartWarning,
    Crash, BackupSucceeded, BackupFailed, ServerUpdate, AppUpdateAvailable, AppUpdateSucceeded, AppUpdateFailed, WebUiProblem,
}

/// <summary>
/// One Discord channel of an instance: the webhook that posts there, and which messages it gets. The address of the webhook is
/// like a password: whoever has it can post in the channel. It is kept encrypted for this Windows user, and never goes into the
/// log or a message.
/// </summary>
public sealed class DiscordChannel
{
    /// <summary>The address, encrypted by Windows. Empty: this channel isn't set up.</summary>
    public string ProtectedAddress { get; set; } = "";

    public bool Online { get; set; } = true;
    public bool Offline { get; set; } = true;

    /// <summary>Off at first, like the next two, because it puts the names of players on Discord.</summary>
    public bool Joined { get; set; }
    public bool Left { get; set; }
    public bool FirstTime { get; set; }

    /// <summary>What is typed in the console with "say". Off at first, so nothing meant for the game only gets out.</summary>
    public bool Say { get; set; }

    /// <summary>The warnings before the daily restart that players get in the chat.</summary>
    public bool RestartWarnings { get; set; } = true;

    public bool Crashes { get; set; } = true;

    /// <summary>Off at first: with frequent backups it is a lot of messages.</summary>
    public bool BackupSucceeded { get; set; }
    public bool BackupFailed { get; set; } = true;
    public bool ServerUpdates { get; set; } = true;
    public bool AppUpdateAvailable { get; set; } = true;
    public bool AppUpdateSucceeded { get; set; } = true;
    public bool AppUpdateFailed { get; set; } = true;

    /// <summary>The Web Management UI's certificate could not be renewed, or its address could not be updated.</summary>
    public bool WebUiProblem { get; set; } = true;

    /// <summary>Null if there is none, or if it was encrypted on another PC or by another Windows user.</summary>
    public string? ReadAddress() => ProtectedAddress.Length == 0 ? null : DiscordWebhook.Unprotect(ProtectedAddress);

    public bool Wants(DiscordEvent what) => what switch
    {
        DiscordEvent.Online => Online,
        DiscordEvent.Offline => Offline,
        DiscordEvent.Joined => Joined,
        DiscordEvent.Left => Left,
        DiscordEvent.FirstTime => FirstTime,
        DiscordEvent.Say => Say,
        DiscordEvent.RestartWarning => RestartWarnings,
        DiscordEvent.Crash => Crashes,
        DiscordEvent.BackupSucceeded => BackupSucceeded,
        DiscordEvent.BackupFailed => BackupFailed,
        DiscordEvent.ServerUpdate => ServerUpdates,
        DiscordEvent.AppUpdateAvailable => AppUpdateAvailable,
        DiscordEvent.AppUpdateSucceeded => AppUpdateSucceeded,
        DiscordEvent.AppUpdateFailed => AppUpdateFailed,
        DiscordEvent.WebUiProblem => WebUiProblem,
        _ => false,
    };

    public void Set(DiscordEvent what, bool on)
    {
        switch (what)
        {
            case DiscordEvent.Online: Online = on; break;
            case DiscordEvent.Offline: Offline = on; break;
            case DiscordEvent.Joined: Joined = on; break;
            case DiscordEvent.Left: Left = on; break;
            case DiscordEvent.FirstTime: FirstTime = on; break;
            case DiscordEvent.Say: Say = on; break;
            case DiscordEvent.RestartWarning: RestartWarnings = on; break;
            case DiscordEvent.Crash: Crashes = on; break;
            case DiscordEvent.BackupSucceeded: BackupSucceeded = on; break;
            case DiscordEvent.BackupFailed: BackupFailed = on; break;
            case DiscordEvent.ServerUpdate: ServerUpdates = on; break;
            case DiscordEvent.AppUpdateAvailable: AppUpdateAvailable = on; break;
            case DiscordEvent.AppUpdateSucceeded: AppUpdateSucceeded = on; break;
            case DiscordEvent.AppUpdateFailed: AppUpdateFailed = on; break;
            case DiscordEvent.WebUiProblem: WebUiProblem = on; break;
        }
    }
}

/// <summary>
/// What an instance posts on Discord, and where: in a public channel for the players, in a private one for the admins, or both.
/// Each has its own webhook and its own choice of messages.
/// </summary>
public sealed class DiscordSettings
{
    /// <summary>What the public channel can get, in the order of its switches.</summary>
    public static readonly IReadOnlyList<DiscordEvent> PublicEvents =
    [
        DiscordEvent.Online, DiscordEvent.Offline, DiscordEvent.Joined, DiscordEvent.Left, DiscordEvent.FirstTime, DiscordEvent.Say, DiscordEvent.RestartWarning,
    ];

    /// <summary>The same for the private channel.</summary>
    public static readonly IReadOnlyList<DiscordEvent> PrivateEvents =
    [
        DiscordEvent.Online, DiscordEvent.Offline, DiscordEvent.Crash, DiscordEvent.BackupSucceeded, DiscordEvent.BackupFailed, DiscordEvent.ServerUpdate,
        DiscordEvent.AppUpdateAvailable, DiscordEvent.AppUpdateSucceeded, DiscordEvent.AppUpdateFailed, DiscordEvent.WebUiProblem, DiscordEvent.Say, DiscordEvent.RestartWarning,
    ];

    /// <summary>For the players.</summary>
    public DiscordChannel Public { get => _public; set => _public = value ?? new(); }

    /// <summary>For the admins. The daily restart warnings are off at first there.</summary>
    public DiscordChannel Private { get => _private; set => _private = value ?? ForAdmins(); }

    private DiscordChannel _public = new();
    private DiscordChannel _private = ForAdmins();

    private static DiscordChannel ForAdmins() => new() { RestartWarnings = false };

    /// <summary>Messages have a line in the colour of the instance and its name on top, if there are several instances.</summary>
    public bool Coloured { get; set; } = true;

    /// <summary>The server update last posted about, so each is mentioned once.</summary>
    public string? UpdatePosted { get; set; }

    public DiscordChannel Channel(bool isPrivate) => isPrivate ? Private : Public;

    public static IReadOnlyList<DiscordEvent> EventsOf(bool isPrivate) => isPrivate ? PrivateEvents : PublicEvents;

    /// <summary>True if that channel is set up, has a switch for this kind of message, and it is on.</summary>
    public bool Wants(bool isPrivate, DiscordEvent what) => EventsOf(isPrivate).Contains(what) && Channel(isPrivate).Wants(what);

    /// <summary>Where a message of this kind goes: no, one or two addresses. Once, if both channels have the same webhook.</summary>
    public List<string> Addresses(DiscordEvent what)
    {
        List<string> found = [];
        foreach (var isPrivate in new[] { false, true })
            if (Wants(isPrivate, what) && Channel(isPrivate).ReadAddress() is { } address && !found.Contains(address)) found.Add(address);
        return found;
    }
}

/// <summary>The instance a message is about: shown as a line in its colour with its name on top.</summary>
public sealed record DiscordMark(string Name, int Colour);

/// <summary>The address of a Discord webhook, and the messages sent to it.</summary>
public static partial class DiscordWebhook
{
    /// <summary>Discord refuses longer messages.</summary>
    public const int MaxMessageLength = 2000;

    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("BDS Manager Discord webhook");

    [GeneratedRegex(@"^/api/(?:v\d+/)?webhooks/(?<id>\d{15,22})/(?<token>[A-Za-z0-9_-]{40,120})/?$")]
    private static partial Regex WebhookPath();

    [GeneratedRegex(@"[?&]thread_id=(?<id>\d{15,22})(?:&|$)")]
    private static partial Regex Thread();

    /// <summary>The address to post to, or null if the text isn't the address of a Discord webhook.</summary>
    public static string? Normalize(string text)
    {
        if (!Uri.TryCreate(text.Trim().Trim('<', '>', '"'), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort) return null;
        if (uri.Host is not ("discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com")) return null;
        if (WebhookPath().Match(uri.AbsolutePath) is not { Success: true } path) return null;
        var thread = Thread().Match(uri.Query);
        return $"https://discord.com/api/webhooks/{path.Groups["id"].Value}/{path.Groups["token"].Value}" +
               (thread.Success ? $"?thread_id={thread.Groups["id"].Value}" : "");
    }

    public static string Protect(string address) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(address), Purpose, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string kept)
    {
        try { return Normalize(Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), Purpose, DataProtectionScope.CurrentUser))); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    /// <summary>A name shown exactly as it is: without Discord taking parts of it for formatting, links or mentions.</summary>
    public static string Plain(string name)
    {
        var text = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsControl(c)) continue;
            if (c < 128 && (char.IsPunctuation(c) || char.IsSymbol(c))) text.Append('\\');
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>
    /// The words of a message for the players, without Minecraft's colour codes: of a "say", a "tellraw" or a "title" command
    /// (also its subtitle or action bar). Null for any other command.
    /// </summary>
    public static string? Announcement(string command)
    {
        command = command.Trim().TrimStart('/');
        string? message = null;
        if (command.StartsWith("say ", StringComparison.OrdinalIgnoreCase)) message = command[4..];
        else if (TitleCommand().Match(command) is { Success: true } title) message = title.Groups[1].Value;
        else if (TellrawCommand().Match(command) is { Success: true } tellraw) message = RawText(tellraw.Groups[1].Value);
        if (message == null) return null;
        var text = ColourCode().Replace(message, "").Trim();
        return text.Length > 0 ? text : null;
    }

    /// <summary>The texts of a tellraw's JSON, put together; null if it isn't one.</summary>
    private static string? RawText(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("rawtext", out var parts) || parts.ValueKind != JsonValueKind.Array) return null;
            var all = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
                if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) all.Append(text.GetString());
            return all.ToString();
        }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex("^title\\s+(?:\"[^\"]*\"|\\S+)\\s+(?:title|subtitle|actionbar)\\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TitleCommand();

    [GeneratedRegex("^tellraw\\s+(?:\"[^\"]*\"|\\S+)\\s+(\\{.*\\})$", RegexOptions.IgnoreCase)]
    private static partial Regex TellrawCommand();

    [GeneratedRegex("§.?")]
    private static partial Regex ColourCode();

    public static string Bold(string name) => $"**{Plain(name)}**";

    /// <summary>The message as Discord takes it. It never notifies anyone (@everyone in a name, say) and shows no previews of links.</summary>
    public static string Payload(string text, DiscordMark? about = null)
    {
        text = text.Length <= MaxMessageLength ? text : text[..(MaxMessageLength - 1)] + "…";
        var mentions = new { parse = Array.Empty<string>() };
        if (about == null) return JsonSerializer.Serialize(new { content = text, allowed_mentions = mentions, flags = 4 }); // no link previews
        return JsonSerializer.Serialize(new
        {
            embeds = new[]
            {
                new
                {
                    author = new { name = about.Name.Length <= 256 ? about.Name : about.Name[..256] },
                    description = text,
                    color = Math.Max(1, about.Colour & 0xFFFFFF), // 0 is "no colour" for Discord, not black
                },
            },
            allowed_mentions = mentions,
        });
    }

    /// <summary>How long Discord asks to wait after too many messages.</summary>
    public static TimeSpan RetryAfter(string? header, string body)
    {
        double? seconds = null;
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("retry_after", out var value) &&
                value.ValueKind == JsonValueKind.Number) seconds = value.GetDouble();
        }
        catch (JsonException) { } // not from Discord itself, but from a server in front of it
        seconds ??= double.TryParse(header, NumberStyles.Float, CultureInfo.InvariantCulture, out var text) ? text : 5;
        return TimeSpan.FromSeconds(Math.Clamp(seconds.Value, 0.5, 300));
    }
}
