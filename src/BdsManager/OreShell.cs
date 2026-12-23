using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace BdsManager;

// The main window's frame, laid out like Minecraft's Create New World screen: a light bar with the page's name on top,
// the sidebar with the server's state and the list of pages on the left, and the chosen page beside it.

/// <summary>One page: a scrolling stack of sections. It scrolls while its bar is dragged, whatever the Windows setting.</summary>
internal sealed class OrePage : LiveScrollPanel
{
    public OrePage(string title, string[] icon)
    {
        Text = title;
        Icon = icon;
        Dock = DockStyle.Fill;
        Padding = new Padding(14, 14, 14, 4);
        BackColor = Ore.Page;
        Visible = false;
    }

    public string[] Icon { get; }

    private bool _settling;

    /// <summary>
    /// Lays the page out once more after its content got another height. Windows Forms decides whether the scroll bar is
    /// needed before the content has wrapped to the new width, so the bar could stay without need, or be missing.
    /// </summary>
    private void Settle()
    {
        if (_settling || !IsHandleCreated || !Visible) return;
        _settling = true;
        BeginInvoke(() =>
        {
            _settling = false;
            if (!IsDisposed) PerformLayout();
        });
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control != null) e.Control.SizeChanged += (_, _) => Settle();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Settle();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Settle();
    }
}

/// <summary>Holds the pages and shows one at a time.</summary>
internal sealed class OrePages : Panel
{
    private readonly List<OrePage> _pages = [];
    private OrePage? _selected;

    public event EventHandler? SelectedIndexChanged;

    /// <summary>Asked before a page is left; false keeps it open (LeaveRefused follows).</summary>
    public Func<OrePage, bool>? MayLeave;

    public event EventHandler? LeaveRefused;

    private bool _asking;

    public IReadOnlyList<OrePage> Pages => _pages;

