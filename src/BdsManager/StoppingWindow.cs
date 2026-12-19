using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>Five dots that go up and down one after the other, like a wave: something is being worked on.</summary>
internal sealed class WaveDots : Control
{
    public const int Count = 5;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public WaveDots()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Size = new Size(200, 56);
        AccessibleRole = AccessibleRole.ProgressBar;
        _timer.Tick += (_, _) => Invalidate();
    }

    /// <summary>How high dot number <paramref name="dot"/> is at a time, from 0 (resting) to 1 (the top of its bounce). Each dot follows the one before it, and between two waves they all rest.</summary>
    public static double Lift(int dot, double seconds)
    {
        const double wave = 1.5, bounce = 0.6, apart = 0.13; // a wave every 1.5 s; a dot is up for 0.6 s, 0.13 s after the one before it
        var at = (seconds - dot * apart) % wave;
        if (at < 0) at += wave;
        return at >= bounce ? 0 : Math.Sin(at / bounce * Math.PI);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _timer.Enabled = Visible && !IsDisposed;
    }

    /// <summary>Draws the five dots in the middle of an area, as they are at a time.</summary>
    /// <param name="size">How big a dot is; they are a little more than twice that apart, and go up by a little more than that.</param>
    public static void Paint(Graphics g, Rectangle area, int size, Color resting, Color up, double seconds)
    {
        var (step, rise) = (size * 13 / 6, size * 7 / 6);
        var before = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var left = area.X + (area.Width - ((Count - 1) * step + size)) / 2;
        var rest = area.Y + (area.Height - size) / 2 + rise / 2;
        for (var i = 0; i < Count; i++)
        {
            var lift = Lift(i, seconds);
            // Brighter on the way up, so the wave is seen even from the corner of the eye.
            using var brush = new SolidBrush(Blend(resting, up, lift));
            g.FillEllipse(brush, left + i * step, rest - (float)(lift * rise), size, size);
        }
        g.SmoothingMode = before;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var (resting, up) = ColoursOn(BackColor, Ore.Text);
        Paint(g, ClientRectangle, LogicalToDeviceUnits(12), resting, up, _clock.Elapsed.TotalSeconds);
    }

    /// <summary>
    /// The colours of the dots on a background, in any theme: at the top of a bounce the wanted colour, or black or white
    /// if that stands out too little there; at rest the same, fainter, but never so faint that it is hard to see.
    /// </summary>
    public static (Color Resting, Color Up) ColoursOn(Color background, Color wanted)
    {
        var up = Contrast(wanted, background) >= 4.5 ? wanted
            : Contrast(Color.White, background) >= Contrast(Color.Black, background) ? Color.White : Color.Black;
        var resting = Blend(background, up, 0.62);
        return (Contrast(resting, background) >= 3 ? resting : up, up);
    }

    /// <summary>How far apart two colours are in brightness, from 1 (the same) to 21 (black on white).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Part(int value) { var s = value / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        static double Light(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        var (first, second) = (Light(a), Light(b));
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static Color Blend(Color from, Color to, double part) =>
        Color.FromArgb((int)(from.R + (to.R - from.R) * part), (int)(from.G + (to.G - from.G) * part), (int)(from.B + (to.B - from.B) * part));

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Shown over the main window while the servers are stopped before BDS Manager closes: the window behind it is blurred and
/// cannot be used, and the dots say that it is being worked on. It has nothing to click: it goes when the servers have stopped.
/// </summary>
internal sealed class StoppingWindow : OreForm
{
    private readonly Form _over;
    private bool _done;

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr window, bool enable);

    /// <summary>The button was pressed, where there is one: the work goes on without this window.</summary>
    public event Action? ButtonPressed;

    public StoppingWindow(Form over, int servers, Icon icon)
        : this(over, icon, T("Stopping Servers"), T("Stopping all instances and running worlds."), T("BDS Manager closes when this is done.")) { }

    /// <summary>The same window for other work that takes a while, with a button if the work can go on without it.</summary>
    public StoppingWindow(Form over, Icon icon, string title, string heading, string note, string? button = null)
    {
        _over = over;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(28, 22, 28, 22) };
        stack.Controls.Add(new Label
        {
            Text = heading,
            AutoSize = true, Anchor = AnchorStyles.None, Font = Ore.Heading, UseMnemonic = false, Margin = new Padding(6, 0, 6, 6),
        });
        stack.Controls.Add(new WaveDots { Anchor = AnchorStyles.None, Margin = new Padding(6, 4, 6, 4), AccessibleName = title });
        stack.Controls.Add(new Label
        {
            Text = note,
            AutoSize = true, Anchor = AnchorStyles.None, ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(6, 6, 6, 0),
        });
        if (button != null)
        {
            var go = new OreButton { Text = button, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(6, 16, 6, 0) };
            go.Click += (_, _) => ButtonPressed?.Invoke();
            stack.Controls.Add(go);
        }
        Controls.Add(stack);
        ResumeLayout(performLayout: true);
    }

    /// <summary>Opens it over the window, which is switched off the way it is for any pop-up: that is what blurs it.</summary>
    public void Open()
    {
        EnableWindow(_over.Handle, false);
        Show(_over);
        Update(); // drawn before the servers are told to stop, which comes next on this thread
    }

    /// <summary>The servers were not stopped after all: the window behind can be used again.</summary>
    public void Done()
    {
        _done = true;
        if (!_over.IsDisposed && _over.IsHandleCreated) EnableWindow(_over.Handle, true);
        Close();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_done && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; // Alt+F4: it waits for the servers
        base.OnFormClosing(e);
    }
}
