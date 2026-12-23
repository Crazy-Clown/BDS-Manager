namespace BdsManager;

/// <summary>
/// Places pop-up windows in the middle of the BDS Manager window, or in the middle of the screen when the main window
/// is hidden in the tray or minimized. Always kept fully on that screen.
/// </summary>
internal static class WindowPlacement
{
    /// <summary>A window made small enough for a screen, and moved so that all of it is on it.</summary>
    public static Rectangle Within(Rectangle window, Rectangle work)
    {
        var (wide, high) = (Math.Min(window.Width, work.Width), Math.Min(window.Height, work.Height));
        return new Rectangle(Math.Clamp(window.X, work.Left, work.Right - wide), Math.Clamp(window.Y, work.Top, work.Bottom - high), wide, high);
    }

    /// <summary>Call from the pop-up's OnLoad, when its final (DPI-scaled) size is known.</summary>
    public static void Center(Form popup)
    {
        // Form.Owner isn't set by ShowDialog(owner), so fall back to the main window.
        var owner = popup.Owner ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        var overOwner = owner is { Visible: true, WindowState: not FormWindowState.Minimized } && owner != popup;

        var screen = overOwner ? Screen.FromControl(owner!) : Screen.FromPoint(Cursor.Position);
        var area = overOwner ? owner!.Bounds : screen.WorkingArea;
        var work = screen.WorkingArea;

        var x = area.Left + (area.Width - popup.Width) / 2;
        var y = area.Top + (area.Height - popup.Height) / 2;
        x = Math.Max(work.Left, Math.Min(x, work.Right - popup.Width));
        y = Math.Max(work.Top, Math.Min(y, work.Bottom - popup.Height));

        popup.StartPosition = FormStartPosition.Manual;
        popup.Location = new Point(x, y);
    }
}
