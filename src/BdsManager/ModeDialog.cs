using System.Drawing.Drawing2D;

namespace BdsManager;

/// <summary>How BDS Manager is used: for one Bedrock server, or for several.</summary>
public enum BdsMode { Single, Multi }

/// <summary>
/// The choice between Single-Instance Mode and Multi-Instance Mode: at the first start, and behind the BDS Mode button. Two
/// pictures to click, a box below that says what the one pointed at offers, and Confirm, which is grey until one is chosen.
/// </summary>
internal sealed class ModeDialog : OreForm
{
    private readonly ModeCard _single = new(BdsMode.Single), _multi = new(BdsMode.Multi);
    private readonly OreButton _confirm = new() { Text = T("Confirm"), AutoSize = true, Kind = ButtonKind.Secondary, Enabled = false, MinimumSize = new Size(180, 40) };
    private readonly OreSection _about = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
    private readonly Label _points = new() { AutoSize = true, UseMnemonic = false, MinimumSize = new Size(640, 0), MaximumSize = new Size(640, 0), Margin = new Padding(6, 4, 6, 4) };
    private BdsMode? _pointedAt;
    /// <summary>The mode in use, behind the BDS Mode button: Confirm is there only once the other one is clicked.</summary>
    private readonly BdsMode? _inUse;

    private readonly bool _askBeforeClosing;

    /// <summary>The window was closed without a choice, and the user confirmed that BDS Manager is to exit.</summary>
    public bool ExitWanted { get; private set; }

    /// <summary>The mode that is highlighted; null until one was clicked.</summary>
    public BdsMode? Chosen { get; private set; }

    /// <param name="chosen">The mode that is highlighted at first; null for none.</param>
    /// <param name="switching">True behind the BDS Mode button: there is a mode already, and Cancel keeps it.</param>
    /// <param name="askBeforeClosing">Closing the window without a choice is a wish to exit BDS Manager, which is asked first: at a start without any instance.</param>
    public ModeDialog(BdsMode? chosen, bool switching, Icon icon, bool askBeforeClosing = false)
    {
        _askBeforeClosing = askBeforeClosing;
        _inUse = switching ? chosen : null;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("BDS Mode");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var cards = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Anchor = AnchorStyles.None };
        var column = 0;
        foreach (var card in new[] { _single, _multi })
        {
            card.AccessibleName = TitleOf(card.Mode);
            card.AccessibleDescription = string.Join(". ", PointsOf(card.Mode));
            card.Click += (_, _) => Choose(card.Mode);
            card.MouseEnter += (_, _) => PointAt(card.Mode);
            // Only when this tile is still the one pointed at: moving straight onto the other tile, its "entered" can come before this "left".
            card.MouseLeave += (_, _) => { if (_pointedAt == card.Mode) PointAt(null); };
            // Not on keyboard focus: the window opens with the focus on the first tile, which would describe the wrong mode.
            cards.Controls.Add(card, column, 0);
            cards.Controls.Add(new Label { Text = TitleOf(card.Mode), AutoSize = true, Anchor = AnchorStyles.None, UseMnemonic = false, Font = Ore.Heading, Margin = new Padding(3, 4, 3, 0) }, column, 1);
            cards.Controls.Add(new Label
            {
                Text = card.Mode == BdsMode.Single ? T("One Bedrock Server") : T("Multiple Bedrock Servers"),
                AutoSize = true, Anchor = AnchorStyles.None, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(3, 2, 3, 8),
            }, column++, 2);
        }

        var inside = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        inside.Controls.Add(_points);
        _about.Controls.Add(inside);

