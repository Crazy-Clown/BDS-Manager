namespace BdsManager;

/// <summary>What the windows show of an instance at this moment.</summary>
/// <param name="World">The world that is played, or the one that is loaded at the next start.</param>
/// <param name="Process">The number of its process; null if it doesn't run.</param>
/// <param name="Players">"2/10" while the server is up.</param>
/// <param name="Update">The newer version there is for it, or null.</param>
/// <param name="AutoStart">It starts again after a crash, and when BDS Manager starts with Windows.</param>
/// <param name="StartOnLaunch">"Auto Start Instance on BDS Manager Launch" is on for it: what the card shows as Auto start.</param>
/// <param name="CanRestart">BDS Manager runs it, and it is up.</param>
/// <param name="Restarting">Restart was clicked, and it isn't up again yet: the button stays where it is, greyed out.</param>
/// <param name="UpToDate">It is known to have the latest version.</param>
internal sealed record InstanceInfo(Instance Instance, string Name, Color Colour, string Tags, string World, InstancePorts Ports, string State, Color StateColour,
    bool Running, bool CanStart, bool CanStop, int? Process, string? Players, bool IsOpen, string? Version,
    string? Update = null, bool UpToDate = false, bool CanUpdate = false, bool AutoStart = false, bool CanRestart = false, bool Restarting = false, bool Starting = false, bool StartOnLaunch = false)
{
    public string Tcp => $"{Ports.Tcp}";
    public string Udp => Ports.Udp is not { } udp ? "—" : Ports.Local is { } local && local != udp ? $"{udp} → {local}" : $"{udp}";
}

/// <summary>The pages a tile of an instance leads to, in the order of the sidebar.</summary>
internal enum InstancePage { Console, Worlds, GameRules, Permissions, Addons, Network, Backups, Metrics, Logs }

/// <summary>
/// The list of Instance Management: a card for each instance in the style of Server Metrics, with its colour as the line on
/// top and the square before its name, small buttons to rename it, for each of its pages and to restart it, Start or Stop,
/// its state, players, world, version and ports,
/// and a notice if there is an update for it.
/// </summary>
internal sealed class InstanceCards : Panel
{
    private const int Gap = 8;
    private readonly List<InstanceCard> _cards = [];

    /// <summary>One of the small page buttons of an instance was clicked.</summary>
    public event Action<Instance, InstancePage>? PageClicked;

    public event Action<Instance>? StartClicked, StopClicked, RestartClicked, OpenClicked, ColourClicked, UpdateClicked, RenameClicked;

    /// <summary>An instance is to go to another place in the list: with the arrows of its card, or dragged there.</summary>
    public event Action<Instance, int>? MoveRequested;

    /// <summary>How long the mouse button is held on a card before it can be dragged, so a click doesn't move it by accident.</summary>
    internal const int HoldMilliseconds = 20;

    private readonly DropLine _line = new();
    private readonly System.Windows.Forms.Timer _hold = new() { Interval = HoldMilliseconds };
    private InstanceCard? _held;   // the card the mouse button is down on
    private Point _heldAt;         // where, on the screen
    private bool _armed, _dragging;
    private int _slot = -1;        // before which card the dragged one goes; the number of cards for after the last

    public InstanceCards()
    {
        DoubleBuffered = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = new Padding(4);
        AccessibleName = T("Instances");
        Controls.Add(_line);
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            _armed = _held != null;
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hold.Dispose();
        base.Dispose(disposing);
    }

