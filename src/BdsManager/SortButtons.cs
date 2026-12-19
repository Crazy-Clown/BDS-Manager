using System.Drawing.Drawing2D;

namespace BdsManager;

/// <summary>
/// One compact button with two halves: the upper one moves something up in its list, the lower one moves it down. The half
/// that can't do anything, because the first is at the top or the last at the bottom, is dimmed and doesn't react.
/// </summary>
internal sealed class SortButtons : Control
{
    private bool _canUp = true, _canDown = true;
    private int _hover, _pressed; // -1 the upper half, 1 the lower half, 0 none

    public event Action? Up, Down;

    public SortButtons()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = new Size(22, 28);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.SpinButton;
    }

    /// <summary>It isn't the first of its list.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool CanUp { get => _canUp; set { if (_canUp == value) return; _canUp = value; Invalidate(); } }

    /// <summary>It isn't the last of its list.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool CanDown { get => _canDown; set { if (_canDown == value) return; _canDown = value; Invalidate(); } }

    private int HalfAt(Point at) => !ClientRectangle.Contains(at) ? 0 : at.Y < Height / 2 ? -1 : 1;
    private bool Can(int half) => Enabled && (half < 0 ? _canUp : half > 0 && _canDown);

    /// <summary>Does what a click on a half does: -1 the upper one, 1 the lower one. Nothing if that half is dimmed.</summary>
    public void Press(int half)
    {
        if (!Can(half)) return;
        (half < 0 ? Up : Down)?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var half = HalfAt(e.Location);
        if (half != _hover) { _hover = half; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        (_hover, _pressed) = (0, 0);
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _pressed = HalfAt(e.Location); Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var half = _pressed;
        _pressed = 0;
        Invalidate();
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && half != 0 && half == HalfAt(e.Location)) Press(half);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Up or Keys.Down)
        {
            Press(e.KeyCode == Keys.Up ? -1 : 1);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var u = Math.Max(1, DeviceDpi / 96);
        var r = ClientRectangle;
        var middle = r.Height / 2;
        Ore.Fill(g, Ore.Panel, r);
        foreach (var half in new[] { -1, 1 })
        {
            var area = half < 0 ? new Rectangle(0, 0, r.Width, middle) : new Rectangle(0, middle, r.Width, r.Height - middle);
            var can = Can(half);
            if (can && _pressed == half) Ore.Fill(g, Ore.PanelDark, area);
            else if (can && _hover == half) Ore.Fill(g, Ore.PanelLight, area);
            // The chevron: bright where a click moves it, faint where there is nowhere to go.
            var colour = can ? Ore.Text : Color.FromArgb(70, Ore.Muted);
            var (cx, cy) = (area.X + area.Width / 2f, area.Y + area.Height / 2f);
            var (w, h) = (area.Width * 0.24f, area.Height * 0.2f);
            using var pen = new Pen(colour, Math.Max(2f, r.Width / 11f)) { StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Miter };
            var before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(pen, half < 0
                ? [new PointF(cx - w, cy + h), new PointF(cx, cy - h), new PointF(cx + w, cy + h)]
                : [new PointF(cx - w, cy - h), new PointF(cx, cy + h), new PointF(cx + w, cy - h)]);
            g.SmoothingMode = before;
        }
        Ore.Fill(g, Ore.Outline, 0, middle, r.Width, u);
        Ore.Frame(g, Focused ? Ore.Focus : Ore.Outline, r, u);
    }
}

/// <summary>The glowing yellow line that shows where something that is being dragged will go when it is let go.</summary>
internal sealed class DropLine : Control
{
    public static readonly Color Glow = Color.FromArgb(0xFF, 0xDD, 0x55);

    public DropLine()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Visible = false;
        Enabled = false; // the mouse goes through it
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = ClientRectangle;
        Ore.Fill(g, Parent?.BackColor ?? Ore.Panel, r);
        // Brightest in the middle, fading out above and below.
        var core = Math.Max(2, r.Height / 5);
        var middle = r.Height / 2f;
        for (var y = 0; y < r.Height; y++)
        {
            var away = Math.Abs(y + 0.5f - middle) / middle;
            var alpha = Math.Abs(y + 0.5f - middle) <= core / 2f ? 255 : (int)(170 * (1 - away) * (1 - away));
            if (alpha > 0) Ore.Fill(g, Color.FromArgb(alpha, Glow), r.X, y, r.Width, 1);
        }
    }
}
