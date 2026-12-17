namespace BdsManager;

/// <summary>
/// The Status section of <see cref="DeleteInstanceWindow"/> and <see cref="DeleteWorldWindow"/>: the instance with its colour,
/// and in a line each what becomes of what belongs to it. <see cref="NewWorldWindow"/> shows with it where the world goes.
/// </summary>
internal sealed class DeleteStatus : TableLayoutPanel
{
    private static readonly Font NameFont = new(Ore.BodyBold.FontFamily, 14f, FontStyle.Bold);
    private readonly TableLayoutPanel _rows = new() { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
    private IReadOnlyList<(string Name, string Text, Color Colour)> _shown = [];

    /// <param name="heading">What it is about; "Status" if null.</param>
    public DeleteStatus(string instance, Color colour, string? heading = null)
    {
        DoubleBuffered = true;
        ColumnCount = 2;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Ore.PanelDark;
        Padding = new Padding(14, 10, 14, 10);
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = new Label { Text = heading ?? T("Status"), AutoSize = true, Font = Ore.Label, ForeColor = Ore.Muted, Margin = new Padding(0, 0, 0, 6) };
        Controls.Add(title, 0, 0);
        SetColumnSpan(title, 2);
        Controls.Add(new Swatch(colour) { Size = new Size(26, 26), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 10, 6) }, 0, 1);
        Controls.Add(new Label
        {
            Text = instance, AutoSize = true, MaximumSize = new Size(620, 0), UseMnemonic = false, Anchor = AnchorStyles.Left,
            Font = NameFont, ForeColor = Ore.Text, Margin = new Padding(0, 0, 0, 4),
        }, 1, 1);
        Controls.Add(_rows, 0, 2);
        SetColumnSpan(_rows, 2);
    }

    public void Show(IReadOnlyList<(string Name, string Text, Color Colour)> rows)
    {
        if (rows.SequenceEqual(_shown)) return;
        _shown = rows;
        // Made once and used again, as controls added later don't get the size of the screen's scaling.
        _rows.SuspendLayout();
        while (_rows.Controls.Count < rows.Count * 2)
        {
            _rows.Controls.Add(new Label { AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, ForeColor = Ore.Muted, Margin = new Padding(0, 2, 12, 2) });
            _rows.Controls.Add(new Label { AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 2, 0, 2) });
        }
        for (var i = 0; i < _rows.Controls.Count; i++)
        {
            var (label, used) = (_rows.Controls[i], i / 2 < rows.Count);
            label.Visible = used;
            if (!used) continue;
            var (name, text, colour) = rows[i / 2];
            label.Text = i % 2 == 0 ? name : text;
            if (i % 2 == 1) (label.ForeColor, label.MaximumSize) = (colour, new Size(LogicalToDeviceUnits(570), 0));
        }
        _rows.ResumeLayout(performLayout: true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Ore.Frame(e.Graphics, Ore.Outline, ClientRectangle, LogicalToDeviceUnits(2));
    }

    private sealed class Swatch(Color colour) : Control
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Math.Max(1, LogicalToDeviceUnits(1));
            Ore.Fill(e.Graphics, Parent!.BackColor, ClientRectangle);
            InstanceColours.Paint(e.Graphics, colour, Rectangle.Inflate(ClientRectangle, -2 * t, -2 * t), t);
        }
    }
}
