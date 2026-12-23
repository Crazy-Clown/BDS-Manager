using System.Runtime.InteropServices;

namespace BdsManager;

// Sections, framed lists and lists with columns in the Ore UI look (see Ore).

/// <summary>A titled section: a raised grey panel with a light top edge and a dark bottom edge.</summary>
internal sealed class OreSection : GroupBox
{
    public OreSection()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ore.Title;
        BackColor = Ore.Panel;
        Padding = new Padding(14, 16, 14, 12);
        Margin = new Padding(0, 0, 0, 10);
    }

    /// <summary>What is inside uses the plain font unless it has its own: this control's font is for the title.</summary>
    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is { } added && added != _header) added.Font = Ore.Body;
    }

    private SectionHeader? _header;
    private string _summary = "";
    private Color _summaryColour = Ore.Muted;

    /// <summary>The user folded the section in or out.</summary>
    public event EventHandler? CollapsedChanged;

    /// <summary>Lets the user fold the section in and out with a click on its title bar. It has one control inside, which fills it.</summary>
    public void MakeCollapsible()
    {
        if (_header != null) return;
        _header = new SectionHeader(this) { AccessibleName = Text };
        _header.Click += (_, _) =>
        {
            Collapsed = !Collapsed;
            CollapsedChanged?.Invoke(this, EventArgs.Empty);
        };
        Controls.Add(_header);
        _header.BringToFront();
        Collapsed = false;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Collapsed
    {
        get;
        set
        {
            if (_header == null) return;
            field = value;
            _header.AccessibleDescription = value ? T("Collapsed") : T("Expanded"); // for screen readers
            foreach (Control c in Controls) if (c != _header) c.Visible = !value;
            _header.Invalidate();
            Parent?.PerformLayout(this, nameof(Collapsed));
            Invalidate();
        }
    }

    /// <summary>Shown in the title bar while the section is folded in: what is going on inside.</summary>
    public void SetSummary(string text, Color colour)
    {
        if ((_summary, _summaryColour) == (text, colour)) return;
        (_summary, _summaryColour) = (text, colour);
        _header?.Invalidate();
    }

    private (string Text, Font Font, Color Colour)[] _beside = [];

    /// <summary>Shown right beside the title of a section that doesn't fold.</summary>
    public void SetBeside(string text, Color colour) => SetBeside([(text, false)], colour);

    /// <summary>The same, in parts that are each plain or bold, such as "<b>Running:</b> Server <b>World:</b> Island".</summary>
    public void SetBeside(IReadOnlyList<(string Text, bool Bold)> parts, Color colour) =>
        SetBeside([.. parts.Select(p => (p.Text, p.Bold ? Ore.BodyBold : Ore.Body, colour))]);

    /// <summary>The same, each part in a font and colour of its own, such as a label and its value.</summary>
    public void SetBeside(IReadOnlyList<(string Text, Font Font, Color Colour)> parts)
    {
        (string Text, Font Font, Color Colour)[] shown = [.. parts.Where(p => p.Text.Length > 0)];
        if (_beside.SequenceEqual(shown)) return;
        _beside = shown;
        AccessibleDescription = string.Join(" ", shown.Select(p => p.Text)); // for screen readers
        Invalidate();
    }

    private Control? _onTitle;

    /// <summary>A control, such as a button, at the right end of the title line of a section that doesn't fold, level with the title.</summary>
    public void PutOnTitle(Control control)
    {
        _onTitle = control;
        control.VisibleChanged += (_, _) => PerformLayout();
        var font = control.Font;
        Controls.Add(control);
        control.Font = font; // its own, such as that of a button, not the plain one of what is inside
        control.BringToFront();
        PerformLayout();
    }

    private void PlaceOnTitle()
    {
        if (_onTitle is not { } c) return;
        var size = c.GetPreferredSize(Size.Empty);
        var middle = LogicalToDeviceUnits(8) + (FontHeight + LogicalToDeviceUnits(2)) / 2; // the middle of the title, as PaintTitle draws it
        c.SetBounds(Width - Padding.Right - c.Margin.Right - size.Width, Math.Max(LogicalToDeviceUnits(3), middle - size.Height / 2), size.Width, size.Height);
    }

    private int HeaderHeight => Padding.Top + FontHeight;

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (_header == null && !(Controls.Count == 1 && Controls[0] is MetricsPanel)) return base.GetPreferredSize(proposedSize); // one that wraps its cards is asked how high it gets
        if (Collapsed) return new Size(MinimumSize.Width, HeaderHeight + LogicalToDeviceUnits(4));
        var around = new Size(Padding.Horizontal, HeaderHeight + Padding.Bottom);
        var size = around;
        foreach (Control c in Controls)
        {
            if (c == _header) continue;
            var inside = c.GetPreferredSize(new Size(Math.Max(0, proposedSize.Width - around.Width), 0));
            size = inside + around; // docked, so without margins
        }
        return size;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        // Below the light edge at the top, and above the dark one at the bottom when folded in.
        var t = LogicalToDeviceUnits(2);
        _header?.SetBounds(0, t, Width, HeaderHeight - t);
        PlaceOnTitle();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (_header == null) return;
        _header.AccessibleName = Text;
        _header.Invalidate();
    }

    /// <summary>A pixel picture left of the title (see OreIcons).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string[]? Picture
    {
        get;
        set { field = value; Invalidate(invalidateChildren: true); }
    }

    /// <summary>The colour of the instance a section is about: a line on top of it and a square before its title.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color? Mark
    {
        get;
        set { if (field == value) return; field = value; Invalidate(invalidateChildren: true); }
    }

    private int Dot => Math.Max(1, (int)Math.Round(LogicalToDeviceUnits(OreIcons.Size) / (double)OreIcons.Size));

    /// <summary>Where the title starts: after the picture, if there is one.</summary>
    private int TitleLeft => Mark != null ? Padding.Left + LogicalToDeviceUnits(26) : Padding.Left + LogicalToDeviceUnits(Picture == null ? 1 : 3) + (Picture == null ? 0 : OreIcons.Size * Dot + LogicalToDeviceUnits(8));

    private void PaintTitle(Graphics g, int y, int room)
    {
        var height = FontHeight + LogicalToDeviceUnits(2);
        if (Mark is { } mark)
        {
            var side = LogicalToDeviceUnits(14);
            InstanceColours.Paint(g, mark, new Rectangle(Padding.Left + LogicalToDeviceUnits(3), y + (height - side) / 2, side, side), LogicalToDeviceUnits(1));
        }
        else if (Picture != null)
            Ore.Pixels(g, Picture, OreIcons.Colour, new Point(Padding.Left + LogicalToDeviceUnits(3), y + (height - OreIcons.Size * Dot) / 2), Dot);
        Ore.DrawText(g, Text, Font, new Rectangle(TitleLeft, y, room, height), Ore.Text,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (_header != null || _beside.Length == 0) return;
        var left = TitleLeft + TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + LogicalToDeviceUnits(12);
        var end = TitleLeft + room;
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        foreach (var (part, font, colour) in _beside)
        {
            if (left >= end) break;
            var width = TextRenderer.MeasureText(part, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            Ore.DrawText(g, part, font, new Rectangle(left, y, Math.Min(width, end - left), height), colour, flags);
            left += width; // the text is measured with its padding, which is the space between the parts
        }
    }

    /// <summary>The title bar of a section that folds: a button as wide as the section, with a chevron at the right (down: folded in, up: folded out).</summary>
    private sealed class SectionHeader : Button
    {
        private static readonly string[] Up = [.. Ore.Chevron.Reverse()];
        private readonly OreSection _section;
        private bool _hover;

        public SectionHeader(OreSection section)
        {
            _section = section;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            TabIndex = 0;
        }

        private int U(int units) => LogicalToDeviceUnits(units);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_hover ? Ore.PanelHover : _section.BackColor);
            if (_section.Mark is { } mark) Ore.Fill(g, mark, 0, 0, Width, U(3));
            var chevron = new Rectangle(Width - U(44), 0, U(32), Height);
            Ore.Glyph(g, _section.Collapsed ? Ore.Chevron : Up, Ore.Text, chevron, U(2));

            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
            var left = _section.TitleLeft;
            var title = Math.Min(TextRenderer.MeasureText(_section.Text, _section.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width, chevron.X - left);
            _section.PaintTitle(g, U(8) - Top, title);
            if (_section.Collapsed && _section._summary.Length > 0)
                Ore.DrawText(g, _section._summary, Ore.Body, new Rectangle(left + title + U(16), 0, Math.Max(0, chevron.X - left - title - U(20)), Height),
                    _section._summaryColour, flags | TextFormatFlags.Right);
            if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, ClientRectangle, U(2));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = LogicalToDeviceUnits(2);
        g.Clear(BackColor);
        Ore.Fill(g, Ore.PanelLight, 0, 0, Width, t);
        Ore.Fill(g, Ore.PanelDark, 0, Height - 2 * t, Width, t);
        Ore.Fill(g, Ore.Outline, 0, Height - t, Width, t);
        if (_header == null) PaintTitle(g, LogicalToDeviceUnits(8), Width - TitleLeft - Padding.Right);
    }
}

