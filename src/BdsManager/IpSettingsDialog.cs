namespace BdsManager;

/// <summary>Sets how a network adapter gets its IP address: from the router (DHCP), or a static one typed here.</summary>
internal sealed class IpSettingsDialog : OreForm
{
    private readonly NetworkAdapter _adapter;
    private readonly IReadOnlyList<NetworkAdapter> _all;
    private readonly OreRadioButton _dhcp = new() { Text = T("Automatic (DHCP): the router gives the address"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly OreRadioButton _static = new() { Text = T("Static: always the address typed here"), AutoSize = true, Margin = new Padding(3, 4, 3, 6) };
    private readonly OreTextBox _ip = Box(T("IP address")), _mask = Box(T("Subnet mask")), _gateway = Box(T("Gateway")), _dns1 = Box(T("DNS server")), _dns2 = Box(T("Second DNS server"));
    private readonly Label _problem = new() { AutoSize = true, MaximumSize = new Size(600, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(6, 8, 3, 0) };
    private readonly OreButton _apply = new() { Text = T("Apply and Test"), AutoSize = true, Kind = ButtonKind.Primary, Shield = !FirewallRules.IsAdministrator() };
    private bool _dnsSuggested;

    /// <summary>What to set, once the window was closed with OK.</summary>
    public IpSettings? Settings { get; private set; }

    private static OreTextBox Box(string name) => new() { Width = 220, MaxLength = 18, AccessibleName = name };

    /// <param name="serversRunning">Whether players could be thrown off by a change.</param>
    public IpSettingsDialog(NetworkAdapter adapter, IReadOnlyList<NetworkAdapter> all, bool startStatic, bool serversRunning, Icon icon)
    {
        (_adapter, _all) = (adapter, all);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("IP Settings");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var now = adapter.Configured;
        var known = now.Dhcp ? adapter.Addresses.FirstOrDefault(a => !a.Ip.StartsWith("169.254.")) : now.Addresses.FirstOrDefault();
        (_ip.Text, _mask.Text) = (known?.Ip ?? "", known?.Mask ?? "255.255.255.0");
        _gateway.Text = (now.Dhcp ? adapter.Gateway : now.Gateway) ?? "";
        (_dns1.Text, _dns2.Text) = (now.Dns.ElementAtOrDefault(0) ?? "", now.Dns.ElementAtOrDefault(1) ?? "");
        _static.Checked = startStatic || !now.Dhcp;
        _dhcp.Checked = !_static.Checked;

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(new Label { Text = adapter.Name, Font = Ore.Heading, AutoSize = true, UseMnemonic = false, Margin = new Padding(4, 0, 3, 0) });
        stack.Controls.Add(Note(adapter.Description, new Padding(6, 0, 3, 8)));
        stack.Controls.Add(Section(T("IP address"), _dhcp, _static, Fields((T("IP address:"), _ip), (T("Subnet mask:"), _mask), (T("Gateway:"), _gateway))));
        stack.Controls.Add(Section(T("DNS servers"), Fields((T("First:"), _dns1), (T("Second:"), _dns2))));
        stack.Controls.Add(Note(T("For a static address, choose one your router doesn't give to other devices: outside its DHCP range, or reserved for this PC there. If the address changes, the port forwarding rules in the router need the new one."), new Padding(6, 10, 3, 0)));
        if (serversRunning) stack.Controls.Add(Note(T("Servers are running: players can be disconnected for a moment, or have to join again."), new Padding(6, 8, 3, 0), Ore.Orange));
        stack.Controls.Add(Note(T("Windows asks for an administrator. BDS Manager then tests the connection, and puts the earlier settings back if it doesn't work."), new Padding(6, 8, 3, 0)));
        stack.Controls.Add(_problem);

        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        _apply.Click += (_, _) =>
        {
            Check();
            if (_apply.Enabled) DialogResult = DialogResult.OK;
        };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 14, 0, 0), WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, _apply]);
        stack.Controls.Add(buttons);
        Controls.Add(stack);

        _static.CheckedChanged += (_, _) => ShowKind();
        foreach (var box in new[] { _ip, _mask, _gateway, _dns1, _dns2 }) box.TextChanged += (_, _) => Check();
        ShowKind();
        AcceptButton = _apply;
        CancelButton = cancel;
        ActiveControl = _static.Checked ? _ip : _dhcp;
        ResumeLayout(performLayout: true);
    }

    private static TableLayoutPanel Fields(params (string Label, OreTextBox Box)[] fields)
    {
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var (label, box) in fields)
        {
            grid.Controls.Add(new Label { Text = label, Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 3, 3) });
            grid.Controls.Add(box);
        }
        return grid;
    }

    private static OreSection Section(string title, params Control[] controls)
    {
        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        foreach (var control in controls) grid.Controls.Add(control);
        var section = new OreSection { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        section.Controls.Add(grid);
        return section;
    }

    private static Label Note(string text, Padding margin, Color? colour = null) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(600, 0), ForeColor = colour ?? Ore.Muted, Margin = margin, UseMnemonic = false };

    private void ShowKind()
    {
        var typed = _static.Checked;
        _ip.Enabled = _mask.Enabled = _gateway.Enabled = typed;
        _dns1.PlaceholderText = typed ? "" : T("From the router");
        _dns2.PlaceholderText = typed ? T("Optional") : "";
        // A static address needs DNS servers of its own: those in use now are a good start.
        if (typed && _dns1.TextLength + _dns2.TextLength == 0)
        {
            var dns = _adapter.Dns.Where(UdpPortsSetting.IsIPv4).ToList();
            (_dns1.Text, _dns2.Text) = (dns.ElementAtOrDefault(0) ?? "", dns.ElementAtOrDefault(1) ?? "");
            _dnsSuggested = true;
        }
        else if (!typed && _dnsSuggested)
        {
            _dns1.Text = _dns2.Text = "";
            _dnsSuggested = false;
        }
        Check();
    }

    private void Check()
    {
        (Settings, var problem) = IpSettings.Read(_dhcp.Checked, _ip.Text, _mask.Text, _gateway.Text, _dns1.Text, _dns2.Text, _adapter, _all);
        var same = Settings != null && Settings.Same(_adapter.Configured);
        _problem.ForeColor = same ? Ore.Muted : Ore.Orange;
        _problem.Text = same ? T("These are the settings in use.") : problem ?? (_static.Checked && _gateway.Text.Trim().Length == 0 ? T("Without a gateway, this adapter only reaches its own network, not the internet.") : "");
        _problem.Visible = _problem.Text.Length > 0;
        _apply.Enabled = Settings != null && !same;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
