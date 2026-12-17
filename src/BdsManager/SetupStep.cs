namespace BdsManager;

internal enum SetupState
{
    /// <summary>A step with choices, filled in and fine.</summary>
    Ready,
    /// <summary>Something has to be changed before the instance can be created.</summary>
    Problem,
    Waiting, Working, Done, Skipped, Warning, Failed,
}

/// <summary>
/// A step of <see cref="NewInstanceWindow"/>: a mark (tick, exclamation mark or cross), a picture, its name and a line about it.
/// With choices it has an Edit button, which unfolds them below.
/// </summary>
internal sealed class SetupStep : TableLayoutPanel
{
    private readonly StepHeader _header;

    /// <summary>The choices; shown below the header while the step is open.</summary>
    public TableLayoutPanel Body { get; } = new()
    {
        ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Visible = false, BackColor = Ore.PanelDark,
        Margin = new Padding(2, 0, 2, 2), Padding = new Padding(16, 8, 16, 14),
    };

    /// <summary>Edit, or Done while the step is open.</summary>
    public OreButton Edit { get; } = new() { Text = T("Edit"), AutoSize = true };

    /// <summary>Edit or Done was clicked.</summary>
    public event Action<SetupStep>? Toggled;

    public SetupStep(string title, string[] picture, bool choices)
    {
        ColumnCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        BackColor = Ore.Panel;
        Margin = new Padding(0, 0, 0, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _header = new StepHeader(title, picture, choices ? Edit : null) { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = 62 };
        Controls.Add(_header);
        if (!choices) return;
        Controls.Add(Body);
        Edit.AccessibleName = $"{T("Edit")}: {title}";
        Edit.Click += (_, _) => Toggled?.Invoke(this);
        _header.Click += (_, _) => Toggled?.Invoke(this);
        _header.Cursor = Cursors.Hand;
    }

    public string Title => _header.Title;
    public string Summary => _header.Summary;
    public SetupState State => _header.State;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Open
    {
        get;
        set
        {
            field = value;
            Body.Visible = value;
            Edit.Text = value ? T("Done") : T("Edit");
            Edit.AccessibleName = $"{Edit.Text}: {Title}";
            _header.PerformLayout();
        }
    }

    /// <summary>Its choices can't be changed any more: it is folded, without its button.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Locked
    {
        get => _header.Locked;
        set
        {
            if (value && Open) Open = false;
            _header.Locked = value;
            _header.Cursor = value || !Controls.Contains(Body) ? Cursors.Default : Cursors.Hand;
        }
    }

    public void Show(SetupState state, string summary) => _header.Set(state, summary);

    private sealed class StepHeader : Control
    {
        private readonly string[] _picture;
        private readonly OreButton? _edit;

        public string Title { get; }
        public string Summary { get; private set; } = "";
        public SetupState State { get; private set; } = SetupState.Waiting;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Locked
        {
            get;
            set
            {
                field = value;
                if (_edit != null) _edit.Visible = !value;
                Invalidate();
            }
        }

        public StepHeader(string title, string[] picture, OreButton? edit)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            (Title, _picture, _edit) = (title, picture, edit);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = title;
            if (edit != null) Controls.Add(edit);
        }

        public void Set(SetupState state, string summary)
        {
            if ((state, summary) == (State, Summary)) return;
            (State, Summary) = (state, summary);
            AccessibleDescription = summary;
            Invalidate();
        }

        private int U(int units) => LogicalToDeviceUnits(units);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_edit == null) return;
            var size = _edit.PreferredSize;
            _edit.SetBounds(Width - U(14) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        }

        private Color Colour => State switch
        {
            SetupState.Ready or SetupState.Done => Ore.Green,
            SetupState.Problem or SetupState.Failed => Ore.Red,
            SetupState.Warning => Ore.Orange,
            SetupState.Working => Ore.Text,
            _ => Ore.Faint,
        };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ore.Fill(g, BackColor, ClientRectangle);
            Ore.Frame(g, Ore.Outline, ClientRectangle, U(2));
            if (State == SetupState.Working) Ore.Fill(g, Ore.Green, U(2), U(2), U(4), Height - U(4));

            var mark = new Rectangle(U(16), (Height - U(26)) / 2, U(26), U(26));
            Ore.Fill(g, Ore.Page, mark);
            Ore.Frame(g, State is SetupState.Waiting or SetupState.Skipped ? Ore.Faint : Colour, mark, U(2));
            switch (State)
            {
                case SetupState.Ready or SetupState.Done: Ore.Glyph(g, Ore.Tick, Colour, mark, U(2)); break;
                case SetupState.Failed: Ore.Glyph(g, Ore.Cross, Colour, mark, U(2)); break;
                case SetupState.Working: Ore.Fill(g, Ore.Green, mark.X + U(9), mark.Y + U(9), U(8), U(8)); break;
                case SetupState.Skipped: Ore.Fill(g, Ore.Faint, mark.X + U(7), mark.Y + U(12), U(12), U(2)); break;
                case SetupState.Problem or SetupState.Warning:
                    Ore.Fill(g, Colour, mark.X + U(12), mark.Y + U(6), U(3), U(9));
                    Ore.Fill(g, Colour, mark.X + U(12), mark.Y + U(17), U(3), U(3));
                    break;
            }

            var size = Math.Max(1, U(2));
            Ore.Pixels(g, _picture, OreIcons.Colour, new Point(U(56), (Height - OreIcons.Size * size) / 2), size);
            var left = U(102);
            var width = (_edit == null || Locked ? Width : _edit.Left) - U(12) - left;
            var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var wraps = TextRenderer.MeasureText(g, Summary, Ore.Body, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > width; // two lines then
            Ore.DrawText(g, Title, Ore.Label, new Rectangle(left, U(wraps ? 2 : 8), width, U(24)), State == SetupState.Waiting ? Ore.Muted : Ore.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Ore.DrawText(g, Summary, Ore.Body, wraps ? new Rectangle(left, U(24), width, U(36)) : new Rectangle(left, U(31), width, U(22)), State switch
                {
                    SetupState.Problem or SetupState.Failed => Ore.Red,
                    SetupState.Warning => Ore.Orange,
                    _ => Ore.Muted,
                },
                flags | (wraps ? TextFormatFlags.WordBreak : TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine));
        }
    }
}
