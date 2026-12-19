using System.Globalization;
using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// One setting under Advanced Server Configurations, like a <see cref="GameRuleCard"/>: its name, key and type with the description
/// underneath, and a switch, a list or a box at the right. "Use Default" takes it back.
/// </summary>
internal sealed class ServerOptionCard : Panel
{
    private static readonly Font IdFont = new("Consolas", 9.5f);
    private static Font BadgeFont => Ore.BodySized(7.5f, FontStyle.Bold);

    private readonly OreCheckBox? _switch;
    private readonly OreNumberBox? _number;
    private readonly ChoiceBox? _choice;
    private readonly OreTextBox? _text;
    private readonly OreButton? _apply, _word;
    private readonly OreButton _default = new() { Text = T("Use Default"), Margin = Padding.Empty, Visible = false };
    private string? _value;
    private bool _set, _restart, _changed, _showing;

    /// <summary>The user chose another value, or the default (null).</summary>
    public event Action<ServerOption, string?>? Chosen;

    public ServerOptionCard(ServerOption option)
    {
        Option = option;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ore.PanelDark;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = option.Name;
        switch (option.Type)
        {
            case OptionType.Switch:
                _switch = new OreCheckBox { Switch = true, Margin = Padding.Empty, AccessibleName = option.Name, AccessibleDescription = option.Description };
                _switch.CheckedChanged += (_, _) => { if (!_showing) Chosen?.Invoke(Option, _switch.Checked ? "true" : "false"); };
                Controls.Add(_switch);
                break;
            case OptionType.Choice:
                _choice = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, Margin = Padding.Empty, AccessibleName = option.Name, AccessibleDescription = option.Description };
                _choice.Items.AddRange([.. option.Choices]);
                _choice.SelectionChangeCommitted += (_, _) => { if (!_showing && _choice.SelectedItem is string value && value != _value) Chosen?.Invoke(Option, value); };
                Controls.Add(_choice);
                break;
            case OptionType.Number:
                _number = new OreNumberBox { Minimum = option.Minimum, Maximum = option.Maximum, Margin = Padding.Empty, AccessibleName = option.Name };
                Controls.Add(_number);
                break;
            default:
                _text = new OreTextBox { Margin = Padding.Empty, AccessibleName = option.Name, AccessibleDescription = option.Description };
                _text.KeyDown += (_, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    Choose(_text.Text.Trim());
                };
                Controls.Add(_text);
                break;
        }
        if (_number != null || _text != null)
        {
            _apply = new OreButton { Text = T("Apply"), Margin = Padding.Empty, AccessibleDescription = option.Name };
            _apply.Click += (_, _) => Choose(_number != null ? ((long)_number.Value).ToString(CultureInfo.InvariantCulture) : _text!.Text.Trim());
            Controls.Add(_apply);
        }
        if (option.Word is { } word)
        {
            _word = new OreButton { Text = word, Margin = Padding.Empty, AccessibleDescription = option.Name };
            _word.Click += (_, _) => Choose(word);
            Controls.Add(_word);
        }
        _default.AccessibleDescription = option.Name;
        _default.Click += (_, _) => Chosen?.Invoke(Option, null);
        Controls.Add(_default);
    }

    public ServerOption Option { get; }

    private void Choose(string value) => Chosen?.Invoke(Option, value);

    /// <param name="properties">server.properties as it is now.</param>
    /// <param name="restart">It differs from what the running server started with.</param>
    public void ShowValue(IReadOnlyDictionary<string, string> properties, bool canChange, bool restart)
    {
        var value = Option.In(properties);
        // Something typed but not applied yet stays, unless the file has another value now.
        var other = value != _value;
        (_value, _set, _restart, _changed) = (value, Option.IsSet(properties), restart, Option.IsChanged(properties));
        _showing = true;
        if (_switch != null) (_switch.Checked, _switch.Enabled) = (value.Equals("true", StringComparison.OrdinalIgnoreCase), canChange);
        if (_choice != null)
        {
            if (value.Length > 0 && !_choice.Items.Contains(value))
            {
                if (Option.Choices.FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } same) value = _value = same;
                else _choice.Items.Add(value); // something else was typed into the file
            }
            _choice.SelectedItem = value;
            _choice.Enabled = canChange;
        }
        if (_number != null)
        {
            if (other && long.TryParse(value.Length > 0 ? value : Option.Sample, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                if (number > _number.Maximum) _number.Maximum = number;
                if (number < _number.Minimum) _number.Minimum = number;
                _number.Value = number;
            }
            _number.Enabled = canChange;
        }
        if (_text != null)
        {
            if (other) _text.Text = value;
            _text.ReadOnly = !canChange;
        }
        if (_word != null) (_word.Enabled, _word.Kind) = (canChange, value.Equals(Option.Word, StringComparison.OrdinalIgnoreCase) ? ButtonKind.Primary : ButtonKind.Secondary);
        if (_apply != null) _apply.Enabled = canChange;
        _default.Enabled = canChange;
        _default.Visible = _changed;
        _showing = false;
        PerformLayout();
        Invalidate();
    }

    // ───────────────────────────── Layout and painting ─────────────────────────────

    private int U(int units) => LogicalToDeviceUnits(units);
    private int Edge => U(16);
    private int ValueWidth => U(72);
    private int BoxWidth => U(_number != null ? 150 : 220);

    // Measuring the buttons is slow, and their texts don't change: a new language makes new cards.
    private (Size Apply, Size Default, Size Word, Size All)? _sizes;

    private (Size Apply, Size Default, Size Word, Size All) Sizes()
    {
        if (_sizes is { } known) return known;
        var (apply, normal, word) = (_apply?.PreferredSize ?? Size.Empty, _default.PreferredSize, _word?.PreferredSize ?? Size.Empty);
        var width = _switch != null ? ValueWidth + U(8) + U(54) : BoxWidth + (_apply == null ? 0 : U(8) + apply.Width);
        var below = normal.Width + (_word == null ? 0 : U(6) + word.Width);
        var all = new Size(Math.Max(width, below), U(42) + normal.Height); // there is always room for Use Default, so nothing moves when it appears
        _sizes = (apply, normal, word, all);
        return _sizes.Value;
    }

    private Size ControlsSize() => Sizes().All;

    /// <summary>Beside the text if there's room for it, otherwise underneath.</summary>
    private bool Beside(int width) => _switch != null || width - ControlsSize().Width - 3 * Edge >= U(250);
    private int TextWidth(int width) => width - 2 * Edge - (Beside(width) ? ControlsSize().Width + Edge : 0);
    private int DescriptionHeight(int width) =>
        TextRenderer.MeasureText(Option.Description, Ore.Body, new Size(TextWidth(width), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;

    private static Size Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix);

    private string TypeText => Option.Type switch
    {
        OptionType.Switch => T("BOOLEAN"),
        OptionType.Number => T("INTEGER"),
        OptionType.Decimal => T("DECIMAL"),
        OptionType.Choice => T("CHOICE"),
        _ => T("TEXT"),
    };

    private string DefaultText
    {
        get
        {
            if (Option.Default is not { } value) return "";
            return value.Length == 0 ? T("Default: not set") : T($"Default: {value}");
        }
    }

    private List<(string Text, Font Font, Color Ink, Color Back)> Badges()
    {
        var badges = new List<(string, Font, Color, Color)> { (Option.Id, IdFont, Ore.Green, Ore.Outline), (TypeText, BadgeFont, Ore.Muted, Ore.Page) };
        if (DefaultText.Length > 0) badges.Add((DefaultText, BadgeFont, _changed ? Ore.Orange : Ore.Muted, BackColor));
        if (_restart) badges.Add((T("RESTART NEEDED"), BadgeFont, Ore.Orange, Ore.Page));
        else if (!_set) badges.Add((T("COMMENTED OUT"), BadgeFont, Ore.Muted, Ore.Page));
        return badges;
    }

    private (int Width, int Height) _measured = (-1, 0); // measuring the text is slow, and the page asks often

    public int HeightFor(int width)
    {
        if (_measured.Width == width) return _measured.Height;
        var height = Measured(width);
        _measured = (width, height);
        return height;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        (_measured, _sizes) = ((-1, 0), null);
        base.OnFontChanged(e);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        (_measured, _sizes) = ((-1, 0), null);
        base.OnDpiChangedAfterParent(e);
    }

    private int Measured(int width)
    {
        var text = U(12 + 26 + 26 + 2) + DescriptionHeight(width);
        var controls = ControlsSize().Height;
        return Beside(width) ? Math.Max(text, controls + U(12)) + U(16) : text + U(10) + controls + U(16);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = ControlsSize();
        var beside = Beside(Width);
        var top = beside ? U(14) : Height - U(16) - size.Height;
        // At the right if it is beside the text, at the left otherwise.
        int Left(int width) => beside ? Width - Edge - width : Edge;
        if (_switch != null) _switch.SetBounds(Width - Edge - U(54), top, U(54), U(32));
        if (_choice != null)
        {
            _choice.SetBoxHeight(U(36));
            _choice.SetBounds(Left(BoxWidth), top, BoxWidth, _choice.Height);
        }
        if (_apply != null)
        {
            var apply = Sizes().Apply.Width;
            var x = Left(BoxWidth + U(8) + apply);
            _number?.SetBounds(x, top + U(1), BoxWidth, U(34));
            _text?.SetBounds(x, top + U(1), BoxWidth, U(34));
            _apply.SetBounds(x + BoxWidth + U(8), top, apply, U(36));
        }
        var (_, normal, word, _) = Sizes();
        var at = Left(normal.Width + (_word == null ? 0 : word.Width + U(6)));
        _word?.SetBounds(beside && !_default.Visible ? Width - Edge - word.Width : at, top + U(42), word.Width, word.Height);
        _default.SetBounds(at + (_word == null ? 0 : word.Width + U(6)), top + U(42), normal.Width, normal.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = U(2);
        g.Clear(BackColor);
        Ore.Fill(g, Ore.PanelLight, 0, 0, Width, t);
        Ore.Fill(g, Ore.Outline, 0, Height - t, Width, t);
        if (_changed) Ore.Fill(g, Ore.Orange, 0, 0, 2 * t, Height - t);

        const TextFormatFlags middle = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var width = TextWidth(Width);
        Ore.DrawText(g, Option.Name, Ore.Label, new Rectangle(Edge, U(10), width, U(26)), Ore.Text, middle | TextFormatFlags.EndEllipsis);
        var (x, end) = (Edge + U(3), Edge + width);
        foreach (var (text, font, ink, back) in Badges())
        {
            var size = Measure(text, font) + new Size(U(6), U(4));
            var r = new Rectangle(x, U(38) + (U(26) - size.Height) / 2, Math.Min(size.Width, end - x), size.Height);
            if (r.Width < U(24)) break;
            Ore.Fill(g, back, r);
            Ore.DrawText(g, text, font, r, ink, middle | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            x = r.Right + U(8);
        }
        Ore.DrawText(g, Option.Description, Ore.Body, new Rectangle(Edge, U(66), width, DescriptionHeight(Width)), Ore.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        if (_switch != null)
            Ore.DrawText(g, _switch.Checked ? "true" : "false", Ore.BodyBold, new Rectangle(_switch.Left - U(8) - ValueWidth, _switch.Top, ValueWidth, _switch.Height),
                _switch.Checked ? Ore.Green : Ore.Muted, middle | TextFormatFlags.Right);
    }

    /// <summary>A list that the mouse wheel scrolls past: the page is long, and a value would be changed on the way.</summary>
    private sealed class ChoiceBox : OreComboBox
    {
        protected override void WndProc(ref Message m)
        {
            const int wheel = 0x20A;
            if (m.Msg == wheel && !DroppedDown && Parent is { IsHandleCreated: true } parent)
            {
                m.Result = SendMessage(parent.Handle, m.Msg, m.WParam, m.LParam);
                return;
            }
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        private static extern nint SendMessage(nint window, int message, nint w, nint l);
    }
}

/// <summary>
/// Puts controls underneath each other at full width, each as high as it needs to be at exactly that width. A TableLayoutPanel
/// measures a row of buttons narrower than it shows it, and leaves an empty line where it thought they would wrap.
/// </summary>
internal sealed class StackedPanel : Panel
{
    private static readonly object ShownTag = new();

    /// <summary>Shows or hides one part. A part counts by this, not by Visible, which is false for all of them while the section is folded in.</summary>
    public void SetShown(Control part, bool shown)
    {
        part.Tag = shown ? ShownTag : null;
        part.Visible = shown;
        PerformLayout();
    }

    public StackedPanel(params Control[] parts)
    {
        Margin = Padding.Empty;
        foreach (var part in parts)
        {
            part.AutoSize = false;
            part.Dock = DockStyle.None;
            part.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            part.Tag = ShownTag;
            Controls.Add(part);
        }
    }

    private int Place(int width, bool put)
    {
        var y = 0;
        foreach (Control part in Controls)
        {
            if (!part.Visible && !Equals(part.Tag, ShownTag)) continue;
            var height = part.GetPreferredSize(new Size(width, 0)).Height;
            if (put) part.SetBounds(0, y, width, height);
            y += height;
        }
        return y;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        return new Size(width, Place(width, put: false));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Place(Width, put: true);
    }
}

/// <summary>What is in the section: the controls on top, and the cards underneath, side by side in a wide window. It is as high as they need; the page scrolls.</summary>
internal sealed class ServerOptionList : Panel
{
    private readonly Control _top;
    private IReadOnlyList<ServerOptionCard> _shown = [];
    private (int Width, int Height) _measured = (-1, 0);

    public ServerOptionList(Control top)
    {
        _top = top;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        Controls.Add(top);
    }

    /// <summary>
    /// It is never less high than this, however few cards the search leaves: as high as the page, so that the section stays
    /// at the top of the page and nothing moves while the list gets shorter and longer.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int MinHeight { get; set; }

    private int Gap => LogicalToDeviceUnits(8);
    private int Columns(int width) => width >= LogicalToDeviceUnits(1240) ? 2 : 1;

    /// <summary>Shows these cards in this order; the others are hidden. True if the height may be another one now.</summary>
    public bool Show(IReadOnlyList<ServerOptionCard> cards)
    {
        if (cards.SequenceEqual(_shown)) return false;
        _measured = (-1, 0);
        SuspendLayout();
        foreach (var card in _shown.Except(cards)) card.Visible = false;
        _shown = cards;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i].Parent != this) Controls.Add(cards[i]);
            cards[i].TabIndex = i + 1; // after the controls on top, in the order shown
            cards[i].Visible = true;
        }
        ResumeLayout(performLayout: true);
        return true;
    }

    /// <summary>Makes the windows of the cards before they are shown, so that showing them is quick.</summary>
    public void Prepare()
    {
        static void Make(Control control)
        {
            _ = control.Handle;
            foreach (Control child in control.Controls) Make(child);
        }
        Make(this);
        foreach (var card in _shown) card.HeightFor(Width);
    }

    /// <summary>Removes all cards for good.</summary>
    public void DisposeCards()
    {
        _shown = [];
        _measured = (-1, 0);
        foreach (var card in Controls.OfType<ServerOptionCard>().ToList()) card.Dispose();
    }

    /// <summary>Goes through the cards with the place of each, and returns the height of it all.</summary>
    private int Place(int width, Action<ServerOptionCard, Rectangle>? put)
    {
        var y = _top.GetPreferredSize(new Size(width, 0)).Height + Gap;
        var columns = Columns(width);
        var wide = (width - (columns - 1) * Gap) / columns;
        if (wide <= LogicalToDeviceUnits(200)) return y; // the window is minimized
        for (var i = 0; i < _shown.Count; i += columns)
        {
            var row = _shown.Skip(i).Take(columns).ToList();
            var height = row.Max(c => c.HeightFor(wide));
            for (var c = 0; c < row.Count; c++) put?.Invoke(row[c], new Rectangle(c * (wide + Gap), y, wide, height));
            y += height + Gap;
        }
        return y;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        if (_measured.Width != width) _measured = (width, Place(width, null));
        return new(LogicalToDeviceUnits(400), Math.Max(_measured.Height, MinHeight));
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        _measured = (-1, 0);
        base.OnDpiChangedAfterParent(e);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _top.SetBounds(0, 0, Width, _top.GetPreferredSize(new Size(Width, 0)).Height);
        Place(Width, (card, at) => card.Bounds = at);
    }
}
