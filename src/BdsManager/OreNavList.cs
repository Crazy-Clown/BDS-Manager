using System.ComponentModel;

namespace BdsManager;

/// <summary>
/// The list of pages in the sidebar. In a window too low for all of them it scrolls: with the wheel, by dragging the bar, and
/// by itself to the page that is chosen or has the focus. The bar lies over the right edge, and is only there while the mouse
/// is over the list.
/// </summary>
internal sealed class OreNavList : Panel
{
    private readonly Thumb _bar;
    private readonly List<Control> _rows = [];
    private int _offset;

    public OreNavList()
    {
        _bar = new Thumb(this) { Visible = false };
        Controls.Add(_bar);
    }

    /// <summary>How high all rows are together.</summary>
    public int ContentHeight => _rows.Sum(r => r.Height);

    /// <summary>How far down it can be scrolled; 0 when everything fits.</summary>
    public int MostOffset => Math.Max(0, ContentHeight - ClientSize.Height);

    /// <summary>How far down it is scrolled.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Offset
    {
        get => _offset;
        set
        {
            value = Math.Clamp(value, 0, MostOffset);
            if (_offset == value) return;
            _offset = value;
            PerformLayout();
            Update(); // the rows follow the mouse at once
        }
    }

    /// <summary>The bar is on the screen now.</summary>
    internal bool BarShown { get; private set; }

    internal Rectangle BarBounds => _bar.Bounds;

    public void Add(OreNavButton row)
    {
        row.Dock = DockStyle.None;
        _rows.Add(row);
        Controls.Add(row);
        row.MouseEnter += (_, _) => ShowBar();
        row.MouseMove += (_, _) => ShowBar(); // the window was made lower meanwhile
        row.MouseLeave += (_, _) => PointerLeft();
        row.GotFocus += (_, _) => Reveal(row);
        row.CheckedChanged += (_, _) => { if (row.Checked) Reveal(row); };
        row.SizeChanged += (_, _) => PerformLayout();
        _bar.BringToFront();
    }

    /// <summary>Scrolls just as far as needed to show all of a row.</summary>
    public void Reveal(Control row)
    {
        var top = _rows.TakeWhile(r => r != row).Sum(r => r.Height);
        if (top < Offset) Offset = top;
        else if (top + row.Height > Offset + ClientSize.Height) Offset = top + row.Height - ClientSize.Height;
    }

    private void PointerLeft()
    {
        if (!_bar.Dragging && !ClientRectangle.Contains(PointToClient(Cursor.Position))) HideBar();
    }

    /// <summary>The mouse is over the list.</summary>
    internal void ShowBar()
    {
        if (MostOffset > 0 && !BarShown) BarShown = _bar.Visible = true;
    }

    private void HideBar()
    {
        if (BarShown) BarShown = _bar.Visible = false;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_bar == null) return; // while it is made
        _offset = Math.Clamp(_offset, 0, MostOffset); // the window has become higher
        var y = -_offset;
        foreach (var row in _rows)
        {
            row.SetBounds(0, y, ClientSize.Width, row.Height);
            y += row.Height;
        }
        if (MostOffset == 0)
        {
            HideBar();
            return;
        }
        var (wide, gap) = (LogicalToDeviceUnits(6), LogicalToDeviceUnits(3));
        var high = BarHeight;
        _bar.SetBounds(ClientSize.Width - wide - gap, gap + (int)((long)(Track - high) * _offset / MostOffset), wide, high);
    }

    private int Track => Math.Max(1, ClientSize.Height - 2 * LogicalToDeviceUnits(3));
    private int BarHeight => Math.Min(Track, Math.Max(LogicalToDeviceUnits(24), (int)((long)Track * ClientSize.Height / Math.Max(1, ContentHeight))));

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); ShowBar(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); PointerLeft(); }

    /// <summary>The wheel, also over a row: a row passes it on to the list.</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (MostOffset == 0) return;
        ShowBar();
        Offset -= (int)Math.Round(e.Delta / 120.0 * (_rows.Count > 0 ? _rows[0].Height : 0));
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    /// <summary>The bar itself: only the part to drag, so the rows show beside it.</summary>
    private sealed class Thumb : Control
    {
        private readonly OreNavList _list;
        private int _grabbed, _from;

        public Thumb(OreNavList list)
        {
            _list = list;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.ScrollBar;
        }

        public bool Dragging { get; private set; }

        protected override void OnPaint(PaintEventArgs e) => e.Graphics.Clear(Dragging ? Ore.Text : Ore.Muted);

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            (Dragging, _grabbed, _from) = (true, Cursor.Position.Y, _list.Offset);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var room = _list.Track - _list.BarHeight;
            if (Dragging && room > 0) _list.Offset = _from + (int)((long)(Cursor.Position.Y - _grabbed) * _list.MostOffset / room);
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Drop(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) Drop(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _list.PointerLeft(); }

        private void Drop()
        {
            if (!Dragging) return;
            Dragging = false;
            Invalidate();
            _list.PointerLeft();
        }
    }
}
