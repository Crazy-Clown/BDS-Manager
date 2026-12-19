using System.ComponentModel;

namespace BdsManager;

// Buttons, check boxes, switches and radio buttons in the Ore UI look (see Ore). Each one is the Windows Forms control
// with its own painting, so the keyboard, focus and screen readers work as they always did.

internal enum ButtonKind { Secondary, Primary, Destructive, Caution, Notice }

/// <summary>A raised button: light grey, green (the main action, or makes something new), red (stops or deletes something), orange (forgets changes not saved yet or opens another instance) or blue (a notice).</summary>
internal sealed class OreButton : Button
{
    private bool _hover, _mouseDown, _keyDown;
    private ButtonKind _kind;

    public OreButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlatStyle = FlatStyle.Flat; // dark mode has Windows draw the standard style itself
        Font = Ore.Label;
        Margin = new Padding(4);
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    /// <summary>
    /// Why the button is greyed out, shown as a tip while the mouse is over it. A disabled control gets no mouse
    /// events, so its parent watches the mouse instead.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? WhyDisabled
    {
        get => _whyDisabled;
        set
        {
            _whyDisabled = value;
            if (!Enabled) Watch();
        }
    }

    private string? _whyDisabled;
    private Control? _watched;
    private ToolTip? _whyTip;
    private bool _whyShown;

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        if (_whyDisabled != null) Watch();
    }

    private void Watch()
    {
        if (_watched == Parent) return;
        if (_watched != null) { _watched.MouseMove -= ParentMouseMove; _watched.MouseLeave -= ParentMouseLeave; }
        _watched = Parent;
        if (_watched != null) { _watched.MouseMove += ParentMouseMove; _watched.MouseLeave += ParentMouseLeave; }
    }

    private void ParentMouseMove(object? sender, MouseEventArgs e)
    {
        var over = !Enabled && Visible && !string.IsNullOrEmpty(_whyDisabled) && Bounds.Contains(e.Location);
        if (over == _whyShown) return;
        if (!over) { HideWhy(); return; }
        _whyTip ??= new ToolTip { ShowAlways = true };
        _whyTip.Show(_whyDisabled, this, 0, Height + 2, 8000);
        _whyShown = true;
    }

    private void ParentMouseLeave(object? sender, EventArgs e) => HideWhy();

    private void HideWhy()
    {
        if (!_whyShown) return;
        _whyShown = false;
        _whyTip?.Hide(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_watched != null) { _watched.MouseMove -= ParentMouseMove; _watched.MouseLeave -= ParentMouseLeave; }
            _whyTip?.Dispose();
            _busyTimer?.Dispose();
            _busyTip?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>The big button in the sidebar: capitals with a shadow.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Hero { get; init; }

    /// <summary>Shows Windows' shield: Windows asks for permission first.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Shield { get; init; }

    /// <summary>A pixel picture beside the text (see OreIcons).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string[]? Picture { get; init; }

    /// <summary>The picture comes after the text, at the end of the button.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PictureLast { get; init; }

    /// <summary>A square in front of the text shows a colour the button stands for; see Swatch.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasSwatch { get; init; }

    /// <summary>The colour of the square; null draws it empty and crossed out, for "none".</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? Swatch
    {
        get;
        set { field = value; Invalidate(); }
    }

    private System.Windows.Forms.Timer? _busyTimer;
    private ToolTip? _busyTip;

    /// <summary>The tip while it is busy.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string BusyText { get; set; } = T("Starting…");

    /// <summary>The tip that is shown now because it is busy, or nothing.</summary>
    internal string BusyTipNow => _busyTip?.GetToolTip(this) ?? "";
    private static readonly System.Diagnostics.Stopwatch BusyClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// What the button stands for is under way: it keeps its size and place, but is grey, without its text, and has the
    /// moving dots on it. A click does nothing until it is over.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Busy
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Cursor = value ? Cursors.Default : Cursors.Hand;
            if (value)
            {
                _busyTimer ??= NewBusyTimer();
                _busyTimer.Start();
            }
            else _busyTimer?.Stop();
            // What it is busy with, as a tip under the mouse: the button itself has no text meanwhile.
            if (value) (_busyTip ??= Ore.NewToolTip()).SetToolTip(this, BusyText);
            else if (_busyTip != null) { _busyTip.SetToolTip(this, ""); _busyTip.Hide(this); } // gone at once, also when it is showing
            Invalidate();
        }
    }

    private System.Windows.Forms.Timer NewBusyTimer()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 30 };
        timer.Tick += (_, _) => { if (Visible && IsHandleCreated) Invalidate(); };
        return timer;
    }

    protected override void OnClick(EventArgs e)
    {
        if (!Busy) base.OnClick(e);
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    private Font TextFont => Text.Any(char.IsDigit) ? Ore.Number : Font; // version numbers stay easy to read

    /// <summary>The other texts this button can have: it is wide enough for each, so it keeps its size when the text changes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<string> OtherTexts { get; init; } = [];

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, TextFont, Size.Empty, TextFormatFlags.HidePrefix);
        foreach (var other in OtherTexts) text.Width = Math.Max(text.Width, TextRenderer.MeasureText(other, TextFont, Size.Empty, TextFormatFlags.HidePrefix).Width);
        return new Size(Math.Max(MinimumSize.Width, text.Width + U(Shield || Picture != null ? 50 : HasSwatch ? 48 : 24)), Math.Max(MinimumSize.Height, text.Height + U(16)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Panel);
        if (Busy)
        {
            // Grey and still, whatever it is otherwise: only the dots move.
            var area = Ore.Box(g, ClientRectangle, Ore.GreySkin, U(2), U(4));
            if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, ClientRectangle, U(2));
            var dot = Math.Max(U(5), Math.Min(U(8), area.Height / 3));
            var (resting, up) = WaveDots.ColoursOn(Ore.GreySkin.Face, Ore.GreySkin.Ink); // seen in every theme
            WaveDots.Paint(g, area, dot, resting, up, BusyClock.Elapsed.TotalSeconds);
            return;
        }
        var pressed = Enabled && ((_mouseDown && _hover) || _keyDown);
        var lit = _hover || pressed;
        var skin = !Enabled ? Ore.OffSkin : Kind switch
        {
            ButtonKind.Primary => lit ? Ore.GreenHover : Ore.GreenSkin,
            ButtonKind.Destructive => lit ? Ore.RedHover : Ore.RedSkin,
            ButtonKind.Caution => lit ? Ore.OrangeHover : Ore.OrangeSkin,
            ButtonKind.Notice => lit ? Ore.BlueHover : Ore.BlueSkin,
            _ => lit ? Ore.GreyHover : Ore.GreySkin,
        };
        var t = U(2);
        var lip = U(4);
        var r = ClientRectangle;
        if (pressed && !Ore.Theme.Flat) r = new Rectangle(r.X, r.Y + lip, r.Width, r.Height - lip); // the button goes down
        var face = Ore.Box(g, r, skin, t, pressed ? 0 : lip);
        if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, ClientRectangle, t);

        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                                      TextFormatFlags.EndEllipsis | TextFormatFlags.HidePrefix;
        if (Shield)
        {
            var size = U(16);
            g.DrawIcon(SystemIcons.Shield, new Rectangle(face.X + U(8), face.Y + (face.Height - size) / 2, size, size));
            face = new Rectangle(face.X + U(24), face.Y, face.Width - U(24), face.Height);
        }
        if (Picture != null)
        {
            var dot = Math.Max(1, (int)Math.Round(U(OreIcons.Size) / (double)OreIcons.Size));
            var size = OreIcons.Size * dot;
            // Greyed out, the picture is too: each colour as a grey, faded halfway into the button.
            Func<char, Color> colours = Enabled ? OreIcons.Colour : c =>
            {
                var colour = OreIcons.Colour(c);
                var grey = (colour.R * 30 + colour.G * 59 + colour.B * 11) / 100;
                return Color.FromArgb((grey + skin.Face.R) / 2, (grey + skin.Face.G) / 2, (grey + skin.Face.B) / 2);
            };
            Ore.Pixels(g, Picture, colours, new Point(Text.Length == 0 ? face.X + (face.Width - size) / 2 : PictureLast ? face.Right - U(8) - size : face.X + U(8), face.Y + (face.Height - size) / 2), dot);
            // The text is centred on the whole button if there is room beside the picture, or else in what is left.
            var taken = U(8) + size + U(4);
            // Measured as one plain line: with the flags for centring, the width that comes back is of no use here.
            if (TextRenderer.MeasureText(Text, TextFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.HidePrefix).Width > face.Width - 2 * taken)
                face = new Rectangle(PictureLast ? face.X : face.X + taken, face.Y, face.Width - taken, face.Height);
        }
        if (HasSwatch)
        {
            // The square, then the text in the room that is left, so they never overlap.
            var size = U(16);
            var square = new Rectangle(face.X + U(8), face.Y + (face.Height - size) / 2, size, size);
            using (var fill = new SolidBrush(Swatch ?? Ore.Page)) g.FillRectangle(fill, square);
            using (var edge = new Pen(Ore.Outline, Math.Max(1, U(1)))) g.DrawRectangle(edge, square.X, square.Y, square.Width - 1, square.Height - 1);
            if (Swatch == null)
            {
                using var none = new Pen(Ore.Muted, Math.Max(1, U(2)));
                g.DrawLine(none, square.Left + U(2), square.Bottom - U(3), square.Right - U(3), square.Top + U(2));
            }
            var taken = U(8) + size + U(2);
            face = new Rectangle(face.X + taken, face.Y, face.Width - taken, face.Height);
        }
        if (Ore.Theme.Shadows)
        {
            // As the Java edition writes on its buttons: the text again behind it, one pixel of the font down and to the right,
            // in a quarter of its brightness. Dark text has no use for a shadow.
            if (skin.Ink.GetBrightness() > 0.5f)
            {
                var font = Hero ? Font : TextFont;
                var by = font.FontFamily.Equals(Ore.Body.FontFamily) ? U(1) : Math.Max(1, (int)Math.Round(font.Height / 11.0));
                Ore.DrawText(g, Text, font, face with { X = face.X + by, Y = face.Y + by }, Color.FromArgb(skin.Ink.R / 4, skin.Ink.G / 4, skin.Ink.B / 4), flags);
            }
        }
        else if (Hero && Enabled && Kind != ButtonKind.Caution) // dark text has no use for a shadow
            Ore.DrawText(g, Text, Font, face with { X = face.X + U(2), Y = face.Y + U(2) }, skin.Lip, flags);
        Ore.DrawText(g, Text, TextFont, face, skin.Ink, flags);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _mouseDown = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _mouseDown = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var over = ClientRectangle.Contains(e.Location);
        if (over != _hover) { _hover = over; Invalidate(); } // dragged off the button, or back on
        base.OnMouseMove(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) { _keyDown = true; Invalidate(); }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) { _keyDown = false; Invalidate(); base.OnKeyUp(e); }
    protected override void OnLostFocus(EventArgs e) { _keyDown = _mouseDown = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e)
    {
        _hover = _mouseDown = _keyDown = false;
        Invalidate();
        base.OnEnabledChanged(e);
        if (Enabled) HideWhy();
        else if (_whyDisabled != null) Watch();
    }
}

