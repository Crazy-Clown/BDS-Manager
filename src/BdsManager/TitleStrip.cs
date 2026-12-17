namespace BdsManager;

/// <summary>
/// The strip on top of windows that aren't about one instance: a picture and the window's title, under a line in the colours of
/// the instances, which also fade in at the right. It can name the instances the window is about. See InstanceMark for the others.
/// </summary>
internal sealed class TitleStrip : Control
{
    public const int StripHeight = 46;
    private static readonly int[,] Dither = { { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 } };

    private readonly string[] _picture;
    private IReadOnlyList<Color> _colours;
    private IReadOnlyList<(string Name, Color Colour)> _about = [];

    /// <summary>The colours of all instances, in the order of the list. MainForm sets it.</summary>
    public static Func<IReadOnlyList<Color>>? AllColours { get; set; }

    /// <param name="colours">Null for those of all instances.</param>
    public TitleStrip(string[] picture, IReadOnlyList<Color>? colours = null)
    {
        _picture = picture;
        _colours = OrAll(colours);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Graphic;
        Height = StripHeight;
        Margin = Padding.Empty;
    }

    private static IReadOnlyList<Color> OrAll(IReadOnlyList<Color>? colours) =>
        colours is { Count: > 0 } ? colours : AllColours?.Invoke() is { Count: > 0 } all ? all : [Ore.Green];

    /// <summary>Names the instances the window is about, next to the title; the strip is in their colours.</summary>
    public void ShowInstances(IReadOnlyList<(string Name, Color Colour)> about)
    {
        _about = about;
        _colours = OrAll([.. about.Select(a => a.Colour)]);
        AccessibleDescription = string.Join(", ", about.Select(a => a.Name));
        Invalidate();
    }

