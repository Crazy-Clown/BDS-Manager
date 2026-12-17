using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// The look of BDS Manager, after Minecraft's Ore UI: its colours, pixel fonts and bevelled boxes. Everything is drawn
/// in code, so no pictures from the game are used. The fonts are Pixelify Sans and Jersey 10 (SIL Open Font License,
/// see the Fonts folder).
/// </summary>
internal static class Ore
{
    // ───────────────────────────── Colours ─────────────────────────────

    public static readonly Color Outline = Hex(0x1E1E1F);
    public static readonly Color Page = Hex(0x313233);        // behind the sections, the sidebar, inside text boxes
    public static readonly Color PageLight = Hex(0x454647);
    public static readonly Color Panel = Hex(0x48494A);       // sections
    public static readonly Color PanelHover = Hex(0x535456);  // the title bar of a section that folds, under the mouse
    public static readonly Color PanelLight = Hex(0x5A5B5C);
    public static readonly Color PanelDark = Hex(0x333334);
    public static readonly Color FieldShade = Hex(0x242425);  // the dark strip at the top of a text box
    public static readonly Color Header = Hex(0xE6E8EB);
    public static readonly Color HeaderLip = Hex(0x8C8D90);
    public static readonly Color ListItem = Hex(0x58585A);
    public static readonly Color Row = Hex(0x3A3B3C);         // every other row of a list

    public static readonly Color Text = Color.White;
    public static readonly Color Muted = Hex(0xC6C7CA);       // descriptions
    public static readonly Color Faint = Hex(0x9A9B9E);       // switched-off controls

    // Status colours, readable on the sections.
    public static readonly Color Green = Hex(0x86D562);
    public static readonly Color Orange = Hex(0xFFBB4D);
    public static readonly Color Red = Hex(0xFF9C9C);
    public static readonly Color Blue = Hex(0x8FB8FF);
    public static readonly Color Notice = Hex(0x2E6BE5);
    public static readonly Color NoticeLight = Hex(0x5C8DF0);

    /// <summary>The colours of a raised box: its face, the bevel around it, and the lip underneath.</summary>
    public sealed record Skin(Color Face, Color Light, Color Bevel, Color Lip, Color Ink);

    public static readonly Skin GreenSkin = new(Hex(0x3C8527), Hex(0x639D52), Hex(0x4F913C), Hex(0x1D4D13), Color.White);
    public static readonly Skin GreenHover = new(Hex(0x2A641C), Hex(0x558449), Hex(0x3F7432), Hex(0x153A0E), Color.White);
    public static readonly Skin GreySkin = new(Hex(0xD0D1D4), Hex(0xECEDEE), Hex(0xE3E3E5), Hex(0x58585A), Hex(0x1E1E1F));
    public static readonly Skin GreyHover = new(Hex(0xB1B2B5), Hex(0xD8D9DB), Hex(0xC8C9CB), Hex(0x48494A), Hex(0x1E1E1F));
    public static readonly Skin RedSkin = new(Hex(0xCA3636), Hex(0xD55E5E), Hex(0xCF4A4A), Hex(0xAD1D1D), Color.White);
    public static readonly Skin RedHover = new(Hex(0xA62B2B), Hex(0xBC5555), Hex(0xB14141), Hex(0x7E1515), Color.White);
    public static readonly Skin OrangeSkin = new(Orange, Hex(0xFFD794), Hex(0xFFC86E), Hex(0xB0741A), Hex(0x1E1E1F));
    public static readonly Skin OrangeHover = new(Hex(0xF0A52E), Hex(0xF7C474), Hex(0xF3B450), Hex(0x935E10), Hex(0x1E1E1F));
    public static readonly Skin BlueSkin = new(Notice, NoticeLight, Hex(0x4279E8), Hex(0x1B469B), Color.White);
    public static readonly Skin BlueHover = new(Hex(0x2257C4), Hex(0x4E7FDD), Hex(0x3668D0), Hex(0x153A82), Color.White);
    public static readonly Skin OffSkin = new(Hex(0x5E5F61), Hex(0x6C6D6F), Hex(0x666769), Hex(0x3C3D3E), Hex(0xA9AAAD));
    public static readonly Skin TrackSkin = new(Hex(0x8C8D90), Hex(0xA3A4A6), Hex(0x97989B), Hex(0x58585A), Hex(0x1E1E1F));

    private static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

    // ───────────────────────────── Fonts ─────────────────────────────

    private static readonly PrivateFontCollection Fonts = new();
    private static readonly FontFamily PixelFamily = LoadFont("BdsManager.PixelifySans.ttf", "Pixelify Sans");
    private static readonly FontFamily HeroFamily = LoadFont("BdsManager.Jersey10-Regular.ttf", "Jersey 10");

