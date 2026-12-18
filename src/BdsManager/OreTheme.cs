namespace BdsManager;

/// <summary>
/// A look of BDS Manager: its colours, and how its boxes are drawn. The values written here are those of "Bedrock",
/// the look after Minecraft's Ore UI; another theme names what it has differently. Everything is drawn in code, so no
/// pictures from the game are used.
/// </summary>
internal sealed record OreTheme(string Id, string Name)
{
    /// <summary>Boxes as in the menus of the Java edition: a light edge at the top and left, a dark one at the bottom and right, and no lip underneath.</summary>
    public bool Flat { get; init; }
    /// <summary>Light text on buttons has a shadow.</summary>
    public bool Shadows { get; init; }
    /// <summary>Windows' own parts (scroll bars, the edges of windows) are dark.</summary>
    public bool Dark { get; init; } = true;

    /// <summary>
    /// A font file of the user's own in Data\fonts for the pixel texts of this theme; null for the app's own fonts.
    /// The file is not part of BDS Manager: without it, the theme uses the app's fonts.
    /// </summary>
    public string? FontFile { get; init; }
    /// <summary>The sizes of that font, in points: labels and buttons, section titles, the big button, a longer text on it, the page's name.</summary>
    public float[] FontSizes { get; init; } = [12f, 15f, 24f, 18f, 27f];

    /// <summary>A font that comes with BDS Manager for the pixel texts of this theme (a file of the Fonts folder), with its sizes; null for the usual two.</summary>
    public string? OwnFont { get; init; }
    public float[] OwnFontSizes { get; init; } = [12f, 15f, 24f, 18f, 27f];

    public Color Outline { get; init; } = Hex(0x1E1E1F);
    public Color Page { get; init; } = Hex(0x313233);        // behind the sections, the sidebar, inside text boxes
    public Color PageLight { get; init; } = Hex(0x454647);
    public Color Panel { get; init; } = Hex(0x48494A);       // sections
    public Color PanelHover { get; init; } = Hex(0x535456);  // the title bar of a section that folds, under the mouse
    public Color PanelLight { get; init; } = Hex(0x5A5B5C);
    public Color PanelDark { get; init; } = Hex(0x333334);
    public Color FieldShade { get; init; } = Hex(0x242425);  // the dark strip at the top of a text box
    public Color FieldOff { get; init; } = Hex(0x3D3E3F);    // inside a text box that is switched off
    public Color Header { get; init; } = Hex(0xE6E8EB);
    public Color HeaderLip { get; init; } = Hex(0x8C8D90);
    public Color HeaderInk { get; init; } = Color.Black;     // the page's name in the header
    public Color ListItem { get; init; } = Hex(0x58585A);
    public Color ListHover { get; init; } = Hex(0x8C8D90);   // the row under the mouse in an open drop-down
    public Color Row { get; init; } = Hex(0x3A3B3C);         // every other row of a list

    public Color Text { get; init; } = Color.White;
    public Color Muted { get; init; } = Hex(0xC6C7CA);       // descriptions
    public Color Faint { get; init; } = Hex(0x9A9B9E);       // switched-off controls
    public Color Focus { get; init; } = Color.White;         // around what the keyboard is on

    // Status colours, readable on the sections.
    public Color Green { get; init; } = Hex(0x86D562);
    public Color Orange { get; init; } = Hex(0xFFBB4D);
    public Color Red { get; init; } = Hex(0xFF9C9C);
    public Color Blue { get; init; } = Hex(0x8FB8FF);
    public Color Notice { get; init; } = Hex(0x2E6BE5);
    public Color NoticeLight { get; init; } = Hex(0x5C8DF0);

