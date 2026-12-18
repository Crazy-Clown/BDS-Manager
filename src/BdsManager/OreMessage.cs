using System.Media;

namespace BdsManager;

/// <summary>
/// Shows a question or message (described by a <see cref="TaskDialogPage"/>, as for Windows' own task dialogs) in the
/// Ore UI look: a header with the title and a cross, the text, any choices, and the buttons stacked underneath.
/// </summary>
internal sealed class OreMessage : OreForm
{
    private const int TextWidth = 500;
    private const int PictureWidth = 44; // next to the text, with the room around it

    private readonly TaskDialogPage _page;
    private readonly Dictionary<OreRadioButton, TaskDialogRadioButton> _choices = [];
    private readonly PromptInput? _input;
    private readonly PromptPlayers? _players;
    private OreTextBox? _inputBox;
    private OreCheckBox? _verification;
    private OreButton? _first;
    private Point _dragFrom;

    /// <summary>The button pressed. Esc and the cross count as Cancel.</summary>
    public TaskDialogButton Result { get; private set; } = TaskDialogButton.Cancel;

    private readonly string? _bold; // a name in the text, shown in bold

    public OreMessage(TaskDialogPage page, PromptInput? input = null, (string Name, Color Colour)? about = null, PromptPlayers? players = null, string? bold = null)
    {
        _bold = bold;
        _page = page;
        _players = players;
        _input = input;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = page.Caption ?? Prompt.Caption;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        KeyPreview = true;
        Padding = new Padding(2);
        BackColor = Ore.Page;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var stack = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(2, 2), Margin = Padding.Empty,
        };
        stack.Controls.Add(BuildHeader());
        if (about is { } instance) stack.Controls.Add(new InstanceMark(instance.Name, instance.Colour) { Size = new Size(TextWidth + 40, InstanceMark.MarkHeight) });
        else stack.Controls.Add(new ColourLine(LineColours()) { Size = new Size(TextWidth + 40, 4), Margin = Padding.Empty });
        stack.Controls.Add(about == null ? BuildDressedBody() : BuildBody(_page.Heading, _page.Text));
        if (!string.IsNullOrEmpty(page.Verification?.Text)) stack.Controls.Add(BuildVerification(page.Verification));
        stack.Controls.Add(BuildButtons());
        Controls.Add(stack);
        ActiveControl = (Control?)_inputBox ?? _first; // Enter presses the standard button from the box too
        ResumeLayout(performLayout: true);
    }

    private Control BuildHeader()
    {
        var header = new Strip { Size = new Size(TextWidth + 40, 46), Text = Text, Font = Ore.Title, Margin = Padding.Empty, Centred = true };
        if (_page.AllowCancel)
        {
            var close = new CrossButton { Size = new Size(40, 38), Location = new Point(TextWidth - 4, 3), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            close.Click += (_, _) => Cancel();
            header.Controls.Add(close);
        }
        // There is no title bar, so the header moves the window.
        header.MouseDown += (_, e) => _dragFrom = e.Location;
        header.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) Location += new Size(e.X - _dragFrom.X, e.Y - _dragFrom.Y); };
        return header;
    }

    /// <summary>In the colour of what it says; a plain message has those of all instances.</summary>
    private IReadOnlyList<Color> LineColours() =>
        HeadingColour() is var colour && colour != Ore.Text ? [colour]
        : _page.Icon == TaskDialogIcon.ShieldWarningYellowBar ? [Ore.Orange]
        : TitleStrip.AllColours?.Invoke() is { Count: > 0 } all ? all : [Ore.Green];

    /// <summary>A message about no instance: a picture of what kind it is, and a short first paragraph as the heading if it has none.</summary>
    private Control BuildDressedBody()
    {
        var (heading, text) = SplitHeading(_page.Heading, _page.Text);
        var both = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        both.Controls.Add(new MessagePicture(MessagePicture.For(_page.Icon, _page.Buttons.Count > 1)) { Margin = new Padding(20, 16, 0, 12) }, 0, 0);
        both.Controls.Add(BuildBody(heading, text, PictureWidth), 1, 0);
        return both;
    }

    internal static (string? Heading, string? Text) SplitHeading(string? heading, string? text)
    {
        const int most = 110;
        if (!string.IsNullOrEmpty(heading) || text == null) return (heading, text);
        var unified = text.ReplaceLineEndings("\n");
        var end = unified.IndexOf("\n\n", StringComparison.Ordinal);
        return end is <= 0 or > most || unified[..end].Contains('\n') || unified[end - 1] == ':' ? (heading, text) : (unified[..end], unified[(end + 2)..].TrimStart('\n'));
    }

    private Control BuildBody(string? heading, string? text, int less = 0)
    {
        var width = TextWidth - less;
        var body = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(less > 0 ? 14 : 20, 14, 20, 12), Margin = Padding.Empty,
        };
        if (!string.IsNullOrEmpty(heading))
            body.Controls.Add(new WrappedText { Text = heading, Font = Ore.Heading, ForeColor = HeadingColour(), MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 10) });
        if (!string.IsNullOrEmpty(text))
            body.Controls.Add(new WrappedText { Text = text, Bold = _bold, Font = Ore.Body, ForeColor = Ore.Text, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6) });
        if (_players != null)
        {
            body.Controls.Add(new PlayerTiles(_players.Players) { MaximumSize = new Size(width, 0), Margin = new Padding(0, 6, 0, 6) });
            body.Controls.Add(new WrappedText { Text = _players.After, Font = Ore.Body, ForeColor = Ore.Muted, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6) });
        }
        foreach (var choice in _page.RadioButtons)
        {
            var radio = new OreRadioButton
            {
                Text = choice.Text ?? "", Checked = choice.Checked, AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 4, 0, 2),
            };
            radio.CheckedChanged += (_, _) =>
            {
                if (!radio.Checked) return;
                foreach (var (other, each) in _choices) each.Checked = other == radio; // exactly one is chosen
            };
            _choices[radio] = choice;
            body.Controls.Add(radio);
        }
        if (_input != null)
        {
            body.Controls.Add(new Label { Text = _input.Label, AutoSize = true, ForeColor = Ore.Text, Margin = new Padding(0, 10, 0, 2) });
            _inputBox = new OreTextBox { Text = _input.Text, MaxLength = _input.MaxLength, Width = width, AccessibleName = _input.Label, Margin = new Padding(0, 0, 0, 6) };
            _inputBox.TextChanged += (_, _) => _input.Text = _inputBox.Text;
            body.Controls.Add(_inputBox);
        }
        return body;
    }

    private Control BuildVerification(TaskDialogVerificationCheckBox box)
    {
        _verification = new OreCheckBox { Text = box.Text ?? "", Checked = box.Checked, AutoSize = true, MaximumSize = new Size(TextWidth, 0), Margin = Padding.Empty };
        _verification.CheckedChanged += (_, _) => box.Checked = _verification.Checked;
        var strip = new Strip
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(TextWidth + 40, 48), Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 9),
        };
        _verification.Location = new Point(20, 9);
        strip.Controls.Add(_verification);
        return strip;
    }

    private Control BuildButtons()
    {
        var pad = new Strip { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Padding = new Padding(16, 14, 16, 14) };
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(16, 14), Margin = Padding.Empty };
        var buttons = _page.Buttons.Count > 0 ? _page.Buttons.ToList() : [TaskDialogButton.OK];
        var standard = _page.DefaultButton is { } wanted && buttons.Contains(wanted) ? wanted : buttons[0];
        // When the safe answer is the default, the other one does something that can't be undone: it is red.
        var risky = IsBackOut(standard) && buttons.Count > 1;
        foreach (var button in buttons)
        {
            var kind = button.Tag is ButtonKind wantedKind ? wantedKind // a colour of its own
                : IsBackOut(button) && buttons.Count > 1 ? ButtonKind.Secondary
                : risky ? ButtonKind.Destructive
                : button == standard ? ButtonKind.Primary : ButtonKind.Secondary;
            var control = new OreButton
            {
                Text = TextOf(button), Kind = kind, Shield = button.ShowShieldIcon, Enabled = button.Enabled,
                Size = new Size(TextWidth + 8, 40), Margin = new Padding(0, 0, 0, button == buttons[^1] ? 0 : 6),
            };
            control.Click += (_, _) => Finish(button);
            stack.Controls.Add(control);
            if (button == standard)
            {
                AcceptButton = control;
                _first = control;
            }
        }
        pad.Controls.Add(stack);
        return pad;
    }

    /// <summary>The standard buttons are named here; Windows would name them in its own language.</summary>
    private static string TextOf(TaskDialogButton button) =>
        button == TaskDialogButton.OK ? T("OK") :
                button == TaskDialogButton.Cancel ? T("Cancel") :
                button == TaskDialogButton.Yes ? T("Yes") :
                button == TaskDialogButton.No ? T("No") :
                button == TaskDialogButton.Close ? T("Close") : button.Text ?? "";

    private static bool IsBackOut(TaskDialogButton button) =>
        button == TaskDialogButton.Cancel || button == TaskDialogButton.No || button == TaskDialogButton.Close;

    private Color HeadingColour() =>
        _page.Icon == TaskDialogIcon.Error ? Ore.Red :
        _page.Icon == TaskDialogIcon.Warning ? Ore.Orange :
        _page.Icon == TaskDialogIcon.ShieldSuccessGreenBar ? Ore.Green : Ore.Text;

    private void Finish(TaskDialogButton button)
    {
        Result = button;
        DialogResult = DialogResult.OK;
    }

    private void Cancel()
    {
        if (_page.AllowCancel) Finish(TaskDialogButton.Cancel);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            if (_page.AllowCancel || _page.Buttons.Contains(TaskDialogButton.Cancel)) Finish(TaskDialogButton.Cancel);
        }
        else if (e is { Control: true, KeyCode: Keys.C } && _inputBox is not { Focused: true }) // copies the message, as in Windows' own messages
        {
            try { Clipboard.SetText(string.Join("\r\n\r\n", new[] { Text, _page.Heading, _page.Text, _players == null ? null : PlayerTiles.AsText(_players.Players), _players?.After }.Where(t => !string.IsNullOrEmpty(t)))); }
            catch (System.Runtime.InteropServices.ExternalException) { } // the clipboard is busy; nothing to do
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && DialogResult is not DialogResult.OK && !_page.AllowCancel) e.Cancel = true; // Alt+F4
        base.OnFormClosing(e);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_page.Icon == TaskDialogIcon.Error) SystemSounds.Hand.Play();
        else if (_page.Icon == TaskDialogIcon.Warning) SystemSounds.Exclamation.Play();
        Activate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Ore.Frame(e.Graphics, Ore.Outline, ClientRectangle, LogicalToDeviceUnits(2));
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return p;
        }
    }

    /// <summary>A raised strip across the window: the header, the tick box and the buttons each sit on one.</summary>
    private sealed class Strip : Panel
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Centred { get; init; }

        public Strip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ore.Panel;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = LogicalToDeviceUnits(2);
            e.Graphics.Clear(BackColor);
            Ore.Fill(e.Graphics, Ore.PanelLight, 0, 0, Width, t);
            Ore.Fill(e.Graphics, Ore.PanelDark, 0, Height - t, Width, t);
            if (Centred)
                Ore.DrawText(e.Graphics, Text, Font, new Rectangle(LogicalToDeviceUnits(40), 0, Width - LogicalToDeviceUnits(80), Height), Ore.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private sealed class CrossButton : Button
    {
        private bool _hover;

        public CrossButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            AccessibleName = T("Close");
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(_hover ? Ore.PanelLight : Ore.Panel);
            Ore.Glyph(e.Graphics, Ore.Cross, Ore.Text, ClientRectangle, LogicalToDeviceUnits(2));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    }

    /// <summary>Text that wraps at its maximum width, also inside long paths, which a label would cut off.</summary>
    private sealed class WrappedText : Label
    {
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

        public WrappedText()
        {
            AutoSize = true;
            UseMnemonic = false;
        }

        /// <summary>A name in the text that is drawn in bold, where it first occurs.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string? Bold { get; init; }

        private bool HasBold => !string.IsNullOrEmpty(Bold) && Text.Contains(Bold, StringComparison.Ordinal);

        public override Size GetPreferredSize(Size proposedSize) => HasBold
            ? new Size(MaximumSize.Width, LayOut(null))
            : TextRenderer.MeasureText(Text, Font, new Size(MaximumSize.Width, int.MaxValue), Flags) with { Width = MaximumSize.Width };

        protected override void OnPaint(PaintEventArgs e)
        {
            if (HasBold) LayOut(e.Graphics);
            else TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags);
        }

        /// <summary>Places the text word by word, as two fonts can't be drawn in one go; draws it if there is something to draw on. Returns its height.</summary>
        private int LayOut(Graphics? g)
        {
            const TextFormatFlags plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            using var bold = new Font(Font, FontStyle.Bold);
            // As a word of its own if it is one, so that a short name isn't found inside another word first.
            var from = Text.IndexOf(" " + Bold + " ", StringComparison.Ordinal) is >= 0 and var spaced ? spaced + 1 : Text.IndexOf(Bold!, StringComparison.Ordinal);
            // It starts where the other texts do: those are drawn with a little room on the left.
            var (left, width, line) = (LogicalToDeviceUnits(3), MaximumSize.Width, Font.Height + LogicalToDeviceUnits(2));
            var (x, y) = (left, 0);
            foreach (System.Text.RegularExpressions.Match token in System.Text.RegularExpressions.Regex.Matches(Text, @"\n|[ \t]+|[^\s]+"))
            {
                if (token.Value == "\n")
                {
                    (x, y) = (left, y + line);
                    continue;
                }
                // A word that is partly in the name is cut there, so that a full stop after the name stays plain.
                var cuts = new[] { token.Index, Math.Clamp(from, token.Index, token.Index + token.Length), Math.Clamp(from + Bold!.Length, token.Index, token.Index + token.Length), token.Index + token.Length };
                var pieces = Enumerable.Range(0, 3).Where(i => cuts[i + 1] > cuts[i])
                    .Select(i => (Text: Text[cuts[i]..cuts[i + 1]], Font: cuts[i] >= from && cuts[i + 1] <= from + Bold!.Length ? bold : Font)).ToList();
                var sizes = pieces.Select(p => TextRenderer.MeasureText(p.Text, p.Font, new Size(int.MaxValue, int.MaxValue), plain).Width).ToList();
                var space = string.IsNullOrWhiteSpace(token.Value);
                if (space && x == left) continue; // no space at the start of a line
                if (!space && x > left && x + sizes.Sum() > width) (x, y) = (left, y + line);
                for (var i = 0; i < pieces.Count; i++)
                {
                    if (g != null && !space) TextRenderer.DrawText(g, pieces[i].Text, pieces[i].Font, new Point(x, y), ForeColor, plain);
                    x += sizes[i];
                }
            }
            return y + line;
        }
    }
}
