using BdsManager;

namespace BdsManager.Tests;

public sealed class ConsoleInputTests
{
    [Fact]
    public void A_message_becomes_the_command_of_its_kind()
    {
        Assert.Equal("list", ConsoleInput.Command(CommandKind.Console, " list "));
        Assert.Equal("say Hello all", ConsoleInput.Command(CommandKind.Say, "Hello all"));
        Assert.Equal("say §cHello", ConsoleInput.Command(CommandKind.Say, "Hello", 'c'));
        Assert.Equal("list", ConsoleInput.Command(CommandKind.Console, "list", 'c'));
        Assert.Equal("say §cHi all", ConsoleInput.Command(CommandKind.Console, "say Hi all", 'c'));
        Assert.Equal("w \"A B\" §cHi", ConsoleInput.Coloured("w \"A B\" Hi", 'c'));
        Assert.Equal("title @a subtitle §cHi", ConsoleInput.Coloured("title @a subtitle Hi", 'c'));
        Assert.Equal("title @a clear", ConsoleInput.Coloured("title @a clear", 'c'));
        Assert.Equal("tellraw @a {\"rawtext\":[{\"text\":\"§cHi\"},{\"text\":\"x\"}]}", ConsoleInput.Coloured("tellraw @a {\"rawtext\":[{\"text\":\"Hi\"},{\"text\":\"x\"}]}", 'c'));
        Assert.Contains("w \"A B\" ", ConsoleInput.PlayerSuggestions(["A B", "Alex"]));
        Assert.Contains("msg Alex ", ConsoleInput.PlayerSuggestions(["A B", "Alex"]));
        Assert.Equal("w \"Steve Smith\" §cHi", ConsoleInput.Command(CommandKind.Whisper, "Hi", 'c', "Steve Smith"));
        Assert.Equal("w @a Hi", ConsoleInput.Command(CommandKind.Whisper, "Hi"));
        Assert.Equal(("Alex", "come here"), ConsoleInput.Addressed("@alex come here", ["Al", "Alex"]));
        Assert.Equal(("Al", ""), ConsoleInput.Addressed("@Al ", ["Al", "Alex"]));
        Assert.Null(ConsoleInput.Addressed("@Bob hi", ["Al"]));
        Assert.Null(ConsoleInput.Addressed("hi @Al", ["Al"]));
        Assert.Equal("title \"Alex\" title Hi", ConsoleInput.Command(CommandKind.Title, "Hi", null, "Alex"));
        Assert.StartsWith("tellraw \"Alex\" {", ConsoleInput.Command(CommandKind.Tellraw, "Hi", null, "Alex"));
        Assert.Equal("title @a title Welcome", ConsoleInput.Command(CommandKind.Title, "Welcome"));
        Assert.Equal("tellraw @a {\"rawtext\":[{\"text\":\"He said \\\"hi\\\" \\\\ Grüße\"}]}", ConsoleInput.Command(CommandKind.Tellraw, "He said \"hi\" \\ Grüße"));
    }

    [Fact]
    public void Colour_codes_become_coloured_parts()
    {
        var runs = ConsoleInput.Runs("> say §cHello §lbig§r world\nnext");
        Assert.Equal(["> say ", "Hello big", " world\n", "next"], runs.Select(r => r.Text));
        Assert.Null(runs[0].Colour);
        Assert.Equal(System.Drawing.Color.FromArgb(255, 85, 85), runs[1].Colour);
        Assert.Null(runs[2].Colour);
        Assert.Null(runs[3].Colour);
        Assert.Equal("plain", Assert.Single(ConsoleInput.Runs("plain")).Text);
    }

    [Fact]
    public void In_a_tellraw_the_colour_ends_with_its_text()
    {
        var runs = ConsoleInput.Runs("> tellraw @a {\"rawtext\":[{\"text\":\"§aHe said \\\"hi\\\"\"}]}\n> w \"Alex\" §chi \"there\"");
        Assert.Equal(["> tellraw @a {\"rawtext\":[{\"text\":\"", "He said \\\"hi\\\"", "\"}]}\n", "> w \"Alex\" ", "hi \"there\""], runs.Select(r => r.Text));
        Assert.Null(runs[0].Colour);
        Assert.Equal(System.Drawing.Color.FromArgb(85, 255, 85), runs[1].Colour);
        Assert.Null(runs[2].Colour);
        Assert.Null(runs[3].Colour);
        Assert.Equal(System.Drawing.Color.FromArgb(255, 85, 85), runs[4].Colour); // not JSON: the colour goes to the end of the line
    }

    [Fact]
    public void A_setting_line_is_told_from_a_command()
    {
        var options = ServerOptions.All();
        var (option, value) = ConsoleInput.Setting("Online-Mode = TRUE", options)!.Value;
        Assert.Equal("online-mode", option.Id);
        Assert.Equal("true", value);
        Assert.Equal("Dropped", ConsoleInput.Setting("chat-restriction=dropped", options)!.Value.Value);
        Assert.Null(ConsoleInput.Setting("gamerule pvp true", options));
        Assert.Null(ConsoleInput.Setting("no-such-setting=1", options));
    }

    [Fact]
    public void Rules_and_settings_are_suggested()
    {
        var all = ConsoleInput.Suggestions(GameRules.All(), ServerOptions.All());
        Assert.Contains("gamerule keepinventory true", all);
        Assert.Contains("gamerule keepinventory false", all);
        Assert.Contains("gamerule spawnradius 10", all);
        Assert.Contains("online-mode=false", all);
        Assert.Contains("chat-restriction=Dropped", all);
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.DoesNotContain(all, s => ServerOptions.All().Any(o => o.Secret && s.StartsWith(o.Id + "=")));
    }
}
