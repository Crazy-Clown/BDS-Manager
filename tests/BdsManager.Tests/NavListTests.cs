using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace BdsManager.Tests;

public class NavListTests
{
    private static OreNavList Make(int height, out List<OreNavButton> rows)
    {
        var list = new OreNavList { Size = new Size(250, height) };
        rows = [.. Enumerable.Range(1, 11).Select(i => new OreNavButton(new OrePage($"Page {i}", OreIcons.Server)) { Height = 30 })];
        foreach (var row in rows) list.Add(row);
        return list;
    }

    [Fact]
    public void Without_room_for_all_pages_it_scrolls_and_shows_the_chosen_one() => OreTests.OnUiThread(() =>
    {
        using var list = Make(200, out var rows);
        Assert.Equal(130, list.MostOffset);
        Assert.Equal(0, rows[0].Top);
        rows[10].Checked = true;
        Assert.Equal(200, rows[10].Bottom);
        list.Offset = 9999;
        Assert.Equal(130, list.Offset);
        rows[0].Checked = true;
        Assert.Equal(0, rows[0].Top);
        list.Offset = 100;
        list.Height = 400; // now all of them fit
        Assert.Equal((0, 0), (list.Offset, rows[0].Top));
    });

    [Fact]
    public void The_bar_is_only_there_when_needed_and_the_mouse_is_over_it() => OreTests.OnUiThread(() =>
    {
        using var list = Make(200, out _);
        Assert.False(list.BarShown);
        list.ShowBar();
        Assert.True(list.BarShown);
        Assert.True(list.BarBounds is { Height: > 20 and < 200 } bar && bar.Right <= list.Width);
        list.Height = 400;
        Assert.False(list.BarShown);
        list.ShowBar();
        Assert.False(list.BarShown);
    });

    [Theory]
    [InlineData(0, 0, 1366, 720, 1620, 1290, 1366, 720)] // a small screen at 150%
    [InlineData(0, 0, 2560, 1400, 1800, 1260, 1800, 1260)]
    public void The_window_is_never_larger_than_the_screen(int x, int y, int w, int h, int wide, int high, int fitsWide, int fitsHigh)
    {
        var fitted = WindowPlacement.Within(new Rectangle(300, 200, wide, high), new Rectangle(x, y, w, h));
        Assert.Equal(new Size(fitsWide, fitsHigh), fitted.Size);
        Assert.True(new Rectangle(x, y, w, h).Contains(fitted));
    }
}
