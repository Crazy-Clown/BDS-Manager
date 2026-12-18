namespace BdsManager;

/// <summary>
/// The cards of a section of the Server Metrics page, for one server or all together: processor use, memory and players with
/// a graph of the last minutes, and the disk space. Above them is a line with a button to pause or resume them all. Each card also has a bar underneath: the whole PC for all together, the highest value for one server.
/// </summary>
internal sealed class MetricsPanel : Control
{
    // One colour for each thing, checked for colour blindness and contrast on the dark cards.
    public static readonly Color CpuColour = Color.FromArgb(0x33, 0x8C, 0xED);
    public static readonly Color MemoryColour = Color.FromArgb(0xE7, 0x66, 0x24);
    public static readonly Color PlayersColour = Color.FromArgb(0x00, 0xA8, 0x88);
    private static readonly Color WorldsColour = Color.FromArgb(0xD2, 0x8E, 0x05);
    private static readonly Color BackupsColour = Color.FromArgb(0xE2, 0x4D, 0x8B);
    public static readonly Color ServerColour = Color.FromArgb(0x98, 0x87, 0xEF);

    private const int CardHeight = 166, Gap = 8, LeastCard = 168, ButtonSize = 24, BarHeight = 44; // at 100% scaling
    private const double Full = 0.9;                              // a bar this full gets a warning
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

    private readonly MetricHistory _history;
    private readonly TimeSpan _between;
    private readonly List<(Rectangle Graph, Func<MetricSample, double?> Value, Func<double, string> Text, double Top)> _graphs = [];
    private Point? _mouse;

    // The cards, in order; also how the paused ones are saved.
    public const string Cpu = "cpu", Memory = "memory", Players = "players", Storage = "storage";
    public static readonly IReadOnlyList<string> Cards = [Cpu, Memory, Players, Storage];
    private readonly PauseButton[] _buttons;
    private readonly ToolTip _tips = Ore.NewToolTip();
    private readonly HashSet<string> _paused;

    /// <summary>What a paused card goes on showing.</summary>
    private sealed record Snapshot(MetricHistory History, DateTime At, (long Total, long Available)? Memory);
    private readonly Dictionary<string, Snapshot> _snapshots = [];

    /// <summary>The user paused a card or resumed it.</summary>
    public event EventHandler? PauseChanged;

    public IEnumerable<string> Paused => Cards.Where(_paused.Contains);

    /// <summary>Paused by the user, or because the server is stopped.</summary>
    public bool IsPaused(string card) => !_running || _paused.Contains(card);

    /// <summary>False for one server: its cards then have nothing about the whole PC.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool WholePc { get; init; } = true;

    private readonly OreButton _all = new() { AutoSize = true, Visible = false, TabIndex = 0 };
    private string _note = "";

    /// <summary>The button above the cards was clicked.</summary>
    public event Action? AllClicked;

    /// <summary>Whose cards these are, for screen readers: several of these are on one page.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string About { get; set { if (field == value) return; field = value; NameButtons(); } } = "";

    /// <summary>The line above the cards: the text of the button (null: none), and what is beside it.</summary>
    public void SetBar(string? button, string note)
    {
        if (_all.Visible == (button != null) && (button == null || _all.Text == button) && _note == note) return;
        _all.Text = button ?? "";
        _all.AccessibleName = About.Length == 0 ? button : $"{button}: {About}";
        _all.Visible = button != null;
        _note = note;
        PerformLayout();
        Invalidate();
    }

    public MetricsPanel(MetricHistory history, TimeSpan between, IEnumerable<string>? paused = null, string about = "")
    {
        _all.Click += (_, _) => AllClicked?.Invoke();
        _paused = [.. (paused ?? []).Where(Cards.Contains)];
        _buttons = [.. Cards.Select((card, i) =>
        {
            var button = new PauseButton { TabIndex = i + 1 };
            button.Click += (_, _) => { SetPaused(card, !IsPaused(card)); Changed(); };
            return button;
        })];
        Controls.AddRange(_buttons); // laid out as soon as they are added, so all of them have to be there
        Controls.Add(_all);
        About = about;
        NameButtons();
        (_history, _between) = (history, between);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Dock = DockStyle.Fill;
        AccessibleRole = AccessibleRole.Chart;
    }

