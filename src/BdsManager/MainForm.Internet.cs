using System.Net;
using System.Net.Sockets;

namespace BdsManager;

// Public Access page: making the server reachable by players outside your home network.
public sealed partial class MainForm
{
    private const int DefaultServerPort = 19132;

    private readonly OreTextBox _serverPortBox = new() { Width = 200, Text = DefaultServerPort.ToString() };
    private readonly OreButton _applyPortButton = new() { Text = T("Apply Port"), AutoSize = true };
    private readonly Label _firewallStatus = ValueLabel();
    private readonly OreButton _firewallButton = new() { Text = T("Update Firewall Rules"), AutoSize = true };
    private readonly OreTextBox _publicIpBox = new() { Width = 300 }; // fits a full IPv6 address
    private readonly OreRadioButton _ipv4Radio = new() { Text = "IPv4", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly OreRadioButton _ipv6Radio = new() { Text = "IPv6", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly OreButton _detectIpButton = new() { Text = T("Detect Public IP"), AutoSize = true };
    private readonly OreCheckBox _autoPublicIpBox = new()
    {
        Text = T("Keep the public IP up to date automatically"),
        AutoSize = true,
        Switch = true,
        Margin = new Padding(3, 2, 3, 3),
    };
    private readonly OreTextBox _udpPortsBox = new() { Width = 200, PlaceholderText = "e.g. 19135-19155" };
    private readonly OreTextBox _localPortsBox = new() { Width = 200, PlaceholderText = T("Same as UDP ports") };
    private readonly OreButton _applyUdpPortsButton = new() { Text = T("Apply Ports"), AutoSize = true };
    private readonly OreButton _applyInternetButton = new()
    {
        Text = T("Apply Settings"),
        AutoSize = true,
        Kind = ButtonKind.Primary,
    };
    private readonly OreButton _resetNetworkButton = new() { Text = T("Reset to Current"), AutoSize = true, Enabled = false, Kind = ButtonKind.Caution };
    private OrePage _networkTab = null!;
    private readonly Label _internetCurrent = ValueLabel();
    private readonly Label _forwardingNote = new()
    {
        AutoSize = true,
        MaximumSize = new Size(820, 0), // wrap long lines instead of clipping them
        Margin = new Padding(3, 4, 3, 4),
    };

    private OreSection BuildInternetGroup()
    {
        var grid = Grid(2);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        void AddRow(string label, Control content)
        {
            var name = NameLabel(label);
            name.Anchor = AnchorStyles.Left;
            grid.Controls.Add(name, 0, row);
            grid.Controls.Add(content, 1, row);
            row++;
        }
        static Label Hint(string text)
        {
            var hint = PlainLabel(text);
            hint.ForeColor = Ore.Muted;
            return hint;
        }

        AddRow(T("Server port, TCP:"), Row(_serverPortBox, _applyPortButton, Hint(T("server-port, default 19132"))));

        AddRow(T("Public IP address:"), Row(_publicIpBox, _detectIpButton));
        AddRow(T("Address type:"), Row(_ipv4Radio, _ipv6Radio));
        grid.Controls.Add(Row(_autoPublicIpBox, Hint(T("Checked daily"))), 1, row++);

        AddRow(T("UDP ports:"), Row(_udpPortsBox, _applyUdpPortsButton, Hint(T("Public range players connect to"))));

        AddRow(T("Local ports:"), Row(_localPortsBox, Hint(T("Optional: only if your router maps to other ports"))));

        var applyRow = Row(_resetNetworkButton, _applyInternetButton);
        applyRow.Margin = new Padding(0, 5, 0, 0);
        grid.Controls.Add(applyRow, 1, row++);

        grid.Controls.Add(NameLabel(T("In server.properties:")), 0, row);
        grid.Controls.Add(_internetCurrent, 1, row++);
        AddRow(T("Windows Firewall:"), Row(_firewallStatus, _firewallButton));

        _udpPortsBox.Text = _settings.UdpPorts ?? "";
        _localPortsBox.Text = _settings.LocalUdpPorts ?? "";
        _network = new NetworkValues(_serverPortBox.Text, _udpPortsBox.Text, _localPortsBox.Text, "");
        _ipv6Radio.Checked = _settings.PublicIpV6;
        _ipv4Radio.Checked = !_settings.PublicIpV6;
        ShowIpPlaceholder();
        _ipv6Radio.CheckedChanged += (_, _) => SetIpVersion(_ipv6Radio.Checked);
        _detectIpButton.Click += async (_, _) => await DetectPublicIpAsync();
        _autoPublicIpBox.Checked = _settings.AutoUpdatePublicIp;
        _autoPublicIpBox.CheckedChanged += async (_, _) => await SetAutoPublicIpAsync(_autoPublicIpBox.Checked);
        _applyInternetButton.Click += async (_, _) => await ApplyInternetSettingsAsync();
        _applyUdpPortsButton.Click += async (_, _) => await ApplyUdpPortsAsync();
        _applyPortButton.Click += async (_, _) => await ApplyServerPortAsync();
        _firewallButton.Click += async (_, _) => await UpdateFirewallAsync();
        // The firewall's UDP rule follows these boxes, so show "out of date" as soon as they change.
        _udpPortsBox.TextChanged += (_, _) => RefreshFirewallStatus();
        _localPortsBox.TextChanged += (_, _) => RefreshFirewallStatus();
        foreach (var box in new[] { _serverPortBox, _publicIpBox, _udpPortsBox, _localPortsBox }) box.TextChanged += (_, _) => UpdateNetworkReset();
        _resetNetworkButton.Click += (_, _) => ResetNetworkBoxes();
        return Group(T("Public access"), grid);
    }

    /// <summary>What to set on the router: the ports to forward, and the address players connect to.</summary>
    private OreSection BuildRouterGroup()
    {
        var grid = Grid(1); // docked, so the text sits inside the group's frame
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_forwardingNote, 0, 0);
        return Group(T("Router configuration requirements"), grid);
    }

    // ───────────────────────────── Changes not saved yet ─────────────────────────────

    /// <summary>The settings in use, as the boxes on this page show them until they are edited. Local is blank if it is the same as Udp.</summary>
    private sealed record NetworkValues(string Port, string Udp, string Local, string Ip);

    private NetworkValues _network = new("", "", "", "");

    private bool PortEdited => _serverPortBox.Text.Trim() != _network.Port;

    private bool UdpEdited => !SamePorts(_udpPortsBox.Text, _network.Udp) ||
                              !SamePorts(LocalOr(_localPortsBox.Text, _udpPortsBox.Text), LocalOr(_network.Local, _network.Udp));

    /// <summary>An empty box isn't an edit: it means the address is looked up when the settings are applied.</summary>
    private bool IpEdited => _publicIpBox.Text.Trim() is { Length: > 0 } typed && typed != _network.Ip && !UdpPortsSetting.SameIp(typed, _network.Ip);

    private bool NetworkEdited => PortEdited || UdpEdited || IpEdited;

    private static string LocalOr(string local, string udp) => string.IsNullOrWhiteSpace(local) ? udp : local;

    private static bool SamePorts(string a, string b) =>
        a.Trim() == b.Trim() || (UdpPortRange.TryParse(a, out var first, out _) && UdpPortRange.TryParse(b, out var second, out _) && first == second);

    private void UpdateNetworkReset() => _resetNetworkButton.Enabled = !_busy && NetworkEdited;

    /// <summary>Reset to Current: the boxes show the settings in use again.</summary>
    private void ResetNetworkBoxes()
    {
        // An address of the other kind was detected or typed: back to the kind in use as well.
        if (IpEdited && UdpPortsSetting.ParseIp(_network.Ip) is { } ip && UdpPortsSetting.IsIPv6(ip) != _settings.PublicIpV6)
            (_settings.PublicIpV6 ? _ipv4Radio : _ipv6Radio).Checked = true;
        RefreshInternet(reset: true);
    }

    /// <summary>
    /// Asks what to do with edits on this page that aren't saved yet. False: stay, with the edits still in the boxes.
    /// <paramref name="finish"/> is what is left to do once they are saved: the firewall rules, and offering a restart if asked to.
    /// </summary>
    private bool ConfirmNetworkChanges(out Func<bool, Task>? finish)
    {
        finish = null;
        if (_busy || !NetworkEdited) return true; // while busy nothing can be applied: asked the next time
        string Line(string label, string from, string to) =>
            $"{label} {(from.Length > 0 ? from : T("(not set)"))} → {(to.Trim().Length > 0 ? to.Trim() : T("(not set)"))}";
        var lines = new List<string>();
        if (PortEdited) lines.Add(Line(T("Server port, TCP:"), _network.Port, _serverPortBox.Text));
        if (IpEdited) lines.Add(Line(T("Public IP address:"), _network.Ip, _publicIpBox.Text));
        if (!SamePorts(_udpPortsBox.Text, _network.Udp)) lines.Add(Line(T("UDP ports:"), _network.Udp, _udpPortsBox.Text));
        if (!SamePorts(_localPortsBox.Text, _network.Local)) lines.Add(Line(T("Local ports:"), _network.Local, _localPortsBox.Text));
        var ports = PortEdited || UdpEdited;
        switch (Prompt.ApplyChanges(this, T("Apply your changes to the network settings?"), lines,
                    ports ? T("The Windows Firewall rules are updated too. Windows may ask for permission.") : ""))
        {
            case null: return false;
            case false:
                ResetNetworkBoxes();
                return true;
        }
        if (ReadPropertiesToChange() is not { } current || CollectNetworkChanges(current, editedOnly: true) is not { } changes ||
            !SaveNetworkSettings(changes, "internet")) return false;
        finish = async offerRestart =>
        {
            if (ports) await UpdateFirewallAsync(ask: false);
            if (offerRestart) await OfferRestartAsync(T("apply the new network settings"));
        };
        return true;
    }

    /// <summary>Before another page is shown or the window is hidden. False to stay.</summary>
    private bool LeaveNetworkSettings()
    {
        if (!ConfirmNetworkChanges(out var finish)) return false;
        if (finish != null) BeginInvoke(async () => await finish(true)); // once the other page is shown
        return true;
    }

    /// <summary>Before quitting. False to keep BDS Manager open.</summary>
    private async Task<bool> ConfirmNetworkChangesAsync()
    {
        if (NetworkEdited) ShowMainWindow();
        if (!ConfirmNetworkChanges(out var finish)) return false;
        if (finish != null) await finish(false);
        return true;
    }

    // ───────────────────────────── Server port (TCP) ─────────────────────────────

    private int ServerPortInFile()
    {
        if (PropertiesPath is { } path && File.Exists(path))
        {
            try
            {
                if (ServerProperties.Read(path).TryGetValue(ServerProperties.ServerPort, out var text) &&
                    int.TryParse(text, out var port) && port is >= 1 and <= 65535)
                    return port;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return DefaultServerPort;
    }

    private async Task ApplyServerPortAsync()
    {
        if (_busy) return;
        if (PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return;
        }
        if (!int.TryParse(_serverPortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            Info(T("The server port must be a number from 1 to 65535 (the default is 19132)."));
            _serverPortBox.Focus();
            return;
        }

        var current = ServerPortInFile();
        if (port == current)
        {
            Info(T($"{ServerProperties.ServerPort} is already {port}."));
            return;
        }
        if (Ask(T($"Change the server port?\n\n    {ServerProperties.ServerPort}={port}   (currently {current})\n\n" +
                  $"A backup of {ServerProperties.FileName} is kept, and the Windows Firewall rules are updated afterwards.")) != DialogResult.Yes)
            return;

        try
        {
            var backup = ServerProperties.Update(propertiesPath,
                new Dictionary<string, string> { [ServerProperties.ServerPort] = port.ToString() },
                PropertiesBackupDirectory("server-port"));
            Log($"Set {ServerProperties.ServerPort}={port}. Previous file backed up to {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
            return;
        }

        RefreshInternet();
        await UpdateFirewallAsync();
        await OfferRestartAsync(T("use the new port"));
    }

    // ───────────────────────────── Windows Firewall ─────────────────────────────

    private string? ServerExePath => ServerDirectory is { } dir ? Path.Combine(dir, ServerInstaller.ServerExe) : null;

    /// <summary>
    /// The UDP range the firewall must open on this PC, read from the boxes on this page (not from server.properties):
    /// the Local ports box if filled in, otherwise the UDP ports box. Null if both are empty.
    /// </summary>
    private bool TryGetFirewallUdpPorts(out UdpPortRange? ports, out string? error)
    {
        ports = null;
        error = null;
        var text = !string.IsNullOrWhiteSpace(_localPortsBox.Text) ? _localPortsBox.Text : _udpPortsBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!UdpPortRange.TryParse(text, out var range, out error)) return false;
        ports = range;
        return true;
    }

    /// <summary>
    /// Replaces BDS Manager's firewall rules: TCP for server-port as written in server.properties, and UDP for the
    /// range in this page's boxes. Shows a notice first, and Windows asks for permission if BDS Manager isn't an administrator.
    /// </summary>
    /// <param name="ask">False if the user has just agreed to it: then only Windows asks for permission.</param>
    private async Task UpdateFirewallAsync(bool ask = true)
    {
        if (ServerExePath is not { } program)
        {
            Info(T("Choose the server folder first (Browse… on the Server page)."));
            return;
        }
        if (!TryGetFirewallUdpPorts(out var udp, out var udpError))
        {
            Info(T($"The firewall rules were not updated: the UDP ports on the Public Access page are not valid.\n\n{udpError}"));
            return;
        }
        var tcp = ServerPortInFile();
        var admin = FirewallRules.IsAdministrator();

        var notice =
            T($"BDS Manager will set these Windows Firewall rules so players can reach your server:\n\n" +
              $"    \"{FirewallRules.TcpRuleName}\": allow incoming TCP port {tcp}   (server-port)\n") +
            (udp is { } u ? T($"    \"{FirewallRules.UdpRuleName}\": allow incoming UDP ports {u}   (from the UDP ports on this page)\n") : "") +
            T($"\nThe rules apply to all network profiles (Domain, Private and Public), and only to:\n{program}\n\n" +
              $"Any existing rules with these names are replaced.\n\n") +
            (admin
                ? T("BDS Manager is running as administrator, so no permission prompt is needed.")
                : T("BDS Manager is not running as administrator, so Windows will ask for permission (User Account Control). " +
                    "Choose Yes there to create the rules."));

        var update = new TaskDialogButton(T("Update Rules")) { ShowShieldIcon = !admin }; // UAC shield when elevation is needed
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = T("Update the Windows Firewall rules?"),
            Text = notice,
            Icon = TaskDialogIcon.Shield,
            Buttons = { update, TaskDialogButton.Cancel },
            DefaultButton = update,
        };
        if (ask && Prompt.Show(this, page) != update)
        {
            Log("Windows Firewall rules were not updated.");
            RefreshInternet();
            return;
        }

        _firewallButton.Enabled = _applyPortButton.Enabled = _applyUdpPortsButton.Enabled = _applyInternetButton.Enabled = false;
        try
        {
            Log(admin ? "Updating Windows Firewall rules…" : "Updating Windows Firewall rules… (approve the Windows permission prompt)");
            var result = await FirewallRules.ApplyAsync(program, tcp, udp);
            switch (result.Outcome)
            {
                case FirewallOutcome.Updated:
                    _settings.FirewallTcpPort = tcp;
                    _settings.FirewallUdpPorts = udp?.ToString();
                    _settings.FirewallProgram = program;
                    _settings.FirewallUpdated = DateTime.Now;
                    SaveSettings();
                    Log($"Windows Firewall rules updated: TCP {tcp}" + (udp is { } r ? $", UDP {r}" : "") + $" for {program}");
                    break;
                case FirewallOutcome.Cancelled:
                    Log("Windows Firewall rules were not updated: the permission prompt was cancelled.");
                    Info(T("The firewall rules were not updated because the Windows permission prompt was cancelled.\n\n" +
                           "Click Update Firewall Rules on the Public Access page to try again."));
                    break;
                default:
                    Log($"Windows Firewall rules could not be updated: {result.Error}");
                    Error(T($"The Windows Firewall rules could not be updated.\n\n{result.Error}"));
                    break;
            }
        }
        finally
        {
            RefreshInternet();
        }
    }

    private string IpVersionName => _settings.PublicIpV6 ? "IPv6" : "IPv4";

    private void ShowIpPlaceholder() =>
        _publicIpBox.PlaceholderText = _settings.PublicIpV6 ? T("e.g. 2001:db8::10") : "e.g. 205.55.44.111";

    /// <summary>
    /// Chooses which kind of public address is detected and applied. server.properties isn't changed here. The box shows
    /// the address in the file if it is of that kind; otherwise it is emptied, so an address of the other kind isn't applied.
    /// </summary>
    private void SetIpVersion(bool ipv6)
    {
        if (_settings.PublicIpV6 == ipv6) return;
        _settings.PublicIpV6 = ipv6;
        SaveSettings();
        _aboutPublicIp = null; // the About page looks it up again
        ShowIpPlaceholder();
        _publicIpBox.Text = "";
        RefreshInternet();
        Log($"Public IP detection now uses {IpVersionName}." +
            (_settings.AutoUpdatePublicIp ? $" The next automatic check writes the {IpVersionName} address to {ServerProperties.ServerPublicIp}." : ""));
    }

    /// <summary>One line for the log: the message, then what each lookup service answered.</summary>
    private static string IpProblem(InvalidOperationException ex) =>
        ex.Message.Replace("\n\n", " ") + (ex.InnerException is { } details ? $" ({details.Message})" : "");

    private async Task<IPAddress?> DetectPublicIpAsync()
    {
        _detectIpButton.Enabled = _ipv4Radio.Enabled = _ipv6Radio.Enabled = false;
        try
        {
            var ip = await NetworkInfo.GetPublicIpAsync(Http, _settings.PublicIpV6);
            _publicIpBox.Text = ip.ToString();
            Log($"Public IP address: {ip}");
            return ip;
        }
        catch (InvalidOperationException ex)
        {
            Log($"Public IP check failed: {IpProblem(ex)}");
            Error(ex.Message);
            return null;
        }
        finally
        {
            _detectIpButton.Enabled = _ipv4Radio.Enabled = _ipv6Radio.Enabled = true;
        }
    }

    // ───────────────────────────── Automatic public IP updates ─────────────────────────────

    private bool _publicIpCheckRunning;

    private async Task SetAutoPublicIpAsync(bool enabled)
    {
        if (_settings.AutoUpdatePublicIp == enabled) return;
        _settings.AutoUpdatePublicIp = enabled;
        SaveSettings();
        Log(enabled
            ? $"Automatic public IP updates turned on: checked at start-up and every 24 hours. The IP is written to {ServerProperties.ServerPublicIp}."
            : "Automatic public IP updates turned off.");
        if (enabled) await AutoUpdatePublicIpAsync(force: true);
    }

    /// <summary>
    /// With automatic public IP updates on: looks up the public IP and, if it differs from server-public-ip, writes the
    /// new IP there without asking. The port ranges are kept exactly as written (an IP in front of them, the older format,
    /// is taken out), and nothing else in server.properties changes. The previous file is copied first into its own folder (never over an existing backup).
    /// Problems are only logged, so nothing pops up. <paramref name="force"/> checks even if the last check was recent
    /// (start-up, or just turned on); otherwise it runs only when 24 hours have passed.
    /// </summary>
    private async Task AutoUpdatePublicIpAsync(bool force)
    {
        if (!_settings.AutoUpdatePublicIp || _publicIpCheckRunning) return;
        if (!force && _settings.LastPublicIpCheck is { } last && DateTime.Now - last < PublicIpCheckInterval) return;
        if (_busy) return; // installing, restoring or backing up: the hourly timer tries again
        if (PropertiesPath is not { } path || !File.Exists(path)) return;

        _publicIpCheckRunning = true;
        try
        {
            IPAddress ip;
            var ipv6 = _settings.PublicIpV6;
            try
            {
                ip = await NetworkInfo.GetPublicIpAsync(Http, ipv6);
            }
            catch (InvalidOperationException ex)
            {
                Log($"Automatic public IP check failed (it will be tried again in an hour): {IpProblem(ex)}");
                return;
            }
            if (_busy || ipv6 != _settings.PublicIpV6) return; // something started, or the choice changed, meanwhile: try again later

            var changes = UdpPortsSetting.IpChanges(ServerProperties.Read(path), ip);
            if (changes.Count == 0)
            {
                Log($"Automatic public IP check: {ip}, unchanged.");
            }
            else
            {
                var backupDir = Path.Combine(AppSettings.PublicIpBackupsDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                var backup = ServerProperties.Update(path, changes, backupDir);
                Log($"Automatic public IP update: set {Describe(changes, ", ")} (ports unchanged). Previous file saved to {backup}" +
                    (_server.IsRunning || HasExternalServer() ? ". Restart the server when convenient so players can use the new address." : ""));
                RefreshInternet();
            }
            _settings.LastPublicIpCheck = DateTime.Now;
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Automatic public IP update could not update {ServerProperties.FileName}: {ex.Message}");
        }
        finally
        {
            _publicIpCheckRunning = false;
        }
    }

    private static string Describe(IEnumerable<KeyValuePair<string, string>> changes, string separator) =>
        string.Join(separator, changes.Select(kv => $"{kv.Key}={kv.Value}"));

    /// <summary>The ports typed on this page (local ports default to the UDP ports). If they can't be used, says why and returns false.</summary>
    private bool TryGetTypedPorts(out UdpPortRange ports, out UdpPortRange localPorts)
    {
        localPorts = default;
        if (!UdpPortRange.TryParse(_udpPortsBox.Text, out ports, out var portError))
        {
            Info(portError!);
            _udpPortsBox.Focus();
            return false;
        }
        localPorts = ports;
        if (string.IsNullOrWhiteSpace(_localPortsBox.Text)) return true;
        if (!UdpPortRange.TryParse(_localPortsBox.Text, out localPorts, out var localError))
        {
            Info(T($"Local ports: " + $"{localError}"));
            _localPortsBox.Focus();
            return false;
        }
        if (localPorts.End - localPorts.Start != ports.End - ports.Start)
        {
            Info(T($"The local ports must be the same number of ports as the UDP ports " +
                   $"({ports.End - ports.Start + 1}), because each public port maps to one local port."));
            _localPortsBox.Focus();
            return false;
        }
        return true;
    }

    /// <summary>server.properties as it is now, or null (after saying why) if it's missing or can't be read.</summary>
    private Dictionary<string, string>? ReadPropertiesToChange()
    {
        if (PropertiesPath is not { } path || !File.Exists(path))
        {
            Info(T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
            return null;
        }
        try
        {
            return ServerProperties.Read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not read {ServerProperties.FileName}.\n\n{ex.Message}"));
            return null;
        }
    }

    /// <summary>Apply Ports: writes the UDP and local ports only, without looking up the public IP.</summary>
    private async Task ApplyUdpPortsAsync()
    {
        if (_busy || ReadPropertiesToChange() is not { } current || !TryGetTypedPorts(out var ports, out var localPorts)) return;
        var changes = UdpPortsSetting.PortChanges(current, ports, localPorts);
        if (changes.All(kv => current.TryGetValue(kv.Key, out var value) && value.Trim() == kv.Value))
        {
            Info(T($"{Describe(changes, "\n")}\n\nis already set in {ServerProperties.FileName}."));
            return;
        }
        var moved = changes.ContainsKey(ServerProperties.ServerPublicIp)
            ? T($"The public IP moves from {ServerProperties.ServerUdpPorts} to its own setting. ") : "";
        await WriteNetworkSettingsAsync(changes, T("Change the UDP ports?"), moved, "udp-ports", T("use the new ports"));
    }

    /// <summary>
    /// What to write for what is in the boxes: all of it, or only what was edited. Null (after saying why) if something can't be used.
    /// </summary>
    private Dictionary<string, string>? CollectNetworkChanges(Dictionary<string, string> current, bool editedOnly)
    {
        var changes = new Dictionary<string, string>();
        if (PortEdited)
        {
            if (!int.TryParse(_serverPortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
            {
                Info(T("The server port must be a number from 1 to 65535 (the default is 19132)."));
                _serverPortBox.Focus();
                return null;
            }
            changes[ServerProperties.ServerPort] = port.ToString();
        }
        // Without UDP ports, the other settings can still be applied.
        if (UdpEdited || (!editedOnly && (_udpPortsBox.Text.Trim().Length > 0 || !NetworkEdited)))
        {
            if (!TryGetTypedPorts(out var ports, out var localPorts)) return null;
            foreach (var (key, value) in UdpPortsSetting.PortChanges(current, ports, localPorts)) changes[key] = value;
        }
        if (editedOnly ? IpEdited : _publicIpBox.Text.Trim().Length > 0)
        {
            if (UdpPortsSetting.ParseIp(_publicIpBox.Text) is not { } ip || UdpPortsSetting.IsIPv6(ip) != _settings.PublicIpV6)
            {
                Info(_settings.PublicIpV6
                    ? T("Enter a public IPv6 address (such as 2001:db8::10), click Detect Public IP, or choose IPv4.")
                    : T("Enter a valid IPv4 address (such as 203.0.113.10), click Detect Public IP, or choose IPv6."));
                _publicIpBox.Focus();
                return null;
            }
            foreach (var (key, value) in UdpPortsSetting.IpChanges(current, ip)) changes.TryAdd(key, value);
            changes[ServerProperties.ServerPublicIp] = ip.ToString();
        }
        return changes;
    }

    /// <summary>Apply Settings: writes the server port, the public IP and the UDP ports.</summary>
    private async Task ApplyInternetSettingsAsync()
    {
        if (_busy || ReadPropertiesToChange() is not { } current) return;
        if (string.IsNullOrWhiteSpace(_publicIpBox.Text) && await DetectPublicIpAsync() == null && !NetworkEdited) return;
        if (CollectNetworkChanges(current, editedOnly: false) is not { } changes) return;
        if (changes.All(kv => current.TryGetValue(kv.Key, out var value) && value.Trim() == kv.Value))
        {
            Info(T($"{Describe(changes, "\n")}\n\nis already set in {ServerProperties.FileName}."));
            return;
        }
        await WriteNetworkSettingsAsync(changes,
            T($"Update {ServerProperties.FileName} so players can connect over the internet?"),
            _settings.PublicIpV6 ? T("The server takes one public address. With an IPv6 address, players who only have IPv4 may not be able to join. ") : "",
            "internet", T("apply the new network settings"));
    }

    /// <summary>Asks, writes the settings (keeping a backup), then updates the firewall rules and offers a restart.</summary>
    private async Task WriteNetworkSettingsAsync(Dictionary<string, string> changes, string question, string note, string backupName, string restartPurpose)
    {
        if (Ask(T($"{question}\n\n    {Describe(changes, "\n    ")}\n\n{note}A backup of {ServerProperties.FileName} is kept.")) != DialogResult.Yes)
            return;
        if (!SaveNetworkSettings(changes, backupName)) return;
        await UpdateFirewallAsync();
        await OfferRestartAsync(restartPurpose);
    }

    /// <summary>Writes the settings to server.properties, keeping a backup. False, after saying why, if that didn't work.</summary>
    private bool SaveNetworkSettings(Dictionary<string, string> changes, string backupName)
    {
        try
        {
            var backup = ServerProperties.Update(PropertiesPath!, changes, PropertiesBackupDirectory(backupName));
            Log($"Set {Describe(changes, ", ")}. Previous file backed up to {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}"));
            return false;
        }
        if (changes.ContainsKey(ServerProperties.ServerUdpPorts) && UdpPortRange.TryParse(_udpPortsBox.Text, out var ports, out _))
        {
            _settings.UdpPorts = ports.ToString();
            _settings.LocalUdpPorts = UdpPortRange.TryParse(_localPortsBox.Text, out var localPorts, out _) ? localPorts.ToString() : null;
            SaveSettings();
        }
        RefreshInternet();
        return true;
    }

    /// <summary>After a server.properties change: restart a server we run, or remind about one we don't.</summary>
    private async Task OfferRestartAsync(string purpose)
    {
        if (_server.IsRunning)
        {
            if (Ask(T($"The server is running. Restart it now to {purpose}?")) != DialogResult.Yes) return;
            SetBusy(true);
            try
            {
                if (!await StopServerAsync(T($"Restarting the server to {purpose}"))) return;
            }
            finally
            {
                SetBusy(false);
            }
            StartServer();
        }
        else if (HasExternalServer())
        {
            Info(T($"Your server is running outside BDS Manager. Restart it to {purpose}."));
        }
    }

    /// <summary>Shows the settings in server.properties. Boxes the user has edited keep what was typed, unless <paramref name="reset"/>.</summary>
    private void RefreshInternet(bool reset = false)
    {
        Dictionary<string, string> props = new(StringComparer.OrdinalIgnoreCase);
        if (PropertiesPath is { } path && File.Exists(path))
        {
            try { props = ServerProperties.Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        props.TryGetValue(ServerProperties.ServerUdpPorts, out var udpValue);
        var (_, udpPorts, localPorts) = UdpPortsSetting.Parse(udpValue);
        var publicIp = UdpPortsSetting.PublicIp(props);
        props.TryGetValue(ServerProperties.ServerPublicIp, out var publicIpValue);
        var serverPort = props.TryGetValue(ServerProperties.ServerPort, out var p) && p.Length > 0 ? p : DefaultServerPort.ToString();

        _internetCurrent.Text =
            $"{ServerProperties.ServerPort}={serverPort}   " + $"{ServerProperties.ServerPublicIp}={(string.IsNullOrWhiteSpace(publicIpValue) ? T("(not set)") : publicIpValue)}\n" + $"{ServerProperties.ServerUdpPorts}={(string.IsNullOrEmpty(udpValue) ? T("(not set)") : udpValue)}";
        var publicAddress = UdpPortsSetting.ParseIp(publicIp);
        var isIPv6 = publicAddress != null && UdpPortsSetting.IsIPv6(publicAddress);
        var (port, udp, address) = (reset || !PortEdited, reset || !UdpEdited, reset || !IpEdited); // the boxes to fill
        _network = string.IsNullOrEmpty(udpPorts) // not in the file: the ones used before
            ? new NetworkValues(serverPort, _settings.UdpPorts ?? "", _settings.LocalUdpPorts ?? "", publicAddress?.ToString() ?? "")
            : new NetworkValues(serverPort, udpPorts, string.IsNullOrEmpty(localPorts) || localPorts == udpPorts ? "" : localPorts, publicAddress?.ToString() ?? "");
        if (port && _serverPortBox.Text != _network.Port) _serverPortBox.Text = _network.Port;
        if (udp && (reset || UdpEdited)) (_udpPortsBox.Text, _localPortsBox.Text) = (_network.Udp, _network.Local);
        var shownIp = publicAddress != null && isIPv6 == _settings.PublicIpV6 ? _network.Ip : "";
        if (address && _publicIpBox.Text != shownIp) _publicIpBox.Text = shownIp;

        var localIp = NetworkInfo.GetLocalIPv4()?.ToString() ?? T("this PC");
        var ports = string.IsNullOrEmpty(udpPorts) ? "" :
                        string.IsNullOrEmpty(localPorts) || localPorts == udpPorts ? T($" and UDP {udpPorts}") :
            T($" and UDP {udpPorts} (to local ports {localPorts})");
        _forwardingNote.Text =
            (isIPv6
                ? T($"In your router's IPv6 firewall, allow TCP port {serverPort}{ports} to this PC. (IPv6 is usually not forwarded: the address is the PC's own.)\n")
                : T($"On your router, forward TCP port {serverPort}{ports} to {localIp}.\n")) +
            T($"Players then add a server with address {(string.IsNullOrEmpty(publicIp) ? T("<your public IP>") : publicIp)} and port {serverPort}.\n" +
              $"Most home internet connections change their public IP from time to time: if players can't connect, detect and apply it again.");

        RefreshFirewallStatus();
        var hasProperties = !_busy && PropertiesPath is { } pp && File.Exists(pp);
        _applyInternetButton.Enabled = _applyPortButton.Enabled = _applyUdpPortsButton.Enabled = hasProperties;
        _firewallButton.Enabled = !_busy && ServerDirectory != null;
        UpdateNetworkReset();
    }

    /// <summary>Shows the rules BDS Manager last created, and whether they still match the current ports.</summary>
    private void RefreshFirewallStatus()
    {
        if (_settings.FirewallUpdated is not { } updated || _settings.FirewallTcpPort is not { } tcp)
        {
            _firewallStatus.Text = T("No rules created yet");
            _firewallStatus.ForeColor = Ore.Text;
            return;
        }

        var wantedUdp = TryGetFirewallUdpPorts(out var udp, out _) ? udp?.ToString() : null;
        var upToDate = tcp == ServerPortInFile() &&
                       string.Equals(_settings.FirewallUdpPorts, wantedUdp, StringComparison.Ordinal) &&
                       string.Equals(_settings.FirewallProgram, ServerExePath, StringComparison.OrdinalIgnoreCase);
        _firewallStatus.Text = T($"TCP {tcp}") +
                               (_settings.FirewallUdpPorts is { } u ? T($", UDP {u}") : "") +
                               T($" (updated {updated:g})") +
                               (upToDate ? "" : T("\nOut of date: click Update Firewall Rules"));
        _firewallStatus.ForeColor = upToDate ? Ore.Green : Ore.Orange;
    }
}
