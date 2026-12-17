namespace BdsManager;

/// <summary>Shown when the user starts a server: the ports it uses, which the router has to let through and players connect to.</summary>
internal sealed class PortsWindow : OreForm
{
    public PortsWindow(InstanceInfo info, string? publicIp, string localIp, string? firewall, Icon icon, Action<bool> showAlways, Action settings)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        var name = info.Name;
        Text = T($"Ports of \"{name}\"");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(640, 330);
        BackColor = Ore.Panel;

        var heading = new Label { Text = name, Font = Ore.Heading, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 2, 3, 2) };
        var title = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        title.Controls.Add(new ColourSwatch { Colour = info.Colour, Enabled = false, Anchor = AnchorStyles.Left, TabStop = false });
        title.Controls.Add(heading);

        var facts = new FactTiles();
        var tiles = new List<(string, string, Color)> { (T("TCP port"), info.Tcp, info.Colour), (T("UDP ports"), info.Udp, info.Colour) };
        tiles.Add((T("Forward to (this PC)"), localIp, info.Colour));
        tiles.Add((T("Players connect to"), string.IsNullOrEmpty(publicIp) ? "—" : publicIp, info.Colour));
        facts.Set(tiles);

        var note = new Label
        {
            Text = T("The server is starting. For players outside your home network, these ports have to be forwarded to this PC in your router.") + " " +
                   (firewall ?? T("The Windows Firewall has been checked for them.")) +
                   (string.IsNullOrEmpty(publicIp) ? " " + T("The public IP address isn't set yet: the Network Settings page can detect it.") : ""),
            AutoSize = true, MaximumSize = new Size(600, 0), ForeColor = Ore.Muted, Margin = new Padding(4, 10, 4, 6),
        };
        var always = new OreCheckBox { Text = T("Show this at every start"), Checked = true, AutoSize = true, Switch = true };
        var again = new Label { Text = T("You can also change this on the Network Settings page."), AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 4, 2) };
        always.CheckedChanged += (_, _) => showAlways(always.Checked);

        var close = new OreButton { Text = T("Close"), AutoSize = true, Kind = ButtonKind.Primary };
        close.Click += (_, _) => Close();
        var copy = new OreButton { Text = T("Copy"), AutoSize = true, AccessibleDescription = T("Copy the ports and addresses as text") };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(name + Environment.NewLine + string.Join(Environment.NewLine, tiles.Select(t => $"{t.Item1}: {t.Item2}"))); }
            catch (System.Runtime.InteropServices.ExternalException) { } // another program is using the clipboard
        };
        var network = new OreButton { Text = T("Network Settings"), AutoSize = true };
        network.Click += (_, _) => { Close(); settings(); };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([close, network, copy]);

        var grid = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var control in new Control[] { title, facts, note, always, again, buttons })
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(control);
        }
        Controls.Add(grid);
        AcceptButton = CancelButton = close;
        ResumeLayout(performLayout: true);
        grid.Layout += (_, _) => note.MaximumSize = new Size(Math.Max(100, grid.ClientSize.Width - grid.Padding.Horizontal - 8), 0);
        _grid = grid;
    }

    private readonly TableLayoutPanel _grid;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClientSize = new Size(ClientSize.Width, _grid.GetPreferredSize(new Size(ClientSize.Width, 0)).Height); // as high as its texts
        WindowPlacement.Center(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        Dispose();
    }
}
