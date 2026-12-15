using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// Dark mode: the window colours chosen with the Dark mode box under Open Dir. Windows Forms draws the controls; this
/// switches the mode while windows are open (no restart, so a running server isn't disturbed) and keeps the status
/// colours readable on either background.
/// </summary>
public static class Theme
{
    // Each status colour on a light background, and the one that replaces it on a dark background.
    private static readonly (Color Light, Color Dark)[] StatusColours =
    [
        (Color.DarkGreen, Color.LightGreen),
        (Color.ForestGreen, Color.LimeGreen),
        (Color.DarkOrange, Color.Orange),
        (Color.Firebrick, Color.Salmon),
        (Color.DarkRed, Color.LightCoral),
        (Color.RoyalBlue, Color.CornflowerBlue),
    ];

    public static Color Green => Pick(Color.DarkGreen);
    public static Color BrightGreen => Pick(Color.ForestGreen);
    public static Color Orange => Pick(Color.DarkOrange);
    public static Color Red => Pick(Color.Firebrick);
    public static Color DeepRed => Pick(Color.DarkRed);
    public static Color Blue => Pick(Color.RoyalBlue);

    private static Color Pick(Color light) => Convert(light, Application.IsDarkModeEnabled);

    /// <summary>A status colour's version for the given mode. Any other colour is returned as it is.</summary>
    public static Color Convert(Color colour, bool dark)
    {
        foreach (var (light, darkVersion) in StatusColours)
            if (colour == light || colour == darkVersion) return dark ? darkVersion : light;
        return colour;
    }

    /// <summary>Sets the mode for windows opened from now on. Called before the first window is created.</summary>
    public static void SetMode(bool dark) => Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);

    /// <summary>Changes the mode, including every window that is already open.</summary>
    public static void Switch(bool dark)
    {
        SetMode(dark);
        foreach (var form in Application.OpenForms.Cast<Form>().ToList())
        {
            if (!form.IsHandleCreated) continue;
            SendMessage(form.Handle, WmSetRedraw, 0, 0); // repaint once at the end, not control by control
            try
            {
                // The form keeps its own window (server output is delivered through it); only its title bar changes.
                var useDark = Application.IsDarkModeEnabled ? 1 : 0;
                _ = DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
                foreach (Control child in form.Controls) Renew(child);
            }
            finally
            {
                SendMessage(form.Handle, WmSetRedraw, 1, 0);
            }
            RedrawWindow(form.Handle, 0, 0, RdwInvalidate | RdwErase | RdwFrame | RdwAllChildren);
        }
    }

    /// <summary>Windows picks a control's light or dark look when its handle is created, so each one is created again.</summary>
    private static void Renew(Control control)
    {
        var dark = Application.IsDarkModeEnabled;
        // Only set a colour that changes: setting one stops a control following its parent.
        if (Convert(control.ForeColor, dark) is var colour && colour != control.ForeColor) control.ForeColor = colour;
        switch (control)
        {
            case ListView list:
                foreach (ListViewItem item in list.Items)
                    if (Convert(item.ForeColor, dark) is var itemColour && itemColour != item.ForeColor) item.ForeColor = itemColour;
                break;
            case TextBoxBase or ComboBox when control.BackColor.IsSystemColor:
                // The background brush is kept until the colour changes, so it would still be the other mode's.
                control.BackColor = Color.Gray;
                control.ResetBackColor();
                break;
            case ButtonBase { FlatStyle: FlatStyle.Standard } button:
                // The object that paints a button is kept until it is measured or drawn in another style.
                button.FlatStyle = FlatStyle.Flat;
                button.GetPreferredSize(Size.Empty);
                button.FlatStyle = FlatStyle.Standard;
                break;
        }
        Fix(control);
        if (control.IsHandleCreated) RecreateHandle(control);
        foreach (var child in control.Controls.Cast<Control>().ToList()) Renew(child);
    }

    /// <summary>Corrects the controls Windows Forms leaves light (or invisible) in dark mode, in a window that has just been built.</summary>
    public static void FixAll(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            Fix(child);
            FixAll(child);
        }
    }

    private static void Fix(Control control)
    {
        var dark = Application.IsDarkModeEnabled;
        if (control is TabPage page)
        {
            // The visual style paints tab pages white whatever the mode.
            if (dark) page.BackColor = SystemColors.Control;
            else page.ResetBackColor();
            page.UseVisualStyleBackColor = !dark;
        }
        else if (control is ProgressBar bar)
        {
            if (dark) bar.BackColor = SystemColors.ControlLight;
            else bar.ResetBackColor();
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RecreateHandle")]
    private static extern void RecreateHandle(Control control);

    private const int WmSetRedraw = 0x000B;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const uint RdwInvalidate = 0x1, RdwErase = 0x4, RdwAllChildren = 0x80, RdwFrame = 0x400;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

/// <summary>A group box with a quiet grey border in dark mode, where Windows Forms draws a bright white one.</summary>
internal sealed class ThemedGroupBox : GroupBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (!Application.IsDarkModeEnabled)
        {
            base.OnPaint(e);
            return;
        }
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var inset = LogicalToDeviceUnits(8);
        var text = TextRenderer.MeasureText(e.Graphics, Text, Font, new Size(Math.Max(1, Width - 2 * inset), Height), flags);
        using (var pen = new Pen(Color.FromArgb(85, 85, 85)))
            e.Graphics.DrawRectangle(pen, 0, text.Height / 2, Width - 1, Height - text.Height / 2 - 1);
        var title = new Rectangle(inset, 0, text.Width, text.Height);
        using (var back = new SolidBrush(BackColor)) e.Graphics.FillRectangle(back, title);
        TextRenderer.DrawText(e.Graphics, Text, Font, title, ForeColor, flags);
    }
}
