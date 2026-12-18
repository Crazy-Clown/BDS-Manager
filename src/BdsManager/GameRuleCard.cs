namespace BdsManager;

/// <summary>
/// One game rule on the Game Rules page: its name, id and type with the description underneath, and a switch or a number box
/// with presets at the right. A change only shows once the server has confirmed it.
/// </summary>
internal sealed class GameRuleCard : Panel
{
    private static readonly Font IdFont = new("Consolas", 9.5f);
    private static readonly Font TypeFont = new(Ore.Body.FontFamily, 7.5f, FontStyle.Bold);

    private readonly OreCheckBox? _switch;
    private readonly OreNumberBox? _number;
    private readonly OreButton? _apply;
    private readonly List<(long Value, OreButton Button)> _presets = [];
    private long? _value;
    private bool _waiting, _showing;

    /// <summary>The user chose another value.</summary>
    public event Action<GameRule, long>? Chosen;

    public GameRuleCard(GameRule rule)
    {
        Rule = rule;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ore.Panel;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = rule.Name;
        if (!rule.IsNumber)
        {
            _switch = new OreCheckBox { Switch = true, Margin = Padding.Empty, AccessibleName = rule.Name, AccessibleDescription = rule.Description };
            // However it was switched (mouse, keyboard, screen reader), it goes back until the server has confirmed the change.
            _switch.CheckedChanged += (_, _) =>
            {
                if (_showing) return;
                var wanted = _switch.Checked;
                ShowSwitch(!wanted);
                Choose(wanted ? 1 : 0);
            };
            Controls.Add(_switch);
            return;
        }
        _number = new OreNumberBox { Minimum = rule.Minimum, Maximum = rule.Maximum, AccessibleName = rule.Name, Margin = Padding.Empty };
        _apply = new OreButton { Text = T("Apply"), Margin = Padding.Empty, AccessibleDescription = rule.Name };
        _apply.Click += (_, _) => Choose((long)_number.Value);
        Controls.AddRange([_number, _apply]);
        foreach (var (value, meaning) in rule.Presets)
        {
            var button = new OreButton { Text = $"{value} ({meaning})", Margin = Padding.Empty, AccessibleDescription = rule.Name };
            button.Click += (_, _) => Choose(value);
            _presets.Add((value, button));
            Controls.Add(button);
        }
    }

    public GameRule Rule { get; }

    private void Choose(long value)
    {
        if (!_waiting) Chosen?.Invoke(Rule, value);
    }

    private void ShowSwitch(bool on)
    {
        _showing = true;
        _switch!.Checked = on;
        _showing = false;
    }

    /// <summary>Shows the rule's value.</summary>
    /// <param name="canChange">False while the server is stopped.</param>
    /// <param name="waiting">True from sending a change until the server answers.</param>
    public void ShowValue(long? value, bool canChange, bool waiting)
    {
        var changed = value != _value || waiting != _waiting;
        if (_switch != null)
        {
            ShowSwitch(value is not (null or 0));
            _switch.Enabled = canChange;
        }
        if (_number != null && _apply != null)
        {
            // A number typed but not applied yet stays, unless the server has another value now.
            if (value is { } number && value != _value)
            {
                if (number > _number.Maximum) _number.Maximum = number;
                if (number < _number.Minimum) _number.Minimum = number;
                _number.Value = number;
            }
            _number.Enabled = _apply.Enabled = canChange;
            foreach (var (preset, button) in _presets)
            {
                button.Enabled = canChange;
                button.Kind = preset == value ? ButtonKind.Primary : ButtonKind.Secondary;
            }
        }
        _value = value;
        _waiting = waiting;
        if (changed) Invalidate();
    }

    // ───────────────────────────── Layout and painting ─────────────────────────────

    private int U(int units) => LogicalToDeviceUnits(units);
    private int Edge => U(16);
    private int ValueWidth => U(72);
    private int ChipsWidth => _presets.Sum(p => p.Button.PreferredSize.Width + U(6)) - U(6);

    private Size ControlsSize() => _switch != null
        ? new Size(ValueWidth + U(8) + U(54), U(32))
        : new Size(Math.Max(ChipsWidth, U(158) + _apply!.PreferredSize.Width), U(36) + (_presets.Count > 0 ? U(6) + _presets[0].Button.PreferredSize.Height : 0));