    public Ore.Skin GreenSkin { get; init; } = new(Hex(0x3C8527), Hex(0x639D52), Hex(0x4F913C), Hex(0x1D4D13), Color.White);
    public Ore.Skin GreenHover { get; init; } = new(Hex(0x2A641C), Hex(0x558449), Hex(0x3F7432), Hex(0x153A0E), Color.White);
    public Ore.Skin GreySkin { get; init; } = new(Hex(0xD0D1D4), Hex(0xECEDEE), Hex(0xE3E3E5), Hex(0x58585A), Hex(0x1E1E1F));
    public Ore.Skin GreyHover { get; init; } = new(Hex(0xB1B2B5), Hex(0xD8D9DB), Hex(0xC8C9CB), Hex(0x48494A), Hex(0x1E1E1F));
    public Ore.Skin RedSkin { get; init; } = new(Hex(0xCA3636), Hex(0xD55E5E), Hex(0xCF4A4A), Hex(0xAD1D1D), Color.White);
    public Ore.Skin RedHover { get; init; } = new(Hex(0xA62B2B), Hex(0xBC5555), Hex(0xB14141), Hex(0x7E1515), Color.White);
    public Ore.Skin OrangeSkin { get; init; } = new(Hex(0xFFBB4D), Hex(0xFFD794), Hex(0xFFC86E), Hex(0xB0741A), Hex(0x1E1E1F));
    public Ore.Skin OrangeHover { get; init; } = new(Hex(0xF0A52E), Hex(0xF7C474), Hex(0xF3B450), Hex(0x935E10), Hex(0x1E1E1F));
    public Ore.Skin BlueSkin { get; init; } = new(Hex(0x2E6BE5), Hex(0x5C8DF0), Hex(0x4279E8), Hex(0x1B469B), Color.White);
    public Ore.Skin BlueHover { get; init; } = new(Hex(0x2257C4), Hex(0x4E7FDD), Hex(0x3668D0), Hex(0x153A82), Color.White);
    public Ore.Skin OffSkin { get; init; } = new(Hex(0x5E5F61), Hex(0x6C6D6F), Hex(0x666769), Hex(0x3C3D3E), Hex(0xA9AAAD));
    public Ore.Skin TrackSkin { get; init; } = new(Hex(0x8C8D90), Hex(0xA3A4A6), Hex(0x97989B), Hex(0x58585A), Hex(0x1E1E1F));

    internal static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

    /// <summary>
    /// The colours a control can have been given as its own, in a fixed order. When the theme changes, a control with
    /// one of these gets the colour at the same place of the new theme, so within a theme they all differ.
    /// </summary>
    public IReadOnlyList<Color> ControlColours =>
    [
        Outline, Page, PageLight, Panel, PanelHover, PanelLight, PanelDark, FieldShade, Header, HeaderLip, ListItem, Row,
        Text, Muted, Faint, Green, Orange, Red, Blue, Notice, NoticeLight,
    ];
}

/// <summary>The themes there are. The first one is used until another is chosen.</summary>
internal static class OreThemes
{
    private static Color Hex(int rgb) => OreTheme.Hex(rgb);
    private static readonly Color White = Color.White, Hot = Hex(0xFFFFA0); // Java's text under the mouse is pale yellow

    public static readonly OreTheme Bedrock = new("bedrock", "Bedrock");

