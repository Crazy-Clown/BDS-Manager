namespace BdsManager;

/// <summary>One instance in the list of Server Actions: its colour, its state, whether it starts automatically, and Start or Stop.</summary>
internal sealed class ServerActionRow : Control
{
    public const int RowHeight = 62;
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    private InstanceInfo? _info;
    private bool _showing;

    public Instance Instance { get; }
    public OreButton Start { get; } = new() { Text = T("Start"), AutoSize = true, Kind = ButtonKind.Primary };
    public OreButton Stop { get; } = new() { Text = T("Stop"), AutoSize = true, Kind = ButtonKind.Destructive, Visible = false };
    public OreCheckBox AutoStart { get; } = new() { Text = T("Auto start"), AutoSize = true, Switch = true };
    /// <summary>The same restart button as on the instance's card in Instance Management: only while its server runs.</summary>
    public OreButton Restart { get; } = new() { Picture = OreIcons.Again, Size = new Size(28, 28), Visible = false };
    private readonly ToolTip _tip = new();

    public event Action<bool>? AutoStartChanged;

    public ServerActionRow(Instance instance)
    {
        Instance = instance;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Grouping;
        BackColor = Ore.FieldShade;
        ForeColor = Ore.Text;
        AutoStart.CheckedChanged += (_, _) => { if (!_showing) AutoStartChanged?.Invoke(AutoStart.Checked); };
        Controls.AddRange([AutoStart, Restart, Start, Stop]);
        _tip.SetToolTip(Restart, T("Restart"));
        Disposed += (_, _) => _tip.Dispose();
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    public void Show(InstanceInfo info)
    {
        if (info == _info) return;
        _info = info;
        _showing = true;
        AutoStart.Checked = info.StartOnLaunch; // "Auto Start Instance on BDS Manager Launch"
        _showing = false;
        var name = info.Name;
        Start.AccessibleName = T($"Start {name}");
        Stop.AccessibleName = T($"Stop {name}");
        AutoStart.AccessibleName = T($"Start {name} automatically");
        Restart.AccessibleName = T($"Restart {name}");
        Restart.Visible = (info.Running && info.Process != null && info.CanRestart) || info.Restarting; // stays, greyed out, while it restarts
        Restart.Enabled = info.CanRestart;
        // The focus stays on the button when Start becomes Stop.
        var (shown, hidden) = info.Running && !info.Starting ? (Stop, Start) : (Start, Stop); // Start stays, with the dots, while it starts
        // While it starts, and from a click on restart until it is up again, the button that is shown has the moving dots.
        var busy = info.Starting || info.Restarting;
        shown.BusyText = info.Restarting ? T("Restarting the server…") : T("Starting…");
        hidden.Busy = false;
        shown.Busy = busy;
        Start.Enabled = info.CanStart || (busy && shown == Start);
        Stop.Enabled = info.CanStop || (busy && shown == Stop);
        var focused = hidden.Focused;
        shown.Visible = true;
        if (focused) shown.Focus();
        hidden.Visible = false;
        AccessibleName = $"{name}. {info.State}. {T("World")}: {info.World}";
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var width = Math.Max(Start.PreferredSize.Width, Stop.PreferredSize.Width);
        var height = Start.PreferredSize.Height;
        foreach (var button in new[] { Start, Stop }) button.SetBounds(Width - U(12) - width, (Height - height) / 2, width, height);
        // Restart is left of Stop. Its place is kept while the server is stopped, so Auto start doesn't move when it starts.
        Restart.SetBounds(Start.Left - U(8) - U(28), (Height - U(28)) / 2, U(28), U(28));
        var auto = AutoStart.PreferredSize;
        AutoStart.SetBounds(Restart.Left - U(14) - auto.Width, (Height - auto.Height) / 2, auto.Width, auto.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ore.Fill(g, BackColor, ClientRectangle);
        if (_info is not { } info) return;
        Ore.Fill(g, info.Colour, 0, 0, U(8), Height);
        Ore.Frame(g, Ore.Outline, ClientRectangle, U(1));
        InstanceColours.Paint(g, info.Colour, new Rectangle(U(18), U(12), U(16), U(16)), U(1));
        var right = AutoStart.Left - U(10);
        Ore.DrawText(g, info.Name, Ore.Heading, new Rectangle(U(42), U(7), right - U(42), U(26)), Ore.Text, Line);
        var players = info.Players;
        var state = info.Running && players != null ? $"{info.State}  ·  {T($"Players: {players}")}" : info.State;
        Ore.DrawText(g, state, Ore.BodyBold, new Rectangle(U(18), U(34), right - U(18), U(22)), info.StateColour, Line);
    }
}

/// <summary>
/// What the Server Actions button opens: all instances, running or not, each with Start or Stop and the switch for starting
/// it automatically; on top of them, buttons for all at once.
/// </summary>
internal sealed class ServerActionsPopup : ToolStripDropDown
{
    private const int RowWidth = 610, Edge = 12, Gap = 6, MostRows = 8;
    private readonly int _dpi;
    private readonly Panel _panel = new() { BackColor = Ore.Panel, ForeColor = Ore.Text };
    private readonly Panel _list = new() { BackColor = Ore.Panel, AutoScroll = true, AccessibleName = T("Instances") };
    private readonly Label _title = new() { Text = T("Server Actions"), Font = Ore.Title, AutoSize = true, UseMnemonic = false };
    private readonly Label _count = new() { Font = Ore.BodyBold, AutoSize = true, UseMnemonic = false };
    private readonly OreButton _restartAll = new() { Text = T("Restart All"), AutoSize = true };
    private readonly OreButton _startAll = new() { Text = T("Start All"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _stopAll = new() { Text = T("Stop All"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly Label _about = new()
    {
        Text = T("Auto start: BDS Manager starts the server of the instance each time BDS Manager is opened."),
        ForeColor = Ore.Muted, AutoSize = true, UseMnemonic = false,
    };
    private readonly OreCheckBox _windows = new() { Text = T("Start BDS Manager when you sign in to Windows"), AutoSize = true, Switch = true };
    private readonly List<ServerActionRow> _rows = [];
    private readonly ToolStripControlHost _host;
    private bool _showing;

    public event Action<Instance>? StartClicked, StopClicked, RestartClicked;
    public event Action<Instance, bool>? AutoStartChanged;
    public event Action? StartAllClicked, StopAllClicked, RestartAllClicked;
    public event Action<bool>? WindowsStartChanged;

    public ServerActionsPopup(int dpi)
    {
        _dpi = dpi;
        AccessibleName = _panel.AccessibleName = T("Server Actions");
        _panel.Controls.AddRange([_title, _count, _restartAll, _startAll, _stopAll, _list, _about, _windows]);
        _restartAll.Click += (_, _) => RestartAllClicked?.Invoke();
        _startAll.Click += (_, _) => StartAllClicked?.Invoke();
        _stopAll.Click += (_, _) => StopAllClicked?.Invoke();
        _windows.CheckedChanged += (_, _) => { if (!_showing) WindowsStartChanged?.Invoke(_windows.Checked); };
        Padding = new Padding(1);
        BackColor = Ore.Outline;
        _host = new ToolStripControlHost(_panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
        Items.Add(_host);
    }

    private int U(int units) => units * _dpi / 96;

    public void Show(IReadOnlyList<InstanceInfo> all, bool windowsStart)
    {
        if (!_rows.Select(r => r.Instance).SequenceEqual(all.Select(i => i.Instance))) Build(all);
        for (var i = 0; i < all.Count; i++) _rows[i].Show(all[i]);
        var running = all.Count(i => i.Running);
        _count.Text = T($"{running} of {all.Count} running");
        _count.ForeColor = running > 0 ? Ore.Green : Ore.Muted;
        _startAll.Enabled = all.Any(i => i.CanStart);
        _stopAll.Enabled = all.Any(i => i.CanStop);
        _restartAll.Enabled = all.Any(i => i.Running && i.Process != null && i.CanRestart);
        _showing = true;
        _windows.Checked = windowsStart;
        _showing = false;
    }

    private void Build(IReadOnlyList<InstanceInfo> all)
    {
        foreach (var row in _rows) row.Dispose();
        _rows.Clear();
        // As wide as the title, the count and the three buttons need, and at least as wide as a row is meant to be.
        var (stop, start, restart) = (_stopAll.PreferredSize, _startAll.PreferredSize, _restartAll.PreferredSize);
        var counted = TextRenderer.MeasureText(T($"{99} of {99} running"), _count.Font).Width;
        var width = Math.Max(U(RowWidth), U(-2) + _title.PreferredSize.Width + U(12) + counted + U(16) + restart.Width + start.Width + stop.Width + 2 * U(8));
        var scrolls = all.Count > MostRows;
        _list.AutoScrollPosition = Point.Empty;
        for (var i = 0; i < all.Count; i++)
        {
            var instance = all[i].Instance;
            var row = new ServerActionRow(instance) { TabIndex = i, Bounds = new Rectangle(0, i * U(ServerActionRow.RowHeight + Gap), width - (scrolls ? U(20) : 0), U(ServerActionRow.RowHeight)) };
            row.Start.Click += (_, _) => StartClicked?.Invoke(instance);
            row.Stop.Click += (_, _) => StopClicked?.Invoke(instance);
            row.Restart.Click += (_, _) => RestartClicked?.Invoke(instance);
            row.AutoStartChanged += on => AutoStartChanged?.Invoke(instance, on);
            _rows.Add(row);
            _list.Controls.Add(row);
        }

        // From the right: Stop All, Start All, Restart All.
        _stopAll.SetBounds(U(Edge) + width - stop.Width, U(Edge), stop.Width, stop.Height);
        _startAll.SetBounds(_stopAll.Left - U(8) - start.Width, U(Edge), start.Width, start.Height);
        _restartAll.SetBounds(_startAll.Left - U(8) - restart.Width, U(Edge), restart.Width, restart.Height);
        _title.Location = new Point(U(Edge - 2), U(Edge) + (stop.Height - _title.PreferredSize.Height) / 2);
        _count.Location = new Point(_title.Left + _title.PreferredSize.Width + U(12), U(Edge) + (stop.Height - _count.PreferredSize.Height) / 2);
        var rows = Math.Min(all.Count, MostRows);
        _list.SetBounds(U(Edge), U(Edge) + stop.Height + U(10), width, rows * U(ServerActionRow.RowHeight + Gap));
        _about.MaximumSize = new Size(width, 0);
        _about.Location = new Point(U(Edge - 2), _list.Bottom + U(4));
        _windows.Location = new Point(U(Edge), _about.Top + _about.PreferredSize.Height + U(8));
        _windows.Size = _windows.PreferredSize;
        _host.Size = _panel.Size = new Size(width + U(2 * Edge), _windows.Bottom + U(Edge));
        _host.Size = _panel.Size;
    }
}
