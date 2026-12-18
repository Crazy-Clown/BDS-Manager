using System.Diagnostics;

namespace BdsManager;

// "Router configuration requirements" on the Network Settings page: the ports to forward and how, guides for those who never
// did it, and what to be careful with.
public sealed partial class MainForm
{
    private const string RouterGuides = "https://portforward.com/";
    private const string PortForwardingSteps = "https://www.wikihow.com/Set-Up-Port-Forwarding-on-a-Router";

    private readonly FactTiles _routerFacts = new();
    private readonly Label _routerStepOpen = StepText(), _routerStepFind = StepText(), _routerStepRule = StepText(), _routerStepPlayers = StepText();
    private readonly OreButton _routerPageButton = new() { Text = T("Open Router Page"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _routerGuidesButton = new() { Text = T("Guides by Router Model"), AutoSize = true };
    private readonly OreButton _routerStepsButton = new() { Text = T("Step-by-Step Guide"), AutoSize = true };
    private readonly ToolTip _routerTips = Ore.NewToolTip();
    private string? _routerAddress;

    private static Label StepText() => new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 7, 3, 5) };

    private OreSection? _routerSection;

    private OreSection BuildRouterGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_routerFacts);

        var steps = TwoColumns();
        Label[] texts = [_routerStepOpen, _routerStepFind, _routerStepRule, _routerStepPlayers];
        for (var i = 0; i < texts.Length; i++)
        {
            steps.Controls.Add(new StepNumber(i + 1), 0, i);
            steps.Controls.Add(texts[i], 1, i);
        }
        grid.Controls.Add(steps);

        grid.Controls.Add(new Label { Text = T("Never done this before? These pages help:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(4, 12, 4, 4) });
        var links = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        links.Controls.AddRange([_routerPageButton, _routerGuidesButton, _routerStepsButton]);
        grid.Controls.Add(links);
        _routerPageButton.Click += (_, _) => { if (_routerAddress is { } address) OpenWebPage($"http://{address}/"); };
        _routerGuidesButton.Click += (_, _) => OpenWebPage(RouterGuides);
        _routerStepsButton.Click += (_, _) => OpenWebPage(PortForwardingSteps);
        _routerTips.SetToolTip(_routerGuidesButton, RouterGuides);
        _routerTips.SetToolTip(_routerStepsButton, PortForwardingSteps);

        var careful = TwoColumns();
        careful.BackColor = Ore.FieldShade;
        careful.Padding = new Padding(14, 8, 10, 8);
        careful.Margin = new Padding(4, 14, 4, 4);
        careful.Controls.Add(new Label { Text = "⚠", AutoSize = true, Font = Ore.Title, ForeColor = Ore.Orange, Margin = new Padding(0, 2, 8, 0) }, 0, 0);
        var words = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        words.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var warnings = new[]
        {
            new Label { Text = T("Be careful with your router's rules"), AutoSize = true, Font = Ore.Label, ForeColor = Ore.Orange, Margin = new Padding(3, 4, 3, 4) },
            new Label { Text = T("An open port can be reached by anyone on the internet, and a wrong rule can expose this PC or other devices on your network without you noticing. Forward only the ports shown here, only to this PC, and don't use the DMZ setting."), AutoSize = true, Margin = new Padding(3, 2, 3, 4) },
            new Label { Text = T("If you aren't sure, ask someone who knows about networks to do this for you, or to check it afterwards."), AutoSize = true, Margin = new Padding(3, 2, 3, 4) },
        };
        foreach (var label in warnings) words.Controls.Add(label);
        careful.Controls.Add(words, 1, 0);
        careful.Paint += (_, e) =>
        {
            Ore.Frame(e.Graphics, Ore.Outline, careful.ClientRectangle, LogicalToDeviceUnits(1));
            Ore.Fill(e.Graphics, Ore.Orange, 0, 0, LogicalToDeviceUnits(4), careful.Height);
        };
        careful.Layout += (_, _) =>
        {
            var width = careful.ClientSize.Width - careful.Padding.Horizontal - LogicalToDeviceUnits(50);
            foreach (var label in warnings)
                if (width > 100 && label.MaximumSize.Width != width) label.MaximumSize = new Size(width, 0);
        };
        grid.Controls.Add(careful);
        return _routerSection = Foldable("network-router", Group(T("Router configuration requirements"), grid), OreIcons.Router, openAtFirst: true);
    }

    private static TableLayoutPanel TwoColumns()
    {
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.SizeChanged += (_, _) => FitAboutValues(grid);
        grid.Layout += (_, _) => FitAboutValues(grid);
        return grid;
    }

    private void OpenWebPage(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { Error(T($"Windows could not open the page.\n\n{ex.Message}")); }
    }

    /// <summary>Fills the box in for the ports and addresses in use.</summary>
    private void ShowRouterSteps(bool isIPv6, string tcp, string? udp, string? localUdp, string pcAddress, string? publicIp)
    {
        _routerAddress = AdapterHere != null ? AdapterOf()?.Gateway : NetworkInfo.Gateway()?.ToString();
        _routerPageButton.Enabled = _routerAddress != null;
        _routerTips.SetToolTip(_routerPageButton, _routerAddress == null ? "" : $"http://{_routerAddress}/");
        var sameLocal = string.IsNullOrEmpty(localUdp) || localUdp == udp;
        var address = string.IsNullOrEmpty(publicIp) ? T("<your public IP>") : publicIp;

        var facts = new List<(string, string, Color)> { (T("TCP port"), tcp, MetricsPanel.CpuColour) };
        if (!string.IsNullOrEmpty(udp)) facts.Add((T("UDP ports"), sameLocal ? udp : $"{udp} → {localUdp}", MetricsPanel.PlayersColour));
        if (!isIPv6) facts.Add((T("Forward to (this PC)"), pcAddress, MetricsPanel.ServerColour));
        facts.Add((T("Players connect to"), address, MetricsPanel.MemoryColour));
        if (AllInstances.Count < 2)
        {
            _routerFacts.PerLine = 0;
            _routerFacts.Set(facts);
        }

        _routerStepOpen.Text = _routerAddress is { } router
            ? T($"Open your router's page in a browser (probably http://{router}) and sign in. The password is often on a label on the router.")
            : T("Open your router's page in a browser and sign in. Its address and password are often on a label on the router.");
        _routerStepFind.Text = isIPv6 ? T("Find the IPv6 firewall. It is often under Security or Advanced.")
            : T("Find Port Forwarding. Some routers call it Virtual Server, NAT or Applications & Gaming, and it is often under Advanced.");
        var ports = string.IsNullOrEmpty(udp) ? "" : sameLocal ? T($" and UDP {udp}") : T($" and UDP {udp} (to local ports {localUdp})");
        if (AllInstances.Count < 2) _routerStepRule.Text = isIPv6
            ? T($"Allow TCP port {tcp}{ports} to this PC and save. (IPv6 is usually not forwarded: the address is the PC's own.)")
            : T($"Forward TCP port {tcp}{ports} to {pcAddress} and save.");
        if (AllInstances.Count < 2) _routerStepPlayers.Text = T($"Players then add a server with address {address} and port {tcp}. Most home internet connections change their public IP from time to time: if players can't connect, detect and apply it again.");
    }

    /// <summary>With several instances, the box has the ports and addresses of each: every one needs its own rules, and can have its own adapter.</summary>
    private void ShowRouterInstances(IReadOnlyList<InstanceInfo> all)
    {
        // No instance is open: there is nothing to forward yet, so it shows once one is created.
        if (_routerSection != null) _routerSection.Visible = _main.CurrentInstance != null;
        if (all.Count < 2) return;
        var targets = all.Select(i => (Info: i, Net: For(RunOf(i.Instance), () => (Pc: LocalIpHere ?? T("this PC"), Address: PublicIpHere() ?? T("<your public IP>"),
            Router: AdapterHere == null ? null : AdapterOf()?.Gateway)))).ToList();
        _routerFacts.PerLine = 3;
        _routerFacts.Set([.. targets.SelectMany(t => new[]
        {
            (t.Info.Name, $"TCP {t.Info.Tcp}" + (t.Info.Ports.Udp != null ? $"  ·  UDP {t.Info.Udp}" : ""), t.Info.Colour),
            (T("Forward to (private IP)"), t.Net.Pc, t.Info.Colour), (T("Players connect to (public IP)"), t.Net.Address, t.Info.Colour),
        })]);
        _routerStepRule.Text = T("Make rules for each instance that players join from the internet, to the private IP address behind its ports, and save:") + "\n" +
                               string.Join("\n", targets.Select(t => $"{t.Info.Name}: TCP {t.Info.Tcp}" + (t.Info.Ports.Udp != null ? $", UDP {t.Info.Udp}" : "") + $"  →  {t.Net.Pc}"));
        // An adapter in another network has its own router.
        foreach (var other in targets.Where(t => t.Net.Router != null && t.Net.Router != _routerAddress).GroupBy(t => t.Net.Router))
            _routerStepRule.Text += "\n" + T($"The rules of {string.Join(", ", other.Select(t => t.Info.Name))} belong in the router at http://{other.Key}.");
        _routerStepPlayers.Text = T("Players then add a server with the public IP address and the TCP port of the instance:") + "\n" +
                                  string.Join("\n", targets.Select(t => $"{t.Info.Name}: {t.Net.Address}, {t.Info.Tcp}")) + "\n" + T("Most home internet connections change their public IP from time to time: if players can't connect, detect and apply it again.");
    }

    /// <summary>A number on a small green block.</summary>
    private sealed class StepNumber : Control
    {
        private readonly int _number;

        public StepNumber(int number)
        {
            _number = number;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            Size = new Size(26, 26);
            Margin = new Padding(4, 4, 2, 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = LogicalToDeviceUnits(1);
            var face = Ore.Box(e.Graphics, ClientRectangle, Ore.GreenSkin, t, 2 * t);
            Ore.DrawText(e.Graphics, _number.ToString(), Ore.Number, face, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}

/// <summary>Cards in the style of Server Metrics, each with a name and a value. They share a line, or two if a value needs the room.</summary>
internal sealed class FactTiles : Control
{
    private const int TileHeight = 58, Gap = 8;
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    private IReadOnlyList<(string Name, string Value, Color Colour)> _facts = [];

    public FactTiles()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Dock = DockStyle.Fill;
        AutoSize = true; // as high as its rows
        Margin = new Padding(4);
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Set(IReadOnlyList<(string Name, string Value, Color Colour)> facts)
    {
        if (facts.SequenceEqual(_facts)) return;
        _facts = facts;
        AccessibleName = string.Join(". ", facts.Select(f => $"{f.Name}: {f.Value}"));
        Parent?.PerformLayout(this, nameof(PreferredSize));
        Invalidate();
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    /// <summary>Always this many on a line, so they stay in place when a value gets longer or shorter. 0: as many as fit.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PerLine { get; set; }

    private int Columns(int width)
    {
        if (PerLine > 0) return PerLine;
        if (_facts.Count == 0) return 1;
        var widest = _facts.Max(f => Math.Max(Measure(f.Name, Ore.Label), Measure(f.Value, Ore.Heading))) + U(26);
        var fit = Math.Clamp((width + U(Gap)) / (widest + U(Gap)), 1, _facts.Count);
        return fit < _facts.Count && fit > 2 ? 2 : fit;
        static int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var columns = Columns(proposedSize.Width > 0 ? proposedSize.Width : Width);
        var rows = Math.Max(1, (_facts.Count + columns - 1) / columns);
        return new Size(U(300), rows * U(TileHeight) + (rows - 1) * U(Gap));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Panel);
        var columns = Columns(Width);
        var width = (Width - (columns - 1) * U(Gap)) / columns;
        for (var i = 0; i < _facts.Count; i++)
        {
            var (name, value, colour) = _facts[i];
            var r = new Rectangle(i % columns * (width + U(Gap)), i / columns * (U(TileHeight) + U(Gap)), width, U(TileHeight));
            Ore.Fill(g, Ore.FieldShade, r);
            Ore.Fill(g, colour, r.X, r.Y, r.Width, U(3));
            Ore.Frame(g, Ore.Outline, r, U(1));
            Ore.DrawText(g, name, Ore.Label, new Rectangle(r.X + U(10), r.Y + U(8), r.Width - U(20), U(20)), Ore.Muted, Line);
            var fits = TextRenderer.MeasureText(value, Ore.Heading, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width <= r.Width - U(26);
            Ore.DrawText(g, value, fits ? Ore.Heading : Ore.BodyBold, new Rectangle(r.X + U(10), r.Y + U(27), r.Width - U(20), U(26)), Ore.Text, Line);
        }
    }
}
