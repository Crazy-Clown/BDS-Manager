namespace BdsManager;

// "Use the Windows Firewall" on the Network Settings page: whether BDS Manager makes and checks rules there. It never turns the
// firewall of Windows itself on or off. With a firewall of another maker those rules have no effect, so the page says which
// one decides.
public sealed partial class MainForm
{
    private readonly OreCheckBox _useFirewallBox = KeepRunningSwitch(T("Use the Windows Firewall"));
    private readonly Label _firewallNote = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(4, 2, 4, 6) };
    private readonly NoticeBox _firewallNotice = new();
    private readonly Label _firewallState = ValueLabel();
    private readonly OreButton _windowsSecurityButton = new() { Text = T("Open Windows Security"), AutoSize = true, Visible = false };
    private FirewallProtection? _protection;
    private DateTime _protectionRead;
    private Task? _readingProtection;
    private string _protectionLogged = "";

    /// <summary>The firewall of another maker that decides on this PC, or null.</summary>
    private FirewallProduct? OtherFirewall => _protection?.Others.FirstOrDefault();

    /// <summary>The choice of the user; until there is one, on if the Windows Firewall is on. Never while another firewall decides.</summary>
    private bool UsesFirewall => OtherFirewall == null && (_main.UseWindowsFirewall ?? _protection?.WindowsDecides ?? true);

    /// <summary>The same, once it is known which firewall this PC has.</summary>
    private async Task<bool> UsesFirewallAsync()
    {
        if (DateTime.Now - _protectionRead > TimeSpan.FromMinutes(1)) await ReadProtectionAsync();
        return UsesFirewall;
    }

    private void AddFirewallUse(TableLayoutPanel grid)
    {
        grid.Controls.Add(Row(NameLabel(T("Windows Firewall:")), _firewallState, _windowsSecurityButton));
        _windowsSecurityButton.Click += (_, _) => OpenWindowsSecurity();
        grid.Controls.Add(Row(_useFirewallBox));
        grid.Controls.Add(_firewallNote);
        grid.Controls.Add(_firewallNotice);
        grid.SizeChanged += (_, _) => _firewallNote.MaximumSize = new Size(Math.Max(100, grid.ClientSize.Width - 12), 0);
        _useFirewallBox.CheckedChanged += (_, _) =>
        {
            if (_showingInstance || _useFirewallBox.Checked == UsesFirewall) return;
            For(null, () =>
            {
                _main.UseWindowsFirewall = _useFirewallBox.Checked;
                SaveSettings();
                Log(_useFirewallBox.Checked ? "BDS Manager makes and checks rules in the Windows Firewall." : "BDS Manager no longer makes or checks rules in the Windows Firewall. Those there are stay.");
                ShowFirewallUse();
            });
        };
        _tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (_tabs.SelectedTab == _networkTab && DateTime.Now - _protectionRead > TimeSpan.FromSeconds(30)) await ReadProtectionAsync();
        };
        ShowFirewallUse();
    }

    private Task ReadProtectionAsync() => _readingProtection ??= ReadNowAsync();

    private async Task ReadNowAsync()
    {
        try
        {
            var read = await FirewallProtection.ReadAsync();
            _protectionRead = DateTime.Now;
            if (_exiting || IsDisposed || read == null) return;
            _protection = read;
            For(null, () =>
            {
                ShowFirewallUse();
                TellFirewallOff(read);
                if (read.WindowsDecides || _protectionLogged == FirewallNote()) return;
                _protectionLogged = FirewallNote();
                Log(read.Others.Count > 0 ? $"The firewall of this PC is {string.Join(", ", read.Others.Select(o => o.Name))}, so rules in the Windows Firewall have no effect." : "The Windows Firewall is turned off on this PC.");
            });
        }
        finally { _readingProtection = null; }
    }

    /// <summary>On, off, or replaced by the firewall of another maker.</summary>
    private (string Text, Color Colour) FirewallStateShown()
    {
        if (OtherFirewall is { Name: var name }) return (T($"Replaced by {name}"), Ore.Muted);
        return _protection switch
        {
            null => (_protectionRead == default ? T("Checking…") : T("Couldn't be read"), Ore.Muted),
            { WindowsOn: true } => (T("On"), Ore.Green),
            _ => (T("Off"), Ore.Red),
        };
    }

    /// <summary>A notification when no firewall protects this PC: once, until it was on again.</summary>
    private void TellFirewallOff(FirewallProtection read)
    {
        var off = !read.WindowsOn && read.Others.Count == 0;
        if (off == _main.ToldFirewallOff) return;
        _main.ToldFirewallOff = off;
        SaveSettings();
        if (off)
            _tray.ShowBalloonTip(10000, T("The Windows Firewall is off"),
                T("No firewall protects this PC, while your servers can be reached from the internet. The Network Settings page has a button to turn it on."), ToolTipIcon.Warning);
        else if (read.WindowsOn) Log("The Windows Firewall is on again.");
    }

    private void OpenWindowsSecurity()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("windowsdefender://network/") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { OpenInWindows("firewall.cpl"); } // Windows Server has no Windows Security app
    }

    private string FirewallNote()
    {
        if (_protection is { Others: { Count: > 0 } others })
        {
            var name = string.Join(", ", others.Select(o => o.Name));
            return T($"{name} handles the firewall on this PC, so the rules of the Windows Firewall don't work. Allow the ports of your servers in {name} instead.");
        }
        if (_protection is { WindowsOn: false }) return T("The Windows Firewall is turned off on this PC, so its rules don't do anything. Turn it on in Windows Security, under Firewall & network protection.");
        return UsesFirewall ? T("BDS Manager makes the rules your servers need in the Windows Firewall, and checks them before each start.")
            : T("BDS Manager doesn't make or check rules. The Windows Firewall itself stays on, so allow the ports of your servers there yourself.");
    }

    /// <summary>With a firewall of another maker, a button for that one takes the place of those for the Windows Firewall.</summary>
    private void ShowFirewallButtons()
    {
        var (net, other) = (Net, OtherFirewall);
        _firewallButton.Visible = net.TcpRuleButton.Visible = net.UdpRuleButton.Visible = net.WindowsFirewallButton.Visible = other == null;
        if (net.RulesLabel != null) net.RulesLabel.Visible = other == null;
        net.OtherFirewallButton.Visible = other != null;
        if (other is { Name: var name }) net.OtherFirewallButton.Text = CanOpen(other) ? T($"Open {name}") : T($"Manage in {name}");
    }

    private static bool CanOpen(FirewallProduct product) => product.Program is { } program && (File.Exists(program) || program.Contains("://"));

    /// <summary>Opens the firewall of another maker. If that can't be done from here, says what to allow in it.</summary>
    private void OpenOtherFirewall()
    {
        if (OtherFirewall is not { } other) return;
        if (CanOpen(other))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(other.Program!) { UseShellExecute = true })?.Dispose();
                return;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return; } // the permission prompt was declined
            catch (System.ComponentModel.Win32Exception ex) { Log($"{other.Name} could not be opened: {ex.Message}"); }
        }
        var name = other.Name;
        Info(T($"BDS Manager can't open {name}. Open it yourself, and manage the rules for your server there:") + "\n\n" + PortsToAllow());
    }

    /// <summary>The ports of the instance at hand, and its program.</summary>
    private string PortsToAllow()
    {
        var ports = PortsHere();
        return string.Join("\n", new[] { $"TCP {ports.Tcp}", ports.Local is { } udp ? $"UDP {udp}" : null, ServerExePath }.Where(l => l != null));
    }

    /// <summary>After the ports of the instance at hand were set or changed: they have to be allowed in the other firewall.</summary>
    private void AskToAllowPorts()
    {
        if (OtherFirewall is not { Name: var name } other) return;
        var open = new TaskDialogButton(T($"Open {name}"));
        var instance = HereName;
        var page = new TaskDialogPage
        {
            Heading = T($"Allow the ports of \"{instance}\" in {name}"),
            Text = T($"{name} handles the firewall on this PC, so BDS Manager can't do this for you. Players can connect once you allow these there:") + "\n\n" + PortsToAllow(),
            Icon = TaskDialogIcon.Shield,
            AllowCancel = true,
        };
        if (CanOpen(other)) page.Buttons.Add(open);
        page.Buttons.Add(TaskDialogButton.Close);
        if (Prompt.Show(this, page) == open) OpenOtherFirewall();
    }

    private void ShowFirewallUse()
    {
        var showing = _showingInstance;
        _showingInstance = true;
        try { _useFirewallBox.Checked = UsesFirewall; }
        finally { _showingInstance = showing; }
        _useFirewallBox.Enabled = OtherFirewall == null;
        (_firewallState.Text, _firewallState.ForeColor) = FirewallStateShown();
        _windowsSecurityButton.Visible = _protection is { WindowsOn: false, Others.Count: 0 };
        _firewallNote.Text = FirewallNote();
        _firewallNote.ForeColor = Ore.Muted;
        if (OtherFirewall is { Name: var name })
            _firewallNotice.Set(T($"{name} is the firewall of this PC"), T($"Rules in the Windows Firewall have no effect while it is on. Allow the ports of your servers in {name} instead."));
        else if (_protection is { WindowsOn: false })
            _firewallNotice.Set(T("The Windows Firewall is off"), T("This PC isn't protected, and the rules for your servers don't do anything. Turn it on in Windows Security, under Firewall & network protection."));
        var noticed = _protection is { WindowsDecides: false };
        _firewallNotice.Visible = noticed;
        _firewallNote.Visible = !noticed;
        foreach (var run in _runs.Values.Where(r => r.Net?.Section != null))
            For(run, () =>
            {
                ShowFirewallButtons();
                RefreshFirewallStatus();
                _firewallButton.Enabled = !_busy && ServerDirectory != null && UsesFirewall;
            });
    }
}