    /// <summary>Beside the text if there's room for it, otherwise underneath.</summary>
    private bool Beside(int width) => _switch != null || width - ControlsSize().Width - 3 * Edge >= U(250);
    private int TextWidth(int width) => width - 2 * Edge - (Beside(width) ? ControlsSize().Width + Edge : 0);
    private int DescriptionHeight(int width) =>
        TextRenderer.MeasureText(Rule.Description, Ore.Body, new Size(TextWidth(width), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;

    private Size NameSize => TextRenderer.MeasureText(Rule.Name, Ore.Label, Size.Empty, TextFormatFlags.NoPrefix);
    private Size IdSize => TextRenderer.MeasureText(Rule.Id, IdFont, Size.Empty, TextFormatFlags.NoPrefix) + new Size(U(6), U(4));
    private string TypeText => Rule.IsNumber ? T("INTEGER") : Rule.Words.On == "true" ? T("BOOLEAN") : $"{Rule.Words.On}/{Rule.Words.Off}".ToUpperInvariant();
    private Size TypeSize => TextRenderer.MeasureText(TypeText, TypeFont, Size.Empty, TextFormatFlags.NoPrefix) + new Size(U(6), U(4));

    private bool IsChanged => Rule.Default is { } normal && _value is { } now && now != normal;
    private string NormalText
    {
        get
        {
            if (Rule.Default is not { } normal) return "";
            var value = Rule.Text(normal);
            return T($"Default: {value}");
        }
    }
    private Size NormalSize => NormalText.Length == 0 ? Size.Empty : TextRenderer.MeasureText(NormalText, TypeFont, Size.Empty, TextFormatFlags.NoPrefix) + new Size(U(6), U(4));

    /// <summary>The badges follow the name, or go on a line of their own if it is too long.</summary>
    private bool BadgesBelow(int width) => NameSize.Width + U(12) + IdSize.Width + U(8) + TypeSize.Width + U(8) + NormalSize.Width > TextWidth(width);
    private int DescriptionTop(int width) => U(12) + U(26) + (BadgesBelow(width) ? U(26) : 0) + U(2);

    public int HeightFor(int width)
    {
        var text = DescriptionTop(width) + DescriptionHeight(width);
        var controls = ControlsSize().Height;
        return Beside(width) ? Math.Max(text, controls + U(12)) + U(16) : text + U(10) + controls + U(16);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = ControlsSize();
        var beside = Beside(Width);
        var top = beside ? (Height - U(4) - size.Height) / 2 + U(1) : Height - U(16) - size.Height;
        if (_switch != null)
        {
            _switch.SetBounds(Width - Edge - U(54), top, U(54), size.Height);
            return;
        }
        var apply = _apply!.PreferredSize;
        var x = beside ? Width - Edge - U(158) - apply.Width : Edge;
        _number!.SetBounds(x, top + U(1), U(150), U(34));
        _apply.SetBounds(x + U(158), top, apply.Width, U(36));
        x = beside ? Width - Edge - ChipsWidth : Edge;
        foreach (var (_, button) in _presets)
        {
            var chip = button.PreferredSize;
            button.SetBounds(x, top + U(42), chip.Width, chip.Height);
            x += chip.Width + U(6);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = U(2);
        g.Clear(BackColor);
        Ore.Fill(g, Ore.PanelLight, 0, 0, Width, t);
        Ore.Fill(g, Ore.PanelDark, 0, Height - 2 * t, Width, t);
        Ore.Fill(g, Ore.Outline, 0, Height - t, Width, t);
        if (IsChanged) Ore.Fill(g, Ore.Orange, 0, 0, 2 * t, Height - t);

        const TextFormatFlags middle = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var line = new Rectangle(Edge, U(12), TextWidth(Width), U(26));
        Ore.DrawText(g, Rule.Name, Ore.Label, line, Ore.Text, middle | TextFormatFlags.EndEllipsis);
        var (x, y) = BadgesBelow(Width) ? (Edge + U(3), line.Bottom) : (Edge + NameSize.Width + U(12), line.Y);
        x = Badge(Rule.Id, IdFont, IdSize, Ore.Green, Ore.Outline);
        x = Badge(TypeText, TypeFont, TypeSize, Ore.Muted, Ore.Page);
        if (NormalText.Length > 0) Badge(NormalText, TypeFont, NormalSize, IsChanged ? Ore.Orange : Ore.Muted, Ore.Panel);

        Ore.DrawText(g, Rule.Description, Ore.Body, new Rectangle(Edge, DescriptionTop(Width), TextWidth(Width), DescriptionHeight(Width)), Ore.Muted,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        if (_switch != null)
        {
            var text = _waiting ? "…" : _value is { } value ? Rule.Text(value) : "—";
            Ore.DrawText(g, text, Ore.BodyBold, new Rectangle(_switch.Left - U(8) - ValueWidth, _switch.Top, ValueWidth, _switch.Height),
                _value is > 0 && !_waiting ? Ore.Green : Ore.Muted, middle | TextFormatFlags.Right);
        }

        int Badge(string text, Font font, Size size, Color ink, Color back)
        {
            var r = new Rectangle(x, y + (U(26) - size.Height) / 2, size.Width, size.Height);
            Ore.Fill(g, back, r);
            Ore.DrawText(g, text, font, r, ink, middle | TextFormatFlags.HorizontalCenter);
            return r.Right + U(8);
        }
    }
}

/// <summary>
/// The cards, one under the other, with a scroll bar of its own: its width never depends on whether the bar is needed, so
/// nothing about the cards can change the layout they are placed in.
/// </summary>
internal sealed class GameRuleList : Panel
{
    private readonly Panel _inner = new() { BackColor = Ore.Page, Margin = Padding.Empty };
    private readonly VScrollBar _bar = new() { Dock = DockStyle.Right, TabStop = false };
    private IReadOnlyList<GameRuleCard> _shown = [];
    private bool _placing;

    public GameRuleList()
    {
        BackColor = Ore.Page;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        Controls.AddRange([_inner, _bar]);
        _bar.HandleCreated += (_, _) => _ = SetWindowTheme(_bar.Handle, Ore.Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); // dark or light, like the other scroll bars
        _bar.ValueChanged += (_, _) => _inner.Top = -_bar.Value;
    }

    /// <summary>Shows these cards in this order, from the top; the others are hidden.</summary>
    public void Show(IReadOnlyList<GameRuleCard> cards)
    {
        if (cards.SequenceEqual(_shown)) return;
        _inner.SuspendLayout();
        foreach (var card in _shown.Except(cards)) card.Visible = false;
        _shown = cards;
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (card.Parent != _inner)
            {
                _inner.Controls.Add(card);
                // With the Tab key. Not with the mouse: the switch would move away between pressing and releasing the button.
                card.Enter += (_, _) => { if (MouseButtons == MouseButtons.None) BringIntoView(card); };
            }
            card.TabIndex = i; // the Tab key follows the order shown
            card.Visible = true;
        }
        _bar.Value = 0;
        Place();
        _inner.ResumeLayout();
    }

    private void Place()
    {
        if (_placing) return;
        _placing = true;
        try
        {
            var width = ClientSize.Width - _bar.Width - LogicalToDeviceUnits(6);
            if (width <= LogicalToDeviceUnits(200) || ClientSize.Height <= 0) return; // the window is minimized
            var y = 0;
            foreach (var card in _shown)
            {
                var height = card.HeightFor(width);
                card.SetBounds(0, y, width, height);
                y += height + LogicalToDeviceUnits(8);
            }
            var page = ClientSize.Height;
            var last = Math.Max(0, y - page);
            if (_bar.Value > last) _bar.Value = last;
            _bar.Maximum = Math.Max(0, y - 1);
            _bar.LargeChange = page;
            _bar.SmallChange = LogicalToDeviceUnits(40);
            _bar.Visible = last > 0;
            _inner.SetBounds(0, -_bar.Value, width, Math.Max(y, page));
        }
        finally
        {
            _placing = false;
        }
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(nint window, string? app, string? ids);

    private void ScrollTo(int y) => _bar.Value = Math.Clamp(y, 0, Math.Max(0, _bar.Maximum + 1 - _bar.LargeChange));

    private void BringIntoView(GameRuleCard card)
    {
        if (card.Top < _bar.Value) ScrollTo(card.Top);
        else if (card.Bottom > _bar.Value + ClientSize.Height) ScrollTo(card.Bottom - ClientSize.Height);
    }

    /// <summary>Removes all cards for good.</summary>
    public void DisposeCards()
    {
        _shown = [];
        foreach (var card in _inner.Controls.OfType<GameRuleCard>().ToList()) card.Dispose();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Place();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        ScrollTo(_bar.Value - e.Delta * LogicalToDeviceUnits(100) / 120);
    }
}