    /// <summary>Descriptions, paths, lists and values: a plain font, easy to read in small sizes.</summary>
    public static readonly Font Body = new(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, 9.75f);
    public static readonly Font BodyBold = new(Body, FontStyle.Bold);
    /// <summary>Headings and buttons that may hold a number: 2 and 8 look alike in the pixel font.</summary>
    public static readonly Font Number = new(Body.FontFamily, 11f, FontStyle.Bold);
    public static readonly Font Heading = new(Body.FontFamily, 13f, FontStyle.Bold);
    /// <summary>Labels, buttons and check boxes.</summary>
    public static readonly Font Label = Pixel(PixelFamily, 12f);
    /// <summary>Section titles.</summary>
    public static readonly Font Title = Pixel(PixelFamily, 15f);
    /// <summary>The big green button.</summary>
    public static readonly Font Hero = Pixel(HeroFamily, 24f);
    /// <summary>For a longer text on the big button.</summary>
    public static readonly Font HeroLong = Pixel(HeroFamily, 18f);
    /// <summary>The page name at the top of the window.</summary>
    public static readonly Font PageTitle = Pixel(HeroFamily, 27f);

    private static Font Pixel(FontFamily family, float points) =>
        new(family, points, family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold);

    private static FontFamily LoadFont(string resource, string name)
    {
        using var stream = typeof(Ore).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The font {resource} is missing.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        // Joined letters ("fi" drawn as one shape) are hard to read in a pixel font: the font's table of them is hidden.
        for (int i = 12, tables = data[4] << 8 | data[5]; tables > 0; i += 16, tables--)
            if (data.AsSpan(i, 4).SequenceEqual("GSUB"u8)) data[i] = (byte)'x';
        var memory = Marshal.AllocCoTaskMem(data.Length); // kept as long as the app runs: the fonts are read from it
        Marshal.Copy(data, 0, memory, data.Length);
        Fonts.AddMemoryFont(memory, data.Length);
        uint count = 0;
        _ = AddFontMemResourceEx(memory, (uint)data.Length, 0, ref count); // for GDI, which draws most of the text
        return Fonts.Families.FirstOrDefault(f => f.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) ?? FontFamily.GenericSansSerif;
    }

    // ───────────────────────────── Start-up ─────────────────────────────

    /// <summary>Called once before the first window: Windows' own parts (scroll bars, file dialogs) go dark, and menus get the Ore UI look.</summary>
    public static void Start()
    {
        KeyboardFocus.Watch();
        Application.SetColorMode(SystemColorMode.Dark);
        ToolStripManager.Renderer = new OreMenuRenderer();
    }