/// <summary>A sunken frame around a list or the console, white while the keyboard is in it.</summary>
internal sealed class OreFrame : Panel
{
    public OreFrame(Control content)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(2);
        Dock = DockStyle.Fill;
        Margin = new Padding(4);
        MinimumSize = content.MinimumSize;
        content.Dock = DockStyle.Fill;
        content.MinimumSize = Size.Empty;
        Controls.Add(content);
    }

    protected override void OnPaint(PaintEventArgs e) =>
        Ore.Frame(e.Graphics, Ore.Outline, ClientRectangle, Padding.Left);
}

/// <summary>A list with columns: dark rows, a green selected row, and pixel headings.</summary>
internal sealed class OreListView : ListView
{
    private HeaderWindow? _header;
    private bool _fitted;
    private ToolTip? _cellTip;
    private (int Row, int Column) _tipFor = (-1, -1);
    private string _tipText = "";

    /// <summary>The last column takes the width that is left even when its texts are longer: they end in "…", and the whole text shows as a tip under the mouse. So the list never needs a scroll bar sideways for it.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShortenLast { get; set; }

    /// <summary>A column that gives way when all of them together are too wide, as <see cref="ShortenLast"/> does; -1 for none.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ShortenColumn { get; set; } = -1;
    private int _shortenedFor;
    private ImageList? _rowHeight; // an empty picture as tall as a row: how Windows is told the height of rows