/// <summary>A check box: a square with a pixel tick, or an on/off switch for a setting.</summary>
internal sealed class OreCheckBox : CheckBox
{
    private bool _hover;

    public OreCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ore.Label;
        Cursor = Cursors.Hand;
    }

    /// <summary>Drawn as Ore UI's switch, for settings that are on or off.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Switch { get; init; }

    private int U(int units) => LogicalToDeviceUnits(units);
    private bool Wraps => MaximumSize.Width > 0;
    private Size BoxSize => Switch ? new Size(U(50), U(26)) : new Size(U(22), U(22));

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = Wraps
            ? TextRenderer.MeasureText(Text, Font, new Size(MaximumSize.Width - BoxSize.Width - U(12), 0), TextFormatFlags.HidePrefix | TextFormatFlags.WordBreak)
            : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.HidePrefix);
        return new Size(BoxSize.Width + U(8) + text.Width + U(4), Math.Max(BoxSize.Height, text.Height) + U(6));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Panel);
        var box = new Rectangle(new Point(U(1), (Height - BoxSize.Height) / 2), BoxSize);
        if (Switch) PaintSwitch(g, box);
        else PaintBox(g, box, Checked, Enabled, _hover, U(2));
        if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, Rectangle.Inflate(box, U(1), U(1)), U(2));
        var text = new Rectangle(box.Right + U(8), 0, Width - box.Right - U(8), Height);
        Ore.DrawText(g, Text, Font, text, Enabled ? ForeColor : Ore.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HidePrefix |
            (Wraps ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis));
    }

    public static void PaintBox(Graphics g, Rectangle box, bool ticked, bool enabled, bool hover, int t)
    {
        var skin = !enabled ? Ore.OffSkin : ticked ? (hover ? Ore.GreenHover : Ore.GreenSkin) : hover ? Ore.OffSkin : Ore.TrackSkin;
        Ore.Box(g, box, skin, t, 0);
        if (ticked) Ore.Glyph(g, Ore.Tick, enabled ? Color.White : Ore.OffSkin.Ink, box, Math.Max(1, (box.Width - 2 * t) / 10));
    }

    /// <summary>On: green on the left with a line, the raised thumb on the right. Off: the thumb on the left, grey with a ring on the right.</summary>
    private void PaintSwitch(Graphics g, Rectangle box)
    {
        var t = U(2);
        var half = box.Width / 2;
        var track = !Enabled ? Ore.OffSkin : Checked ? Ore.GreenSkin : Ore.TrackSkin;
        var sunk = new Rectangle(Checked ? box.X : box.X + half - t, box.Y + U(3), box.Width - half + t, box.Height - U(3));
        var face = Ore.Box(g, sunk, track, t, 0);
        var ink = !Enabled ? track.Ink : Checked ? Color.White : Ore.Outline;
        if (Checked) Ore.Fill(g, ink, face.X + (face.Width - t) / 2, face.Y + (face.Height - U(9)) / 2, t, U(9));
        else Ore.Frame(g, ink, new Rectangle(face.X + (face.Width - U(9)) / 2, face.Y + (face.Height - U(9)) / 2, U(9), U(9)), t);
        var thumb = new Rectangle(Checked ? box.Right - half - t : box.X, box.Y, half + t, box.Height);
        Ore.Box(g, thumb, !Enabled ? Ore.OffSkin : _hover ? Ore.GreyHover : Ore.GreySkin, t, U(3));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
}