    public void Show(IReadOnlyList<InstanceInfo> instances)
    {
        if (!_cards.Select(c => c.Instance).SequenceEqual(instances.Select(i => i.Instance)))
        {
            SuspendLayout();
            foreach (var card in _cards.Where(c => instances.All(i => i.Instance != c.Instance)).ToList())
            {
                _cards.Remove(card);
                Controls.Remove(card);
                card.Dispose();
            }
            var ordered = instances.Select(i => _cards.Find(c => c.Instance == i.Instance) ?? Create(i.Instance)).ToList();
            _cards.Clear();
            _cards.AddRange(ordered);
            for (var i = 0; i < _cards.Count; i++) _cards[i].TabIndex = i;
            ResumeLayout(performLayout: false);
            PerformLayout();   // a new order alone adds or removes nothing, so no layout is waiting
            Parent?.PerformLayout(this, nameof(PreferredSize));
        }
        for (var i = 0; i < _cards.Count; i++)
        {
            _cards[i].Alone = _cards.Count == 1;
            (_cards[i].Sort.CanUp, _cards[i].Sort.CanDown) = (i > 0, i < _cards.Count - 1);
            _cards[i].Show(instances[i]);
        }
    }

    private InstanceCard Create(Instance instance)
    {
        var card = new InstanceCard(instance);
        card.Start.Click += (_, _) => StartClicked?.Invoke(instance);
        card.Stop.Click += (_, _) => StopClicked?.Invoke(instance);
        card.Restart.Click += (_, _) => RestartClicked?.Invoke(instance);
        card.PageChosen += page => PageClicked?.Invoke(instance, page);
        card.Click += (_, _) => { if (!card.IsOpen && !_dragging) OpenClicked?.Invoke(instance); };
        card.Sort.Up += () => MoveRequested?.Invoke(instance, _cards.IndexOf(card) - 1);
        card.Sort.Down += () => MoveRequested?.Invoke(instance, _cards.IndexOf(card) + 1);
        card.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Hold(card, card.PointToScreen(e.Location)); };
        card.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) DragTo(card, card.PointToScreen(e.Location)); };
        card.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) Drop(card); };
        card.MouseCaptureChanged += (_, _) => { if (!card.Capture && _held == card && !_dragging) Release(); };
        card.Swatch.Click += (_, _) => ColourClicked?.Invoke(instance);
        card.UpdateButton.Click += (_, _) => UpdateClicked?.Invoke(instance);
        card.RenameButton.Click += (_, _) => RenameClicked?.Invoke(instance);
        Controls.Add(card);
        return card;
    }

    // ───────────────────────────── Dragging a card to another place ─────────────────────────────

    /// <summary>The mouse button went down on a card: once it is held for a moment, the card can be dragged.</summary>
    private void Hold(InstanceCard card, Point onScreen)
    {
        Release();
        if (_cards.Count < 2) return;
        (_held, _heldAt) = (card, onScreen);
        _hold.Start();
    }

    /// <summary>The mouse moves with the button down: the line shows where the card would go.</summary>
    internal void DragTo(InstanceCard card, Point onScreen)
    {
        if (_held != card || !_armed) return;
        if (!_dragging)
        {
            // Not before the mouse really moves: holding it still is a click.
            var moved = SystemInformation.DragSize;
            if (Math.Abs(onScreen.X - _heldAt.X) < moved.Width && Math.Abs(onScreen.Y - _heldAt.Y) < moved.Height) return;
            _dragging = true;
            card.Cursor = Cursors.SizeAll;
        }
        ShowSlot(SlotAt(PointToClient(onScreen).Y));
    }

    /// <summary>Before which card a place at this height is: the cards whose middle is above it come first.</summary>
    private int SlotAt(int y) => _cards.Count(c => c.Top + c.Height / 2 < y);

    private void ShowSlot(int slot)
    {
        _slot = slot;
        var from = _held == null ? -1 : _cards.IndexOf(_held);
        // Right before or after itself is where it is already: no line.
        if (slot < 0 || slot == from || slot == from + 1)
        {
            _line.Visible = false;
            return;
        }
        var (thick, gap) = (LogicalToDeviceUnits(10), LogicalToDeviceUnits(Gap));
        var y = slot == 0 ? 0 : slot >= _cards.Count ? _cards[^1].Bottom - thick : _cards[slot].Top - gap / 2 - thick / 2;
        _line.SetBounds(0, y, ClientSize.Width, thick);
        _line.Visible = true;
        _line.BringToFront();
    }

    /// <summary>The mouse button is let go: the card goes where the line is.</summary>
    private void Drop(InstanceCard card)
    {
        var (dragged, slot, from) = (_dragging && _held == card, _slot, _cards.IndexOf(card));
        // The click that ends a drag opens nothing: Click comes before this, while it is still being dragged.
        Release();
        if (!dragged || slot < 0 || slot == from || slot == from + 1) return;
        MoveRequested?.Invoke(card.Instance, slot > from ? slot - 1 : slot);
    }

    internal void DropNow(InstanceCard card) => Drop(card);

    /// <summary>For a test: the card is held long enough to be dragged.</summary>
    internal void HoldNow(InstanceCard card, Point onScreen)
    {
        Hold(card, onScreen);
        _hold.Stop();
        _armed = _held != null;
    }

    /// <summary>The line is where a card would go, or not shown.</summary>
    internal (bool Shown, int Slot) LineNow => (_line.Visible, _slot);

    private void Release()
    {
        _hold.Stop();
        if (_held is { IsDisposed: false } card) card.Cursor = card.IsOpen ? Cursors.Default : Cursors.Hand;
        (_held, _armed, _dragging, _slot) = (null, false, false, -1);
        _line.Visible = false;
    }

    internal IReadOnlyList<InstanceCard> Cards => _cards;

    /// <summary>The square of an instance, to open the colours under.</summary>
    public Control? SwatchOf(Instance instance) => _cards.Find(c => c.Instance == instance)?.Swatch;

    public override Size GetPreferredSize(Size proposedSize) =>
        new(LogicalToDeviceUnits(500), _cards.Count * LogicalToDeviceUnits(InstanceCard.CardHeight) + Math.Max(0, _cards.Count - 1) * LogicalToDeviceUnits(Gap));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var height = LogicalToDeviceUnits(InstanceCard.CardHeight);
        for (var i = 0; i < _cards.Count; i++) _cards[i].SetBounds(0, i * (height + LogicalToDeviceUnits(Gap)), ClientSize.Width, height);
    }
}

