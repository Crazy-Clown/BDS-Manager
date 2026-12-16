using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// Whether to draw the white box around the control that has the keyboard. Only while someone moves around with the Tab
/// key; the first mouse click takes it away. (Windows' own cue, ShowFocusCues, stays on for good after one key.)
/// </summary>
internal sealed class KeyboardFocus : IMessageFilter
{
    public static bool Shown { get; private set; }

    /// <summary>Called once, before any window is created.</summary>
    public static void Watch() => Application.AddMessageFilter(new KeyboardFocus());

    public bool PreFilterMessage(ref Message m)
    {
        const int keyDown = 0x0100, leftDown = 0x0201, rightDown = 0x0204, middleDown = 0x0207, frameLeftDown = 0x00A1;
        if (m.Msg == keyDown && (Keys)(int)m.WParam == Keys.Tab && (Control.ModifierKeys & (Keys.Control | Keys.Alt)) == 0) Show(true);
        else if (m.Msg is leftDown or rightDown or middleDown or frameLeftDown) Show(false);
        return false; // only looking
    }

    private static void Show(bool shown)
    {
        if (Shown == shown) return;
        Shown = shown;
        Control.FromChildHandle(GetFocus())?.Invalidate();
    }

    [DllImport("user32.dll")]
    private static extern nint GetFocus();
}