    /// <summary>
    /// After the menus of the Java edition: dark earth behind everything, stone-grey buttons with white text and a
    /// shadow that turn blue with a white edge under the mouse, and a light grey bar like its inventory windows.
    /// </summary>
    public static readonly OreTheme Java = new("java", "Java")
    {
        Flat = true,
        Shadows = true,
        OwnFont = "Monocraft.ttf", // every letter as wide as the next, so the sizes are smaller than in Bedrock for the same room
        OwnFontSizes = [9f, 12f, 15f, 12f, 18f],
        FontFile = "java.ttf",
        FontSizes = [12f, 15f, 18f, 13.5f, 21f],
        Outline = Hex(0x000000),
        Page = Hex(0x201811),
        PageLight = Hex(0x4A3929),
        Panel = Hex(0x3A2B1F),
        PanelHover = Hex(0x46352A),
        PanelLight = Hex(0x5A4533),
        PanelDark = Hex(0x2A1F16),
        FieldShade = Hex(0x120D09),
        FieldOff = Hex(0x2E241B),
        Header = Hex(0xC6C6C6),
        HeaderLip = Hex(0x555555),
        HeaderInk = Hex(0x404040),
        ListItem = Hex(0x4C3B2C),
        Row = Hex(0x2B2018),
        Text = White,
        Muted = Hex(0xC2B8AE),
        Faint = Hex(0x8A7F74),
        Green = Hex(0x55FF55),
        Orange = Hex(0xFFAA00),
        Red = Hex(0xFF5555),
        Blue = Hex(0x55FFFF),
        Notice = Hex(0x1B0F2E),
        NoticeLight = Hex(0x5000C8),
        GreySkin = new(Hex(0x6F6F6F), Hex(0xA8A8A8), Hex(0x6F6F6F), Hex(0x4C4C4C), White),
        GreyHover = new(Hex(0x7E88BF), Hex(0xBEC7FF), Hex(0x7E88BF), Hex(0x5C669D), Hot) { Edge = White },
        GreenSkin = new(Hex(0x3F8F3A), Hex(0x73CC6C), Hex(0x3F8F3A), Hex(0x2A5F27), White),
        GreenHover = new(Hex(0x4CAF46), Hex(0x93E88C), Hex(0x4CAF46), Hex(0x2F6F2B), Hot) { Edge = White },
        RedSkin = new(Hex(0xA83232), Hex(0xDD7373), Hex(0xA83232), Hex(0x6E1F1F), White),
        RedHover = new(Hex(0xC24242), Hex(0xEE9090), Hex(0xC24242), Hex(0x7A2424), Hot) { Edge = White },
        OrangeSkin = new(Hex(0xC8841C), Hex(0xF2C060), Hex(0xC8841C), Hex(0x855610), White),
        OrangeHover = new(Hex(0xDD9A30), Hex(0xFFD880), Hex(0xDD9A30), Hex(0x946414), Hot) { Edge = White },
        BlueSkin = new(Hex(0x3B4CA0), Hex(0x7F8FE2), Hex(0x3B4CA0), Hex(0x252F66), White),
        BlueHover = new(Hex(0x4A5DC0), Hex(0x9AA8F2), Hex(0x4A5DC0), Hex(0x2C3878), Hot) { Edge = White },
        OffSkin = new(Hex(0x2C2C2C), Hex(0x3C3C3C), Hex(0x2C2C2C), Hex(0x1C1C1C), Hex(0xA0A0A0)),
        // Sunken, like a slot of the inventory: dark at the top and left, white at the bottom and right.
        TrackSkin = new(Hex(0x8B8B8B), Hex(0x373737), Hex(0x8B8B8B), White, Hex(0x1E1E1F)),
    };