    public void Add(OrePage page)
    {
        _pages.Add(page);
        Controls.Add(page);
        SelectedTab ??= page;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OrePage? SelectedTab
    {
        get => _selected;
        set
        {
            if (value == null || value == _selected || _asking) return;
            var old = _selected;
            if (old != null && MayLeave != null)
            {
                _asking = true;
                bool leave;
                try { leave = MayLeave(old); }
                finally { _asking = false; }
                if (!leave)
                {
                    LeaveRefused?.Invoke(this, EventArgs.Empty);
                    return;
                }
            }
            _selected = value;
            SuspendLayout();
            value.Visible = true;
            value.BringToFront();
            if (old != null) old.Visible = false;
            ResumeLayout(performLayout: true);
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The page after (or before) the one shown, going round at the ends.</summary>
    public void Step(int by)
    {
        if (_selected != null) SelectedTab = _pages[(_pages.IndexOf(_selected) + by + _pages.Count) % _pages.Count];
    }
}

/// <summary>A page's row in the sidebar: its icon and name, lighter while its page is shown. The up and down keys move between them.</summary>
internal sealed class OreNavButton : RadioButton
{
    private readonly OrePage _page;
    private bool _hover;

    public OreNavButton(OrePage page)
    {
        _page = page;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = page.Text;
        AccessibleDescription = T($"Shows the {page.Text} page");
        Font = Ore.Label;
        AutoSize = false;
        Size = new Size(200, 42);
        Dock = DockStyle.Top;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = LogicalToDeviceUnits(2);
        g.Clear(Checked ? Ore.Panel : _hover ? Ore.Row : Ore.Page);
        if (Checked)
        {
            Ore.Fill(g, Ore.PanelLight, 0, 0, Width, t);
            Ore.Fill(g, Ore.PanelLight, 0, Height - t, Width, t);
            Ore.Fill(g, Ore.Text, 0, 0, 2 * t, Height);
        }
        if (Focused && KeyboardFocus.Shown) Ore.Frame(g, Ore.Focus, ClientRectangle, t);
        var size = Math.Max(1, LogicalToDeviceUnits(16) / 16 + (LogicalToDeviceUnits(16) >= 24 ? 1 : 0));
        var icon = OreIcons.Size * size;
        var slot = LogicalToDeviceUnits(28);
        var frame = new Rectangle(LogicalToDeviceUnits(14), (Height - slot) / 2, slot, slot);
        Ore.Fill(g, Ore.Outline, frame);
        Ore.Pixels(g, _page.Icon, OreIcons.Colour, new Point(frame.X + (slot - icon) / 2, frame.Y + (slot - icon) / 2), size);
        Ore.DrawText(g, Text, Font, new Rectangle(frame.Right + LogicalToDeviceUnits(10), 0, Width - frame.Right - LogicalToDeviceUnits(10), Height), Ore.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
}

/// <summary>The light bar along the top, with the page's name in the middle.</summary>
internal sealed class OreHeader : Panel
{
    public OreHeader()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ore.Header;
        Font = Ore.PageTitle;
        Height = 60;
        Dock = DockStyle.Top;
    }

    /// <summary>The icon of the page, before its name.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[]? Picture { get; set { field = value; Invalidate(); } }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var lip = LogicalToDeviceUnits(4);
        var t = LogicalToDeviceUnits(2);
        e.Graphics.Clear(BackColor);
        Ore.Fill(e.Graphics, Ore.HeaderLip, 0, Height - lip - t, Width, lip);
        Ore.Fill(e.Graphics, Ore.Outline, 0, Height - t, Width, t);
        const TextFormatFlags line = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var (title, high) = (Text.ToUpperInvariant(), Height - lip - t);
        var dot = Math.Max(1, LogicalToDeviceUnits(2));
        var picture = Picture == null ? 0 : OreIcons.Size * dot;
        var gap = Picture == null ? 0 : LogicalToDeviceUnits(10);
        var x = (Width - picture - gap - TextRenderer.MeasureText(title, Font, Size.Empty, line).Width) / 2;
        if (Picture != null) Ore.Pixels(e.Graphics, Picture, OreIcons.Colour, new Point(x, (high - picture) / 2), dot);
        Ore.DrawText(e.Graphics, title, Font, new Rectangle(x + picture + gap, 0, Width - x - picture - gap, high), Ore.HeaderInk, line);
    }
}

/// <summary>
/// The picture in the sidebar: a little block landscape drawn in code, by day while the server is online and by night
/// while it is offline.
/// </summary>
internal sealed class OreScene : Control
{
    private const int Columns = 76, Rows = 36;
    private Bitmap? _picture;
    private bool _day;

    public OreScene()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "Server picture";
    }

    /// <summary>True while the server is online.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Day
    {
        get => _day;
        set
        {
            if (_day == value) return;
            _day = value;
            _picture?.Dispose();
            _picture = null;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = LogicalToDeviceUnits(2);
        Ore.Fill(e.Graphics, Ore.Outline, ClientRectangle);
        e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(_picture ??= Draw(_day), Rectangle.Inflate(ClientRectangle, -t, -t));
    }

    private static Bitmap Draw(bool day)
    {
        var picture = new Bitmap(Columns, Rows);
        Color Shade(int rgb)
        {
            var c = Color.FromArgb(unchecked((int)0xFF000000) | rgb);
            return day ? c : Color.FromArgb(c.R * 30 / 100, c.G * 34 / 100, c.B * 52 / 100);
        }
        var speckle = new Random(7); // always the same landscape
        void Put(int x, int y, Color c) { if (x is >= 0 and < Columns && y is >= 0 and < Rows) picture.SetPixel(x, y, c); }
        void Block(int x, int y, int w, int h, Color c) { for (var i = 0; i < w; i++) for (var j = 0; j < h; j++) Put(x + i, y + j, c); }

        // Sky
        for (var y = 0; y < Rows; y++)
        {
            var band = Math.Min(y / 4, 6);
            var sky = day ? Color.FromArgb(110 + band * 14, 165 + band * 10, 250) : Color.FromArgb(10 + band * 3, 12 + band * 4, 30 + band * 7);
            for (var x = 0; x < Columns; x++) Put(x, y, sky);
        }
        if (day)
        {
            Block(60, 4, 6, 6, Color.FromArgb(255, 250, 200));
            Block(61, 5, 4, 4, Color.FromArgb(255, 236, 110));
            foreach (var (x, y, w) in new[] { (6, 5, 14), (10, 4, 7), (32, 8, 16), (36, 7, 8), (50, 3, 7) }) Block(x, y, w, 1, Color.FromArgb(245, 250, 255));
        }
        else
        {
            for (var i = 0; i < 34; i++) Put(speckle.Next(Columns), speckle.Next(17), Color.FromArgb(210, 215, 240));
            Block(60, 4, 6, 6, Color.FromArgb(226, 229, 238));
            Block(61, 6, 2, 1, Color.FromArgb(184, 189, 205));
            Block(63, 8, 2, 1, Color.FromArgb(184, 189, 205));
        }

        // Far hills, near hills with grass on dirt and stone, and a lake
        for (var x = 0; x < Columns; x++)
        {
            var far = 18 - (int)(3 * Math.Sin(x / 9.0) + 2 * Math.Sin(x / 4.0 + 1)) / 2;
            Block(x, far, 1, Rows - far, Shade(0x5C8F6B));
        }
        for (var x = 0; x < Columns; x++)
        {
            var near = 24 - (int)(3.4 * Math.Sin(x / 11.0 + 2) + 1.4 * Math.Sin(x / 5.0)) / 1;
            if (near >= 26) Block(x, 26, 1, Rows - 26, Shade(x % 7 < 2 ? 0x4A8BE0 : 0x3A78D0));
            else
            {
                Block(x, near, 1, 2, Shade(speckle.Next(4) == 0 ? 0x86C455 : 0x6FB043));
                for (var y = near + 2; y < Rows; y++)
                    Put(x, y, Shade(y < near + 6 ? (speckle.Next(5) == 0 ? 0x9B7350 : 0x866043) : speckle.Next(5) == 0 ? 0x8F8F8F : 0x7A7A7A));
            }
        }

        // Trees, and a house whose windows glow at night
        foreach (var (x, y) in new[] { (9, 21), (50, 20), (66, 22) })
        {
            Block(x, y - 4, 1, 5, Shade(0x6B4E2E));
            Block(x - 2, y - 7, 5, 3, Shade(0x3F7F2C));
            Block(x - 1, y - 8, 3, 1, Shade(0x4F9338));
            Put(x - 1, y - 6, Shade(0x57A03D));
            Put(x + 1, y - 5, Shade(0x2F6420));
        }
        Block(55, 17, 8, 6, Shade(0xB08A55));
        Block(54, 16, 10, 1, Shade(0x6B4E2E));
        Block(55, 15, 8, 1, Shade(0x7C5A36));
        Block(56, 14, 6, 1, Shade(0x6B4E2E));
        Block(56, 18, 2, 2, day ? Color.FromArgb(170, 215, 240) : Color.FromArgb(255, 214, 110));
        Block(60, 19, 2, 4, Shade(0x5A4026));
        return picture;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>The pages' icons, 16 by 16 pixels, drawn for BDS Manager.</summary>
internal static class OreIcons
{
    public const int Size = 16;

    public static Color Colour(char c) => Color.FromArgb(unchecked((int)0xFF000000) | c switch
    {
        'k' => 0x1E1E1F, 'w' => 0xFFFFFF, 'l' => 0xC6C6C6, 'g' => 0x8B8B8B, 'd' => 0x565656,
        'G' => 0x7CC354, 'H' => 0x4C8F2F, 'b' => 0x866043, 'B' => 0x5C4230, 't' => 0xC89B5A,
        'u' => 0x4C8CF0, 'U' => 0x2456A8, 'c' => 0x6FE0EE, 'C' => 0x2FA3B8,
        'y' => 0xFFDD55, 'o' => 0xD9921E, 'r' => 0xE05050, _ => 0xFF00FF,
    });


    /// <summary>A pencil, for giving something another name.</summary>
    public static readonly string[] Pencil =
    [
        "                ",
        "          kkk   ",
        "         krrrk  ",
        "        klkrrrk ",
        "       kyylkrrk ",
        "      kyyyylkk  ",
        "     kyyyyyok   ",
        "    kyyyyyok    ",
        "   kyyyyyok     ",
        "  ktyyyyok      ",
        "  kttyyok       ",
        " kkttook        ",
        " kkktkk         ",
        " kkkk           ",
        "                ",
        "                ",
    ];

    /// <summary>Network settings: three computers on one line. In colours that show on light and on dark.</summary>
    public static readonly string[] Network =
    [
        "     uuuuuu     ",
        "     ucccCu     ",
        "     ucccCu     ",
        "     uCCCCu     ",
        "     uuuuuu     ",
        "       uu       ",
        "       uu       ",
        " uuuuuuuuuuuuuu ",
        "   uu      uu   ",
        "   uu      uu   ",
        " uuuuuu  uuuuuu ",
        " ucccCu  ucccCu ",
        " ucccCu  ucccCu ",
        " uCCCCu  uCCCCu ",
        " uuuuuu  uuuuuu ",
        "                ",
    ];

    /// <summary>Web Management: a globe, for BDS Manager in a browser.</summary>
    public static readonly string[] Web =
    [
        "                ",
        "     kkkkkk     ",
        "   kkucccuukk   ",
        "  kuuuCcCuuuuk  ",
        "  kuuCuuuCuuuk  ",
        " kcccccccccccck ",
        " kuuCuuuuuCuuuk ",
        " kuuCuuuuuCuuuk ",
        " kuuCuuuuuCuuuk ",
        " kcccccccccccck ",
        "  kuuCuuuCuuuk  ",
        "  kuuuCcCuuuuk  ",
        "   kkuuccuukk   ",
        "     kkkkkk     ",
        "                ",
        "                ",
    ];

    /// <summary>Restart: an arrow that goes round.</summary>
    public static readonly string[] Again =
    [
        "                ",
        "      kkkk   k  ",
        "    kkkkkkkk kk ",
        "   kkk    kkkkk ",
        "  kkk      kkkk ",
        "  kk      kkkkk ",
        "  kk            ",
        "  kk            ",
        "  kk         kk ",
        "  kk         kk ",
        "  kkk       kkk ",
        "   kkk     kkk  ",
        "    kkkkkkkkk   ",
        "      kkkkk     ",
        "                ",
        "                ",
    ];

    /// <summary>Two people.</summary>
    public static readonly string[] Players =
    [
        "                ",
        "        kkkkk   ",
        "       kBBBBBk  ",
        "  kkkkkkBtttBk  ",
        " kbbbbbktwtwtk  ",
        " kbtttbktttttk  ",
        " ktwtwtkktttkk  ",
        " ktttttkuuuuuuk ",
        " kktttkkuuuuuuk ",
        " kGGGGGGkuuuutk ",
        " kGGGGGGkuuuukk ",
        " ktGGGGtkUUUUk  ",
        " kkGGGGkkUkkUk  ",
        "  kHHHHkkUkkUk  ",
        "  kHkkHk kk kk  ",
        "  kkk kkk       ",
    ];

    /// <summary>A clipboard with ticks.</summary>
    public static readonly string[] Allowlist =
    [
        "     kkkkkk     ",
        "  kkkklgglkkkk  ",
        "  kbbklggggkbk  ",
        "  kbbkkkkkkkbk  ",
        "  kbwwwwwwwwbk  ",
        "  kbwwwwwGwwbk  ",
        "  kbwGwwGGwwbk  ",
        "  kbwGGGGwwwbk  ",
        "  kbwwGGwwwwbk  ",
        "  kbwwwwwwwwbk  ",
        "  kbwggggggwbk  ",
        "  kbwwwwwwwwbk  ",
        "  kbwggggwwwbk  ",
        "  kbwwwwwwwwbk  ",
        "  kbbbbbbbbbbk  ",
        "  kkkkkkkkkkkk  ",
    ];

    /// <summary>A router with two aerials.</summary>
    public static readonly string[] Router =
    [
        "                ",
        "  kk   cc   kk  ",
        "  kg  c  c  gk  ",
        "  kg    c   gk  ",
        "  kg   cc   gk  ",
        "  kg        gk  ",
        "  kg        gk  ",
        "  kg        gk  ",
        " kkkkkkkkkkkkkk ",
        " kllllllllllllk ",
        " klGGlGGlyylldk ",
        " klGGlGGlyylldk ",
        " kllllllllllldk ",
        " kddddddddddddk ",
        " kkkkkkkkkkkkkk ",
        "  kk        kk  ",
    ];

    // The sections of the Server page.

    /// <summary>Two servers, one behind the other.</summary>
    public static readonly string[] Instances =
    [
        "                ",
        "     kkkkkkkkkk ",
        "     kggggggggk ",
        "     kgHggggdgk ",
        "     kggggggggk ",
        " kkkkkkkkkkkkgk ",
        " kllllllllllkgk ",
        " klGGlllgggdkgk ",
        " klGGlllllldkgk ",
        " kddddddddddkgk ",
        " kllllllllllkgk ",
        " klyylllgggdkkk ",
        " klyylllllldk   ",
        " kddddddddddk   ",
        " kkkkkkkkkkkk   ",
        "                ",
    ];

    /// <summary>A heartbeat on a screen.</summary>
    public static readonly string[] Status =
    [
        "                ",
        " llllllllllllll ",
        " lkkkkkkkkkkkkd ",
        " lkkkkkkkkkkkkd ",
        " lkkkkGkkkkkkkd ",
        " lkkkkGGkkkkkkd ",
        " lkkkGGGkkkkkkd ",
        " lkkkGkGkkGkkkd ",
        " lGGGGkGkGGGGGd ",
        " lkkkkkGGGkkkkd ",
        " lkkkkkGGkkkkkd ",
        " lkkkkkkGkkkkkd ",
        " lkkkkkkkkkkkkd ",
        " lkkkkkkkkkkkkd ",
        " dddddddddddddd ",
        "                ",
    ];

    /// <summary>A green arrow into a tray: a download.</summary>
    public static readonly string[] Updater =
    [
        "                ",
        "     kkkkkk     ",
        "     kGGGHk     ",
        "     kGGGHk     ",
        "     kGGGHk     ",
        "     kGGGHk     ",
        "  kkkkGGGHkkkk  ",
        "  kGGGGGGHHHHk  ",
        "   kGGGGGHHHk   ",
        "    kGGGGHHk    ",
        " kkk kGGGHk kkk ",
        " klk  kGHk  klk ",
        " klk   kk   klk ",
        " kllllllllllllk ",
        " kddddddddddddk ",
        " kkkkkkkkkkkkkk ",
    ];

    /// <summary>An arrow that goes round: starts again by itself.</summary>
    public static readonly string[] KeepRunning =
    [
        "                ",
        "    kkkkkk  kkk ",
        "   kuuuuuukkuuk ",
        "  kuuuuuuuuuuuk ",
        " kuuuUkkkkuuuuk ",
        " kuuUk   kuuuuk ",
        " kuuk   kuuuuuk ",
        " kuuk   kkkkkkk ",
        " kkkkkkk   kuuk ",
        " kuuuuuk   kuuk ",
        " kuuuuk   kUuuk ",
        " kuuuukkkkUuuuk ",
        " kuuuuuuuuuuuk  ",
        " kuukkuuuuuuk   ",
        " kkk  kkkkkk    ",
        "                ",
    ];

    /// <summary>An envelope.</summary>
    public static readonly string[] Email =
    [
        "                ",
        "                ",
        " kkkkkkkkkkkkkk ",
        " kgwwwwwwwwwwgk ",
        " kwgwwwwwwwwgwk ",
        " kwwgwwwwwwgwwk ",
        " kwwwgwwwwgwwwk ",
        " kwwwwgrrgwwwwk ",
        " kwwwwwrrwwwwwk ",
        " kwwwwwwwwwwwwk ",
        " kwwwwwwwwwwwwk ",
        " kllllllllllllk ",
        " kkkkkkkkkkkkkk ",
        "                ",
        "                ",
        "                ",
    ];

    /// <summary>A bell.</summary>
    public static readonly string[] Notifications =
    [
        "                ",
        "       kk       ",
        "      kyyk      ",
        "    kkyyyykk    ",
        "   kyywyyyyok   ",
        "   kywyyyyyok   ",
        "   kywyyyyyok   ",
        "   kywyyyyyok   ",
        "   kywyyyyyok   ",
        "  kyywyyyyyook  ",
        " kyyyyyyyyyyook ",
        " kooooooooooook ",
        " kkkkkkkkkkkkkk ",
        "      kyyk      ",
        "       kk       ",
        "                ",
    ];

    /// <summary>A cog.</summary>
    public static readonly string[] Settings =
    [
        "                ",
        "      kkkk      ",
        "  kk  kllk  kk  ",
        " kllkkkllkkkllk ",
        " klllllllllllgk ",
        "  kllllllllggk  ",
        "  klllkkkkgggk  ",
        " kkllk    kggkk ",
        " kllk      kggk ",
        " kkllk    kggkk ",
        "  klllkkkkgggk  ",
        "  kllllllggggk  ",
        " kllllgggggggdk ",
        " klgkkkggkkkgdk ",
        "  kk  kggk  kk  ",
        "      kkkk      ",
    ];

    /// <summary>Coloured bars.</summary>
    /// <summary>A folder, for Quick links.</summary>
    public static readonly string[] Links =
    [
        "                ",
        "                ",
        " kkkkkk         ",
        " kyyyyyk        ",
        " kyyyyyykkkkkkk ",
        " kooooooooooook ",
        " kooooooooooook ",
        " kyyyyyyyyyyyyk ",
        " kyyyyyyyyyyyyk ",
        " kyyyyyyyyyyyyk ",
        " kyyyyyyyyyyyyk ",
        " kyyyyyyyyyyyyk ",
        " kooooooooooook ",
        " kkkkkkkkkkkkkk ",
        "                ",
        "                ",
    ];

    /// <summary>A monitor.</summary>
    public static readonly string[] ThisPc =
    [
        "                ",
        " kkkkkkkkkkkkkk ",
        " kllllllllllllk ",
        " klUUUUUUUUUUlk ",
        " klUuuuuuuuuUlk ",
        " klUuwwuuuuuUlk ",
        " klUuwuuuuuuUlk ",
        " klUuuuuuuuuUlk ",
        " klUUUUUUUUUUlk ",
        " kllllllllGGllk ",
        " kkkkkkkkkkkkkk ",
        "      kggk      ",
        "      kggk      ",
        "    kkkllkkk    ",
        "    kllllllk    ",
        "    kkkkkkkk    ",
    ];

    public static readonly string[] Performance =
    [
        "                ",
        " kk             ",
        " lk        kkkk ",
        " lk        kGGk ",
        " lk        kGGk ",
        " lk   kkkk kGGk ",
        " lk   kyyk kGGk ",
        " lk   kyyk kGGk ",
        " lkkkkkyyk kGGk ",
        " lkuukkyyk kGGk ",
        " lkuukkyyk kGGk ",
        " lkuukkyyk kGGk ",
        " lkuukkyyk kGGk ",
        " lllllllllllllk ",
        " kkkkkkkkkkkkkk ",
        "                ",
    ];

    public static readonly string[] Server =
    [
        "                ",
        " llllllllllllll ",
        " lgggggggggggdd ",
        " lgGggHgggddddd ",
        " lgggggggggggdd ",
        " dddddddddddddd ",
        " llllllllllllll ",
        " lgggggggggggdd ",
        " lgGgGgggggdddd ",
        " lgggggggggggdd ",
        " dddddddddddddd ",
        " llllllllllllll ",
        " lgyggHgggddddd ",
        " lgggggggggggdd ",
        " dddddddddddddd ",
        "                ",
    ];

    public static readonly string[] Console =
    [
        "                ",
        " llllllllllllll ",
        " lggggggggggggd ",
        " lgkkkkkkkkkkgd ",
        " lgkGkkkkkkkkgd ",
        " lgkkGkkkkkkkgd ",
        " lgkkkGkkkkkkgd ",
        " lgkkGkkkkkkkgd ",
        " lgkGkkGGGkkkgd ",
        " lgkkkkkkkkkkgd ",
        " lggggggggggggd ",
        " dddddddddddddd ",
        "      dggd      ",
        "      dggd      ",
        "   lggggggggd   ",
        "                ",
    ];

    public static readonly string[] Worlds =
    [
        "                ",
        " GGHGGGGHGGGGGG ",
        " GGGGGHGGGGHGGG ",
        " HGGHGGGHGGGGHG ",
        " GHHGHHGGHHGHHH ",
        " HbHHbbHHbbHbbH ",
        " bbbHbbbbHbbbbb ",
        " bbBbbbtbbbbBbb ",
        " bbbbbbbbbBbbbb ",
        " btbbBbbbbbbbtb ",
        " bbbbbbbtbbbbbb ",
        " bBbbbbbbbbbBbb ",
        " bbbbtbbBbbbbbb ",
        " bbbbbbbbbbtbbb ",
        " bbBbbbbbBbbbbb ",
        "                ",
    ];

    /// <summary>Three levers at different heights.</summary>
    public static readonly string[] GameRules =
    [
        "                ",
        "  kk   kk   kk  ",
        "  gk   gk   gk  ",
        " GGGk  gk   gk  ",
        " GHGk  gk  uuuk ",
        " kkkk  gk  uUuk ",
        "  gk   gk  kkkk ",
        "  gk   gk   gk  ",
        "  gk  yyyk  gk  ",
        "  gk  yoyk  gk  ",
        "  gk  kkkk  gk  ",
        "  gk   gk   gk  ",
        "  gk   gk   gk  ",
        "  kk   kk   kk  ",
        "                ",
        "                ",
    ];

    public static readonly string[] Permissions =
    [
        "                ",
        "   yyyy         ",
        "  ywwyyo        ",
        " ywyooyyo       ",
        " yyo  oyo       ",
        " yyo  oyo       ",
        " yyyooyyo       ",
        "  yyyyyoo       ",
        "   oooyyyo      ",
        "      oyyyo     ",
        "       oyyyo    ",
        "        oyyyo   ",
        "       oyoyyyo  ",
        "        o oyoyo ",
        "           o oo ",
        "                ",
    ];

    public static readonly string[] Addons =
    [
        "                ",
        " cccccc uuuuuu  ",
        " cwcccC uwuuuU  ",
        " cccccC uuuuuU  ",
        " cccccC uuuuuU  ",
        " cccccC uuuuuU  ",
        " cCCCCC uUUUUU  ",
        "                ",
        " yyyyyy   GG    ",
        " ywyyyo   GG    ",
        " yyyyyo GGGGGG  ",
        " yyyyyo GGGGGG  ",
        " yyyyyo   HG    ",
        " yooooo   HH    ",
        "                ",
        "                ",
    ];

    public static readonly string[] PublicAccess =
    [
        "                ",
        "     uuuuuu     ",
        "   uuGGGuuuuU   ",
        "  uuGGGGGuGGuU  ",
        "  uGGGGGuuGGGU  ",
        " uuGGGGuuuuGGuU ",
        " uuuGGuuuuuuuuU ",
        " uuuuGGuuuuGuuU ",
        " uuuuGGGuuGGGuU ",
        " uuuuGGGGuGGGUU ",
        " uuuuuGGGuuGGUU ",
        "  uuuuGGuuuuUU  ",
        "  UuuuGuuuuUUU  ",
        "   UUuuuuUUUU   ",
        "     UUUUUU     ",
        "                ",
    ];

    public static readonly string[] Backups =
    [
        "                ",
        "                ",
        "  BBBBBBBBBBBB  ",
        " BttttttttttttB ",
        " BtbbbbbbbbbbtB ",
        " BtbbbbbbbbbbtB ",
        " BttttllltttttB ",
        " BBBBBlglBBBBBB ",
        " BBBBBlglBBBBBB ",
        " BttttllltttttB ",
        " BtbbbbbbbbbbtB ",
        " BtbbbbbbbbbbtB ",
        " BtbbbbbbbbbbtB ",
        " BttttttttttttB ",
        " BBBBBBBBBBBBBB ",
        "                ",
    ];

    /// <summary>A written page, for the Logs page.</summary>
    public static readonly string[] Logs =
    [
        "                ",
        "  llllllllll    ",
        "  lwwwwwwwwdl   ",
        "  lwwwwwwwwdll  ",
        "  lwuuuuwwwdddd ",
        "  lwwwwwwwwwwwd ",
        "  lwddddddddwwd ",
        "  lwwwwwwwwwwwd ",
        "  lwdddddddwwwd ",
        "  lwwwwwwwwwwwd ",
        "  lwrrrrrrwwwwd ",
        "  lwwwwwwwwwwwd ",
        "  lwddddddddwwd ",
        "  lwwwwwwwwwwwd ",
        "  ddddddddddddd ",
        "                ",
    ];

    public static readonly string[] About =
    [
        "                ",
        "  uuuuuuuuuuuu  ",
        " uuuuuuuuuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuuuuuuuuuU ",
        " uuuuuwwwuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuuwwuuuuuU ",
        " uuuuuwwwwuuuuU ",
        " uuuuuuuuuuuuuU ",
        " uuuuuuuuuuuuuU ",
        "  UUUUUUUUUUUU  ",
        "                ",
    ];
}
