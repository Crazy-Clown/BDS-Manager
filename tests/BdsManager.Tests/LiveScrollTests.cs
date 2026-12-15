using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BdsManager;
using Xunit;

namespace BdsManager.Tests;

public class LiveScrollTests
{
    private const int WmVScroll = 0x0115, SbVert = 1, SbThumbTrack = 5, FullDrag = 0x0010;

    [Theory]
    [InlineData("Panel", 0)] // Windows Forms' own panel waits until the mouse button is released
    [InlineData("LiveScrollPanel", 100)]
    [InlineData("LiveScrollTabPage", 100)]
    public void Scrolls_during_a_drag_when_Windows_does_not_show_window_contents_while_dragging(string kind, int expected)
    {
        var position = -1;
        var thread = new Thread(() =>
        {
            using Panel panel = kind switch
            {
                "LiveScrollPanel" => new LiveScrollPanel(),
                "LiveScrollTabPage" => new LiveScrollTabPage("Test"),
                _ => new Panel { AutoScroll = true },
            };
            using var tabs = new TabControl { Size = new System.Drawing.Size(220, 240) };
            if (panel is TabPage page)
            {
                tabs.TabPages.Add(page);
                tabs.CreateControl();
            }
            panel.Size = new System.Drawing.Size(200, 200);
            panel.Controls.Add(new Label { Size = new System.Drawing.Size(50, 1000) });
            panel.CreateControl();
            typeof(ScrollableControl).GetMethod("SetScrollState", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(panel, [FullDrag, false]);

            SetScrollPos(panel.Handle, SbVert, 100, false);
            SendMessage(panel.Handle, WmVScroll, SbThumbTrack, 0);
            position = -panel.AutoScrollPosition.Y;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Equal(expected, position);
    }

    [DllImport("user32.dll")]
    private static extern int SetScrollPos(nint window, int bar, int position, bool redraw);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
