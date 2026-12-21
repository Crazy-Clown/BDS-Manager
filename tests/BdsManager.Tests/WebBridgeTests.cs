using BdsManager;

namespace BdsManager.Tests;

public sealed class WebBridgeTests
{
    [Fact]
    public void A_request_goes_through_as_one_line_and_back()
    {
        var request = new WebMessage(WebMessage.Request) { Id = 7, User = "Admin", Action = WebBridge.Command, Instance = "Survival", Command = "time set day" };
        var line = WebBridge.Encode(request);
        Assert.StartsWith(WebBridge.Prefix, line);
        Assert.DoesNotContain('\n', line);
        Assert.Equal(request, WebBridge.Decode(line) with { List = null, Lines = null }); // records compare lists by reference
    }

    [Fact]
    public void Instances_and_console_lines_go_through()
    {
        var instances = new WebMessage(WebMessage.Instances)
        {
            List = [new WebInstance("Survival", "#ff8800", "Running", true, false, true, true, "2/10", "Island", "1.26.71.1", "survival")],
        };
        var back = WebBridge.Decode(WebBridge.Encode(instances))!;
        Assert.Equal(instances.List, back.List);

        var console = new WebMessage(WebMessage.Console) { Instance = "Survival", Lines = ["[INFO] Server started.", "line \"two\" \\ ünïcode"], Reset = true };
        var lines = WebBridge.Decode(WebBridge.Encode(console))!;
        Assert.Equal(console.Lines, lines.Lines);
        Assert.True(lines.Reset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("info: Microsoft.Hosting.Lifetime[14] Now listening")]
    [InlineData("certificate abc")]
    [InlineData("bdsm not json")]
    [InlineData("bdsm {}")] // no type
    public void Other_lines_are_not_messages(string? line) => Assert.Null(WebBridge.Decode(line));

    [Theory]
    [InlineData("say hello", null)]
    [InlineData("", "The command is empty.")]
    [InlineData("   ", "The command is empty.")]
    [InlineData("say hi\nstop", "The command must be one line.")]
    [InlineData("say hi\rstop", "The command must be one line.")]
    public void A_console_command_from_the_web_is_one_line(string command, string? problem) => Assert.Equal(problem, WebBridge.CommandProblem(command));

    [Fact]
    public void A_very_long_command_is_refused() =>
        Assert.NotNull(WebBridge.CommandProblem(new string('a', WebBridge.MaxCommandLength + 1)));

    [Fact]
    public void Only_known_actions_are_requests()
    {
        Assert.Equal(["command", "do", "restart", "set", "start", "stop"], WebBridge.Actions.Order());
        Assert.DoesNotContain("kill", WebBridge.Actions);
    }
}