    /// <summary>A line made of one piece for each colour.</summary>
    public static void PaintLine(Graphics g, IReadOnlyList<Color> colours, int y, int width, int height)
    {
        for (var i = 0; i < colours.Count; i++)
        {
            var from = width * i / colours.Count;
            Ore.Fill(g, colours[i], from, y, width * (i + 1) / colours.Count - from, height);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int U(int units) => LogicalToDeviceUnits(units);
        const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        static int WidthOf(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

        var g = e.Graphics;
        Ore.Fill(g, Ore.FieldShade, ClientRectangle);
        PaintLine(g, _colours, 0, Width, U(4));

        var title = FindForm()?.Text ?? "";
        if (title.StartsWith(Prompt.Caption + ": ", StringComparison.Ordinal)) title = title[(Prompt.Caption.Length + 2)..];
        Ore.Pixels(g, _picture, OreIcons.Colour, new Point(U(14), U(4) + (Height - U(4) - OreIcons.Size * U(2)) / 2), U(2));
        var x = U(56);
        var room = Math.Min(WidthOf(title, Ore.Title) + U(2), Math.Max(0, Width - x - U(12)));
        Ore.DrawText(g, title, Ore.Title, new Rectangle(x, U(4), room, Height - U(4)), Ore.Text, line);
        x += room + U(14);
        foreach (var (name, colour) in _about)
        {
            room = Math.Min(WidthOf(name, Ore.BodyBold) + U(2), Width - x - U(34));
            if (room < U(40)) break;
            InstanceColours.Paint(g, colour, new Rectangle(x, U(4) + (Height - U(4) - U(14)) / 2, U(14), U(14)), U(1));
            Ore.DrawText(g, name, Ore.BodyBold, new Rectangle(x + U(22), U(4), room, Height - U(4)), Ore.Text, line);
            x += room + U(36);
        }
        Fade(g, Math.Max(x, Width * 2 / 5), U(4), U(4));
    }

    /// <summary>Dots that get closer together towards the right, each in the colour of the line above it.</summary>
    private void Fade(Graphics g, int from, int top, int dot)
    {
        int columns = (Width - from + dot - 1) / dot, rows = (Height - top + dot - 1) / dot;
        if (columns < 6) return;
        for (var column = 0; column < columns; column++)
        {
            // Counted from the right, so the dots stay where they are while the window gets wider.
            var x = Width - (columns - column) * dot;
            var colour = _colours[Math.Clamp((x + dot / 2) * _colours.Count / Width, 0, _colours.Count - 1)];
            using var brush = new SolidBrush(Mix(colour, Ore.FieldShade, 0.45));
            for (var row = 0; row < rows; row++)
                if (Dither[row % 4, (columns - column) % 4] < 12 * (column + 1) / columns) g.FillRectangle(brush, x, top + row * dot, dot, dot);
        }
    }

    private static Color Mix(Color a, Color b, double share)
    {
        int Part(byte x, byte y) => (int)(x * share + y * (1 - share));
        return Color.FromArgb(Part(a.R, b.R), Part(a.G, b.G), Part(a.B, b.B));
    }

    /// <summary>Puts one on top of a window.</summary>
    /// <param name="colours">Null for those of all instances.</param>
    /// <param name="about">Instances to name next to the title.</param>
    public static T OnTopOf<T>(T window, string[] picture, IReadOnlyList<Color>? colours = null, IReadOnlyList<(string Name, Color Colour)>? about = null) where T : Form
    {
        var strip = new TitleStrip(picture, colours);
        if (about is { Count: > 0 }) strip.ShowInstances(about);
        return Place(window, strip);
    }

    /// <summary>Puts a strip on top of a window: what fills the window gets less room at the top, and what has a place of its own moves down.</summary>
    public static T Place<T>(T window, Control strip) where T : Form
    {
        strip.Dock = DockStyle.Top;
        strip.Height = (int)(strip.Height * Math.Max(1f, window.AutoScaleDimensions.Height / 96f));
        window.SuspendLayout();
        foreach (Control control in window.Controls)
            if (control.Dock == DockStyle.None) control.Top += strip.Height;
        window.Controls.Add(strip); // last, so it is docked first
        if (!window.MinimumSize.IsEmpty) window.MinimumSize += new Size(0, strip.Height);
        if (!window.AutoSize) window.ClientSize += new Size(0, strip.Height);
        window.ResumeLayout(performLayout: true);
        return window;
    }
}

/// <summary>The line across a message in the colour of what it says, or in those of all instances.</summary>
internal sealed class ColourLine(IReadOnlyList<Color> colours) : Control
{
    protected override void OnPaint(PaintEventArgs e) => TitleStrip.PaintLine(e.Graphics, colours, 0, Width, Height);
}

/// <summary>The small picture next to a message: what kind of message it is.</summary>
internal sealed class MessagePicture : Control
{
    private const int Dots = 10, Dot = 3;
    private readonly string[] _rows;

    public MessagePicture(string[] rows)
    {
        _rows = rows;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Graphic;
        Size = new Size(Dots * Dot, Dots * Dot);
    }

    protected override void OnPaint(PaintEventArgs e) => Ore.Pixels(e.Graphics, _rows, OreIcons.Colour, Point.Empty, Math.Max(1, Width / Dots));

    public static string[] For(TaskDialogIcon? icon, bool question) =>
        icon == TaskDialogIcon.Error ? Error :
        icon == TaskDialogIcon.Warning ? Warning :
        icon == TaskDialogIcon.ShieldSuccessGreenBar ? Success :
        icon == TaskDialogIcon.Shield || icon == TaskDialogIcon.ShieldWarningYellowBar ? Shield :
        question ? Question : Information;

    private static readonly string[] Warning =
    [
        "  kkkkkk  ",
        " kyykkyyk ",
        "kyyykkyyyk",
        "kyyykkyyyk",
        "kyyykkyyyk",
        "kyyykkyyyk",
        "kyyyyyyyyk",
        "kyyykkyyyk",
        " kooooook ",
        "  kkkkkk  ",
    ];

    private static readonly string[] Error =
    [
        "  kkkkkk  ",
        " krrrrrrk ",
        "krwrrrrwrk",
        "krrwrrwrrk",
        "krrrwwrrrk",
        "krrrwwrrrk",
        "krrwrrwrrk",
        "krwrrrrwrk",
        " krrrrrrk ",
        "  kkkkkk  ",
    ];

    private static readonly string[] Success =
    [
        "  kkkkkk  ",
        " kGGGGGGk ",
        "kGGGGGGwGk",
        "kGGGGGwwGk",
        "kGwGGwwGGk",
        "kGwwwwGGGk",
        "kGGwwGGGGk",
        "kGGGGGGGGk",
        " kHHHHHHk ",
        "  kkkkkk  ",
    ];

    private static readonly string[] Shield =
    [
        "kkkk  kkkk",
        "kuukkkkyyk",
        "kuuuuyyyyk",
        "kuuuuyyyyk",
        "kuuuuyyyyk",
        "kyyyyuuuuk",
        "kyyyyuuuuk",
        " kyyyuuuk ",
        "  kyyuuk  ",
        "   kkkk   ",
    ];

    private static readonly string[] Information =
    [
        "  kkkkkk  ",
        " kuuwwuuk ",
        "kuuuwwuuuk",
        "kuuuuuuuuk",
        "kuuwwwuuuk",
        "kuuuwwuuuk",
        "kuuuwwuuuk",
        "kuuwwwwuuk",
        " kUUUUUUk ",
        "  kkkkkk  ",
    ];

    private static readonly string[] Question =
    [
        "  kkkkkk  ",
        " kuwwwwuk ",
        "kuwwuuwwuk",
        "kuuuuuwwuk",
        "kuuuuwwuuk",
        "kuuuwwuuuk",
        "kuuuuuuuuk",
        "kuuuwwuuuk",
        " kUUUUUUk ",
        "  kkkkkk  ",
    ];
}
