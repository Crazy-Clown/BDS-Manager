using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>
/// What is posted on Discord, and where: for one instance, or for all of them. An instance can use the webhook and the choice of
/// messages of all instances, or have its own of each. The address of the webhook is like a password: whoever has it can post
/// in the channel. It is kept encrypted for this Windows user, and never goes into the log or a message.
/// </summary>
public sealed class DiscordSettings
{
    /// <summary>The address, encrypted by Windows. Empty: Discord isn't set up.</summary>
    public string ProtectedAddress { get; set; } = "";

    /// <summary>The main switch: off pauses everything, and keeps the address and the choices.</summary>
    public bool Enabled { get; set; } = true;

    public bool StartStop { get; set; } = true;
    public bool Crashes { get; set; } = true;

    /// <summary>Players joining and leaving. Off at first, because it puts their names on Discord.</summary>
    public bool Players { get; set; }

    public bool FailedBackups { get; set; } = true;
    public bool Updates { get; set; } = true;

    /// <summary>New versions of BDS Manager itself.</summary>
    public bool AppUpdates { get; set; } = true;

    /// <summary>The warnings before the daily restart that players get in the chat.</summary>
    public bool RestartWarnings { get; set; } = true;

    /// <summary>Players who join for the first time. Off at first, like <see cref="Players"/>.</summary>
    public bool FirstTime { get; set; }

    /// <summary>What is typed in the console with "say". Off at first, so nothing meant for the game only gets out.</summary>
    public bool Announcements { get; set; }

    /// <summary>The server update last posted about, so each is mentioned once.</summary>
    public string? UpdatePosted { get; set; }

    /// <summary>The same for BDS Manager.</summary>
    public string? AppUpdatePosted { get; set; }

    /// <summary>For an instance: post to the webhook of all instances. Null: as long as it has none of its own.</summary>
    public bool? SharedWebhook { get; set; }

    /// <summary>For an instance: the choice of messages is that of all instances. Null: as long as it has no webhook of its own.</summary>
    public bool? SharedChoices { get; set; }

    /// <summary>For all instances: messages have a line in the colour of the instance and its name on top, if there are several.</summary>
    public bool Coloured { get; set; } = true;

    [JsonIgnore]
    public bool UsesSharedWebhook => SharedWebhook ?? ProtectedAddress.Length == 0;

    [JsonIgnore]
    public bool UsesSharedChoices => SharedChoices ?? ProtectedAddress.Length == 0;

    /// <summary>Where the messages of an instance go now (null if nowhere), and which ones are wanted.</summary>
    public static (string? Address, DiscordSettings Choices) Target(DiscordSettings own, DiscordSettings shared) =>
        (own.Enabled && shared.Enabled ? (own.UsesSharedWebhook ? shared : own).ReadAddress() : null, own.UsesSharedChoices ? shared : own);

    public void TakeChoices(DiscordSettings from) =>
        (StartStop, Crashes, Players, FailedBackups, Updates, AppUpdates, RestartWarnings, FirstTime, Announcements) =
        (from.StartStop, from.Crashes, from.Players, from.FailedBackups, from.Updates, from.AppUpdates, from.RestartWarnings, from.FirstTime, from.Announcements);

    /// <summary>Null if there is none, or if it was encrypted on another PC or by another Windows user.</summary>
    public string? ReadAddress() => ProtectedAddress.Length == 0 ? null : DiscordWebhook.Unprotect(ProtectedAddress);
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

    /// <summary>The text of a "say" command, without Minecraft's colour codes; null for any other command.</summary>
    public static string? Announcement(string command)
    {
        command = command.Trim().TrimStart('/');
        if (!command.StartsWith("say ", StringComparison.OrdinalIgnoreCase)) return null;
        var text = ColourCode().Replace(command[4..], "").Trim();
        return text.Length > 0 ? text : null;
    }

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