    /// <summary>Bedrock at night: near-black pages and sections, and dark buttons in place of the light grey ones.</summary>
    public static readonly OreTheme BedrockDark = new("bedrock-dark", "Bedrock (Dark)")
    {
        Outline = Hex(0x050506),
        Page = Hex(0x111112),
        PageLight = Hex(0x2A2B2C),
        Panel = Hex(0x1B1C1D),
        PanelHover = Hex(0x252628),
        PanelLight = Hex(0x343537),
        PanelDark = Hex(0x151516),
        FieldShade = Hex(0x09090A),
        FieldOff = Hex(0x1F2021),
        Header = Hex(0x202122),
        HeaderLip = Hex(0x3A3B3D),
        HeaderInk = Hex(0xF2F2F2),
        ListItem = Hex(0x2D2E30),
        ListHover = Hex(0x45464A),
        Row = Hex(0x18191A),
        Text = Hex(0xEDEDED),
        Muted = Hex(0xCBCCCF),
        Faint = Hex(0x97989C),
        Green = Hex(0x6FCB4B),
        Orange = Hex(0xF5A93A),
        Red = Hex(0xF28B8B),
        Blue = Hex(0x7FA8F5),
        Notice = Hex(0x1F4FB3),
        NoticeLight = Hex(0x3F74DD),
        GreySkin = new(Hex(0x3A3B3D), Hex(0x535457), Hex(0x464749), Hex(0x1C1D1E), Hex(0xEDEDED)),
        GreyHover = new(Hex(0x4B4C4F), Hex(0x666769), Hex(0x58595C), Hex(0x262728), White),
        GreenSkin = new(Hex(0x2F6E1F), Hex(0x4E8A40), Hex(0x3E7A2F), Hex(0x163B0E), White),
        GreenHover = new(Hex(0x3C8527), Hex(0x639D52), Hex(0x4F913C), Hex(0x1D4D13), White),
        RedSkin = new(Hex(0xA32B2B), Hex(0xBA5252), Hex(0xAE3E3E), Hex(0x6E1515), White),
        RedHover = new(Hex(0xBE3434), Hex(0xD06060), Hex(0xC64A4A), Hex(0x851B1B), White),
        OrangeSkin = new(Hex(0xD99A32), Hex(0xE9BC6E), Hex(0xE0AA4E), Hex(0x8A5A10), Hex(0x151516)),
        OrangeHover = new(Hex(0xF0AD3F), Hex(0xF7CB80), Hex(0xF3BB5C), Hex(0x9C6814), Hex(0x151516)),
        BlueSkin = new(Hex(0x2457C4), Hex(0x4E7FDD), Hex(0x3668D0), Hex(0x153A82), White),
        BlueHover = new(Hex(0x2E6BE5), Hex(0x5C8DF0), Hex(0x4279E8), Hex(0x1B469B), White),
        OffSkin = new(Hex(0x262728), Hex(0x303133), Hex(0x2B2C2D), Hex(0x171718), Hex(0x6E6F72)),
        TrackSkin = new(Hex(0x4A4B4E), Hex(0x5E5F62), Hex(0x545558), Hex(0x2B2C2E), Hex(0xEDEDED)),
    };

    /// <summary>Java at night: black and dark stone in place of the earth, with the same buttons a shade darker.</summary>
    public static readonly OreTheme JavaDark = Java with
    {
        Id = "java-dark",
        Name = "Java (Dark)",
        Page = Hex(0x0E0E0E),
        PageLight = Hex(0x2E2E2E),
        Panel = Hex(0x1A1A1A),
        PanelHover = Hex(0x252525),
        PanelLight = Hex(0x3A3A3A),
        PanelDark = Hex(0x141414),
        FieldShade = Hex(0x050505),
        FieldOff = Hex(0x1F1F1F),
        Header = Hex(0x2B2B2B),
        HeaderLip = Hex(0x161616),
        HeaderInk = Hex(0xE0E0E0),
        ListItem = Hex(0x303030),
        ListHover = Hex(0x4A5080),
        Row = Hex(0x181818),
        Muted = Hex(0xCECECE),
        Faint = Hex(0x929292),
        Notice = Hex(0x100010),
        GreySkin = new(Hex(0x4A4A4A), Hex(0x747474), Hex(0x4A4A4A), Hex(0x2A2A2A), White),
        GreyHover = new(Hex(0x5A6394), Hex(0x929CD6), Hex(0x5A6394), Hex(0x3A416C), Hot) { Edge = White },
        GreenSkin = new(Hex(0x2F6F2B), Hex(0x58AB52), Hex(0x2F6F2B), Hex(0x1D481A), White),
        GreenHover = new(Hex(0x3C8F37), Hex(0x77CC70), Hex(0x3C8F37), Hex(0x245922), Hot) { Edge = White },
        RedSkin = new(Hex(0x852626), Hex(0xBB5858), Hex(0x852626), Hex(0x541717), White),
        RedHover = new(Hex(0xA03030), Hex(0xD36D6D), Hex(0xA03030), Hex(0x631B1B), Hot) { Edge = White },
        OrangeSkin = new(Hex(0xA66C14), Hex(0xDBA84C), Hex(0xA66C14), Hex(0x6C460B), White),
        OrangeHover = new(Hex(0xBD7E20), Hex(0xEFBE64), Hex(0xBD7E20), Hex(0x784F0E), Hot) { Edge = White },
        BlueSkin = new(Hex(0x2E3C80), Hex(0x6676C6), Hex(0x2E3C80), Hex(0x1B244E), White),
        BlueHover = new(Hex(0x3A4B9E), Hex(0x7F8FDE), Hex(0x3A4B9E), Hex(0x212C60), Hot) { Edge = White },
        OffSkin = new(Hex(0x1C1C1C), Hex(0x2A2A2A), Hex(0x1C1C1C), Hex(0x101010), Hex(0x808080)),
        TrackSkin = new(Hex(0x5A5A5A), Hex(0x202020), Hex(0x5A5A5A), Hex(0x9A9A9A), Hex(0x000000)),
    };