internal sealed partial class InstanceCard : Control
{
    [System.Text.RegularExpressions.GeneratedRegex(@"\s*\([^()]*\)")]
    private static partial System.Text.RegularExpressions.Regex Brackets();

    public const int CardHeight = 98;
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    private InstanceInfo? _info;
    private bool _hover;
    private readonly ToolTip _tip = Ore.NewToolTip();
    private readonly ToolTip _buttonTip = Ore.NewToolTip(); // of its own, so the tips of the texts don't take those of the buttons away
    private readonly List<(Rectangle Area, string Text)> _cut = []; // texts that didn't fit, as painted last
    private string? _tipText;

    /// <summary>It is the one the pages show. A click on any other card switches to that.</summary>
    public bool IsOpen => _info?.IsOpen == true;

    public Instance Instance { get; }

    /// <summary>It is the only card: there is no other instance to tell it from, so it doesn't say that it is the selected one.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Alone { get; set { if (field == value) return; field = value; Sort.Visible = !value; PerformLayout(); Invalidate(); } } = true;
    public ColourSwatch Swatch { get; } = new();
    public OreButton Start { get; } = new() { Text = T("Start"), AutoSize = true, Kind = ButtonKind.Primary };
    public OreButton Stop { get; } = new() { Text = T("Stop"), AutoSize = true, Kind = ButtonKind.Destructive, Visible = false };
    public OreButton Restart { get; } = new() { Picture = OreIcons.Again, Size = new Size(28, 28), Visible = false };

    /// <summary>A small button for each page of the instance, with the picture the page has in the sidebar and in that order.</summary>
    public IReadOnlyList<(InstancePage Page, OreButton Button)> PageButtons { get; } = [.. Enum.GetValues<InstancePage>().Select(page => (page, Small(PictureOf(page))))];

