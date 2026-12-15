using System.Net;
using System.Net.Sockets;

namespace BdsManager;

// Internet tab: making the server reachable by players outside your home network.
public sealed partial class MainForm
{
    private const int DefaultServerPort = 19132;

    private readonly TextBox _serverPortBox = new() { Width = 200, Text = DefaultServerPort.ToString() };
    private readonly Button _applyPortButton = new() { Text = "Apply Port", AutoSize = true };
    private readonly Label _firewallStatus = ValueLabel();
    private readonly Button _firewallButton = new() { Text = "Update Firewall Rules", AutoSize = true };
    private readonly TextBox _publicIpBox = new() { Width = 200, PlaceholderText = "e.g. 205.55.44.111" };
    private readonly Button _detectIpButton = new() { Text = "Detect Public IP", AutoSize = true };
    private readonly CheckBox _autoPublicIpBox = new()
    {
        Text = "Keep the public IP up to date automatically (when BDS Manager starts, and every 24 hours)",
        AutoSize = true,
        Margin = new Padding(3, 2, 3, 3),
    };
    private readonly TextBox _udpPortsBox = new() { Width = 200, PlaceholderText = "e.g. 19135-19155" };
    private readonly TextBox _localPortsBox = new() { Width = 200, PlaceholderText = "Same as UDP ports" };
    private readonly Button _applyInternetButton = new()
    {
        Text = "Apply to server.properties",
        AutoSize = true,
        Padding = new Padding(8, 3, 8, 3),
    };
    private readonly Label _internetCurrent = ValueLabel();
    private readonly Label _forwardingNote = new()
    {
        AutoSize = true,
        MaximumSize = new Size(680, 0), // wrap long lines instead of clipping them
        Margin = new Padding(3, 4, 3, 4),
    };

