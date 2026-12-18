using System.Net;
using System.Text.Json;
using Xunit;

namespace BdsManager.Tests;

public class DiscordTests
{
    private static readonly string Token = new('a', 60);
    private static readonly string Address = $"https://discord.com/api/webhooks/123456789012345678/{Token}";
    private static readonly string Other = Address.Replace("123456789012345678", "223456789012345678");

    /// <summary>Stands in for Discord: nothing here reaches the internet.</summary>
    private sealed class FakeDiscord(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        private int _next;
        public List<(string Address, string Text)> Received { get; } = [];
        public TaskCompletionSource? Hold { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            lock (Received) Received.Add((request.RequestUri!.ToString(), TextOf(json.RootElement)));
            if (Hold != null) await Hold.Task;
            var n = Interlocked.Increment(ref _next) - 1;
            return n < answers.Length ? answers[n]() : new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        private static string TextOf(JsonElement message) => message.TryGetProperty("content", out var content) ? content.GetString()!
            : message.GetProperty("embeds")[0] is var embed ? $"[{embed.GetProperty("author").GetProperty("name").GetString()} {embed.GetProperty("color").GetInt32():X6}] {embed.GetProperty("description").GetString()}" : "";
    }

    private static Func<HttpResponseMessage> Answer(HttpStatusCode status, string body = "") => () => new(status) { Content = new StringContent(body) };

    private static (DiscordSender Sender, List<string> Log, List<TimeSpan> Waits) Sender(HttpMessageHandler discord)
    {
        var (log, waits) = (new List<string>(), new List<TimeSpan>());
        return (new DiscordSender(log.Add, discord, wait => { waits.Add(wait); return Task.CompletedTask; }), log, waits);
    }

    [Fact]
    public void Only_the_address_of_a_Discord_webhook_is_taken()
    {
        Assert.Equal(Address, DiscordWebhook.Normalize(Address));
        Assert.Equal(Address, DiscordWebhook.Normalize($"  <{Address}/> \r\n"));
        Assert.Equal(Address, DiscordWebhook.Normalize(Address.Replace("discord.com", "ptb.discord.com")));
        Assert.Equal(Address, DiscordWebhook.Normalize(Address.Replace("discord.com/api", "discordapp.com/api/v10")));
        Assert.Equal(Address + "?thread_id=223456789012345678", DiscordWebhook.Normalize(Address + "?wait=true&thread_id=223456789012345678"));
        foreach (var wrong in new[]
                 {
                     "", "hello", "https://discord.com/channels/123456789012345678/123456789012345678", "https://discord.gg/abc",
                     Address.Replace("https", "http"), Address.Replace("discord.com", "discord.com.example.org"), Address.Replace("discord.com", "example.org"),
                     Address.Replace("https://", "https://example.org@evil."), Address.Replace("discord.com", "discord.com:8443"),
                     Address[..^30], Address + "/slack", Address + "/../../x",
                 })
            Assert.Null(DiscordWebhook.Normalize(wrong));
    }

    [Fact]
    public void The_address_is_saved_encrypted_and_for_each_instance()
    {
        var settings = new AppSettings();
        Assert.Null(settings.Discord.Public.ReadAddress());
        Assert.Null(settings.Discord.Private.ReadAddress());
        Assert.False(settings.Discord.Public.Joined); // names are only posted once asked for
        Assert.False(settings.Discord.Public.Left);
        Assert.False(settings.Discord.Public.FirstTime);
        Assert.False(settings.DiscordModule); // off until it is switched on
        settings.Discord.Public.ProtectedAddress = DiscordWebhook.Protect(Address);
        settings.Discord.Private.ProtectedAddress = DiscordWebhook.Protect(Other);
        var json = JsonSerializer.Serialize(settings);
        Assert.DoesNotContain(Token, json);
        Assert.DoesNotContain("webhooks", json);
        var read = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(Address, read.Discord.Public.ReadAddress());
        Assert.Equal(Other, read.Discord.Private.ReadAddress());

        Assert.Null(new DiscordChannel { ProtectedAddress = "AAAA" }.ReadAddress()); // from another PC
        Assert.Null(new DiscordChannel { ProtectedAddress = "not base64!" }.ReadAddress());
        Assert.NotNull(JsonSerializer.Deserialize<AppSettings>("""{"Discord":null}""")!.Discord);
        Assert.NotNull(JsonSerializer.Deserialize<AppSettings>("""{"Discord":{"Public":null,"Private":null}}""")!.Discord.Private);
        Assert.False(typeof(AppSettings).GetProperty(nameof(AppSettings.Discord))!.IsDefined(typeof(AppWideAttribute), false));
        Assert.True(typeof(AppSettings).GetProperty(nameof(AppSettings.DiscordModule))!.IsDefined(typeof(AppWideAttribute), false));
    }

    [Fact]
    public void Names_are_shown_as_they_are_and_notify_nobody()
    {
        Assert.Equal(@"\_\*Alex\*\_ 1", DiscordWebhook.Plain("_*Alex*_ 1"));
        Assert.Equal(@"\@everyone \<\@1\>", DiscordWebhook.Plain("@everyone\n <@1>"));
        Assert.Equal("**Zoë 世界**", DiscordWebhook.Bold("Zoë 世界"));
        using var json = JsonDocument.Parse(DiscordWebhook.Payload("hi @everyone"));
        Assert.Equal(0, json.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        using var longOne = JsonDocument.Parse(DiscordWebhook.Payload(new string('x', 5000)));
        Assert.Equal(DiscordWebhook.MaxMessageLength, longOne.RootElement.GetProperty("content").GetString()!.Length);
    }

    /// <summary>The switches are in two columns: in the smallest window, half of it has to be enough for the text in every language.</summary>
    [Theory]
    [InlineData("english")]
    [InlineData("german")]
    [InlineData("french")]
    [InlineData("spanish")]
    [InlineData("arabic")]
    [InlineData("chinese-simplified")]
    [InlineData("chinese-traditional")]
    public void The_switches_fit_beside_each_other(string language)
    {
        using var stream = typeof(AppSettings).Assembly.GetManifestResourceStream($"BdsManager.languages.{language}.json")!;
        using var json = JsonDocument.Parse(stream);
        var texts = json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object).SelectMany(p => p.Value.EnumerateObject()).ToList();
        foreach (var key in new[]
                 {
                     "dc-ev-online", "dc-ev-offline", "dc-ev-joined", "dc-ev-left", "discord-first", "discord-say", "discord-restart", "dc-ev-crash",
                     "dc-ev-backup-ok", "dc-ev-backup-failed", "discord-update", "dc-ev-app-available", "dc-ev-app-ok", "dc-ev-app-failed",
                 })
        {
            var text = texts.Single(t => t.Name == "worlds." + key).Value.GetString()!;
            using var box = new OreCheckBox { Text = text, Switch = true, AutoSize = true };
            Assert.True(box.GetPreferredSize(System.Drawing.Size.Empty).Width <= 365 * box.DeviceDpi / 96, $"{language}: \"{text}\" is {box.GetPreferredSize(System.Drawing.Size.Empty).Width} wide");
        }
    }

    [Theory]
    [InlineData("say Hello all", "Hello all")]
    [InlineData("/SAY  §aHello §lall", "Hello all")]
    [InlineData("say", null)]
    [InlineData("say §a", null)]
    [InlineData("saying no", null)]
    [InlineData("stop", null)]
    [InlineData("title @a title §cWelcome back", "Welcome back")]
    [InlineData("title @a actionbar Hi", "Hi")]
    [InlineData("title @a clear", null)]
    [InlineData("tellraw @a {\"rawtext\":[{\"text\":\"§dHello \"},{\"text\":\"all\"}]}", "Hello all")]
    [InlineData("tellraw @a {broken", null)]
    public void Only_messages_for_the_players_are_announcements(string command, string? text) => Assert.Equal(text, DiscordWebhook.Announcement(command));

    [Fact]
    public void Reads_how_long_to_wait()
    {
        Assert.Equal(TimeSpan.FromSeconds(1.5), DiscordWebhook.RetryAfter("9", """{"retry_after": 1.5}"""));
        Assert.Equal(TimeSpan.FromSeconds(9), DiscordWebhook.RetryAfter("9", "<html>"));
        Assert.Equal(TimeSpan.FromSeconds(5), DiscordWebhook.RetryAfter(null, "[]"));
        Assert.Equal(TimeSpan.FromSeconds(300), DiscordWebhook.RetryAfter("86400", ""));
    }

    [Fact]
    public async Task Messages_go_out_in_order_and_waiting_ones_together()
    {
        var hold = new TaskCompletionSource();
        var discord = new FakeDiscord { Hold = hold };
        var (sender, log, _) = Sender(discord);
        sender.Post(Address, "one");
        while (true) { lock (discord.Received) if (discord.Received.Count == 1) break; await Task.Delay(5); }
        sender.Post(Address, "two");
        sender.Post(Address, "three");
        sender.Post(Address + "?thread_id=1", "elsewhere");
        hold.SetResult();
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal([(Address, "one"), (Address, "two\nthree"), (Address + "?thread_id=1", "elsewhere")], discord.Received);
        Assert.Empty(log);
        sender.Post(Address, "four"); // starts again
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal(4, discord.Received.Count);
    }

    [Fact]
    public void Waits_when_Discord_says_so_and_tries_again_when_it_is_out_of_reach()
    {
        var discord = new FakeDiscord(Answer(HttpStatusCode.TooManyRequests, """{"retry_after": 2}"""), Answer(HttpStatusCode.BadGateway),
            () => throw new HttpRequestException("No such host is known. (discord.com:443)"));
        var (sender, log, waits) = Sender(discord);
        sender.Post(Address, "hello");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal(4, discord.Received.Count);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)], waits);
        Assert.Empty(log);
    }

    [Fact]
    public void Gives_up_after_a_while_without_naming_the_address()
    {
        var down = Enumerable.Repeat(Answer(HttpStatusCode.ServiceUnavailable), 4).ToArray();
        var discord = new FakeDiscord(down);
        var (sender, log, _) = Sender(discord);
        sender.Post(Address, "lost");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Contains("503", Assert.Single(log));
        Assert.DoesNotContain(Token, log[0]);
        sender.Post(Address, "back");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal("back", discord.Received[^1].Text);
    }

    [Fact]
    public async Task Stops_posting_to_a_deleted_webhook_until_a_test_works()
    {
        var discord = new FakeDiscord(Answer(HttpStatusCode.NotFound));
        var (sender, log, _) = Sender(discord);
        sender.Post(Address, "one");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.True(sender.IsGone(Address));
        Assert.DoesNotContain(Token, Assert.Single(log));
        sender.Post(Address, "two");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Single(discord.Received);

        Assert.Equal(DiscordAnswer.Sent, (await sender.TestAsync(Address, "test")).Answer);
        Assert.False(sender.IsGone(Address));
        sender.Post(Address, "three");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal(["one", "test", "three"], discord.Received.Select(r => r.Text));
    }

    [Fact]
    public void An_instance_has_a_public_and_a_private_channel_with_their_own_messages()
    {
        var own = new DiscordSettings();
        Assert.Empty(own.Addresses(DiscordEvent.Online)); // nothing is set up

        own.Public.ProtectedAddress = DiscordWebhook.Protect(Address);
        own.Private.ProtectedAddress = DiscordWebhook.Protect(Other);
        Assert.Equal([Address, Other], own.Addresses(DiscordEvent.Online));
        Assert.Equal([Address, Other], own.Addresses(DiscordEvent.Offline));
        Assert.Equal([Other], own.Addresses(DiscordEvent.Crash));
        Assert.Equal([Other], own.Addresses(DiscordEvent.BackupFailed));
        Assert.Equal([Other], own.Addresses(DiscordEvent.ServerUpdate));
        Assert.Equal([Other], own.Addresses(DiscordEvent.AppUpdateAvailable));
        Assert.Equal([Other], own.Addresses(DiscordEvent.AppUpdateSucceeded));
        Assert.Equal([Other], own.Addresses(DiscordEvent.AppUpdateFailed));
        Assert.Equal([Address], own.Addresses(DiscordEvent.RestartWarning)); // for the admins it is off at first
        foreach (var quiet in new[] { DiscordEvent.Joined, DiscordEvent.Left, DiscordEvent.FirstTime, DiscordEvent.Say, DiscordEvent.BackupSucceeded })
            Assert.Empty(own.Addresses(quiet));

        // Each switch is for its own channel.
        own.Public.Set(DiscordEvent.Offline, false);
        Assert.Equal([Other], own.Addresses(DiscordEvent.Offline));
        Assert.Equal([Address, Other], own.Addresses(DiscordEvent.Online));
        own.Private.Set(DiscordEvent.Say, true);
        own.Public.Set(DiscordEvent.Joined, true);
        Assert.Equal([Other], own.Addresses(DiscordEvent.Say));
        Assert.Equal([Address], own.Addresses(DiscordEvent.Joined));
        Assert.Empty(own.Addresses(DiscordEvent.Left));

        // The public channel has no switch for what only admins should read, whatever a settings file says.
        foreach (var what in Enum.GetValues<DiscordEvent>()) own.Public.Set(what, true);
        Assert.Equal([Other], own.Addresses(DiscordEvent.Crash));
        Assert.Equal([Other], own.Addresses(DiscordEvent.BackupFailed));
        Assert.False(own.Wants(false, DiscordEvent.AppUpdateFailed));
        foreach (var what in Enum.GetValues<DiscordEvent>())
        {
            own.Private.Set(what, true);
            Assert.True(own.Private.Wants(what));
            own.Private.Set(what, false);
            Assert.False(own.Private.Wants(what));
            Assert.Contains(what, DiscordSettings.PublicEvents.Concat(DiscordSettings.PrivateEvents)); // each has a switch somewhere
        }

        // Both channels with the same webhook: a message is posted once.
        var same = new DiscordSettings();
        same.Public.ProtectedAddress = same.Private.ProtectedAddress = DiscordWebhook.Protect(Address);
        Assert.Equal([Address], same.Addresses(DiscordEvent.Online));

        // One channel is enough.
        var half = new DiscordSettings();
        half.Private.ProtectedAddress = DiscordWebhook.Protect(Other);
        Assert.Equal([Other], half.Addresses(DiscordEvent.Online));
    }

    [Fact]
    public void Settings_from_before_the_two_channels_start_afresh()
    {
        var before = JsonSerializer.Serialize(new
        {
            Discord = new { ProtectedAddress = DiscordWebhook.Protect(Address), Enabled = true, Players = true, SharedWebhook = false },
            SharedDiscord = new { ProtectedAddress = DiscordWebhook.Protect(Other), Enabled = true },
        });
        var settings = JsonSerializer.Deserialize<AppSettings>(before)!;
        Assert.False(settings.DiscordModule);
        Assert.Equal("", settings.Discord.Public.ProtectedAddress);
        Assert.Equal("", settings.Discord.Private.ProtectedAddress);
        Assert.False(settings.Discord.Public.Joined);
        Assert.DoesNotContain("SharedDiscord", JsonSerializer.Serialize(settings)); // the old webhooks are not kept
    }

    [Fact]
    public async Task Messages_have_the_name_and_colour_of_their_instance_and_are_not_mixed()
    {
        var hold = new TaskCompletionSource();
        var discord = new FakeDiscord { Hold = hold };
        var (sender, _, _) = Sender(discord);
        var (one, two) = (new DiscordMark("One", 0x00FFFF), new DiscordMark("Two", 0));
        sender.Post(Address, "first", one);
        while (true) { lock (discord.Received) if (discord.Received.Count == 1) break; await Task.Delay(5); }
        sender.Post(Address, "a", new DiscordMark("One", 0x00FFFF));
        sender.Post(Address, "b", one);
        sender.Post(Address, "c", two);
        sender.Post(Address, "for all");
        hold.SetResult();
        Assert.True(sender.Finish(TimeSpan.FromSeconds(10)));
        Assert.Equal(["[One 00FFFF] first", "[One 00FFFF] a\nb", "[Two 000001] c", "for all"], discord.Received.Select(r => r.Text));
        using var json = JsonDocument.Parse(DiscordWebhook.Payload("hi @everyone", one));
        Assert.Equal(0, json.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        Assert.False(json.RootElement.TryGetProperty("flags", out _)); // it would hide the coloured part
    }
}
