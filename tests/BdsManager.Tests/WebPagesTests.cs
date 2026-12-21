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
            .Where(v => v is not ("accent" or "face" or "light" or "lip" or "ink" or "hover")) // set in app.css itself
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
}
