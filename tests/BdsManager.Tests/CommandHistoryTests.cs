using BdsManager;

namespace BdsManager.Tests;

public sealed class CommandHistoryTests
{
    [Fact]
    public void Up_goes_back_and_Down_comes_forward_to_what_was_typed()
    {
        var history = new CommandHistory();
        Assert.Null(history.Older(""));
        history.Add("list");
        history.Add("time set day");
        history.Add("say hi");

        Assert.Equal("say hi", history.Older(""));
        Assert.Equal("time set day", history.Older("say hi"));
        Assert.Equal("list", history.Older("time set day"));
        Assert.Null(history.Older("list")); // nothing older: the box keeps it
        Assert.Equal("time set day", history.Newer("list"));
        Assert.Equal("say hi", history.Newer("time set day"));
        Assert.Equal("", history.Newer("say hi")); // back to the empty box
        Assert.Null(history.Newer(""));
    }

    [Fact]
    public void Arrows_are_left_to_the_suggestions_while_something_else_is_typed()
    {
        var history = new CommandHistory();
        history.Add("list");
        Assert.True(history.Owns(""));
        Assert.False(history.Owns("ti"));
        Assert.Equal("list", history.Older(""));
        Assert.True(history.Owns("list"));
        Assert.False(history.Owns("list 2")); // changed after it was brought back
        Assert.Null(history.Newer("list 2"));
    }

    [Fact]
    public void The_last_30_are_kept_and_a_repeat_once()
    {
        var history = new CommandHistory();
        for (var i = 1; i <= 40; i++) history.Add($"say {i}");
        history.Add("say 40");
        history.Add("  ");
        Assert.Equal(30, history.Count);
        var text = "";
        string? oldest = null;
        while (history.Older(text) is { } older) oldest = text = older;
        Assert.Equal("say 11", oldest);
    }
}
