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

    /// <summary>The theme in use. Its colours are read whenever something is drawn, so a change shows at once.</summary>
    public static OreTheme Theme { get; private set; } = OreThemes.Bedrock;

    /// <summary>Changes the theme for everything drawn from now on. Windows that are open are recoloured with <see cref="Recolour"/>.</summary>
    public static void Use(OreTheme theme)
    {
        Theme = theme;
        PixelFontsNow = FontsOf(theme);
        // Windows' own parts, such as scroll bars, are dark or light to match.
        var mode = theme.Dark ? SystemColorMode.Dark : SystemColorMode.Classic;
        if (Application.ColorMode != mode) ColourMode.Set(mode);
        OreComboBox.ForgetColours();
    }

    /// <summary>
    /// Gives a control and everything in it the colours of another theme, where they have a colour of the old one
    /// as their own, and has them all drawn again.
    /// </summary>
    public static void Recolour(Control root, OreTheme from, OreTheme to)
    {
        var (oldFonts, newFonts) = (FontsOf(from).All, FontsOf(to).All);
        var (old, next) = (from.ControlColours, to.ControlColours);
        Color? Other(Color colour)
        {
            for (var i = 0; i < old.Count; i++)
                if (old[i].ToArgb() == colour.ToArgb()) return next[i];
            return null;
        }
        void Visit(Control control)
        {
            control.SuspendLayout(); // laid out once, after everything in it has changed
            // What is inside comes first. A control without colours of its own shows those of what it is in: changed after
            // that, its new colour would be looked up among the old ones, and found there as another colour.
            foreach (Control child in control.Controls) Visit(child);
            if (Other(control.BackColor) is { } back) control.BackColor = back;
            if (Other(control.ForeColor) is { } fore) control.ForeColor = fore;
            // The same for the pixel fonts, where the two themes don't share them.
            for (var i = 0; i < oldFonts.Count && !ReferenceEquals(oldFonts, newFonts); i++)
            {
                if (!control.Font.Equals(oldFonts[i]) || oldFonts[i].Equals(newFonts[i])) continue;
                control.Font = newFonts[i];
                break;
            }
            if (control is ListView list)
            {
                foreach (ListViewItem item in list.Items)
                {
                    if (Other(item.BackColor) is { } itemBack) item.BackColor = itemBack;
                    if (Other(item.ForeColor) is { } itemFore) item.ForeColor = itemFore;
                    foreach (ListViewItem.ListViewSubItem sub in item.SubItems)
                    {
                        if (Other(sub.BackColor) is { } subBack) sub.BackColor = subBack;
                        if (Other(sub.ForeColor) is { } subFore) sub.ForeColor = subFore;
                    }
                }
            }
            control.ResumeLayout(performLayout: true);
        }
        Visit(root);
        if (root is Form { IsHandleCreated: true } form) ColourTitleBar(form);
        root.Invalidate(invalidateChildren: true);
    }

    public static Color Outline => Theme.Outline;
    public static Color Page => Theme.Page;
    public static Color PageLight => Theme.PageLight;
    public static Color Panel => Theme.Panel;
    public static Color PanelHover => Theme.PanelHover;
    public static Color PanelLight => Theme.PanelLight;
    public static Color PanelDark => Theme.PanelDark;
    public static Color FieldShade => Theme.FieldShade;
    public static Color Header => Theme.Header;
    public static Color HeaderLip => Theme.HeaderLip;
    public static Color HeaderInk => Theme.HeaderInk;
    public static Color ListItem => Theme.ListItem;
    public static Color Row => Theme.Row;
    public static Color Text => Theme.Text;
    public static Color Muted => Theme.Muted;
    public static Color Faint => Theme.Faint;
    public static Color Focus => Theme.Focus;
    public static Color Green => Theme.Green;
    public static Color Orange => Theme.Orange;
    public static Color Red => Theme.Red;
    public static Color Blue => Theme.Blue;
    public static Color Notice => Theme.Notice;
    public static Color NoticeLight => Theme.NoticeLight;

    /// <summary>The colours of a raised box: its face, the bevel around it, and the lip underneath.</summary>
    public sealed record Skin(Color Face, Color Light, Color Bevel, Color Lip, Color Ink)
    {
        /// <summary>The line around the box, where it isn't the theme's outline.</summary>
        public Color? Edge { get; init; }
    }

    public static Skin GreenSkin => Theme.GreenSkin;
    public static Skin GreenHover => Theme.GreenHover;
    public static Skin GreySkin => Theme.GreySkin;
    public static Skin GreyHover => Theme.GreyHover;
    public static Skin RedSkin => Theme.RedSkin;
    public static Skin RedHover => Theme.RedHover;
    public static Skin OrangeSkin => Theme.OrangeSkin;
    public static Skin OrangeHover => Theme.OrangeHover;
    public static Skin BlueSkin => Theme.BlueSkin;
    public static Skin BlueHover => Theme.BlueHover;
    public static Skin OffSkin => Theme.OffSkin;
    public static Skin TrackSkin => Theme.TrackSkin;

    // ───────────────────────────── Fonts ─────────────────────────────

    private static readonly PrivateFontCollection Fonts = new();
    private static readonly FontFamily PixelFamily = LoadFont("BdsManager.PixelifySans.ttf", "Pixelify Sans");
    private static readonly FontFamily HeroFamily = LoadFont("BdsManager.Jersey10-Regular.ttf", "Jersey 10");

    private static readonly FontFamily UsualBody = SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif;
    private static readonly Dictionary<(string Family, float Size, FontStyle Style, GraphicsUnit Unit), Font> SizedFonts = [];
    private static readonly Dictionary<string, FontFamily?> LanguageFamilies = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The font for a language whose letters the usual fonts don't have; null for the usual fonts.</summary>
    private static FontFamily? _languageFamily;

    /// <summary>The family of the plain font: that of Windows, or the one for the language.</summary>
    public static FontFamily BodyFamily => _languageFamily ?? UsualBody;

    /// <summary>Descriptions, paths, lists and values: a plain font, easy to read in small sizes.</summary>
    public static Font Body { get; private set; } = Sized(UsualBody, 9.75f, FontStyle.Regular);
    public static Font BodyBold { get; private set; } = Sized(UsualBody, 9.75f, FontStyle.Bold);
    /// <summary>Headings and buttons that may hold a number: 2 and 8 look alike in the pixel font.</summary>
    public static Font Number { get; private set; } = Sized(UsualBody, 11f, FontStyle.Bold);
    public static Font Heading { get; private set; } = Sized(UsualBody, 13f, FontStyle.Bold);

    /// <summary>The plain font in another size. The same one is given every time, so it is never disposed of.</summary>
    public static Font BodySized(float points, FontStyle style) => Sized(BodyFamily, points, style);

    private static Font Sized(FontFamily family, float size, FontStyle style, GraphicsUnit unit = GraphicsUnit.Point)
    {
        if (!family.IsStyleAvailable(style)) style = family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        var key = (family.Name, size, style, unit);
        if (!SizedFonts.TryGetValue(key, out var font)) SizedFonts[key] = font = new Font(family, size, style, unit);
        return font;
    }

    /// <summary>The fonts in use, to tell <see cref="Refont"/> afterwards what the windows have.</summary>
    public sealed record FontSet(FontFamily Body, PixelFonts Pixel);

    public static FontSet FontsInUse => new(BodyFamily, PixelFontsNow);

    /// <summary>
    /// Simplified Chinese is drawn in one Chinese font throughout. With the usual fonts, which have no Chinese, Windows
    /// takes each character from whichever of its fonts has it, and they don't match in size and weight.
    /// </summary>
    private static FontFamily? LanguageFamily(string? culture)
    {
        var code = (culture ?? "").Replace('_', '-');
        string? name = code.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) || code.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || code.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) || code.Equals("zh-SG", StringComparison.OrdinalIgnoreCase)
            ? "Microsoft YaHei UI" : null;
        if (name == null) return null;
        if (!LanguageFamilies.TryGetValue(name, out var family))
        {
            try { family = new FontFamily(name); }
            catch (ArgumentException) { family = null; } // not on this PC: the usual fonts
            LanguageFamilies[name] = family;
        }
        return family;
    }

    /// <summary>
    /// The fonts for a language, by its culture code, for everything made from now on. True if they changed:
    /// windows that are open then get them with <see cref="Refont"/>.
    /// </summary>
    public static bool UseLanguage(string? culture)
    {
        var family = LanguageFamily(culture);
        if (family?.Name == _languageFamily?.Name) return false;
        _languageFamily = family;
        Body = Sized(BodyFamily, 9.75f, FontStyle.Regular);
        BodyBold = Sized(BodyFamily, 9.75f, FontStyle.Bold);
        Number = Sized(BodyFamily, 11f, FontStyle.Bold);
        Heading = Sized(BodyFamily, 13f, FontStyle.Bold);
        PixelFontsNow = FontsOf(Theme);
        return true;
    }

    /// <summary>Gives a control and everything in it the fonts now in use, where they have one of those in use before.</summary>
    public static void Refont(Control root, FontSet before)
    {
        var (oldPixel, newPixel) = (before.Pixel.All, PixelFontsNow.All);
        var body = BodyFamily;
        Font? Other(Font font)
        {
            for (var i = 0; i < oldPixel.Count; i++)
                if (font.Equals(oldPixel[i])) return font.Equals(newPixel[i]) ? null : newPixel[i];
            return font.FontFamily.Name == before.Body.Name && body.Name != before.Body.Name ? Sized(body, font.Size, font.Style, font.Unit) : null;
        }
        void Items(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (Other(item.Font) is { } font) item.Font = font;
                if (item is ToolStripDropDownItem { HasDropDownItems: true } parent) Visit(parent.DropDown);
            }
        }
        void Visit(Control control)
        {
            control.SuspendLayout();
            // The control first: what is in it and has no font of its own then has the new one already.
            if (Other(control.Font) is { } font) control.Font = font;
            foreach (Control child in control.Controls) Visit(child);
            if (control is ToolStrip strip) Items(strip.Items);
            if (control is ListView list)
            {
                foreach (ListViewItem item in list.Items)
                {
                    if (Other(item.Font) is { } itemFont) item.Font = itemFont;
                    foreach (ListViewItem.ListViewSubItem sub in item.SubItems)
                        if (Other(sub.Font) is { } subFont) sub.Font = subFont;
                }
            }
            control.ResumeLayout(performLayout: true);
            control.Invalidate();
        }
        Visit(root);
    }

    /// <summary>The pixel fonts of a theme: for labels, buttons and check boxes; section titles; the big button; a longer text on it; the page's name.</summary>
    public sealed record PixelFonts(Font Label, Font Title, Font Hero, Font HeroLong, Font PageTitle)
    {
        public IReadOnlyList<Font> All => [Label, Title, Hero, HeroLong, PageTitle];
    }

    private static readonly PixelFonts OwnFonts = new(Pixel(PixelFamily, 12f), Pixel(PixelFamily, 15f), Pixel(HeroFamily, 24f), Pixel(HeroFamily, 18f), Pixel(HeroFamily, 27f));
    private static readonly Dictionary<string, PixelFonts?> FileFonts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The pixel fonts in use: the app's own, or those of a font file the theme asks for, if that file is there.</summary>
    public static PixelFonts PixelFontsNow { get; private set; } = OwnFonts;

    /// <summary>Labels, buttons and check boxes.</summary>
    public static Font Label => PixelFontsNow.Label;
    /// <summary>Section titles.</summary>
    public static Font Title => PixelFontsNow.Title;
    /// <summary>The big green button.</summary>
    public static Font Hero => PixelFontsNow.Hero;
    /// <summary>For a longer text on the big button.</summary>
    public static Font HeroLong => PixelFontsNow.HeroLong;
    /// <summary>The page name at the top of the window.</summary>
    public static Font PageTitle => PixelFontsNow.PageTitle;

    /// <summary>The folder for font files of one's own, which a theme can use: Data\fonts.</summary>
    public static string FontsFolder => Path.Combine(AppSettings.AppDataDirectory, "fonts");

    /// <summary>
    /// The fonts for a theme. A theme can name a font file that the user puts into <see cref="FontsFolder"/> themselves:
    /// it is read from there and is not part of the app. Without the file, the app's own fonts are used.
    /// </summary>
    private static PixelFonts FontsOf(OreTheme theme)
    {
        var fonts = ThemeFonts(theme);
        if (_languageFamily is not { } family) return fonts;
        Font In(Font font) => Sized(family, font.Size, font.Style, font.Unit);
        return new(In(fonts.Label), In(fonts.Title), In(fonts.Hero), In(fonts.HeroLong), In(fonts.PageTitle));
    }

    private static PixelFonts ThemeFonts(OreTheme theme)
    {
        var usual = OwnFonts;
        if (theme.OwnFont is { } own)
        {
            if (!FileFonts.TryGetValue("own:" + own, out var built))
            {
                var family = LoadFont("BdsManager." + own, null);
                FileFonts["own:" + own] = built = Sized(family, theme.OwnFontSizes);
            }
            usual = built!;
        }
        if (theme.FontFile is not { } file) return usual;
        if (FileFonts.TryGetValue(file, out var known)) return known ?? usual;
        PixelFonts? loaded = null;
        try
        {
            var path = Path.Combine(FontsFolder, file);
            if (File.Exists(path))
            {
                var family = LoadFont(File.ReadAllBytes(path), null);
                loaded = Sized(family, theme.FontSizes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException) { }
        FileFonts[file] = loaded;
        return loaded ?? usual;
    }

    private static PixelFonts Sized(FontFamily family, float[] sizes) =>
        new(Pixel(family, sizes[0]), Pixel(family, sizes[1]), Pixel(family, sizes[2]), Pixel(family, sizes[3]), Pixel(family, sizes[4]));

    private static Font Pixel(FontFamily family, float points) =>
        new(family, points, family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold);

    private static FontFamily LoadFont(string resource, string? name)
    {
        using var stream = typeof(Ore).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The font {resource} is missing.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return LoadFont(data, name);
    }

    /// <param name="name">How the family's name begins; null for the family this file adds.</param>
    private static FontFamily LoadFont(byte[] data, string? name)
    {
        var before = Fonts.Families.Select(f => f.Name).ToHashSet();
        // Joined letters ("fi" drawn as one shape) are hard to read in a pixel font: the font's table of them is hidden.
        for (int i = 12, tables = data[4] << 8 | data[5]; tables > 0; i += 16, tables--)
            if (data.AsSpan(i, 4).SequenceEqual("GSUB"u8)) data[i] = (byte)'x';
        var memory = Marshal.AllocCoTaskMem(data.Length); // kept as long as the app runs: the fonts are read from it
        Marshal.Copy(data, 0, memory, data.Length);
        Fonts.AddMemoryFont(memory, data.Length);
        uint count = 0;
        _ = AddFontMemResourceEx(memory, (uint)data.Length, 0, ref count); // for GDI, which draws most of the text
        return (name == null ? Fonts.Families.FirstOrDefault(f => !before.Contains(f.Name)) : Fonts.Families.FirstOrDefault(f => f.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
            ?? throw new ArgumentException("The file has no font that can be used.");
    }

    // ───────────────────────────── Start-up ─────────────────────────────

    /// <summary>Called once before the first window: Windows' own parts (scroll bars, file dialogs) go dark, and menus get the Ore UI look.</summary>
    public static void Start()
    {
        KeyboardFocus.Watch();
        ColourMode.Set(SystemColorMode.Dark);
        ToolStripManager.Renderer = new OreMenuRenderer();
    }

    /// <summary>Turns off the animation Windows shows and hides the window with (DWMWA_TRANSITIONS_FORCEDISABLED).</summary>
    public static void NoOpenAnimation(Form form)
    {
        var off = 1;
        _ = DwmSetWindowAttribute(form.Handle, 3, ref off, sizeof(int));
    }

    /// <summary>Colours the window's title bar to match (Windows 11; older versions show it dark).</summary>
    public static void ColourTitleBar(Form form)
    {
        static int Bgr(Color c) => c.R | c.G << 8 | c.B << 16;
        // A dark theme has a dark bar with light text; a light theme a light bar, in the page's colour, with dark text.
        int dark = Theme.Dark ? 1 : 0, caption = Bgr(Theme.Dark ? Outline : Page), text = Bgr(Text), border = Bgr(Outline);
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
        Fill(g, skin.Edge ?? Outline, r);
        var inner = Rectangle.Inflate(r, -t, -t);
        if (Theme.Flat)
        {
            // No lip: the light comes from the top left, and the shade at the bottom is a little thicker.
            Fill(g, skin.Face, inner);
            Fill(g, skin.Light, inner.X, inner.Y, inner.Width, t);
            Fill(g, skin.Light, inner.X, inner.Y, t, inner.Height);
            var shade = lip > 0 ? t + Math.Max(1, t / 2) : t;
            Fill(g, skin.Lip, inner.X + t, inner.Bottom - shade, inner.Width - t, shade);
            Fill(g, skin.Lip, inner.Right - t, inner.Y + t, t, inner.Height - t);
            return new Rectangle(inner.X + t, inner.Y + t, inner.Width - 2 * t, inner.Height - t - shade);
        }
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
        Fill(g, enabled ? Page : Theme.FieldOff, r);
        Fill(g, FieldShade, r.X, r.Y, r.Width, 2 * t);
        Frame(g, focused ? Focus : Outline, r, t);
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

    /// <summary>Shown at once, without the animation Windows opens a window with: for a window that is asked for often.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool OpensInstantly { get; init; }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ore.ColourTitleBar(this);
        if (OpensInstantly) Ore.NoOpenAnimation(this);
    }

    /// <summary>
    /// While BDS Manager runs without a window (see ServiceLink.Headless) nothing is shown, and a window that waits for an
    /// answer closes at once without one: otherwise everything would wait for it, and nobody could see why.
    /// </summary>
    protected override void SetVisibleCore(bool value)
    {
        if (!value || !ServiceLink.Headless)
        {
            base.SetVisibleCore(value);
            return;
        }
        if (Modal) DialogResult = DialogResult.Cancel;
        base.SetVisibleCore(false);
    }
}

/// <summary>Right-click and tray menus: grey rows with light lines between groups.</summary>
internal sealed class OreMenuRenderer : ToolStripProfessionalRenderer
{
    public OreMenuRenderer() : base(new Colours()) => RoundedEdges = false;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? Ore.Faint : e.Item.Selected ? Ore.GreenSkin.Ink : Ore.Text; // the row under the mouse is green
        if (e.TextFont is { } font && font.FontFamily.Name != Ore.BodyFamily.Name && font.FontFamily.Name == SystemFonts.MenuFont?.FontFamily.Name)
            e.TextFont = Ore.BodySized(font.SizeInPoints, font.Style); // a menu made with Windows' font: the one for the language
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