    private void SetPaused(string card, bool paused)
    {
        if (!paused)
        {
            _paused.Remove(card);
            _snapshots.Remove(card);
        }
        else if (_paused.Add(card)) Keep(card);
    }

    private void Keep(string card) => _snapshots.TryAdd(card, new Snapshot(_history.Copy(), DateTime.Now, MemoryNow()));

    private void Changed()
    {
        NameButtons();
        Invalidate();
        PauseChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetAllPaused(bool paused)
    {
        foreach (var card in Cards) SetPaused(card, paused);
        Changed();
    }

    private static (long Total, long Available)? MemoryNow() => SystemSummary.Memory() is var (total, available) && total > 0 ? (total, available) : null;

    private void NameButtons()
    {
        string[] names = [T("Processor"), T("Memory"), T("Players"), T("Storage")];
        for (var i = 0; i < _buttons.Length; i++)
        {
            var (button, name, paused) = (_buttons[i], About.Length == 0 ? names[i] : $"{names[i]}, {About}", IsPaused(Cards[i]));
            button.Visible = _running; // a stopped server has nothing to resume
            button.Paused = paused;
            button.AccessibleName = paused ? T($"Resume monitoring: {name}") : T($"Pause monitoring: {name}");
            _tips.SetToolTip(button, paused ? T("Resume monitoring") : T("Pause monitoring"));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Ore.ToolTips.Remove(_tips);
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }

    private Rectangle CardAt(int i)
    {
        var columns = CardsPerRow(Width);
        var left = U(2);
        var width = (Width - 2 * left - (columns - 1) * U(Gap)) / columns;
        return new(left + i % columns * (width + U(Gap)), U(4 + BarHeight) + i / columns * (U(CardHeight) + U(Gap)), width, U(CardHeight));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = _all.PreferredSize;
        _all.SetBounds(U(2), U(2), size.Width, size.Height);
        for (var i = 0; i < _buttons.Length; i++)
        {
            var card = CardAt(i);
            _buttons[i].SetBounds(card.Right - U(ButtonSize + 7), card.Y + U(9), U(ButtonSize), U(ButtonSize));
        }
    }

    private int? _maxPlayers;
    private StorageUse? _storage;
    private bool _running = true;

    public void Show(bool running, int? maxPlayers, StorageUse? storage)
    {
        (_maxPlayers, _storage) = (maxPlayers, storage);
        if (_running != running)
        {
            // While the server is stopped the cards keep what they showed last, and then go on by themselves.
            foreach (var card in Cards.Where(c => !_paused.Contains(c)))
                if (running) _snapshots.Remove(card);
                else Keep(card);
            _running = running;
            NameButtons();
        }
        Invalidate();
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    private int CardsPerRow(int width) => width >= 4 * U(LeastCard) + 3 * U(Gap) ? 4 : 2;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var rows = 4 / CardsPerRow(proposedSize.Width > 0 ? proposedSize.Width : Width);
        return new Size(2 * U(LeastCard), rows * U(CardHeight) + (rows - 1) * U(Gap) + U(6 + BarHeight));
    }

    protected override void OnMouseMove(MouseEventArgs e) { _mouse = e.Location; Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _mouse = null; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Panel);
        _graphs.Clear();
        var start = _all.Visible ? _all.Right + U(12) : U(4);
        Ore.DrawText(g, _note, Ore.Body, new Rectangle(start, U(2), Math.Max(0, Width - start), _all.Visible ? _all.Height : U(36)), Ore.Muted, Line);
        Rectangle Card(int i) => CardAt(i);
        Snapshot Seen(string card) => !IsPaused(card) ? new Snapshot(_history, DateTime.Now, MemoryNow())
            : _snapshots.TryGetValue(card, out var then) ? then : new Snapshot(new MetricHistory(), DateTime.Now, null);

        string None(string card) => _running && !IsPaused(card) ? "…" : "—";
        var latest = Seen(Cpu).History.Latest;
        Graph(g, Card(0), T("Processor"), CpuColour, latest?.ServerCpu is { } cpu ? Percent(cpu) : None(Cpu), Seen(Cpu), s => s.ServerCpu, Percent, 10, 100);
        var busy = latest?.PcCpu is { } pc ? Percent(pc) : IsPaused(Cpu) ? "—" : "…";
        if (WholePc) Meter(g, Card(0), T($"Whole PC: {busy}"), (latest?.PcCpu ?? 0) / 100, warn: false, CpuColour);
        else Highest(Card(0), Seen(Cpu).History, s => s.ServerCpu, Percent, Cpu, CpuColour);

        var memory = Seen(Memory);
        latest = memory.History.Latest;
        Graph(g, Card(1), T("Memory"), MemoryColour, latest?.ServerMemory is { } bytes ? SystemSummary.FormatBytes((long)bytes) : None(Memory), memory,
            s => s.ServerMemory / (1 << 20), v => SystemSummary.FormatBytes((long)(v * (1 << 20))), 100, double.MaxValue);
        if (!WholePc) Highest(Card(1), memory.History, s => s.ServerMemory, v => SystemSummary.FormatBytes((long)v), Memory, MemoryColour);
        else if (memory.Memory is var (total, available))
        {
            var (used, size) = (SystemSummary.FormatBytes(total - available), SystemSummary.FormatBytes(total));
            Meter(g, Card(1), T($"Whole PC: {used} of {size}"), (double)(total - available) / total, warn: true, MemoryColour);
        }

        var players = Seen(Players);
        latest = players.History.Latest;
        var most = $"{players.History.Samples.Max(s => s.Players) ?? 0:0}";
        Graph(g, Card(2), T("Players"), PlayersColour, latest?.Players is { } online ? $"{online:0}" + (_maxPlayers is { } max ? $" / {max}" : "") : None(Players), players,
            s => s.Players, v => $"{v:0}", Math.Max(2, Math.Min(_maxPlayers ?? 4, 4)), double.MaxValue);
        Meter(g, Card(2), T($"Most at once: {most}"), _maxPlayers is > 0 and var limit ? (latest?.Players ?? 0) / limit : 0, warn: false, PlayersColour);

        DrawStorage(g, Card(3));
        Hover(g);
        for (var i = 0; i < Cards.Count; i++)
            if (IsPaused(Cards[i])) Overlay(g, Card(i));
        latest = _history.Latest;
        AccessibleName = $"{T("Processor")}: {(latest?.ServerCpu is { } c ? Percent(c) : None(Cpu))}. {T("Memory")}: {(latest?.ServerMemory is { } m ? SystemSummary.FormatBytes((long)m) : None(Memory))}. " +
                         $"{T("Players")}: {(latest?.Players is { } p ? $"{p:0}" : None(Players))}.";

        // The most of the last minutes, and how near to it the server is now.
        void Highest(Rectangle card, MetricHistory history, Func<MetricSample, double?> read, Func<double, string> text, string name, Color colour)
        {
            var peak = history.Samples.Max(read);
            var highest = peak is { } p ? text(p) : None(name);
            Meter(g, card, T($"Highest: {highest}"), peak > 0 && history.Latest is { } now ? (read(now) ?? 0) / peak.Value : 0, warn: false, colour);
        }
    }

    /// <summary>Dims a paused card and says so across it.</summary>
    private void Overlay(Graphics g, Rectangle card)
    {
        var t = U(1);
        Ore.Fill(g, Color.FromArgb(165, Ore.FieldShade), card.X + t, card.Y + U(3), card.Width - 2 * t, card.Height - U(3) - t);
        var text = T("Paused");
        var words = TextRenderer.MeasureText(text, Ore.Title, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        var sign = U(22);
        var plate = new Rectangle(card.X + (card.Width - words - sign - U(20)) / 2, card.Y + U(72), words + sign + U(20), U(38));
        Ore.Fill(g, Ore.Page, plate);
        Ore.Frame(g, Ore.Outline, plate, U(2));
        Ore.Glyph(g, PauseButton.PauseSign, Ore.Text, new Rectangle(plate.X + U(8), plate.Y, sign, plate.Height), Math.Max(1, U(2)));
        Ore.DrawText(g, text, Ore.Title, new Rectangle(plate.X + U(10) + sign, plate.Y, words, plate.Height), Ore.Text, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
    }

    private static string Percent(double value) => value is > 0 and < 10 ? $"{value:0.0} %" : $"{value:0} %";

    private Rectangle Frame(Graphics g, Rectangle card, string title, Color colour, string value)
    {
        Ore.Fill(g, Ore.FieldShade, card);
        Ore.Fill(g, colour, card.X, card.Y, card.Width, U(3));
        Ore.Frame(g, Ore.Outline, card, U(1));
        var inside = new Rectangle(card.X + U(10), card.Y + U(8), card.Width - U(20), card.Height - U(16));
        Ore.DrawText(g, title, Ore.Label, new Rectangle(inside.X, inside.Y, inside.Width - U(ButtonSize), U(20)), Ore.Muted, Line);
        Ore.DrawText(g, value, Ore.Heading, new Rectangle(inside.X, inside.Y + U(20), inside.Width - U(ButtonSize), U(26)), Ore.Text, Line);
        return inside;
    }

    private void Graph(Graphics g, Rectangle card, string title, Color colour, string value, Snapshot seen, Func<MetricSample, double?> read, Func<double, string> text, double least, double highest)
    {
        var inside = Frame(g, card, title, colour, value);
        var area = new Rectangle(inside.X, inside.Y + U(50), inside.Width, U(60));
        var dot = Math.Max(2, U(3)); // blocks, like everything else here
        var values = seen.History.Columns(area.Width / dot, seen.At, read, _between * 1.5);
        var top = Math.Min(highest, MetricHistory.NiceTop(values.Max() ?? 0, least));
        if (seen.History == _history) _graphs.Add((area, read, text, top)); // not for a paused one

        Ore.Fill(g, Ore.Row, area.X, area.Y, area.Width, U(1));
        Ore.Fill(g, Ore.Row, area.X, area.Y + area.Height / 2, area.Width, U(1));
        var fill = Blend(colour, Ore.FieldShade, 0.4);
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } v) continue;
            var height = Math.Max(U(2), (int)Math.Round(Math.Clamp(v / top, 0, 1) * area.Height));
            Ore.Fill(g, fill, area.X + i * dot, area.Bottom - height, dot, height);
            Ore.Fill(g, colour, area.X + i * dot, area.Bottom - height, dot, U(2));
        }
        Ore.Fill(g, Ore.PanelLight, area.X, area.Bottom, area.Width, U(1));
        Ore.DrawText(g, text(top), Ore.Body, new Rectangle(area.X, area.Y + U(1), area.Width, U(18)), Ore.Faint, Line);
    }