    /// <summary>
    /// "+ Tools" before restart and Start or Stop, at the end of the first line: unfolds the page buttons to its left, and
    /// as "- Tools" folds them in to the right again. While they are unfolded the name has all the room that is left, so they don't cut it short. They start folded in. As slim as the small buttons.
    /// </summary>
    public OreButton ToolsButton { get; } = new() { Picture = OreIcons.Wrench, PictureLast = true, Size = new Size(28, 28) };

    /// <summary>A page of the instance was chosen with its button.</summary>
    public event Action<InstancePage>? PageChosen;

    /// <summary>The page buttons are folded in: only <see cref="ToolsButton"/> is there.</summary>
    public bool Folded { get; private set; } = true;

    private static string ToolsText(bool folded) => (folded ? "+ " : "- ") + T("Tools");

    private static string[] PictureOf(InstancePage page) => page switch
    {
        InstancePage.Console => OreIcons.Console, InstancePage.Worlds => OreIcons.Worlds, InstancePage.GameRules => OreIcons.GameRules, InstancePage.Permissions => OreIcons.Permissions,
        InstancePage.Addons => OreIcons.Addons, InstancePage.Network => OreIcons.Network, InstancePage.Backups => OreIcons.Backups, InstancePage.Metrics => OreIcons.Performance,
        _ => OreIcons.Logs,
    };

    private static OreButton Small(string[] picture) => new() { Picture = picture, Size = new Size(28, 28) };

    /// <summary>What the page is called, as in the sidebar.</summary>
    public static string TitleOf(InstancePage page) => page switch
    {
        InstancePage.Console => T("Console"), InstancePage.Worlds => T("Worlds"), InstancePage.GameRules => T("Game Rules"), InstancePage.Permissions => T("Permissions"),
        InstancePage.Addons => T("Add-ons"), InstancePage.Network => T("Network Settings"), InstancePage.Backups => T("Backups"), InstancePage.Metrics => T("Server Metrics"),
        _ => T("Logs"),
    };
    public OreButton UpdateButton { get; } = new() { AutoSize = true, Kind = ButtonKind.Notice, Visible = false };

    /// <summary>A pencil before the name, after the colour. It has no text, so it is as narrow in every language and takes no room from the buttons.</summary>
    public OreButton RenameButton { get; } = new() { Picture = OreIcons.Pencil, Size = new Size(28, 28) };

    /// <summary>Moves it up or down in the list. Not there while it is the only card.</summary>
    public SortButtons Sort { get; } = new() { Visible = false };

