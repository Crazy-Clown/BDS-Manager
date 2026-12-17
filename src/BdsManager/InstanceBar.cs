namespace BdsManager;

/// <summary>Says which instance something is about: its colour as a line and a square, and its name. For the top of a window.</summary>
internal sealed class InstanceMark : Control
{
    public const int MarkHeight = 34;
    private readonly Color _colour;

    public InstanceMark(string name, Color colour)
    {
        _colour = colour;
        Text = name;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = T($"Instance: {name}");
        Height = MarkHeight;
        Margin = Padding.Empty;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int U(int units) => LogicalToDeviceUnits(units);
        var g = e.Graphics;
        Ore.Fill(g, Ore.FieldShade, ClientRectangle);
        Ore.Fill(g, _colour, 0, 0, Width, U(4));
        InstanceColours.Paint(g, _colour, new Rectangle(U(20), U(12), U(14), U(14)), U(1));
        Ore.DrawText(g, Text, Ore.BodyBold, new Rectangle(U(44), U(4), Math.Max(0, Width - U(52)), Height - U(4)), Ore.Text,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>Puts one on top of a window: what fills the window gets less room at the top, and what has a place of its own moves down.</summary>
    public static T OnTopOf<T>(T window, (string Name, Color Colour)? instance) where T : Form
    {
        if (instance is not { } about) return window;
        var mark = new InstanceMark(about.Name, about.Colour) { Dock = DockStyle.Top };
        var scale = Math.Max(1f, window.AutoScaleDimensions.Height / 96f);
        mark.Height = (int)(MarkHeight * scale);
        window.SuspendLayout();
        foreach (Control control in window.Controls)
            if (control.Dock == DockStyle.None) control.Top += mark.Height;
        window.Controls.Add(mark); // last, so it is docked first
        if (!window.MinimumSize.IsEmpty) window.MinimumSize += new Size(0, mark.Height);
        if (!window.AutoSize) window.ClientSize += new Size(0, mark.Height);
        window.ResumeLayout(performLayout: true);
        return window;
    }
}

/// <summary>The list to choose an instance in: each with its colour, and whether it runs.</summary>
internal sealed class InstanceChoice : OreComboBox
{
    private List<InstanceInfo> _shown = [];
    private bool _showing;

    public event Action<Instance>? Chosen;

    /// <summary>Only the names, without "Running".</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool OnlyNames { get; init; }

    public InstanceChoice()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        AccessibleName = T("Instance shown on this page");
        ColourOf = i => i < _shown.Count ? _shown[i].Colour : null;
        SelectedIndexChanged += (_, _) =>
        {
            if (!_showing && SelectedIndex is >= 0 and var i && i < _shown.Count) Chosen?.Invoke(_shown[i].Instance);
        };
    }

    public InstanceInfo? Open => _shown.Find(i => i.IsOpen);

    /// <summary>False if the list is open just now: it is shown again in a moment.</summary>
    public bool Show(IEnumerable<InstanceInfo> all)
    {
        if (DroppedDown) return false;
        _showing = true;
        try
        {
            _shown = [.. all];
            var names = _shown.Select(Describe).ToList();
            if (!Items.Cast<string>().SequenceEqual(names))
            {
                Items.Clear();
                Items.AddRange([.. names]);
            }
            var open = _shown.FindIndex(i => i.IsOpen);
            if (SelectedIndex != open) SelectedIndex = open;
            Enabled = _shown.Count > 0;
        }
        finally { _showing = false; }
        Invalidate();
        return true;
    }

    private string Describe(InstanceInfo info)
    {
        var name = info.Name;
        if (OnlyNames) return name;
        return name + (info.Running ? "  ·  " + T("Running") : "");
    }
}

/// <summary>
/// The bar on top of the pages that are about one instance: says which one in its colour, and lets the user choose another.
/// </summary>
internal sealed class InstanceBar : Panel
{
    private readonly InstanceChoice _choice = new() { Width = 330, Location = new Point(14, 12) };

    public event Action<Instance>? Chosen;

    public InstanceBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ore.Panel;
        Dock = DockStyle.Top;
        Height = 56;
        _choice.Chosen += i => Chosen?.Invoke(i);
        Controls.Add(_choice);
    }

    private InstanceInfo? Open => _choice.Open;

    public void Show(IEnumerable<InstanceInfo> all)
    {
        if (!_choice.Show(all)) return;
        AccessibleDescription = Open is { } shown ? $"{shown.Name}. {shown.State}" : "";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int U(int units) => LogicalToDeviceUnits(units);
        var g = e.Graphics;
        Ore.Fill(g, BackColor, ClientRectangle);
        Ore.Fill(g, Ore.Outline, 0, Height - U(2), Width, U(2));
        if (Open is not { } info) return;
        Ore.Fill(g, info.Colour, 0, 0, Width, U(5));

        const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var x = _choice.Right + U(16);
        void Say(string text, Font font, Color colour)
        {
            var width = Math.Min(Width - x - U(8), TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + U(2));
            if (width <= U(20)) return;
            Ore.DrawText(g, text, font, new Rectangle(x, U(5), width, Height - U(7)), colour, line);
            x += width + U(10);
        }
        Say(info.State, Ore.BodyBold, info.StateColour);
        if (info.Players is { } players) Say(T($"Players: {players}"), Ore.Body, Ore.Text);
        Say(T("World:") + " " + info.World, Ore.Body, Ore.Muted);
        foreach (var tag in info.Instance.Tags) x = Chip.Paint(g, tag, Ore.PanelDark, Ore.Text, x, (Height - U(18)) / 2, Width - U(8), U) + U(6);
    }
}
