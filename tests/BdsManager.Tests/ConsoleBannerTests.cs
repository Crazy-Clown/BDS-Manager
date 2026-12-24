using System.Drawing;
using BdsManager;

namespace BdsManager.Tests;

public sealed class ConsoleBannerTests
{
    private static readonly BannerFacts Facts = new("My World", "Main", "Survival", "Hard", "1.26.71.1");

    private static readonly string[] Original =
    [
        "#####################################################",
        "#                                                   #",
        "#               LOADING VANILLA WORLD               #",
        "#                                                   #",
        "#####################################################",
    ];

    private static List<string> Show(BannerFilter filter, IEnumerable<string> lines, Func<IReadOnlyList<string>>? banner) =>
        [.. lines.SelectMany(l => filter.Next(l, banner))];

    [Fact]
    public void The_banner_is_replaced_and_everything_around_it_stays()
    {
        string[] lines = ["[INFO] Difficulty: 3 HARD", "[INFO] ", "", .. Original, "[INFO] Opening level", ""];
        Assert.Equal(["[INFO] Difficulty: 3 HARD", "[INFO] ", "", "mine", "", "[INFO] Opening level"], Show(new(), lines, () => ["mine"]));
        Assert.Equal(["[INFO] Difficulty: 3 HARD", "[INFO] ", "[INFO] Opening level"], Show(new(), lines, () => []));
        Assert.Equal(lines, Show(new(), lines, null)); // the original
    }

    [Fact]
    public void Lines_that_only_look_like_a_banner_are_shown_as_they_were()
    {
        string[] lines =
        [
            "", "", "a", "",                                                    // empty lines
            Original[0], "# my add-on #", Original[0], "b",                       // another banner
            Original[0], "not one", Original[0], "", .. Original, "c",           // one that breaks off, then the real one
        ];
        Assert.Equal(["", "", "a", "", Original[0], "# my add-on #", Original[0], "b", Original[0], "not one", Original[0], "", "mine", "", "c"], Show(new(), lines, () => ["mine"]));

        var filter = new BannerFilter(); // the server stops in the middle of it
        Assert.Empty(Show(filter, ["", Original[0], Original[1]], () => ["mine"]));
        Assert.Equal(["", Original[0], Original[1]], filter.Rest());
        Assert.Empty(filter.Rest());

        filter = new BannerFilter(); // the original is chosen while lines wait
        Assert.Empty(filter.Next("", () => ["mine"]));
        Assert.Equal(["", .. Original], Show(filter, Original, null));
    }

    [Fact]
    public void The_frame_is_as_wide_as_its_text_and_straight()
    {
        var lines = ConsoleBanner.Lines(ConsoleBannerKind.World, null, Facts, null);
        Assert.Equal(4, lines.Count);
        Assert.Single(lines.Select(l => l.Length).Distinct());
        Assert.Contains("My World", lines[1]);
        Assert.Contains("Main  ·  Survival  ·  Hard", lines[2]);

        var wide = ConsoleBanner.Lines(ConsoleBannerKind.World, null, Facts with { World = "我的世界" }, null);
        Assert.Equal(wide[0].Length, wide[1].Length + 4); // four characters that take the room of two
        var coded = ConsoleBanner.Lines(ConsoleBannerKind.World, null, Facts with { World = "§6My W\norld" }, 'c');
        Assert.All(coded, l => Assert.StartsWith("§c", l));
        Assert.Contains(" My World ", coded[1]);
        Assert.All(ConsoleBanner.Lines(ConsoleBannerKind.World, null, Facts with { World = new string('x', 300) }, null), l => Assert.True(l.Length < 80));
    }

    [Fact]
    public void The_cat_has_the_world_and_its_settings_beside_it()
    {
        Assert.Equal([@"  /\_/\", " ( o.o )   My World", "  > ^ <    Main - Survival, Hard (1.26.71.1)"], ConsoleBanner.Lines(ConsoleBannerKind.Cat, null, Facts, null));
        Assert.Equal([@"§c  /\_/\", "§c ( o.o )   My World", "§c  > ^ <    §bMain - Survival, Hard (1.26.71.1)"], ConsoleBanner.Lines(ConsoleBannerKind.Cat, null, Facts, 'c'));
        Assert.Equal("  > ^ <    Main", ConsoleBanner.Lines(ConsoleBannerKind.Cat, null, new("My World", "Main", "", "", ""), null)[2]);
    }

    [Fact]
    public void A_banner_of_ones_own_is_filled_in_once_and_keeps_its_colours()
    {
        var lines = ConsoleBanner.Lines(ConsoleBannerKind.Custom, "** {World} **\r\n\r\n§a{instance} {mode} {difficulty} {version} {other}", Facts with { World = "{version}" }, 'c');
        Assert.Equal(["§c** {version} **", "", "§aMain Survival Hard 1.26.71.1 {other}"], lines);
        Assert.Equal(ConsoleBanner.MaxLines, ConsoleBanner.Lines(ConsoleBannerKind.Custom, string.Join('\n', Enumerable.Repeat("x", 50)), Facts, null).Count);
        Assert.Empty(ConsoleBanner.Lines(ConsoleBannerKind.Hidden, "x", Facts, 'c'));
    }

    [Fact]
    public void An_instance_gets_the_nearest_colour_of_Minecraft()
    {
        Assert.Equal('c', ConsoleBanner.CodeOf(Color.FromArgb(250, 90, 80)));
        Assert.Equal('9', ConsoleBanner.CodeOf(Color.FromArgb(80, 90, 250)));
    }

    [Fact]
    public void The_log_file_has_no_colour_codes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bdsm-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var log = new ActivityLog(folder, () => new DateTime(2026, 12, 24)))
            {
                log.Write("> say §cHello §lall§r, 5 § each");
                log.Write("§a╔══╗");
            }
            Assert.Equal(["> say Hello all, 5 § each", "╔══╗"], File.ReadAllLines(Directory.GetFiles(folder).Single()));
        }
        finally { Directory.Delete(folder, true); }
    }
}