/// <summary>A radio button: a diamond, green while chosen.</summary>
internal sealed class OreRadioButton : RadioButton
{
    private bool _hover;

    public OreRadioButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ore.Label;
        Cursor = Cursors.Hand;
    }

    private int U(int units) => LogicalToDeviceUnits(units);
    private bool Wraps => MaximumSize.Width > 0;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = Wraps
            ? TextRenderer.MeasureText(Text, Font, new Size(MaximumSize.Width - U(36), 0), TextFormatFlags.HidePrefix | TextFormatFlags.WordBreak)
            : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.HidePrefix);
        return new Size(U(36) + text.Width, Math.Max(U(24), text.Height) + U(6));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Panel);
        var skin = !Enabled ? Ore.OffSkin : Checked ? (_hover ? Ore.GreenHover : Ore.GreenSkin) : _hover ? Ore.OffSkin : Ore.TrackSkin;
        var size = U(2);
        var middle = new Point(U(13), Height / 2);
        Diamond(g, Focused && KeyboardFocus.Shown ? Ore.Focus : Ore.Outline, middle, 6, size);
        Diamond(g, skin.Light, middle, 5, size);
        Diamond(g, skin.Face, middle, 4, size);
        if (Checked) Diamond(g, Enabled ? Color.White : skin.Ink, middle, 3, size);
        var text = new Rectangle(U(32), 0, Width - U(32), Height);
        Ore.DrawText(g, Text, Font, text, Enabled ? ForeColor : Ore.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HidePrefix |
            (Wraps ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis));
    }

    /// <summary>Stepped like the game's: rows of pixels that get wider towards the middle.</summary>
    private static void Diamond(Graphics g, Color colour, Point middle, int steps, int size)
    {
        for (var row = -steps + 1; row < steps; row++)
        {
            var half = steps - Math.Abs(row);
            Ore.Fill(g, colour, middle.X - half * size + size / 2, middle.Y + row * size - size / 2, (2 * half - 1) * size, size);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
}

/// <summary>A row of buttons to choose one of a few values, the chosen one green and pressed in (as for the game mode).</summary>
internal sealed class OreChoice : TableLayoutPanel
{
    private readonly List<Option> _options = [];

    /// <param name="values">The values, shown starting with a capital.</param>
    public OreChoice(params string[] values)
    {
        Items = values;
        ColumnCount = values.Length;
        RowCount = 1;
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Size = new Size(130 * values.Length, 44);
        foreach (var value in values)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / values.Length));
            _options.Add(new Option { Text = Lang.Value(value), Dock = DockStyle.Fill, Margin = Padding.Empty });
            Controls.Add(_options[^1]);
        }
        SelectedIndex = 0;
    }

    public IReadOnlyList<string> Items { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _options.FindIndex(o => o.Checked);
        set => _options[value].Checked = true;
    }

    public string SelectedItem => Items[SelectedIndex];

    private sealed class Option : RadioButton
    {
        private bool _hover;

        public Option()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Ore.Label;
            AutoSize = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Ore.Panel);
            var t = LogicalToDeviceUnits(2);
            var r = ClientRectangle;
            if (Checked) r = new Rectangle(r.X, r.Y + 2 * t, r.Width, r.Height - 2 * t);
            var skin = !Enabled ? Ore.OffSkin : Checked ? Ore.GreenSkin : _hover ? Ore.GreyHover : Ore.GreySkin;
            var face = Ore.Box(g, r, skin, t, Checked ? 0 : 2 * t);
            if (Checked) Ore.Fill(g, skin.Ink, r.X + r.Width / 2 - LogicalToDeviceUnits(18), r.Bottom - 2 * t, LogicalToDeviceUnits(36), t);
            if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, r, t);
            Ore.DrawText(g, Text, Font, face, skin.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    }
}