    private GroupBox BuildInternetGroup()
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
            hint.ForeColor = SystemColors.GrayText;
            return hint;
        }

        _serverPortBox.Margin = new Padding(3, 4, 3, 3);
        AddRow("Server port (TCP):", Row(_serverPortBox, _applyPortButton, Hint("server-port, default 19132")));

        _publicIpBox.Margin = new Padding(3, 4, 3, 3);
        AddRow("Public IP address:", Row(_publicIpBox, _detectIpButton));
        grid.Controls.Add(_autoPublicIpBox, 1, row++);

        _udpPortsBox.Margin = new Padding(3, 4, 3, 3);
        AddRow("UDP ports:", Row(_udpPortsBox, Hint("Public range players connect to, e.g. 19135-19155")));

        _localPortsBox.Margin = new Padding(3, 4, 3, 3);
        AddRow("Local ports:", Row(_localPortsBox, Hint("Optional: only if your router maps to different ports on this PC")));

        _applyInternetButton.Margin = new Padding(3, 8, 3, 3);
        grid.Controls.Add(_applyInternetButton, 1, row++);

        grid.Controls.Add(NameLabel("In server.properties:"), 0, row);
        grid.Controls.Add(_internetCurrent, 1, row++);
        AddRow("Windows Firewall:", Row(_firewallStatus, _firewallButton));

        _udpPortsBox.Text = _settings.UdpPorts ?? "";
        _localPortsBox.Text = _settings.LocalUdpPorts ?? "";
        _detectIpButton.Click += async (_, _) => await DetectPublicIpAsync();
        _autoPublicIpBox.Checked = _settings.AutoUpdatePublicIp;
        _autoPublicIpBox.CheckedChanged += async (_, _) => await SetAutoPublicIpAsync(_autoPublicIpBox.Checked);
        _applyInternetButton.Click += async (_, _) => await ApplyInternetSettingsAsync();
        _applyPortButton.Click += async (_, _) => await ApplyServerPortAsync();
        _firewallButton.Click += async (_, _) => await UpdateFirewallAsync();
        // The firewall's UDP rule follows these boxes, so show "out of date" as soon as they change.
        _udpPortsBox.TextChanged += (_, _) => RefreshFirewallStatus();
        _localPortsBox.TextChanged += (_, _) => RefreshFirewallStatus();
        return Group("Public access", grid);
    }

    /// <summary>What to set on the router: the ports to forward, and the address players connect to.</summary>
    private GroupBox BuildRouterGroup()
    {
        var grid = Grid(1); // docked, so the text sits inside the group's frame
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_forwardingNote, 0, 0);
        return Group("Router configuration requirements", grid);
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
            Info($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first.");
            return;
        }
        if (!int.TryParse(_serverPortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            Info("The server port must be a number from 1 to 65535 (the default is 19132).");
            _serverPortBox.Focus();
            return;
        }

        var current = ServerPortInFile();
        if (port == current)
        {
            Info($"{ServerProperties.ServerPort} is already {port}.");
            return;
        }
        if (Ask($"Change the server port?\n\n    {ServerProperties.ServerPort}={port}   (currently {current})\n\n" +
                $"A backup of {ServerProperties.FileName} is kept, and the Windows Firewall rules are updated afterwards.") != DialogResult.Yes)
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
            Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
            return;
        }

        RefreshInternet();
        await UpdateFirewallAsync();
        await OfferRestartAsync("use the new port");
    }

    // ───────────────────────────── Windows Firewall ─────────────────────────────

    private string? ServerExePath => ServerDirectory is { } dir ? Path.Combine(dir, ServerInstaller.ServerExe) : null;

    /// <summary>
    /// The UDP range the firewall must open on this PC, read from the boxes on this tab (not from server.properties):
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
    /// range in this tab's boxes. Shows a notice first, and Windows asks for permission if BDS Manager isn't an administrator.
    /// </summary>
    private async Task UpdateFirewallAsync()
    {
        if (ServerExePath is not { } program)
        {
            Info("Choose the server folder first (Browse…).");
            return;
        }
        if (!TryGetFirewallUdpPorts(out var udp, out var udpError))
        {
            Info($"The firewall rules were not updated: the UDP ports on the Public Access tab are not valid.\n\n{udpError}");
            return;
        }
        var tcp = ServerPortInFile();
        var admin = FirewallRules.IsAdministrator();

        var notice =
            "BDS Manager will set these Windows Firewall rules so players can reach your server:\n\n" +
            $"    \"{FirewallRules.TcpRuleName}\": allow incoming TCP port {tcp}   (server-port)\n" +
            (udp is { } u ? $"    \"{FirewallRules.UdpRuleName}\": allow incoming UDP ports {u}   (from the UDP ports on this tab)\n" : "") +
            $"\nThe rules apply to all network profiles (Domain, Private and Public), and only to:\n{program}\n\n" +
            "Any existing rules with these names are replaced.\n\n" +
            (admin
                ? "BDS Manager is running as administrator, so no permission prompt is needed."
                : "BDS Manager is not running as administrator, so Windows will ask for permission (User Account Control). " +
                  "Choose Yes there to create the rules.");

        var update = new TaskDialogButton("Update Rules") { ShowShieldIcon = !admin }; // UAC shield when elevation is needed
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager: Windows Firewall",
            Heading = "Update the Windows Firewall rules?",
            Text = notice,
            Icon = TaskDialogIcon.Shield,
            Buttons = { update, TaskDialogButton.Cancel },
            DefaultButton = update,
        };
        if (Prompt.Show(this, page) != update)
        {
            Log("Windows Firewall rules were not updated.");
            RefreshInternet();
            return;
        }

        _firewallButton.Enabled = _applyPortButton.Enabled = _applyInternetButton.Enabled = false;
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
                    Info("The firewall rules were not updated because the Windows permission prompt was cancelled.\n\n" +
                         "Click Update Firewall Rules on the Public Access tab to try again.");
                    break;
                default:
                    Log($"Windows Firewall rules could not be updated: {result.Error}");
                    Error($"The Windows Firewall rules could not be updated.\n\n{result.Error}");
                    break;
            }
        }
        finally
        {
            RefreshInternet();
        }
    }

    /// <summary>
    /// The public IP to put in server-udp-ports: the one typed on this tab, else the one already in
    /// server.properties, else a fresh lookup.
    /// </summary>
    private async Task<IPAddress?> PublicIpForUdpPortsAsync(IReadOnlyDictionary<string, string> current)
    {
        var typed = _publicIpBox.Text.Trim();
        if (UdpPortsSetting.IsIPv4(typed)) return IPAddress.Parse(typed);
        if (current.TryGetValue(ServerProperties.ServerUdpPorts, out var value) && UdpPortsSetting.Parse(value).Ip is { } existing)
            return IPAddress.Parse(existing);
        return await DetectPublicIpAsync();
    }

    private async Task<IPAddress?> DetectPublicIpAsync()
    {
        _detectIpButton.Enabled = false;
        try
        {
            var ip = await NetworkInfo.GetPublicIPv4Async(Http);
            _publicIpBox.Text = ip.ToString();
            Log($"Public IP address: {ip}");
            return ip;
        }
        catch (InvalidOperationException ex)
        {
            Log($"Public IP check failed: {ex.Message.Replace('\n', ' ')}");
            Error(ex.Message);
            return null;
        }
        finally
        {
            _detectIpButton.Enabled = true;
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
            ? $"Automatic public IP updates turned on: checked at start-up and every 24 hours. Only the IP in {ServerProperties.ServerUdpPorts} is changed."
            : "Automatic public IP updates turned off.");
        if (enabled) await AutoUpdatePublicIpAsync(force: true);
    }

    /// <summary>
    /// With automatic public IP updates on: looks up the public IP and, if it differs from the one in server-udp-ports,
    /// writes the new IP there without asking. The port ranges are kept exactly as written, and nothing else in
    /// server.properties changes. The previous file is copied first into its own folder (never over an existing backup).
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
            try
            {
                ip = await NetworkInfo.GetPublicIPv4Async(Http);
            }
            catch (InvalidOperationException ex)
            {
                Log($"Automatic public IP check failed (it will be tried again in an hour): {ex.Message.Replace('\n', ' ')}");
                return;
            }
            if (_busy) return; // something started while looking up the IP: leave the file alone, try again later

            ServerProperties.Read(path).TryGetValue(ServerProperties.ServerUdpPorts, out var current);
            var updated = UdpPortsSetting.WithIp(current, ip);
            if (updated == null)
            {
                Log($"Automatic public IP check: {ip}. {ServerProperties.ServerUdpPorts} has no ports set, so nothing was changed " +
                    "(set them once on the Public Access tab).");
            }
            else if (string.Equals(updated, current!.Trim(), StringComparison.Ordinal))
            {
                Log($"Automatic public IP check: {ip}, unchanged.");
            }
            else
            {
                var backupDir = Path.Combine(AppSettings.PublicIpBackupsDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                var backup = ServerProperties.Update(path,
                    new Dictionary<string, string> { [ServerProperties.ServerUdpPorts] = updated }, backupDir);
                Log($"Public IP changed: set {ServerProperties.ServerUdpPorts}={updated} (ports unchanged). Previous file saved to {backup}" +
                    (_server.IsRunning || HasExternalServer() ? ". Restart the server when convenient so players can use the new address." : ""));
                if (!_publicIpBox.Focused) _publicIpBox.Text = ip.ToString();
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

    private async Task ApplyInternetSettingsAsync()
    {
        if (_busy) return;
        if (PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath))
        {
            Info($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first.");
            return;
        }
        if (!UdpPortRange.TryParse(_udpPortsBox.Text, out var ports, out var portError))
        {
            Info(portError!);
            _udpPortsBox.Focus();
            return;
        }
        var localPorts = ports;
        if (!string.IsNullOrWhiteSpace(_localPortsBox.Text))
        {
            if (!UdpPortRange.TryParse(_localPortsBox.Text, out localPorts, out var localError))
            {
                Info("Local ports: " + localError);
                _localPortsBox.Focus();
                return;
            }
            if (localPorts.End - localPorts.Start != ports.End - ports.Start)
            {
                Info($"The local ports must be the same number of ports as the UDP ports " +
                     $"({ports.End - ports.Start + 1}), because each public port maps to one local port.");
                _localPortsBox.Focus();
                return;
            }
        }

        IPAddress? ip;
        if (string.IsNullOrWhiteSpace(_publicIpBox.Text))
        {
            ip = await DetectPublicIpAsync();
            if (ip == null) return;
        }
        else if (!UdpPortsSetting.IsIPv4(_publicIpBox.Text.Trim()) || !IPAddress.TryParse(_publicIpBox.Text.Trim(), out ip))
        {
            Info("Enter a valid IPv4 address (such as 203.0.113.10), or click Detect Public IP.");
            _publicIpBox.Focus();
            return;
        }

        // Only server-udp-ports is written; server-public-ip is left exactly as it is.
        var udpPorts = UdpPortsSetting.Format(ip, ports, localPorts);
        if (Ask($"Update {ServerProperties.FileName} so players can connect over the internet?\n\n" +
                $"    {ServerProperties.ServerUdpPorts}={udpPorts}\n\n" +
                $"{ServerProperties.ServerPublicIp} is not changed. A backup of {ServerProperties.FileName} is kept.") != DialogResult.Yes)
            return;

        try
        {
            var backup = ServerProperties.Update(propertiesPath,
                new Dictionary<string, string> { [ServerProperties.ServerUdpPorts] = udpPorts },
                PropertiesBackupDirectory("internet"));
            Log($"Set {ServerProperties.ServerUdpPorts}={udpPorts}. Previous file backed up to {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}");
            return;
        }

        _settings.UdpPorts = ports.ToString();
        _settings.LocalUdpPorts = string.IsNullOrWhiteSpace(_localPortsBox.Text) ? null : localPorts.ToString();
        SaveSettings();
        RefreshInternet();
        await UpdateFirewallAsync();
        await OfferRestartAsync("apply the new network settings");
    }

    /// <summary>After a server.properties change: restart a server we run, or remind about one we don't.</summary>
    private async Task OfferRestartAsync(string purpose)
    {
        if (_server.IsRunning)
        {
            if (Ask($"The server is running. Restart it now to {purpose}?") != DialogResult.Yes) return;
            SetBusy(true);
            try
            {
                if (!await StopServerAsync($"Restarting the server to {purpose}")) return;
            }
            finally
            {
                SetBusy(false);
            }
            StartServer();
        }
        else if (HasExternalServer())
        {
            Info($"Your server is running outside BDS Manager. Restart it to {purpose}.");
        }
    }

    private void RefreshInternet()
    {
        Dictionary<string, string> props = new(StringComparer.OrdinalIgnoreCase);
        if (PropertiesPath is { } path && File.Exists(path))
        {
            try { props = ServerProperties.Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        props.TryGetValue(ServerProperties.ServerUdpPorts, out var udpValue);
        var (publicIp, udpPorts, localPorts) = UdpPortsSetting.Parse(udpValue);
        var serverPort = props.TryGetValue(ServerProperties.ServerPort, out var p) && p.Length > 0 ? p : DefaultServerPort.ToString();

        // The port box shows what server.properties says unless the user is in the middle of typing a new one.
        if (!_serverPortBox.Focused) _serverPortBox.Text = serverPort;
        _internetCurrent.Text =
            $"{ServerProperties.ServerPort}={serverPort}   " +
            $"{ServerProperties.ServerUdpPorts}={(string.IsNullOrEmpty(udpValue) ? "(not set)" : udpValue)}";
        if (_publicIpBox.Text.Length == 0 && !string.IsNullOrEmpty(publicIp)) _publicIpBox.Text = publicIp;
        if (_udpPortsBox.Text.Length == 0 && !string.IsNullOrEmpty(udpPorts)) _udpPortsBox.Text = udpPorts;
        if (_localPortsBox.Text.Length == 0 && !string.IsNullOrEmpty(localPorts) && localPorts != udpPorts)
            _localPortsBox.Text = localPorts;

        var localIp = NetworkInfo.GetLocalIPv4()?.ToString() ?? "this PC";
        var ports = string.IsNullOrEmpty(udpPorts) ? "" :
            string.IsNullOrEmpty(localPorts) || localPorts == udpPorts ? $" and UDP {udpPorts}" :
            $" and UDP {udpPorts} (to local ports {localPorts})";
        _forwardingNote.Text =
            $"On your router, forward TCP port {serverPort}{ports} to {localIp}.\n" +
            $"Players then add a server with address {(string.IsNullOrEmpty(publicIp) ? "<your public IP>" : publicIp)} and port {serverPort}.\n" +
            "Most home internet connections change their public IP from time to time: if players can't connect, detect and apply it again.";

        RefreshFirewallStatus();
        var hasProperties = !_busy && PropertiesPath is { } pp && File.Exists(pp);
        _applyInternetButton.Enabled = _applyPortButton.Enabled = hasProperties;
        _firewallButton.Enabled = !_busy && ServerDirectory != null;
    }

    /// <summary>Shows the rules BDS Manager last created, and whether they still match the current ports.</summary>
    private void RefreshFirewallStatus()
    {
        if (_settings.FirewallUpdated is not { } updated || _settings.FirewallTcpPort is not { } tcp)
        {
            _firewallStatus.Text = "No rules created yet";
            _firewallStatus.ForeColor = SystemColors.ControlText;
            return;
        }

        var wantedUdp = TryGetFirewallUdpPorts(out var udp, out _) ? udp?.ToString() : null;
        var upToDate = tcp == ServerPortInFile() &&
                       string.Equals(_settings.FirewallUdpPorts, wantedUdp, StringComparison.Ordinal) &&
                       string.Equals(_settings.FirewallProgram, ServerExePath, StringComparison.OrdinalIgnoreCase);
        _firewallStatus.Text = $"TCP {tcp}" + (_settings.FirewallUdpPorts is { } u ? $", UDP {u}" : "") +
                               $" (updated {updated:g})" + (upToDate ? "" : "\nOut of date: click Update Firewall Rules");
        _firewallStatus.ForeColor = upToDate ? Color.DarkGreen : Color.DarkOrange;
    }
}
