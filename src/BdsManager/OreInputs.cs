using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BdsManager;

// Text boxes, number boxes, drop-downs and the progress bar in the Ore UI look (see Ore).

/// <summary>
/// A text box, usually of one line, in a sunken box. The box is the control's own border (drawn outside its text area), so it is
/// still an ordinary text box.
/// </summary>
internal sealed class OreTextBox : TextBox
{
    public OreTextBox()
    {
        BorderStyle = BorderStyle.None;
        AutoSize = false;
        BackColor = Ore.Page;
        ForeColor = Ore.Text;
        Font = Ore.Body;
        Height = 34;
        Margin = new Padding(4);
    }

    protected override void OnReadOnlyChanged(EventArgs e)
    {
        base.OnReadOnlyChanged(e);
        BackColor = Ore.Page;
        ForeColor = ReadOnly ? Ore.Muted : Ore.Text;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); RepaintFrame(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); RepaintFrame(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); RepaintFrame(); }

    private void RepaintFrame()
    {
        const uint invalidate = 0x1, frame = 0x400;
        if (IsHandleCreated) RedrawWindow(Handle, 0, 0, invalidate | frame);
    }

    protected override void WndProc(ref Message m)
    {
        const int wmNcCalcSize = 0x83, wmNcHitTest = 0x84, wmNcPaint = 0x85, hitClient = 1;
        switch (m.Msg)
        {
            case wmNcCalcSize:
                base.WndProc(ref m);
                var rect = Marshal.PtrToStructure<Rect>(m.LParam);
                var side = LogicalToDeviceUnits(10);
                var spare = Multiline ? LogicalToDeviceUnits(12) : Math.Max(0, rect.Bottom - rect.Top - FontHeight - LogicalToDeviceUnits(3));
                rect.Left += side;
                rect.Right = Math.Max(rect.Left, rect.Right - side);
                rect.Top += (spare + 1) / 2;
                rect.Bottom -= spare / 2;
                Marshal.StructureToPtr(rect, m.LParam, false);
                return;
            case wmNcHitTest:
                m.Result = hitClient; // a click on the box around the text puts the cursor in it
                return;
            case wmNcPaint:
                PaintFrame();
                m.Result = 0;
                return;
        }
        base.WndProc(ref m);
    }

    private void PaintFrame()
    {
        var dc = GetWindowDC(Handle);
        if (dc == 0) return;
        try
        {
            using var g = Graphics.FromHdc(dc);
            GetWindowRect(Handle, out var window);
            var origin = PointToScreen(Point.Empty);
            g.ExcludeClip(new Rectangle(origin.X - window.Left, origin.Y - window.Top, ClientSize.Width, ClientSize.Height));
            Ore.Field(g, new Rectangle(0, 0, window.Right - window.Left, window.Bottom - window.Top), LogicalToDeviceUnits(2), Focused && !ReadOnly);
        }
        finally
        {
            _ = ReleaseDC(Handle, dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern nint GetWindowDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);
}

/// <summary>A number box with − and + buttons. Typing, the arrow keys and the mouse wheel change it too.</summary>
internal sealed class OreNumberBox : Control
{
    private readonly TextBox _text = new()
    {
        BorderStyle = BorderStyle.None, BackColor = Ore.Page, ForeColor = Ore.Text, Font = Ore.Body, TextAlign = HorizontalAlignment.Center,
    };
    private readonly OreButton _less = new() { Text = "-", TabStop = false, Margin = Padding.Empty, AccessibleName = T("Decrease") };
    private readonly OreButton _more = new() { Text = "+", TabStop = false, Margin = Padding.Empty, AccessibleName = T("Increase") };
    private readonly System.Windows.Forms.Timer _repeat = new();
    private decimal _value, _minimum, _maximum = 100;
    private int _direction;
    private bool _edited;

    public event EventHandler? ValueChanged;

    public OreNumberBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        SetStyle(ControlStyles.Selectable, false); // the text inside takes the focus
        Size = new Size(130, 34);
        Margin = new Padding(4);
        Controls.AddRange([_text, _less, _more]);
        _text.Text = "0";
        _text.TextChanged += (_, _) => _edited = true;
        _text.GotFocus += (_, _) => Invalidate();
        _text.LostFocus += (_, _) => { Commit(); Invalidate(); };
        _text.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Up or Keys.Down)) return;
            e.Handled = true;
            Step(e.KeyCode == Keys.Up ? 1 : -1);
        };
        _text.KeyPress += (_, e) =>
        {
            if (e.KeyChar == '\r') { Commit(); e.Handled = true; }
            else if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
        };
        _text.MouseWheel += (_, e) =>
        {
            if (!_text.Focused) return; // the page is being scrolled, and this happens to be under the mouse
            if (e is HandledMouseEventArgs handled) handled.Handled = true; // the page doesn't scroll as well
            Step(Math.Sign(e.Delta));
        };
        foreach (var (button, direction) in new[] { (_less, -1), (_more, 1) })
        {
            button.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                _direction = direction;
                Step(direction);
                _repeat.Interval = 400; // held down: carries on, faster
                _repeat.Start();
            };
            button.MouseUp += (_, _) => _repeat.Stop();
            button.MouseCaptureChanged += (_, _) => _repeat.Stop();
        }
        _repeat.Tick += (_, _) => { _repeat.Interval = 60; Step(_direction); };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public decimal Minimum { get => _minimum; set { _minimum = value; if (_value < value) Value = value; } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public decimal Maximum { get => _maximum; set { _maximum = value; if (_value > value) Value = value; } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public decimal Increment { get; set; } = 1;

    /// <summary>The number, including one that has been typed but not left yet.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public decimal Value
    {
        get { Commit(); return _value; }
        set
        {
            if (value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value), value, T($"Must be {Minimum} to {Maximum}."));
            var changed = value != _value;
            _value = value;
            var text = value.ToString("0", CultureInfo.CurrentCulture);
            if (_text.Text != text) _text.Text = text;
            _edited = false;
            if (changed) ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What is in the box now, as if it had been typed.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string TypedText { get => _text.Text; set => _text.Text = value; }

    /// <summary>Takes the number typed, kept within the limits. Anything else goes back to the last number.</summary>
    private void Commit()
    {
        if (!_edited) return;
        _edited = false;
        Value = decimal.TryParse(_text.Text, out var typed) ? Math.Clamp(decimal.Truncate(typed), Minimum, Maximum) : _value;
    }

    private void Step(int direction)
    {
        if (!Enabled) return;
        Value = Math.Clamp(Value + direction * Increment, Minimum, Maximum);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var side = Height - LogicalToDeviceUnits(4);
        _less.SetBounds(0, 0, side, Height);
        _more.SetBounds(Width - side, 0, side, Height);
        var height = _text.PreferredHeight;
        _text.SetBounds(side + LogicalToDeviceUnits(4), (Height - height) / 2 + LogicalToDeviceUnits(1), Math.Max(0, Width - 2 * side - LogicalToDeviceUnits(8)), height);
    }

    protected override void OnPaint(PaintEventArgs e) => Ore.Field(e.Graphics, ClientRectangle, LogicalToDeviceUnits(2), _text.Focused);

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _text.Focus(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _text.Focus(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _text.AccessibleName = AccessibleName;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _repeat.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A drop-down list in a dark box with a pixel arrow; the chosen item has a tick.</summary>
internal class OreComboBox : ComboBox
{
    private const int RowUnits = 28;

    public OreComboBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        BackColor = Ore.Page;
        ForeColor = Ore.Text;
        Font = Ore.Body;
        ItemHeight = RowUnits;
        MaxDropDownItems = 12;
        Margin = new Padding(4);
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    // The choice when the list was opened. While it is open, SelectedIndex follows the mouse, and the tick must not.
    private int _chosen = -1;

    protected override void OnDropDown(EventArgs e) { _chosen = SelectedIndex; base.OnDropDown(e); }

    private void ScaleItems()
    {
        if (IsHandleCreated && ItemHeight != U(RowUnits)) ItemHeight = U(RowUnits);
        FitBox();
        PlaceEdit();
    }

    private int _boxHeight;

    /// <summary>Makes the box itself this high, to match what is beside it. The rows of its list stay as they are.</summary>
    public void SetBoxHeight(int height)
    {
        if (_boxHeight == height) return;
        _boxHeight = height;
        Height = height; // for the layout of the line it is on; the box itself follows only with the message
        FitBox();
        Parent?.PerformLayout(this, nameof(Height));
    }

    private void FitBox()
    {
        const int setItemHeight = 0x0153, theBox = -1;
        if (!IsHandleCreated || _boxHeight == 0 || Height == _boxHeight) return;
        var around = Height - (int)SendMessage(Handle, 0x0154, theBox, 0); // CB_GETITEMHEIGHT
        _ = SendMessage(Handle, setItemHeight, theBox, _boxHeight - around);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ScaleItems();
        RemoveListBorder();
        FollowHeight();
        _edit?.ReleaseHandle();
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        _edit = DropDownStyle == ComboBoxStyle.DropDown && GetComboBoxInfo(Handle, ref info) && info.Item != 0 ? new EditWindow(info.Item, this) : null;
    }

    // ───────────────────────────── Suggestions while typing ─────────────────────────────

    private EditWindow? _edit;
    private string _shownRest = "";

    /// <summary>The whole text suggested for what is typed so far, or null.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string, string?>? Complete { get; init; }

    /// <summary>Tab was pressed while this text was suggested. Nothing is filled in before that.</summary>
    public event Action<string>? Completed;

    /// <summary>The suggested text while the cursor is behind what is typed, or null.</summary>
    private string? Suggestion()
    {
        if (Complete == null || !Focused || DroppedDown || Text.Length == 0 || SelectionLength > 0 || SelectionStart != Text.Length) return null;
        return Complete(Text) is { } full && full.Length > Text.Length && full.StartsWith(Text, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>Repaints the text if another suggestion belongs behind it now.</summary>
    private void UpdateSuggestion()
    {
        if (_edit == null) return;
        var rest = Suggestion()?[Text.Length..] ?? "";
        if (rest.Length > 0 || _shownRest.Length > 0) _ = InvalidateRect(_edit.Handle, 0, true);
        _shownRest = rest;
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); UpdateSuggestion(); }

    protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.KeyData == Keys.Tab && Suggestion() != null) e.IsInputKey = true; // not on to the next control yet
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyData == Keys.Tab && Suggestion() is { } full)
        {
            e.Handled = e.SuppressKeyPress = true;
            Completed?.Invoke(full);
            SelectionStart = Text.Length;
            SelectionLength = 0;
            UpdateSuggestion();
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>The text box inside: the rest of the suggestion is drawn in gray behind the typed text.</summary>
    private sealed class EditWindow : NativeWindow
    {
        private readonly OreComboBox _box;

        public EditWindow(nint handle, OreComboBox box)
        {
            _box = box;
            AssignHandle(handle);
        }

        protected override void WndProc(ref Message m)
        {
            const int wmPaint = 0x000F, wmKeyUp = 0x0101, wmLeftUp = 0x0202, positionOfCharacter = 0x00D6;
            base.WndProc(ref m);
            if (_box.IsDisposed) return;
            if (m.Msg is wmKeyUp or wmLeftUp) _box.UpdateSuggestion(); // the cursor may have moved
            if (m.Msg != wmPaint || _box.Suggestion() is not { } full) return;
            var typed = _box.Text;
            var at = (int)SendMessage(Handle, positionOfCharacter, 0, 0);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            _ = HideCaret(Handle);
            using (var g = Graphics.FromHwnd(Handle))
            {
                var x = (short)at + TextRenderer.MeasureText(g, typed, _box.Font, Size.Empty, flags).Width;
                TextRenderer.DrawText(g, full[typed.Length..], _box.Font, new Point(x + 1, (short)(at >> 16)), Ore.Faint, flags);
            }
            _ = ShowCaret(Handle);
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); ScaleItems(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceEdit(); }

    private int _laidOutHeight;

    /// <summary>
    /// Windows sets the real height of the box only when it makes it, which can be after the line it is on was laid out
    /// (at some display scalings): the line must grow with it, or the bottom of the box is cut off.
    /// </summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        FollowHeight();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) FollowHeight();
    }

    private void FollowHeight()
    {
        if (!IsHandleCreated || Height == _laidOutHeight) return;
        _laidOutHeight = Height;
        Parent?.PerformLayout(this, nameof(Height));
    }

    /// <summary>Takes away the line around the open list, which Windows draws in its accent colour (blue).</summary>
    private void RemoveListBorder()
    {
        const int style = -16, border = 0x00800000;
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (GetComboBoxInfo(Handle, ref info) && info.List != 0) _ = SetWindowLong(info.List, style, GetWindowLong(info.List, style) & ~border);
    }

    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); PlaceEdit(); }

    /// <summary>The text of a box that can be typed in, centred inside the drawn frame.</summary>
    private void PlaceEdit()
    {
        if (DropDownStyle != ComboBoxStyle.DropDown || !IsHandleCreated) return;
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(Handle, ref info) || info.Item == 0) return;
        var old = _editFont;
        _editFont = Font.ToHfont();
        _ = SendMessage(info.Item, 0x0030, _editFont, 1); // WM_SETFONT: the text box inside starts with Windows' own font
        if (old != 0) _ = DeleteObject(old);
        var height = FontHeight + U(4); // room for the whole cursor, or bits of it stay behind when it blinks
        MoveWindow(info.Item, U(10), (Height - height) / 2, Math.Max(0, Width - U(44)), height, true);
    }

    /// <summary>Gives the typed text its colours: Windows Forms leaves that out for a control that paints itself.</summary>
    protected override void WndProc(ref Message m)
    {
        const int wmCtlColorEdit = 0x0133, wmCtlColorStatic = 0x0138;
        if (m.Msg is wmCtlColorEdit or wmCtlColorStatic && DropDownStyle == ComboBoxStyle.DropDown)
        {
            _ = SetTextColor(m.WParam, ColorTranslator.ToWin32(Enabled ? Ore.Text : Ore.Faint));
            _ = SetBkColor(m.WParam, ColorTranslator.ToWin32(Ore.Page));
            if (_background == 0) _background = CreateSolidBrush(ColorTranslator.ToWin32(Ore.Page));
            m.Result = _background;
            return;
        }
        base.WndProc(ref m);
    }

    private nint _editFont;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (_editFont != 0) _ = DeleteObject(_editFont);
        _editFont = 0;
    }

    private static nint _background; // one brush for every box, kept while the theme stays

    /// <summary>The theme changed: the brush is made again when it is next needed.</summary>
    internal static void ForgetColours()
    {
        if (_background != 0) _ = DeleteObject(_background);
        _background = 0;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = U(2);
        var r = ClientRectangle;
        Ore.Fill(g, Ore.Page, r);
        Ore.Frame(g, Ore.PageLight, Rectangle.Inflate(r, -t, -t), t);
        Ore.Frame(g, Focused && KeyboardFocus.Shown && Enabled ? Ore.Focus : Ore.Outline, r, t); // white for the keyboard only
        Ore.Glyph(g, Ore.Chevron, Enabled ? Ore.Text : Ore.Faint, new Rectangle(r.Right - U(32), r.Y, U(28), r.Height), Math.Max(1, U(3) / 2));
        if (DropDownStyle != ComboBoxStyle.DropDownList || SelectedIndex < 0) return;
        var x = PaintColour(g, SelectedIndex, r);
        Ore.DrawText(g, GetItemText(SelectedItem) ?? "", Font, new Rectangle(r.X + x, r.Y, r.Width - x - U(32), r.Height), Enabled ? Ore.Text : Ore.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || (e.State & DrawItemState.ComboBoxEdit) != 0) return; // the box itself is drawn in OnPaint
        var r = e.Bounds;
        Ore.Fill(e.Graphics, (e.State & DrawItemState.Selected) != 0 ? Ore.Theme.ListHover : Ore.ListItem, r);
        Ore.Fill(e.Graphics, Ore.HeaderLip, r.X, r.Bottom - 1, r.Width, 1);
        // The frame of the open list.
        var t = U(2);
        Ore.Fill(e.Graphics, Ore.Outline, r.X, r.Y, t, r.Height);
        Ore.Fill(e.Graphics, Ore.Outline, r.Right - t, r.Y, t, r.Height);
        if (e.Index == 0) Ore.Fill(e.Graphics, Ore.Outline, r.X, r.Y, r.Width, t);
        if (e.Index == Items.Count - 1) Ore.Fill(e.Graphics, Ore.Outline, r.X, r.Bottom - t, r.Width, t);
        if (e.Index == _chosen)
            Ore.Glyph(e.Graphics, Ore.Tick, Ore.Text, new Rectangle(r.Right - U(26), r.Y, U(22), r.Height), Math.Max(1, U(3) / 2));
        var x = PaintColour(e.Graphics, e.Index, r);
        Ore.DrawText(e.Graphics, GetItemText(Items[e.Index]) ?? "", Font, new Rectangle(r.X + x, r.Y, r.Width - x - U(28), r.Height), Ore.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>The colour of an item, shown as a square before its text.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, Color?>? ColourOf { get; init; }

    /// <summary>Returns where the text begins.</summary>
    private int PaintColour(Graphics g, int index, Rectangle row)
    {
        if (ColourOf?.Invoke(index) is not { } colour) return U(8);
        InstanceColours.Paint(g, colour, new Rectangle(row.X + U(11), row.Y + (row.Height - U(14)) / 2, U(14), U(14)), U(1));
        return U(34);
    }

    protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
    protected override void OnDropDownClosed(EventArgs e) { Invalidate(); base.OnDropDownClosed(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); UpdateSuggestion(); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); UpdateSuggestion(); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        public int Size;
        public int ItemLeft, ItemTop, ItemRight, ItemBottom, ButtonLeft, ButtonTop, ButtonRight, ButtonBottom, State;
        public nint Combo, Item, List;
    }

    [DllImport("gdi32.dll")] private static extern int SetTextColor(nint dc, int colour);
    [DllImport("gdi32.dll")] private static extern int SetBkColor(nint dc, int colour);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("gdi32.dll")] private static extern nint CreateSolidBrush(int colour);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint window, nint area, bool erase);
    [DllImport("user32.dll")] private static extern bool HideCaret(nint window);
    [DllImport("user32.dll")] private static extern bool ShowCaret(nint window);
    [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(nint combo, ref ComboBoxInfo info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);
}

/// <summary>A progress bar that fills with green, or slides a green block along while the end isn't known (Marquee).</summary>
internal sealed class OreProgressBar : Control
{
    private readonly System.Windows.Forms.Timer _slide = new() { Interval = 30 };
    private ProgressBarStyle _style = ProgressBarStyle.Continuous;
    private int _value, _at;

    public OreProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.ProgressBar;
        Size = new Size(200, 18);
        _slide.Tick += (_, _) => { _at = (_at + 2) % 140; if (Visible) Invalidate(); };
    }

    /// <summary>How much is done, in percent.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 100); AccessibleDescription = $"{_value}%"; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ProgressBarStyle Style
    {
        get => _style;
        set { _style = value; _slide.Enabled = value == ProgressBarStyle.Marquee; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = LogicalToDeviceUnits(2);
        Ore.Box(g, ClientRectangle, Ore.TrackSkin, t, 0);
        var inner = Rectangle.Inflate(ClientRectangle, -t, -t);
        var green = Style == ProgressBarStyle.Marquee
            ? Rectangle.Intersect(inner, new Rectangle(inner.X + inner.Width * (_at - 40) / 100, inner.Y, inner.Width * 40 / 100, inner.Height))
            : inner with { Width = inner.Width * _value / 100 };
        if (green.Width <= 0) return;
        Ore.Fill(g, Ore.GreenSkin.Face, green);
        Ore.Fill(g, Ore.GreenSkin.Light, green.X, green.Y, green.Width, t);
        Ore.Fill(g, Ore.GreenSkin.Bevel, green.X, green.Bottom - t, green.Width, t);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _slide.Dispose();
        base.Dispose(disposing);
    }
}