        _confirm.Click += (_, _) => { if (Chosen != null) DialogResult = DialogResult.OK; };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Anchor = AnchorStyles.None, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.Add(_confirm);
        if (switching)
        {
            var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(110, 40) };
            buttons.Controls.Add(cancel);
            CancelButton = cancel;
        }

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        // The first thing a new user sees.
        if (!switching) stack.Controls.Add(new Label { Text = T("Welcome to BDS Manager"), AutoSize = true, UseMnemonic = false, Font = Ore.Heading, Margin = new Padding(6, 0, 3, 6) });
        stack.Controls.Add(new Label
        {
            Text = switching
                ? T("Choose the mode to use. Servers that are running keep running: on the way to Single-Instance Mode you choose which one to carry over.")
                : T("Choose how you want to use BDS Manager. You can change this at any time with the BDS Mode button."),
            AutoSize = true, MaximumSize = new Size(660, 0), ForeColor = Ore.Muted, Margin = new Padding(6, 0, 3, 10),
        });
        stack.Controls.Add(cards);
        stack.Controls.Add(_about);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = _confirm;
        if (chosen is { } first) Choose(first);
        else ShowAbout();
        ResumeLayout(performLayout: true);
        TitleStrip.OnTopOf(this, OreIcons.Instances);
    }

    private static string TitleOf(BdsMode mode) => mode == BdsMode.Single ? T("Single-Instance Mode") : T("Multi-Instance Mode");

    private static string[] PointsOf(BdsMode mode) => mode == BdsMode.Single
        ?
        [
            T("Run and manage a single Bedrock server"), T("Manage multiple worlds"), T("Add-on support"),
        ]
        :
        [
            T("Run and manage multiple Bedrock Servers"), T("Manage multiple worlds per instance"), T("Add-on support"),
        ];

    private void Choose(BdsMode mode)
    {
        Chosen = mode;
        _pointedAt = mode; // the box shows what was just chosen, whatever was pointed at before
        _single.Chosen = mode == BdsMode.Single;
        _multi.Chosen = mode == BdsMode.Multi;
        _confirm.Enabled = true;
        _confirm.Visible = mode != _inUse; // nothing to confirm while the mode in use is the one selected
        _confirm.Kind = ButtonKind.Primary; // green once there is something to confirm
        ShowAbout();
    }

    private void PointAt(BdsMode? mode)
    {
        _pointedAt = mode;
        ShowAbout();
    }

    /// <summary>The box below is shared: it is about the mode pointed at, otherwise about the one that is chosen.</summary>
    private void ShowAbout()
    {
        if ((_pointedAt ?? Chosen) is not { } mode)
        {
            _about.Text = T("What each mode offers");
            _points.Text = T("Point at a picture to see what that mode offers, and click it to choose it.");
            _points.ForeColor = Ore.Muted;
            return;
        }
        _about.Text = TitleOf(mode);
        _points.ForeColor = Ore.Text;
        _points.Text = string.Join("\n", PointsOf(mode).Select(p => "•  " + p));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // The X, Alt+F4 or any other way out without Confirm: exit BDS Manager, or back to the choice.
        if (_askBeforeClosing && DialogResult != DialogResult.OK && e.CloseReason is CloseReason.UserClosing or CloseReason.None) // not when Windows shuts down
        {
            var confirm = new TaskDialogButton(T("Confirm"));
            ExitWanted = Prompt.Show(this, new TaskDialogPage
            {
                Heading = T("Exit BDS Manager?"),
                Text = T("No mode is chosen and there is no instance yet. Confirm closes BDS Manager; Cancel takes you back to choose a mode."),
                Icon = TaskDialogIcon.Warning,
                Buttons = { confirm, TaskDialogButton.Cancel },
                DefaultButton = confirm, // green; Cancel is grey
                AllowCancel = true,
            }, general: true) == confirm;
            e.Cancel = !ExitWanted;
        }
        base.OnFormClosing(e);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (Chosen is { } chosen) ActiveControl = chosen == BdsMode.Single ? _single : _multi; // the keyboard starts on the mode in use
        WindowPlacement.Center(this);
    }

    /// <summary>One of the two pictures: a player for one server, two players for several. A yellow glow says it is chosen.</summary>
    private sealed class ModeCard : Control
    {
        private const int Edge = 12; // room for the glow
        private static readonly Color Glow = Color.FromArgb(0xFF, 0xDD, 0x55);
        private bool _chosen, _hover;

        private sealed record Look(int Hair, int Skin, int Shirt, int Trousers, int Shoes, bool LongHair, bool Sword);

        // Players of BDS Manager's own, not those of the game.
        private static readonly Look First = new(0x2B2B2B, 0xC68E5E, 0xD9532B, 0x3A3F4B, 0x1E1E1F, false, true);
        private static readonly Look Second = new(0xE8D27A, 0xF0C8A0, 0x7A4FC2, 0x2E6E8E, 0x4A3526, true, false);

        public BdsMode Mode { get; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Chosen
        {
            get => _chosen;
            set { _chosen = value; Invalidate(); }
        }

        public ModeCard(BdsMode mode)
        {
            Mode = mode;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(330, 256);
            Margin = new Padding(4, 0, 4, 0);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.RadioButton;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }

        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Ore.Page);
            var edge = Edge * DeviceDpi / 96;
            var frame = Rectangle.Inflate(ClientRectangle, -edge, -edge);
            if (_chosen)
            {
                // The glow: rings that fade outwards.
                for (var i = edge; i >= 1; i--)
                {
                    using var ring = new Pen(Color.FromArgb(Math.Max(8, 150 - 150 * i / edge), Glow), 2);
                    g.DrawRectangle(ring, Rectangle.Inflate(frame, i, i));
                }
            }
            var line = Math.Max(3, 3 * DeviceDpi / 96);
            using (var border = new SolidBrush(_chosen ? Glow : _hover || Focused ? Ore.Muted : Ore.Outline)) g.FillRectangle(border, frame);
            var picture = Rectangle.Inflate(frame, -line, -line);
            g.SetClip(picture);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            PaintScene(g, picture);
            g.ResetClip();
        }

        private void PaintScene(Graphics g, Rectangle r)
        {
            var unit = Math.Max(2, r.Height / 44); // a player is 32 units tall
            var ground = r.Bottom - 6 * unit;
            // Sky in bands, a sun, and blocks of grass and dirt.
            int[] sky = [0x6FB7F2, 0x7FC2F5, 0x92CDF7, 0xA8D8F9];
            var band = (ground - r.Top + sky.Length - 1) / sky.Length;
            for (var i = 0; i < sky.Length; i++) Fill(g, sky[i], r.Left, r.Top + i * band, r.Width, band);
            Fill(g, 0xFFE27A, r.Right - 11 * unit, r.Top + 4 * unit, 6 * unit, 6 * unit);
            Fill(g, 0xFFF3B8, r.Right - 10 * unit, r.Top + 5 * unit, 4 * unit, 4 * unit);
            foreach (var (x, y, w) in new[] { (4, 6, 9), (6, 4, 5) })
                Fill(g, 0xFFFFFF, r.Left + x * unit, r.Top + y * unit, w * unit, 2 * unit);
            var block = 4 * unit;
            for (var (x, n) = (r.Left, 0); x < r.Right; x += block, n++)
            {
                Fill(g, n % 2 == 0 ? 0x7CC354 : 0x71B84B, x, ground, block, 2 * unit);
                Fill(g, n % 2 == 0 ? 0x866043 : 0x7A573C, x, ground + 2 * unit, block, r.Bottom - ground);
                Fill(g, 0x5C4230, x + unit, ground + 3 * unit + n % 2 * unit, unit, unit);
            }

            var top = ground - 32 * unit;
            var middle = r.Left + r.Width / 2;
            if (Mode == BdsMode.Single) PaintPlayer(g, First, middle - 8 * unit, top, unit);
            else
            {
                PaintPlayer(g, First, middle - 22 * unit, top, unit);
                PaintPlayer(g, Second, middle + 3 * unit, top, unit);
            }
        }

        private static void Fill(Graphics g, int rgb, int x, int y, int width, int height)
        {
            using var brush = new SolidBrush(Color.FromArgb(unchecked((int)0xFF000000) | rgb));
            g.FillRectangle(brush, x, y, width, height);
        }

        private static int Darker(int rgb, int by = 28) =>
            Math.Max(0, (rgb >> 16 & 0xFF) - by) << 16 | Math.Max(0, (rgb >> 8 & 0xFF) - by) << 8 | Math.Max(0, (rgb & 0xFF) - by);

        /// <summary>A blocky player seen from the front, 16 units wide and 32 tall, with something in the hand.</summary>
        private static void PaintPlayer(Graphics g, Look look, int left, int top, int unit)
        {
            void Box(int rgb, int x, int y, int w, int h) => Fill(g, rgb, left + x * unit, top + y * unit, w * unit, h * unit);
            // A block with its right side in shadow.
            void Part(int rgb, int x, int y, int w, int h)
            {
                Box(rgb, x, y, w, h);
                Box(Darker(rgb), x + w - 1, y, 1, h);
            }

            // Shadow on the ground
            Fill(g, 0x4C8F2F, left + unit, top + 32 * unit, 14 * unit, unit);
            // Legs and shoes
            Part(look.Trousers, 4, 20, 4, 10);
            Part(Darker(look.Trousers, 14), 8, 20, 4, 10);
            Part(look.Shoes, 4, 30, 4, 2);
            Part(look.Shoes, 8, 30, 4, 2);
            // Arms: a sleeve, then the hand
            foreach (var x in new[] { 0, 12 })
            {
                Part(look.Skin, x, 8, 4, 12);
                Part(Darker(look.Shirt, 14), x, 8, 4, 5);
            }
            // Body
            Part(look.Shirt, 4, 8, 8, 12);
            Box(Darker(look.Shirt, 40), 4, 18, 8, 1);
            // Head
            Part(look.Skin, 4, 0, 8, 8);
            Box(look.Hair, 4, 0, 8, 2);
            Box(look.Hair, 4, 2, 1, look.LongHair ? 9 : 2);
            Box(look.Hair, 11, 2, 1, look.LongHair ? 9 : 2);
            if (look.LongHair) Box(look.Hair, 5, 2, 1, 1);
            Box(0xFFFFFF, 5, 4, 2, 1);
            Box(0xFFFFFF, 9, 4, 2, 1);
            Box(0x2B2B2B, 6, 4, 1, 1);
            Box(0x2B2B2B, 9, 4, 1, 1);
            Box(Darker(look.Skin, 50), 7, 6, 2, 1);

            // In the right hand: a sword or a pickaxe, held up
            for (var i = 0; i < 3; i++) Box(0x866043, 13 + i, 19 - i, 1, 1);
            if (look.Sword)
            {
                Box(0x565656, 15, 15, 1, 1);
                Box(0x565656, 17, 17, 1, 1);
                Box(0x565656, 16, 16, 1, 1);
                for (var i = 0; i < 8; i++)
                {
                    Box(0x6FE0EE, 17 + i, 15 - i, 1, 1);
                    Box(0x2FA3B8, 17 + i, 16 - i, 1, 1);
                }
            }
            else
            {
                for (var i = 3; i < 10; i++) Box(0x866043, 13 + i, 19 - i, 1, 1);
                // The head of the pickaxe, across the handle
                foreach (var (x, y) in new[] { (17, 8), (18, 8), (19, 8), (20, 9), (21, 9), (22, 10), (23, 11), (23, 12), (24, 13), (24, 14), (24, 15) }) Box(0xC6C6C6, x, y, 1, 1);
                foreach (var (x, y) in new[] { (18, 9), (19, 9), (20, 10), (21, 10), (22, 11), (22, 12), (23, 13), (23, 14) }) Box(0x8B8B8B, x, y, 1, 1);
            }
        }
    }
}