    private static Color Blend(Color a, Color b, double share) =>
        Color.FromArgb((int)(a.R * share + b.R * (1 - share)), (int)(a.G * share + b.G * (1 - share)), (int)(a.B * share + b.B * (1 - share)));

    private void Meter(Graphics g, Rectangle card, string text, double share, bool warn, Color colour)
    {
        share = Math.Clamp(share, 0, 1);
        var full = warn && share >= Full;
        var bar = new Rectangle(card.X + U(10), card.Bottom - U(16), card.Width - U(20), U(8));
        Ore.DrawText(g, full ? text + "  ⚠" : text, Ore.Body, new Rectangle(bar.X, bar.Y - U(22), bar.Width, U(20)), full ? Ore.Orange : Ore.Muted, Line);
        Ore.Fill(g, Ore.PanelLight, bar);
        Ore.Fill(g, full ? Ore.Orange : colour, bar.X, bar.Y, (int)Math.Round(bar.Width * share), bar.Height);
    }

    private void DrawStorage(Graphics g, Rectangle card)
    {
        var inside = Frame(g, card, T("Storage"), WorldsColour, _storage is { } s ? SystemSummary.FormatBytes(s.Total) : IsPaused(Storage) ? "—" : "…");
        if (_storage is not { } use) return;
        (string Name, long Size, Color Colour)[] parts = [(T("Worlds"), use.Worlds, WorldsColour), (T("Backups"), use.Backups, BackupsColour), (T("Server"), use.Server, ServerColour)];

        var bar = new Rectangle(inside.X, inside.Y + U(50), inside.Width, U(12));
        var gap = U(2);
        var shown = parts.Where(p => p.Size > 0).ToList();
        if (shown.Count == 0) Ore.Fill(g, Ore.PanelLight, bar);
        var room = bar.Width - gap * (shown.Count - 1);
        var x = bar.X;
        for (var i = 0; i < shown.Count; i++)
        {
            // Small parts stay visible; the last one ends where the bar does.
            var width = i == shown.Count - 1 ? bar.Right - x : Math.Clamp((int)(room * (double)shown[i].Size / use.Total), U(3), Math.Max(U(3), room - U(3) * (shown.Count - 1)));
            Ore.Fill(g, shown[i].Colour, x, bar.Y, width, bar.Height);
            x += width + gap;
        }

        // Without the drive below them, the rows have more room.
        var (y, row) = WholePc ? (bar.Bottom + U(3), U(18)) : (bar.Bottom + U(10), U(24));
        foreach (var (name, size, colour) in parts)
        {
            Ore.Fill(g, colour, inside.X, y + U(5), U(8), U(8));
            var bytes = SystemSummary.FormatBytes(size);
            var right = TextRenderer.MeasureText(bytes, Ore.Body, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            Ore.DrawText(g, name, Ore.Body, new Rectangle(inside.X + U(13), y, inside.Width - U(13) - right, U(18)), Ore.Muted, Line);
            Ore.DrawText(g, bytes, Ore.Body, new Rectangle(inside.Right - right, y, right, U(18)), Ore.Text, Line | TextFormatFlags.Right);
            y += row;
        }
        if (!WholePc) return;
        var (drive, free) = (use.Drive, SystemSummary.FormatBytes(use.DriveFree));
        Meter(g, card, T($"Drive {drive} {free} free"), use.DriveSize > 0 ? 1 - (double)use.DriveFree / use.DriveSize : 0, warn: true, Ore.Muted);
    }

    /// <summary>The little button in the corner of a card: pause, or play while it is paused.</summary>
    private sealed class PauseButton : Button
    {
        public static readonly string[] PauseSign = ["## ##", "## ##", "## ##", "## ##", "## ##", "## ##"];
        private static readonly string[] PlaySign = ["#    ", "###  ", "#### ", "#### ", "###  ", "#    "];
        private bool _hover;

        public PauseButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Paused { get; set { field = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var (g, t) = (e.Graphics, LogicalToDeviceUnits(2));
            Ore.Fill(g, Paused ? _hover ? Ore.GreenHover.Face : Ore.GreenSkin.Face : _hover ? Ore.PanelHover : Ore.Panel, ClientRectangle);
            Ore.Frame(g, Focused && KeyboardFocus.Shown ? Ore.Focus : Ore.Outline, ClientRectangle, Math.Max(1, t / 2));
            Ore.Glyph(g, Paused ? PlaySign : PauseSign, Paused ? Color.White : Ore.Text, ClientRectangle, t);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    }

    /// <summary>The value at the mouse: a line through the graph, and what it was then.</summary>
    private void Hover(Graphics g)
    {
        if (_mouse is not { } at || _graphs.FirstOrDefault(x => x.Graph.Contains(at)) is not { Value: not null } graph) return;
        var area = graph.Graph;
        var ago = MetricHistory.Span * (1 - (double)(at.X - area.X) / Math.Max(1, area.Width - 1));
        var when = DateTime.Now - ago;
        if (_history.Samples.Where(s => graph.Value(s) != null).MinBy(s => Math.Abs((s.At - when).TotalSeconds)) is not { } nearest ||
            Math.Abs((nearest.At - when).TotalSeconds) > 3 * _between.TotalSeconds) return;
        var value = graph.Value(nearest)!.Value;
        Ore.Fill(g, Ore.Muted, at.X, area.Y, U(1), area.Height);
        var y = area.Bottom - (int)(Math.Clamp(value / graph.Top, 0, 1) * area.Height);
        Ore.Fill(g, Ore.Text, at.X - U(2), y - U(2), U(5), U(5));

        var text = $"{graph.Text(value)}  {nearest.At:T}";
        var size = TextRenderer.MeasureText(text, Ore.Body, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix) + new Size(U(10), U(4));
        var box = new Rectangle(new Point(Math.Clamp(at.X - size.Width / 2, 0, Math.Max(0, Width - size.Width)), area.Y - size.Height - U(2)), size);
        Ore.Fill(g, Ore.Notice, box);
        Ore.Frame(g, Ore.NoticeLight, box, U(1));
        Ore.DrawText(g, text, Ore.Body, box, Color.White, Line | TextFormatFlags.HorizontalCenter);
    }
}