    public OreListView()
    {
        OwnerDraw = true;
        DoubleBuffered = true;
        BorderStyle = BorderStyle.None;
        View = View.Details;
        FullRowSelect = true;
        HideSelection = false;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        BackColor = Ore.Page;
        ForeColor = Ore.Text;
        Font = Ore.Body;
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    /// <summary>The colour for a square before the text of the first column, if rows have one.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<ListViewItem, Color>? ColourOf { get; init; }

    /// <summary>The square of a row was clicked; with where it is.</summary>
    public event Action<ListViewItem, Rectangle>? ColourClicked;

    private Rectangle SquareOf(Rectangle row) => new(row.X + U(7), row.Y + (row.Height - U(14)) / 2, U(14), U(14));

    private ListViewItem? SquareAt(Point at) =>
        ColourOf != null && GetItemAt(at.X, at.Y) is { } item && Rectangle.Inflate(SquareOf(item.Bounds), U(5), U(6)).Contains(at) ? item : null;

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && ColourClicked != null && SquareAt(e.Location) is { } item) ColourClicked(item, SquareOf(item.Bounds));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ShortenLast || ShortenColumn >= 0) TipAt(e.Location);
        if (ColourClicked != null) Cursor = SquareAt(e.Location) != null ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        if (ColourClicked == null || SquareAt(PointToClient(MousePosition)) == null) base.OnDoubleClick(e); // two clicks on the square are about the colour
    }

    /// <summary>Makes every column fit its heading and contents, and the last one take the width that is left.</summary>
    public void FitColumns()
    {
        _fitted = true;
        if (!IsHandleCreated || Columns.Count == 0) return; // done once the list is shown
        foreach (ColumnHeader column in Columns)
        {
            var heading = TextRenderer.MeasureText(column.Text, Ore.Label).Width;
            var widest = 0; // measured here because Windows ignores an item's own (bold) font
            foreach (ListViewItem item in Items)
                if (column.Index < item.SubItems.Count)
                    widest = Math.Max(widest, TextRenderer.MeasureText(item.SubItems[column.Index].Text, item.Font).Width);
            if (column.Index == 0 && CheckBoxes) widest += U(18);
            if (column.Index == 0 && ColourOf != null) widest += U(24);
            column.Width = Math.Max(widest, heading) + U(16);
        }
        if (ShortenColumn >= 0 && ShortenColumn < Columns.Count)
        {
            _shortenedFor = ClientSize.Width;
            var gives = Columns[ShortenColumn];
            var over = Columns.Cast<ColumnHeader>().Sum(c => c.Width) - ClientSize.Width;
            var least = TextRenderer.MeasureText(gives.Text, Ore.Label).Width + U(16);
            if (over > 0) gives.Width = Math.Max(least, gives.Width - over);
        }
        FillWidth();
    }

    private int _lastWidth;

    /// <summary>Shows the whole text of a cut-off cell under the mouse.</summary>
    internal string TipAt(Point at)
    {
        var hit = HitTest(at);
        var column = hit.Item == null || hit.SubItem == null ? -1 : hit.Item.SubItems.IndexOf(hit.SubItem);
        var now = column >= 0 ? (hit.Item!.Index, column) : (-1, -1);
        if (now == _tipFor) return _tipText;
        _tipFor = now;
        if (_cellTip == null) (_cellTip = Ore.NewToolTip()).ShowAlways = true;
        var text = now.Item1 < 0 ? "" : CutOffText(hit.Item!, column);
        // Shown by hand: a tip that is only set does not come up while the mouse stays inside the list.
        _cellTip.Hide(this);
        if (text.Length > 0) _cellTip.Show(text, this, at.X + U(14), at.Y + U(22), 20_000);
        return _tipText = text;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_tipFor == (-1, -1)) return;
        (_tipFor, _tipText) = ((-1, -1), "");
        _cellTip?.Hide(this);
    }

    /// <summary>The text of a cell when it does not fit in its column, otherwise nothing.</summary>
    internal string CutOffText(ListViewItem item, int column)
    {
        var text = item.SubItems[column].Text;
        var room = Columns[column].Width - (column == 0 && ColourOf != null ? U(24) : 0) - (column == 0 && CheckBoxes ? U(18) : 0);
        return TextRenderer.MeasureText(text, item.Font).Width + U(12) > room ? text : "";
    }

    private void FillWidth()
    {
        var last = Columns[^1];
        var rest = ClientSize.Width - Columns.Cast<ColumnHeader>().Sum(c => c.Width) + last.Width;
        if (ShortenLast)
        {
            // Long names in the first column give way too, until the heading of the last one fits.
            var heading = TextRenderer.MeasureText(last.Text, Ore.Label).Width + U(16);
            if (rest < heading && Columns.Count > 1 && Columns[0].Width > U(230))
            {
                var given = Math.Min(heading - rest, Columns[0].Width - U(230));
                Columns[0].Width -= given;
                rest += given;
            }
            _lastWidth = Math.Min(last.Width, U(110));
            last.Width = Math.Max(_lastWidth, rest);
            return;
        }
        _lastWidth = last.Width;
        if (rest > last.Width) last.Width = rest;
    }

    /// <summary>Narrows the last column before the list gets narrower: afterwards Windows has already added a scroll bar, and leaves it there.</summary>
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        if (_fitted && IsHandleCreated && Columns.Count > 0 && _lastWidth > 0 && width < Width)
            Columns[^1].Width = Math.Max(_lastWidth, Columns[^1].Width - (Width - width));
        base.SetBoundsCore(x, y, width, height, specified);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (!_fitted || !IsHandleCreated || Columns.Count == 0 || _lastWidth == 0) return;
        if (ShortenColumn >= 0)
        {
            if (ClientSize.Width != _shortenedFor) FitColumns();
            return;
        }
        var rest = ClientSize.Width - Columns.Cast<ColumnHeader>().Sum(c => c.Width) + Columns[^1].Width;
        var width = Math.Max(_lastWidth, rest);
        if (Columns[^1].Width != width) Columns[^1].Width = width;
    }

    protected override void WndProc(ref Message m)
    {
        const int wmPaint = 0x000F, wmPrintClient = 0x0318, wmReflectNotify = 0x204E, hotTrack = -121, customDraw = -12;
        const int beforeRow = 0x10001, skipDefault = 4;
        var notice = m.Msg == wmReflectNotify ? Marshal.ReadInt32(m.LParam, 2 * nint.Size) : 0;
        if (notice == customDraw && View == View.Details && Marshal.ReadInt32(m.LParam, 3 * nint.Size) == beforeRow)
        {
            base.WndProc(ref m);    // OnDrawItem draws the row
            m.Result = skipDefault; // and Windows adds nothing, such as a blue tint on the selected row
            return;
        }
        if (notice == hotTrack)
        {
            m.Result = 1; // no blue tint on the row under the mouse
            return;
        }
        base.WndProc(ref m);
        if (m.Msg is not (wmPaint or wmPrintClient) || View != View.Details || IsDisposed) return;
        // In dark mode Windows draws lines between the columns under the last row: covered again.
        // A row that is taken out just now belongs to no list any more, and has no place to ask for.
        var last = Items.Count > 0 ? Items[^1] : null;
        if (last != null && last.ListView != this) return;
        var top = last?.Bounds.Bottom ?? U(26);
        if (top >= ClientSize.Height) return;
        using var g = m.Msg == wmPaint ? Graphics.FromHwnd(Handle) : Graphics.FromHdc(m.WParam);
        Ore.Fill(g, BackColor, 0, Math.Max(top, 0), ClientSize.Width, ClientSize.Height);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = SetWindowTheme(Handle, "DarkMode_Explorer", null); // dark scroll bars, without lines between the columns
        var old = _rowHeight;
        SmallImageList = _rowHeight = new ImageList { ImageSize = new Size(1, U(26)) };
        old?.Dispose();
        _header?.ReleaseHandle();
        _header = new HeaderWindow(SendMessage(Handle, 0x101F, 0, 0), this); // LVM_GETHEADER
        if (_fitted) FitColumns();
    }

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        var r = e.Bounds;
        Ore.Fill(e.Graphics, Ore.PageLight, r);
        Ore.Fill(e.Graphics, Ore.PanelLight, r.Right - 1, r.Y, 1, r.Height);
        Ore.Fill(e.Graphics, Ore.Outline, r.X, r.Bottom - 1, r.Width, 1);
        Ore.DrawText(e.Graphics, e.Header?.Text ?? "", Ore.Label, Inset(r), Ore.Text, Flags(e.Header));
    }

    /// <summary>
    /// Draws the whole row, text and all. When the mouse moves onto a row, Windows can ask for the row without then asking
    /// for its cells, so drawing the text in OnDrawSubItem would leave the row empty.
    /// </summary>
    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        var item = e.Item;
        Ore.Fill(e.Graphics, item.Selected ? Ore.GreenSkin.Face : e.ItemIndex % 2 == 0 ? Ore.Page : Ore.Row, e.Bounds);
        var x = e.Bounds.X;
        for (var i = 0; i < Columns.Count; i++)
        {
            var r = new Rectangle(x, e.Bounds.Y, Columns[i].Width, e.Bounds.Height);
            x = r.Right;
            if (i == 0 && CheckBoxes)
            {
                var size = U(16);
                OreCheckBox.PaintBox(e.Graphics, new Rectangle(r.X + U(3), r.Y + (r.Height - size) / 2, size, size), item.Checked, Enabled, false, U(1));
                r = new Rectangle(r.X + U(18), r.Y, r.Width - U(18), r.Height);
            }
            if (i == 0 && ColourOf != null)
            {
                InstanceColours.Paint(e.Graphics, ColourOf(item), SquareOf(e.Bounds), U(1));
                r = new Rectangle(r.X + U(24), r.Y, r.Width - U(24), r.Height);
            }
            if (i < item.SubItems.Count)
                Ore.DrawText(e.Graphics, item.SubItems[i].Text, item.Font, Inset(r), item.Selected ? Color.White : item.UseItemStyleForSubItems ? item.ForeColor : item.SubItems[i].ForeColor, Flags(Columns[i]));
        }
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e) { } // already drawn with the row

    private Rectangle Inset(Rectangle r) => new(r.X + U(6), r.Y, Math.Max(0, r.Width - U(10)), r.Height);

    private static TextFormatFlags Flags(ColumnHeader? column) =>
        (column?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left) |
        TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _header?.ReleaseHandle();
        _rowHeight?.Dispose();
        _cellTip?.Dispose();
    }

    /// <summary>Paints the heading row to the right of the last column, which Windows draws in its own colours.</summary>
    private sealed class HeaderWindow : NativeWindow
    {
        private readonly OreListView _list;

        public HeaderWindow(nint handle, OreListView list)
        {
            _list = list;
            if (handle != 0) AssignHandle(handle);
        }

        protected override void WndProc(ref Message m)
        {
            const int wmPaint = 0x000F, headerGetItemRect = 0x1207;
            base.WndProc(ref m);
            if (m.Msg != wmPaint || _list.IsDisposed) return;
            GetClientRect(Handle, out var all);
            var last = new Rect();
            if (_list.Columns.Count > 0) SendMessage(Handle, headerGetItemRect, _list.Columns.Count - 1, ref last);
            if (last.Right >= all.Right) return;
            using var g = Graphics.FromHwnd(Handle);
            Ore.Fill(g, Ore.PageLight, last.Right, 0, all.Right - last.Right, all.Bottom);
            Ore.Fill(g, Ore.Outline, last.Right, all.Bottom - 1, all.Right - last.Right, 1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, ref Rect rect);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string? app, string? ids);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
}
