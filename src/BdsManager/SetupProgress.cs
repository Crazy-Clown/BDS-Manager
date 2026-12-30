namespace BdsManager;

/// <summary>
/// The progress bar of the New Instance and Delete Instance windows, and of setting up the service, for all steps together: "Step 2 of 6: Install the
/// server", the percentage, and the bar. A light runs over the bar while something goes on. At the end it stays, full, or
/// red where it stopped.
/// </summary>
internal sealed class SetupProgress : Control
{
    private readonly System.Windows.Forms.Timer _move = new() { Interval = 30 };
    private int _steps = 1, _step, _light;
    private double _done, _shown; // in steps; what is shown glides to what is done
    private string _text = "";
    private bool _working, _failed;

    public SetupProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.ProgressBar;
        Size = new Size(200, 56);
        _move.Tick += (_, _) =>
        {
            _shown = _done - _shown < 0.005 ? _done : _shown + (_done - _shown) * 0.2;
            _light = (_light + 2) % 160;
            if (!_working && _shown == _done) _move.Stop();
            Invalidate();
        };
    }

    /// <summary>A font of its own, for a window on another thread: a font can't be used by two at once.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Font? OwnFont { get; init; }

    /// <summary>How much of all steps is done, in percent.</summary>
    public int Percent => (int)Math.Round(_done * 100 / _steps);

    public void Start(int steps)
    {
        (_steps, _step, _done, _shown, _light, _working, _failed) = (Math.Max(1, steps), 0, 0, 0, 0, true, false);
        _move.Start();
        Say("");
    }

    /// <summary>A step begins.</summary>
    /// <param name="step">Its number, from 0.</param>
    public void Begin(int step, string title)
    {
        _step = step;
        _done = Math.Max(_done, step); // never back
        var (number, count) = (step + 1, _steps);
        Say(T($"Step {number} of {count}") + ": " + title);
    }

    /// <summary>How much of the step that goes on is done.</summary>
    public void Part(int percent)
    {
        _done = Math.Max(_done, _step + Math.Clamp(percent, 0, 100) / 100.0);
        Say(_text);
    }

    public void End(int step)
    {
        _done = Math.Max(_done, step + 1);
        Say(_text);
    }

    /// <summary>All is done, or it stopped where it is.</summary>
    public void Finish(bool succeeded)
    {
        (_working, _failed) = (false, !succeeded);
        if (succeeded) _done = _steps;
        _move.Start(); // until it has got there
        Say(succeeded ? T("All steps are done") : T("Stopped"));
    }

    private void Say(string text)
    {
        _text = text;
        AccessibleName = text;
        AccessibleDescription = $"{Percent}%";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int U(int units) => LogicalToDeviceUnits(units);
        const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        Ore.Fill(g, BackColor, ClientRectangle);
        var skin = _failed ? Ore.RedSkin : Ore.GreenSkin;
        var font = OwnFont ?? Ore.BodyBold;
        Ore.DrawText(g, _text, font, new Rectangle(0, 0, Width - U(70), U(24)), Ore.Text, line | TextFormatFlags.Left);
        Ore.DrawText(g, $"{Percent}%", font, new Rectangle(Width - U(70), 0, U(70), U(24)), Ore.Text, line | TextFormatFlags.Right);

        var t = U(2);
        var bar = new Rectangle(0, U(27), Width, U(24));
        Ore.Box(g, bar, Ore.TrackSkin, t, 0);
        var inner = Rectangle.Inflate(bar, -t, -t);
        var full = inner with { Width = (int)(inner.Width * _shown / _steps) };
        if (full.Width > 0)
        {
            Ore.Fill(g, skin.Face, full);
            Ore.Fill(g, skin.Light, full.X, full.Y, full.Width, t);
            Ore.Fill(g, skin.Bevel, full.X, full.Bottom - t, full.Width, t);
        }
        if (_working) // the light goes over the whole bar, so it can be seen before the first step is done
        {
            var width = inner.Width / 6;
            var light = Rectangle.Intersect(inner, new Rectangle(inner.X + (inner.Width + width) * _light / 160 - width, inner.Y, width, inner.Height));
            if (light.Width > 0)
            {
                using var brush = new SolidBrush(Color.FromArgb(50, Color.White));
                g.FillRectangle(brush, light);
            }
        }
        for (var i = 1; i < _steps; i++) // a notch between the steps
            Ore.Fill(g, Ore.Outline, inner.X + inner.Width * i / _steps - t / 2, inner.Y, t, inner.Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _move.Dispose();
        base.Dispose(disposing);
    }
}
