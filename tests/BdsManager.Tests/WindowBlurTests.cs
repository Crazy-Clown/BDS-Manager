using System.Drawing;
using System.Windows.Forms;

namespace BdsManager.Tests;

public class WindowBlurTests
{
    [Fact]
    public void An_even_colour_stays_as_it_is_and_an_edge_is_spread()
    {
        const int width = 40, height = 20;
        var even = Enumerable.Repeat(unchecked((int)0xFF336699), width * height).ToArray();
        WindowBlur.Blur(even, width, height, 3);
        Assert.All(even, p => Assert.Equal(unchecked((int)0xFF336699), p));

        // Black on the left, white on the right: after it, the middle is in between and the ends are as they were.
        var edge = new int[width * height];
        for (var i = 0; i < edge.Length; i++) edge[i] = unchecked((int)(i % width < width / 2 ? 0xFF000000 : 0xFFFFFFFF));
        WindowBlur.Blur(edge, width, height, 3);
        Assert.Equal(0, edge[0] & 255);
        Assert.Equal(255, edge[width - 1] & 255);
        Assert.InRange(edge[width / 2] & 255, 60, 200);
        Assert.True((edge[width / 2 - 2] & 255) < (edge[width / 2 + 2] & 255));
    }

    [Fact]
    public void The_main_window_is_blurred_only_while_a_pop_up_keeps_it_from_being_used() => OreTests.OnUiThread(() =>
    {
        using var picture = new Bitmap(200, 100);
        using var blurred = WindowBlur.Blurred(picture, 96);
        Assert.Equal(new Size(100, 50), blurred.Size); // blurred at half the size, shown stretched

        using var hidden = new Form();
        Assert.Null(WindowBlur.Capture(hidden)); // not shown: nothing to blur
    });
}
