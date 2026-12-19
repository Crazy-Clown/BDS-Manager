using System.Drawing;

namespace BdsManager.Tests;

/// <summary>Server Actions stays open for a click on the title bar, so the window can be dragged with it.</summary>
public sealed class ServerActionsPopupTests
{
    private static readonly Rectangle Window = new(100, 100, 800, 600);
    private static readonly Rectangle Client = new(108, 131, 784, 561); // below a title bar of 31 pixels, inside a frame of 8

    [Theory]
    [InlineData(400, 110, true)]  // the title bar
    [InlineData(103, 400, true)]  // the frame at the left
    [InlineData(400, 400, false)] // inside the window: closes as before
    [InlineData(50, 400, false)]  // another window, or the desktop
    [InlineData(400, 99, false)]  // just above the window
    public void A_click_on_the_title_bar_keeps_it_open(int x, int y, bool keeps) =>
        Assert.Equal(keeps, MainForm.OnTitleBar(Window, Client, new Point(x, y)));
}
