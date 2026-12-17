namespace BdsManager;

/// <summary>
/// Something the user should look at, set apart from the rest of a page: a heading in orange, what it is about as a list of
/// names and values, and what to do in plain text.
/// </summary>
internal sealed class NoticeBox : Control
{
    private const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    private string _heading = "", _text = "";
    private IReadOnlyList<(string Name, string Value)> _rows = [];

    public NoticeBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Dock = DockStyle.Fill;
        AutoSize = true; // as high as its text
        Margin = new Padding(4, 8, 4, 8);
        AccessibleRole = AccessibleRole.Alert;
        Visible = false;
    }

    public void Set(string heading, string text, IReadOnlyList<(string Name, string Value)>? rows = null)
    {
        rows ??= [];
        if (heading == _heading && text == _text && rows.SequenceEqual(_rows)) return;
        (_heading, _text, _rows) = (heading, text, rows);
        AccessibleName = string.Join(". ", new[] { heading }.Concat(rows.Select(r => $"{r.Name}: {r.Value}")).Append(text));
        Parent?.PerformLayout(this, nameof(PreferredSize));
        Invalidate();
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    public override Size GetPreferredSize(Size proposedSize) =>
        new(U(300), Arrange(null, proposedSize.Width is > 0 and < 20000 ? proposedSize.Width : Width));

    protected override void OnPaint(PaintEventArgs e) => Arrange(e.Graphics, Width);

    /// <summary>Draws everything for this width, or only finds out how high it gets.</summary>
    private int Arrange(Graphics? g, int width)
    {
        if (g != null)
        {
            Ore.Fill(g, Ore.FieldShade, ClientRectangle);
            Ore.Frame(g, Ore.Outline, ClientRectangle, U(1));
            Ore.Fill(g, Ore.Orange, 0, 0, U(5), Height);
            Ore.DrawText(g, "⚠", Ore.Heading, new Rectangle(U(14), U(8), U(30), U(28)), Ore.Orange, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        }
        var (left, right, y) = (U(46), width - U(14), U(11));
        int Say(string text, Font font, Color colour, int x, int to)
        {
            var room = new Size(Math.Max(U(60), to - x), int.MaxValue);
            var height = TextRenderer.MeasureText(text, font, room, Wrapped).Height;
            if (g != null) Ore.DrawText(g, text, font, new Rectangle(x, y, room.Width, height), colour, Wrapped);
            return height;
        }
        y += Say(_heading, Ore.Heading, Ore.Orange, left, right) + U(6);
        if (_rows.Count > 0)
        {
            var names = Math.Min((right - left) / 2, _rows.Max(r => TextRenderer.MeasureText(r.Name, Ore.BodyBold, Size.Empty, TextFormatFlags.NoPrefix).Width) + U(18));
            foreach (var (name, value) in _rows)
            {
                if (g != null) Ore.Fill(g, Ore.PanelLight, left, y, right - left, U(1));
                y += U(6);
                y += Math.Max(Say(name, Ore.BodyBold, Ore.Text, left, left + names), Say(value, Ore.Body, Ore.Text, left + names, right)) + U(6);
            }
            if (g != null) Ore.Fill(g, Ore.PanelLight, left, y, right - left, U(1));
            y += U(8);
        }
        return y + Say(_text, Ore.Body, Ore.Muted, left, right) + U(12);
    }
}