    public InstanceCard(Instance instance)
    {
        Instance = instance;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Grouping;
        Controls.AddRange([Sort, Swatch, RenameButton, UpdateButton, .. PageButtons.Select(p => p.Button), ToolsButton, Restart, Start, Stop]);
        ToolsButton.Click += (_, _) => FoldPages(!Folded);
        foreach (Control control in Controls)
        {
            control.MouseEnter += (_, _) => Hover();
            control.MouseLeave += (_, _) => Hover();
        }
        foreach (var (_, button) in PageButtons) button.Visible = false;
        foreach (var (page, button) in PageButtons) button.Click += (_, _) => PageChosen?.Invoke(page);
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    private static string CurrentText => T("Currently Selected Instance");

    public void Show(InstanceInfo info)
    {
        if (info == _info) return;
        _info = info;
        Swatch.Colour = info.Colour;
        var name = info.Name;
        Swatch.AccessibleName = T($"Colour of {name}");
        Start.AccessibleName = T($"Start {name}");
        Stop.AccessibleName = T($"Stop {name}");
        Restart.AccessibleName = T($"Restart {name}");
        foreach (var (page, button) in PageButtons)
        {
            button.AccessibleName = $"{TitleOf(page)}: {name}";
            _buttonTip.SetToolTip(button, TitleOf(page));
        }
        ShowTools();
        RenameButton.AccessibleName = T($"Rename {name}");
        Sort.AccessibleName = T($"Move {name} up or down");
        _buttonTip.SetToolTip(Sort, T("Move up or down. A card can also be dragged to its place."));
        _buttonTip.SetToolTip(RenameButton, T("Rename…"));
        _buttonTip.SetToolTip(Swatch, Swatch.AccessibleName);
        _buttonTip.SetToolTip(Restart, T("Restart"));
        // While it starts, Start stays where it is: grey, with the moving dots. Stop comes once the server is up.
        Start.Visible = !info.Running || info.Starting;
        Stop.Visible = info.Running && !info.Starting;
        Start.Busy = info.Starting;
        Start.Enabled = info.CanStart || info.Starting;
        Stop.Enabled = info.CanStop;
        Restart.Visible = (info.Running && info.Process != null && info.CanRestart) || info.Restarting;
        Restart.Enabled = info.CanRestart;
        Cursor = info.IsOpen ? Cursors.Default : Cursors.Hand;
        foreach (Control control in Controls) if (control is not ColourSwatch) control.Cursor = Cursors.Hand;
        if (info.Update is { } version)
        {
            UpdateButton.Text = T($"Update to {version}");
            UpdateButton.AccessibleName = T($"Update {name} to {version}");
        }
        UpdateButton.Visible = info.Update != null;
        UpdateButton.Enabled = info.CanUpdate;
        AccessibleName = $"{name}. {info.State}. {T("World")}: {info.World}. TCP {info.Tcp}. UDP {info.Udp}. {info.Tags}";
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Sort.SetBounds(U(8), U(10), U(22), U(28));
        Swatch.SetBounds(U(12) + SortRoom, U(14), U(20), U(20));
        // Start or Stop at the end of the first line, with the notice about an update before it.
        var start = Math.Max(Start.PreferredSize.Width, Stop.PreferredSize.Width);
        Start.SetBounds(Width - U(12) - start, U(9), start, U(32));
        Stop.SetBounds(Width - U(12) - start, U(9), start, U(32));
        // Before it, from the right: restart while it runs, Tools, and the page buttons that Tools unfolds to its left.
        var x = Start.Left - U(10);
        if (HasRestart) Restart.SetBounds(x -= U(28), U(11), U(28), U(28));
        if (HasRestart) x -= U(4);
        ToolsButton.SetBounds(x -= ToolsWidth, U(11), ToolsWidth, U(28));
        if (!Folded)
            foreach (var (_, button) in PageButtons.Reverse())
                button.SetBounds(x -= U(28 + 4), U(11), U(28), U(28));
        // The notice about an update comes before them all.
        var update = UpdateButton.PreferredSize.Width;
        UpdateButton.SetBounds(GroupLeft - U(10) - update, U(9), update, U(32));
        if (_info == null) return;
        // The pencil follows the colour, before the name.
        RenameButton.SetBounds(U(38) + SortRoom, U(10), U(28), U(28));
    }

    /// <summary>The server runs and can be started again: its button stands before Stop.</summary>
    private bool HasRestart => Restart.Visible || _info is { Running: true, Process: not null, CanRestart: true } or { Restarting: true };

    /// <summary>Where the buttons before Start or Stop begin: restart, Tools and the page buttons while unfolded.</summary>
    private int GroupLeft => Start.Left - U(10) - (HasRestart ? U(28 + 4) : 0) - ToolsWidth - (Folded ? 0 : PageButtons.Count * U(28 + 4));

    /// <summary>Wide enough for the text with either sign, so it doesn't change with a click.</summary>
    private int ToolsWidth
    {
        get
        {
            // The text, with room around it; then the wrench, drawn in whole pixels of its own, so it can be larger than 16 units.
            var picture = OreIcons.Size * Math.Max(1, (int)Math.Round(U(OreIcons.Size) / (double)OreIcons.Size));
            return U(8) + picture + U(4) + Math.Max(WidthOf(ToolsText(true), ToolsButton.Font), WidthOf(ToolsText(false), ToolsButton.Font)) + U(14);
        }
    }

    /// <summary>Where the name begins: after the colour and the pencil.</summary>
    private int NameLeft => U(38 + 28 + 6) + SortRoom;

    /// <summary>The room the arrows take at the start of the first line, while there are several cards.</summary>
    private int SortRoom => Alone ? 0 : U(22 + 6);

    /// <summary>The text, name and tip of Tools, for whether the page buttons are folded in.</summary>
    private void ShowTools()
    {
        ToolsButton.Text = ToolsText(Folded);
        var does = Folded ? T("Show Tools") : T("Hide Tools");
        ToolsButton.AccessibleName = $"{does}: {_info?.Name}";
        _buttonTip.SetToolTip(ToolsButton, does);
    }

    /// <summary>Unfolds the page buttons to the left of Tools, or folds them in to the right again.</summary>
    private void FoldPages(bool fold)
    {
        Folded = fold;
        foreach (var (_, button) in PageButtons) button.Visible = !fold;
        ShowTools();
        PerformLayout();
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { Hover(); base.OnMouseEnter(e); }

    protected override void OnMouseLeave(EventArgs e)
    {
        Hover();
        Tip(null);
        base.OnMouseLeave(e);
    }

    /// <summary>
    /// The mouse is over the card, its buttons included: going from the card onto one of them leaves the card as Windows
    /// sees it, and without this the card would lose its hover colour and get it back, which flickers.
    /// </summary>
    private void Hover()
    {
        var hover = IsHandleCreated && ClientRectangle.Contains(PointToClient(Cursor.Position));
        if (hover == _hover) return;
        _hover = hover;
        Invalidate();
    }


    /// <summary>A text that is cut off is shown whole while the mouse rests on it.</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Tip(_cut.FirstOrDefault(c => c.Area.Contains(e.Location)).Text);
        base.OnMouseMove(e);
    }

    private void Tip(string? text)
    {
        if (text == _tipText) return;
        _tipText = text;
        _tip.SetToolTip(this, text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
            _buttonTip.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Where the first line ends, before the notice about updates, and how wide the name is on it.</summary>
    private (int Right, int NameWidth) NameLine()
    {
        var right = GroupLeft - U(12);
        if (_info is not { } info) return (right, 0);
        if (info.Update != null) right = UpdateButton.Left - U(8);
        else if (info.UpToDate) right -= TextRenderer.MeasureText(T("Up to date"), Ore.Body, Size.Empty, TextFormatFlags.SingleLine).Width + U(4) + U(8);
        var x = NameLeft;
        var room = right - x - U(6);
        var wanted = TextRenderer.MeasureText(info.Name, Ore.Heading, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + U(2);
        // Unfolded, the page buttons have taken much of the line: the name gets all that is left, before the labels after it.
        if (!Folded) return (right, Math.Min(wanted, Math.Max(U(80), room)));
        return (right, Math.Min(wanted, Math.Max(U(80), Math.Max(room * 2 / 3, info.IsOpen && !Alone ? room - U(8) - Chip.WidthOf(CurrentText, U, Ore.Body) : 0))));
    }

    private static int WidthOf(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

    /// <summary>
    /// The widths of the columns: each gets what its title and value need, and what is left over is shared out. If there isn't
    /// room for all, the short ones still get theirs, and the long ones share the rest.
    /// </summary>
    internal static int[] ColumnWidths(IReadOnlyList<(int Need, int Share)> columns, int width)
    {
        var widths = new int[columns.Count];
        var total = columns.Sum(c => c.Need);
        if (total <= width)
        {
            var extra = width - total;
            var shares = Math.Max(1, columns.Sum(c => c.Share));
            for (var i = 0; i < columns.Count; i++) widths[i] = columns[i].Need + extra * columns[i].Share / shares;
            return widths;
        }
        var left = width;
        var open = Enumerable.Range(0, columns.Count).OrderBy(i => columns[i].Need).ToList();
        while (open.Count > 0)
        {
            var fair = left / open.Count;
            var i = open[0];
            if (columns[i].Need > fair)
            {
                foreach (var j in open) widths[j] = fair;
                break;
            }
            widths[i] = columns[i].Need;
            left -= columns[i].Need;
            open.RemoveAt(0);
        }
        return widths;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = ClientRectangle;
        Ore.Fill(g, _hover && !IsOpen ? Ore.PanelDark : Ore.FieldShade, r);
        if (_info is not { } info) return;
        Ore.Fill(g, info.Colour, r.X, r.Y, r.Width, U(4));
        Ore.Frame(g, Ore.Outline, r, U(1));

        // Name, what it is and its labels on the first line; the state at the end of it.
        var edge = Width - U(12);
        var right = GroupLeft - U(12);
        if (info.Update != null) right = UpdateButton.Left - U(8);
        else if (info.UpToDate)
        {
            var told = T("Up to date");
            var size = TextRenderer.MeasureText(told, Ore.Body, Size.Empty, TextFormatFlags.SingleLine).Width + U(4);
            Ore.DrawText(g, told, Ore.Body, new Rectangle(right - size, U(10), size, U(28)), Ore.Green, Line | TextFormatFlags.Right);
            right -= size + U(8);
        }
        (right, var nameWidth) = NameLine();
        var x = NameLeft;
        _cut.Clear();
        var nameArea = new Rectangle(x, U(10), nameWidth, U(28));
        Ore.DrawText(g, info.Name, Ore.Heading, nameArea, Ore.Text, Line);
        x += nameWidth + U(8);
        if (info.IsOpen && !Alone) x = Chip.Paint(g, CurrentText, Ore.PanelLight, Ore.Text, x, U(15), right, U, Ore.Body) + U(6);
        var hidden = false;
        foreach (var tag in info.Instance.Tags)
        {
            var end = Chip.Paint(g, tag, Ore.Panel, Ore.Muted, x, U(15), right, U);
            hidden |= end == x;
            x = end + U(6);
        }
        if (hidden || WidthOf(info.Name, Ore.Heading) > nameWidth)
            _cut.Add((new Rectangle(nameArea.X, nameArea.Y, Math.Max(nameArea.Width, right - nameArea.X), nameArea.Height),
                hidden ? info.Name + "\n" + string.Join("  ·  ", info.Instance.Tags) : info.Name));

        // What it does, below: each under its name, over the whole width.
        x = U(12);
        string Or(string? value) => value is { Length: > 0 } ? value : "—";
        var columns = new[]
        {
            (T("Status"), info.State, info.StateColour, 30), (T("Players"), info.Running ? Or(info.Players) : "—", Ore.Text, 10), (T("World"), info.World, Ore.Text, 24),
            (T("Version"), Or(info.Version), Ore.Text, 12), (T("Auto start"), info.StartOnLaunch ? T("On") : T("Off"), info.StartOnLaunch ? Ore.Green : Ore.Muted, 8),
            ("TCP", info.Tcp, Ore.Text, 6), ("UDP", info.Udp, Ore.Text, 10),
        };
        var widths = ColumnWidths([.. columns.Select(c => (Math.Max(WidthOf(c.Item1, Ore.Label), WidthOf(c.Item2, Ore.BodyBold)) + U(12), c.Item4))], edge - x);
        for (var i = 0; i < columns.Length; i++)
        {
            var (title, value, colour, _) = columns[i];
            var w = widths[i];
            var shown = value;
            // A state that is too long loses what is in brackets first, such as the number of the process: the players are worth more.
            if (WidthOf(shown, Ore.BodyBold) > w - U(8) && Brackets().Replace(shown, "") is var shorter && shorter != shown) shown = shorter;
            Ore.DrawText(g, title, Ore.Label, new Rectangle(x, U(48), w - U(8), U(18)), Ore.Muted, Line);
            Ore.DrawText(g, shown, Ore.BodyBold, new Rectangle(x, U(66), w - U(8), U(22)), colour, Line);
            if (WidthOf(value, Ore.BodyBold) > w - U(8) || WidthOf(title, Ore.Label) > w - U(8)) _cut.Add((new Rectangle(x, U(46), w, U(44)), $"{title}: {value}"));
            x += w;
        }
    }
}

/// <summary>A label on a small block, as drawn after the name of an instance.</summary>
internal static class Chip
{
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;

    public static int WidthOf(string text, Func<int, int> u, Font? font = null) => TextRenderer.MeasureText(text, font ?? Ore.Label, Size.Empty, Line).Width + u(6);

    /// <summary>Draws it if it fits before <paramref name="right"/>. Returns where it ends.</summary>
    /// <param name="longFont">For a long text: a narrower font, and the text is cut off instead if it doesn't fit.</param>
    public static int Paint(Graphics g, string text, Color back, Color fore, int x, int y, int right, Func<int, int> u, Font? longFont = null)
    {
        var r = new Rectangle(x, y, WidthOf(text, u, longFont), u(20));
        if (longFont != null && r.Right > right && right - x >= u(60)) r.Width = right - x;
        if (r.Right > right) return x;
        Ore.Fill(g, back, r);
        Ore.Frame(g, Ore.Outline, r, u(1));
        Ore.DrawText(g, text, longFont ?? Ore.Label, r, fore, Line | TextFormatFlags.EndEllipsis);
        return r.Right;
    }
}

/// <summary>The square in the colour of an instance. A click lets the user choose another one.</summary>
internal sealed class ColourSwatch : Button
{
    private Color _colour;

    public ColourSwatch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat; // dark mode has Windows draw the standard style itself
        Size = new Size(20, 20);
        Cursor = Cursors.Hand;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Colour
    {
        get => _colour;
        set { _colour = value; Invalidate(); }
    }

    /// <summary>The chosen one of the palette.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Chosen { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Math.Max(1, LogicalToDeviceUnits(1));
        Ore.Fill(e.Graphics, Parent is InstanceCard ? Ore.FieldShade : Parent?.BackColor ?? Ore.Panel, ClientRectangle);
        InstanceColours.Paint(e.Graphics, _colour, Rectangle.Inflate(ClientRectangle, -2 * t, -2 * t), t);
        if (Focused && ShowFocusCues || Chosen) Ore.Frame(e.Graphics, Ore.Green, ClientRectangle, 2 * t);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>The 16 colours in two rows. It opens under a square and closes with a click.</summary>
internal sealed class ColourPalette : ToolStripDropDown
{
    public ColourPalette(int chosen, Action<int> choose, int dpi)
    {
        int U(int units) => units * dpi / 96;
        var panel = new Panel { BackColor = Ore.Panel, Size = new Size(U(8 * 30 + 12), U(2 * 30 + 12)), AccessibleName = T("Colours") };
        for (var i = 0; i < InstanceColours.Shown.Length; i++)
        {
            var colour = InstanceColours.Shown[i];
            var swatch = new ColourSwatch
            {
                Colour = InstanceColours.All[colour],
                Chosen = colour == chosen,
                AccessibleName = InstanceColours.NameOf(colour),
                Bounds = new Rectangle(U(6 + i % 8 * 30 + 2), U(6 + i / 8 * 30 + 2), U(26), U(26)),
                TabIndex = i,
            };
            swatch.Click += (_, _) =>
            {
                Close(ToolStripDropDownCloseReason.ItemClicked);
                choose(colour);
            };
            panel.Controls.Add(swatch);
        }
        Padding = new Padding(1);
        BackColor = Ore.Outline;
        Items.Add(new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = panel.Size });
    }

    /// <summary>Opens it under a control.</summary>
    public static void Open(Control under, int chosen, Action<int> choose, Rectangle? at = null)
    {
        var palette = new ColourPalette(chosen, choose, under.DeviceDpi);
        palette.Closed += (_, _) => under.BeginInvoke(palette.Dispose);
        var place = at ?? under.ClientRectangle;
        palette.Show(under, new Point(place.Left, place.Bottom + 2));
    }
}
