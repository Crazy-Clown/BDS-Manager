namespace BdsManager;

// Windows Forms only moves a scrolling area's content when the mouse button is released if Windows' "Show window
// contents while dragging" is off, as it often is over Remote Desktop. These always move it while the bar is dragged.

/// <summary>A scrolling panel that scrolls while its scroll bar is dragged, whatever the Windows setting.</summary>
public sealed class LiveScrollPanel : Panel
{
    public LiveScrollPanel() => AutoScroll = true;

    protected override void WndProc(ref Message m)
    {
        if (LiveScroll.IsScroll(m)) SetScrollState(ScrollStateFullDrag, true);
        base.WndProc(ref m);
    }
}

/// <summary>A tab page that scrolls while its scroll bar is dragged, whatever the Windows setting.</summary>
public sealed class LiveScrollTabPage : TabPage
{
    public LiveScrollTabPage(string title) : base(title) => AutoScroll = true;

    protected override void WndProc(ref Message m)
    {
        if (LiveScroll.IsScroll(m)) SetScrollState(ScrollStateFullDrag, true);
        base.WndProc(ref m);
    }
}

internal static class LiveScroll
{
    private const int WmHScroll = 0x0114, WmVScroll = 0x0115;

    public static bool IsScroll(in Message m) => m.Msg is WmHScroll or WmVScroll;
}