    /// <summary>Colours the window's title bar to match (Windows 11; older versions show it dark).</summary>
    public static void ColourTitleBar(Form form)
    {
        static int Bgr(Color c) => c.R | c.G << 8 | c.B << 16;
        int dark = 1, caption = Bgr(Outline), text = Bgr(Text), border = Bgr(Outline);
        _ = DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int));
        _ = DwmSetWindowAttribute(form.Handle, 36, ref text, sizeof(int));
        _ = DwmSetWindowAttribute(form.Handle, 34, ref border, sizeof(int));
    }

    // ───────────────────────────── Drawing ─────────────────────────────

    public static void Fill(Graphics g, Color colour, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        using var brush = new SolidBrush(colour);
        g.FillRectangle(brush, x, y, width, height);
    }

    public static void Fill(Graphics g, Color colour, Rectangle r) => Fill(g, colour, r.X, r.Y, r.Width, r.Height);

    /// <summary>A frame of <paramref name="t"/> pixels just inside the rectangle.</summary>
    public static void Frame(Graphics g, Color colour, Rectangle r, int t)
    {
        Fill(g, colour, r.X, r.Y, r.Width, t);
        Fill(g, colour, r.X, r.Bottom - t, r.Width, t);
        Fill(g, colour, r.X, r.Y + t, t, r.Height - 2 * t);
        Fill(g, colour, r.Right - t, r.Y + t, t, r.Height - 2 * t);
    }

    /// <summary>A bevelled box: dark outline, lighter edges and (when <paramref name="lip"/> isn't 0) a lip underneath.</summary>
    /// <returns>The face, where text goes.</returns>
    public static Rectangle Box(Graphics g, Rectangle r, Skin skin, int t, int lip)
    {
        Fill(g, Outline, r);
        var inner = Rectangle.Inflate(r, -t, -t);
        if (lip > 0)
        {
            Fill(g, skin.Lip, inner.X, inner.Bottom - lip, inner.Width, lip);
            inner.Height -= lip;
        }
        Fill(g, skin.Bevel, inner);
        Fill(g, skin.Light, inner.X, inner.Y, inner.Width, t);
        Fill(g, skin.Light, inner.X, inner.Y, t, inner.Height);
        var face = Rectangle.Inflate(inner, -t, -t);
        Fill(g, skin.Face, face);
        return face;
    }

    /// <summary>A sunken box for text: dark, with a darker strip at the top; a white outline while it has the focus.</summary>
    public static void Field(Graphics g, Rectangle r, int t, bool focused, bool enabled = true)
    {
        Fill(g, enabled ? Page : Hex(0x3D3E3F), r);
        Fill(g, FieldShade, r.X, r.Y, r.Width, 2 * t);
        Frame(g, focused ? Color.White : Outline, r, t);
    }

    /// <summary>Draws a little picture given as rows of characters, each a colour from the palette (a space is see-through).</summary>
    public static void Pixels(Graphics g, string[] rows, Func<char, Color> palette, Point at, int size)
    {
        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < rows[y].Length;)
            {
                var c = rows[y][x];
                var run = 1;
                while (x + run < rows[y].Length && rows[y][x + run] == c) run++;
                if (c != ' ') Fill(g, palette(c), at.X + x * size, at.Y + y * size, run * size, size);
                x += run;
            }
        }
    }

    public static readonly string[] Tick = ["       #", "      ##", "#    ## ", "##  ##  ", " ####   ", "  ##    "];
    public static readonly string[] Chevron = ["#     #", "##   ##", " ## ## ", "  ###  ", "   #   "];
    public static readonly string[] Cross = ["##   ##", " ## ## ", "  ###  ", "  ###  ", " ## ## ", "##   ##"];

    /// <summary>The pixel tick, chevron or cross in one colour, in the middle of a rectangle.</summary>
    public static void Glyph(Graphics g, string[] glyph, Color colour, Rectangle r, int size) =>
        Pixels(g, glyph, _ => colour,
            new Point(r.X + (r.Width - glyph[0].Length * size) / 2, r.Y + (r.Height - glyph.Length * size) / 2), size);

    public static void DrawText(Graphics g, string text, Font font, Rectangle r, Color colour, TextFormatFlags flags) =>
        TextRenderer.DrawText(g, text, font, r, colour, flags);

    /// <summary>The blue tip shown while the mouse rests on a control.</summary>
    /// <summary>The tooltips in use, for switching the language.</summary>
    public static List<ToolTip> ToolTips { get; } = [];

    public static ToolTip NewToolTip()
    {
        var tip = new ToolTip { OwnerDraw = true, AutoPopDelay = 20_000 };
        tip.Popup += (_, e) =>
        {
            if (e.AssociatedControl is not { } control || tip.GetToolTip(control) is not { } text) return;
            var size = TextRenderer.MeasureText(text, Body, new Size(control.LogicalToDeviceUnits(420), 0), TextFormatFlags.WordBreak);
            e.ToolTipSize = size + new Size(control.LogicalToDeviceUnits(20), control.LogicalToDeviceUnits(14));
        };
        tip.Draw += (_, e) =>
        {
            Fill(e.Graphics, Notice, e.Bounds);
            Frame(e.Graphics, NoticeLight, e.Bounds, 2);
            DrawText(e.Graphics, e.ToolTipText ?? "", Body, Rectangle.Inflate(e.Bounds, -8, -6), Color.White,
                TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        return tip;
    }

    [DllImport("gdi32.dll")]
    private static extern nint AddFontMemResourceEx(nint font, uint size, nint reserved, ref uint count);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

/// <summary>A window in the Ore UI look: dark, with the plain font, and a title bar to match.</summary>
public class OreForm : Form
{
    public OreForm()
    {
        BackColor = Ore.Page;
        ForeColor = Ore.Text;
        Font = Ore.Body;
        DoubleBuffered = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ore.ColourTitleBar(this);
    }
}

/// <summary>Right-click and tray menus: grey rows with light lines between groups.</summary>
internal sealed class OreMenuRenderer : ToolStripProfessionalRenderer
{
    public OreMenuRenderer() : base(new Colours()) => RoundedEdges = false;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Ore.Text : Ore.Faint;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(Point.Empty, e.Item.Size);
        Ore.Fill(e.Graphics, e.Item is { Selected: true, Enabled: true } ? Ore.GreenSkin.Face : Ore.Panel, r);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Ore.Text;
        base.OnRenderArrow(e);
    }

    private sealed class Colours : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Ore.Panel;
        public override Color MenuBorder => Ore.Outline;
        public override Color ImageMarginGradientBegin => Ore.Panel;
        public override Color ImageMarginGradientMiddle => Ore.Panel;
        public override Color ImageMarginGradientEnd => Ore.Panel;
        public override Color SeparatorDark => Ore.HeaderLip;
        public override Color SeparatorLight => Ore.Panel;
        public override Color CheckBackground => Ore.GreenSkin.Face;
        public override Color CheckSelectedBackground => Ore.GreenSkin.Lip;
        public override Color ButtonSelectedBorder => Ore.Outline;
    }
}
