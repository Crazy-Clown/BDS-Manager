namespace BdsManager;

// The blur over the window while a pop-up is in front of it.
public sealed partial class MainForm
{
    private WindowBlur.Cover? _blur;

    /// <summary>The window is blurred now, because a pop-up is in front of it.</summary>
    internal bool Blurred => _blur != null;

    /// <summary>
    /// Windows switches this window off while a pop-up that has to be answered first is open, whichever it is: one of BDS
    /// Manager's own, a question, or a file picker. That is when it is blurred. A pop-up opened from that pop-up changes
    /// nothing here, so those all stay sharp, and the blur goes when the last of them is closed.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x000A) ShowBlur(m.WParam == 0); // WM_ENABLE
    }

    private void ShowBlur(bool on)
    {
        if (!on)
        {
            if (_blur is not { } cover) return;
            _blur = null;
            Controls.Remove(cover);
            cover.Dispose();
            return;
        }
        if (_blur != null || IsDisposed || Disposing) return;
        using var picture = WindowBlur.Capture(this);
        if (picture == null) return; // hidden or minimized: nothing to see
        _blur = new WindowBlur.Cover(WindowBlur.Blurred(picture, DeviceDpi))
        {
            Bounds = ClientRectangle,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        Controls.Add(_blur);
        _blur.BringToFront();
        _blur.Update(); // drawn before the pop-up appears
    }
}