    /// <summary>Bedrock by day: light grey pages, near-white sections and dark text, with the same light and green buttons.</summary>
    public static readonly OreTheme BedrockLight = new("bedrock-light", "Bedrock (Light)")
    {
        Dark = false,
        Outline = Hex(0x3C3D3F),
        Page = Hex(0xE3E4E7),
        PageLight = Hex(0xF1F2F3),
        Panel = Hex(0xF6F6F7),
        PanelHover = Hex(0xEAEBED),
        PanelLight = Hex(0xFFFFFF),
        PanelDark = Hex(0xD7D8DB),
        FieldShade = Hex(0xC8C9CC),
        FieldOff = Hex(0xD2D3D6),
        Header = Hex(0xC2C3C6),
        HeaderLip = Hex(0x9D9EA1),
        HeaderInk = Hex(0x000000),
        ListItem = Hex(0xDCDDE0),
        ListHover = Hex(0xBFC0C4),
        Row = Hex(0xECEDEF),
        Text = Hex(0x1E1E1F),
        Muted = Hex(0x55565A),
        Faint = Hex(0x8E8F93),
        Focus = Hex(0x0A58CA),
        Green = Hex(0x2E7D1E),
        Orange = Hex(0xAD6500),
        Red = Hex(0xC62828),
        Blue = Hex(0x1F5FD0),
        OffSkin = new(Hex(0xC9CACD), Hex(0xD8D9DC), Hex(0xD0D1D4), Hex(0xA4A5A8), Hex(0x8A8B8F)),
        TrackSkin = new(Hex(0xA9AAAD), Hex(0xC0C1C4), Hex(0xB4B5B8), Hex(0x7A7B7E), Hex(0x1E1E1F)),
    };

    /// <summary>Java by day, after its inventory windows: light grey with a white and a dark edge, dark grey text, and the stone buttons.</summary>
    public static readonly OreTheme JavaLight = Java with
    {
        Id = "java-light",
        Name = "Java (Light)",
        Dark = false,
        Outline = Hex(0x000000),
        Page = Hex(0xE0E0E0),
        PageLight = Hex(0xF0F0F0),
        Panel = Hex(0xC6C6C6),
        PanelHover = Hex(0xD2D2D2),
        PanelLight = Hex(0xFFFFFF),
        PanelDark = Hex(0xB2B2B2),
        FieldShade = Hex(0xA8A8A8),
        FieldOff = Hex(0xCACACA),
        Header = Hex(0x555555),
        HeaderLip = Hex(0x373737),
        HeaderInk = Hex(0xFFFFFF),
        ListItem = Hex(0xD8D8D8),
        ListHover = Hex(0xB4BCEC),
        Row = Hex(0xCDCDCD),
        Text = Hex(0x404040),
        Muted = Hex(0x5A5A5A),
        Faint = Hex(0x7A7A7A),
        Focus = Hex(0x0000AA),
        Green = Hex(0x007A00),
        Orange = Hex(0x8A4B00),
        Red = Hex(0xAA0000),
        Blue = Hex(0x0000C8),
        Notice = Hex(0x100010),
        NoticeLight = Hex(0x5000C8),
        OffSkin = new(Hex(0xAEAEAE), Hex(0xBEBEBE), Hex(0xAEAEAE), Hex(0x969696), Hex(0x707070)),
    };

    public static readonly IReadOnlyList<OreTheme> All = [Bedrock, BedrockDark, BedrockLight, Java, JavaDark, JavaLight];

    /// <summary>The theme with this name in the settings; the first one for a name that isn't known (any more).</summary>
    public static OreTheme Find(string? id) => All.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
