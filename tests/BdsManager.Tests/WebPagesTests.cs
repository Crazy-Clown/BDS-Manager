using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BdsManager;

namespace BdsManager.Tests;

public sealed class WebPagesTests
{
    private static string WebFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "BdsManager.Web"));

    /// <summary>The webui.* keys the pages use: in the C# of the web server and in app.js (start, stop and restart are made from the action).</summary>
    private static IReadOnlySet<string> UsedKeys()
    {
        var sources = Directory.GetFiles(WebFolder(), "*.cs").Append(Path.Combine(WebFolder(), "Assets", "app.js")).Select(File.ReadAllText);
        // Whole keys only, not a prefix such as "webui.warning-" that the script completes.
        var keys = sources.SelectMany(s => Regex.Matches(s, @"""(webui\.[a-z0-9-]*[a-z0-9])""").Select(m => m.Groups[1].Value)).ToHashSet();
        keys.UnionWith(["webui.start", "webui.stop", "webui.restart", "webui.warning-firewall"]);
        // The Summary page's tiles: "webui.summary-" and the page.
        keys.UnionWith(new[] { "instances", "updates", "players", "console", "worlds", "recovery" }.Select(p => "webui.summary-" + p));
        return keys;
    }

    [Fact]
    public void Every_text_of_the_pages_is_in_the_English_file()
    {
        var english = Lang.OfficialTexts()[Lang.English];
        var used = UsedKeys();
        Assert.True(used.Count > 15);
        Assert.Empty(used.Where(k => !english.ContainsKey(k)));
    }

    [Fact]
    public void Every_colour_the_pages_use_comes_from_each_theme()
    {
        var css = File.ReadAllText(Path.Combine(WebFolder(), "Assets", "app.css"));
        var used = Regex.Matches(css, @"var\(--([a-z0-9-]+)").Select(m => m.Groups[1].Value)
            .Where(v => v is not ("accent" or "chosen" or "face" or "light" or "lip" or "ink" or "hover" or "top-h" or "frame-max")) // set in app.css itself, or by app.js (accent, chosen: an instance's colour; top-h: where the bar ends; frame-max: 1920 pixels of the screen)
            .ToHashSet();
        foreach (var theme in OreThemes.All)
        {
            var sent = MainForm.WebSettingsOf(theme, "english").Css!;
            Assert.All(used, name => Assert.Contains($"--{name}:", sent));
        }
    }

    [Fact]
    public void The_settings_carry_the_theme_s_font_and_look()
    {
        var java = MainForm.WebSettingsOf(OreThemes.Java, "german");
        Assert.Equal("Monocraft.ttf", java.Font);
        Assert.True(java.Flat);
        Assert.Equal("german", java.Language);
        var bedrock = MainForm.WebSettingsOf(OreThemes.Bedrock, "english");
        Assert.Equal("PixelifySans.ttf", bedrock.Font);
        Assert.False(bedrock.Flat);
        Assert.Contains("--page: #313233;", bedrock.Css);
        Assert.Contains("color-scheme: dark", bedrock.Css);
        Assert.Contains("color-scheme: light", MainForm.WebSettingsOf(OreThemes.BedrockLight, "english").Css);
    }

    [Fact]
    public void An_instance_is_shown_with_its_colour_as_css() =>
        Assert.Equal("#ff8000", MainForm.WebInstanceOf(new InstanceInfo(new Instance { Name = "A" }, "A", System.Drawing.Color.FromArgb(255, 128, 0), "", "—",
            new InstancePorts(19132, null, null, null, false), "Offline", System.Drawing.Color.Gray, false, true, false, null, null, false, null)).Colour);

    [Fact]
    public void The_console_box_gets_the_desktop_s_kinds_colours_and_suggestions()
    {
        var help = MainForm.WebConsoleHelpOf(dark: false);
        Assert.Equal(WebBridge.Kinds, help.Kinds.Select(k => k.Key));
        Assert.False(help.Kinds[0].HasColour); // a command is sent as typed
        Assert.False(help.Kinds[1].HasTo);     // a "say" is for everyone
        Assert.True(help.Kinds[2].HasTo && help.Kinds[2].HasColour);
        Assert.Equal(Enumerable.Range(0, 16), help.Colours.Select(c => c.Index));
        Assert.Equal("#ffaa00", help.Colours[6].Hex);
        Assert.Contains("gamerule", help.Suggestions);
        Assert.DoesNotContain(help.Suggestions, s => s.Contains('=')); // the Advanced page's settings aren't on the web
        Assert.Contains("{to}", help.Words["to"]);
        Assert.False(help.Dark);
    }

    [Fact]
    public void Worlds_and_a_message_s_kind_colour_and_player_go_through()
    {
        var worlds = new WebMessage(WebMessage.Worlds)
        {
            Instance = "A",
            WorldList = [new WebWorld("Bedrock level", "Running", true, true, true, [new WebRow("Seed", "123")])],
        };
        var back = WebBridge.Decode(WebBridge.Encode(worlds))!;
        Assert.Equal("Bedrock level", back.WorldList![0].Name);
        Assert.True(back.WorldList[0].Running);
        Assert.Equal("123", back.WorldList[0].Rows[0].Value);

        var request = new WebMessage(WebMessage.Request) { Action = WebBridge.Command, Command = "hello", Key = "whisper", Value = "c", To = "Steve" };
        var asked = WebBridge.Decode(WebBridge.Encode(request))!;
        Assert.Equal(("whisper", "c", "Steve"), (asked.Key, asked.Value, asked.To));
    }

    [Fact]
    public void The_player_logs_page_lists_today_s_visits_newest_first()
    {
        var now = DateTime.Today.AddHours(15);
        DateTime At(double hours) => DateTime.Today.AddHours(hours).ToUniversalTime();
        Visit[] visits =
        [
            new("1", "Yesterday", "W", At(-5), At(-4)),
            new("2", "Overnight", "W", At(-1), At(1)),
            new("3", "Alex", "W", At(9), At(10.5)),
            new("4", "Steve", "", At(14), null),
        ];
        var log = MainForm.WebPlayerLogOf(visits, now, kept: true);
        Assert.Equal(["Steve", "Alex", "Overnight"], log.Visits.Select(v => v.Name));
        Assert.True(log.Visits[0].Online);
        Assert.DoesNotContain(log.Visits[0].Rows, r => r.Label == "Left"); // still on
        Assert.False(log.Visits[1].Online);
        Assert.Contains(log.Visits[1].Rows, r => r.Label == "Left");
        Assert.True(log.Visits[0].At > log.Visits[1].At);

        var back = WebBridge.Decode(WebBridge.Encode(new WebMessage(WebMessage.PlayerLogs) { Instance = "A", PlayerLog = log }))!;
        Assert.Equal(3, back.PlayerLog!.Visits.Count);
        Assert.True(back.PlayerLog.Kept);
        Assert.Equal(log.Day, back.PlayerLog.Day);
    }

    [Fact]
    public void The_players_page_reads_a_history_without_changing_it()
    {
        var folder = Directory.CreateTempSubdirectory("bdsm-history-").FullName;
        try
        {
            var start = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            var lines = new[]
            {
                new Visit("111", "Steve", "W", start, start.AddHours(1)),
                new Visit("111", "Steve", "W", start.AddDays(1), start.AddDays(1).AddMinutes(30)),
            }.Select(v => System.Text.Json.JsonSerializer.Serialize(v));
            var path = Path.Combine(folder, PlayerHistory.FileName);
            File.WriteAllLines(path, lines);
            var online = Path.Combine(folder, PlayerHistory.OnlineFileName);
            File.WriteAllText(online, "{}"); // a running server's: must stay
            var visits = PlayerHistory.ReadVisits(folder);
            Assert.Equal(2, visits.Count);
            var steve = PlayerHistory.TimesOf(visits, start.AddDays(2))["111"];
            Assert.Equal(TimeSpan.FromMinutes(90), steve.Total);
            Assert.Equal(start.AddDays(1).AddMinutes(30), steve.LastSeen);
            Assert.False(steve.Online);
            Assert.True(File.Exists(online));
            Assert.Empty(PlayerHistory.ReadVisits(Path.Combine(folder, "none")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
