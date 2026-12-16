using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>
/// What an instance posts on Discord, and where. The address of the webhook is like a password: whoever has it can post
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

    /// <summary>Where messages go now; null if nowhere.</summary>
    public string? PostTo() => Enabled ? ReadAddress() : null;

    /// <summary>Null if there is none, or if it was encrypted on another PC or by another Windows user.</summary>
    public string? ReadAddress() => ProtectedAddress.Length == 0 ? null : DiscordWebhook.Unprotect(ProtectedAddress);
}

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
    public static string Payload(string text) => JsonSerializer.Serialize(new
    {
        content = text.Length <= MaxMessageLength ? text : text[..(MaxMessageLength - 1)] + "…",
        allowed_mentions = new { parse = Array.Empty<string>() },
        flags = 4, // no link previews
    });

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
