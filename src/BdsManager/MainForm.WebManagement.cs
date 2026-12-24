using System.Globalization;
using System.Net;

namespace BdsManager;

// Web Management: BDS Manager from a phone or a browser, for all of BDS Manager rather than one instance.
// The web server is a process of its own (WebUiHost). It starts when the switch is turned on and, with the switch on, when
// BDS Manager starts; after a crash it starts again as a server does (CrashRestarts: 3 times an hour at most).
// Its log goes into BDS Manager's own log, as "Web UI: …".
public sealed partial class MainForm
{
    private OrePage _webTab = null!;
    private readonly OreCheckBox _webUiOnBox = KeepRunningSwitch(T("Web Management UI on"));
    private readonly Label _webStatus = new() { AutoSize = true, Margin = new Padding(23, 2, 3, 6), UseMnemonic = false };
    private readonly OreTextBox _webPortBox = new() { Width = 90, AccessibleName = T("Port of the Web Management UI") };
    private readonly OreButton _webPortApply = new() { Text = T("Apply"), AutoSize = true };
    private readonly OreButton _webOpen = new() { Text = T("Open"), AutoSize = true };
    private FlowLayoutPanel _webPortRow = null!;
    private readonly WebUiHost _webUi = new();
    private readonly CrashRestarts _webCrashes = new();
    private System.Windows.Forms.Timer? _webRestartTimer;
    private int _webLogId;
    private bool _webBusy;

    private OrePage BuildWebManagementTab()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(Row(_webUiOnBox));
        grid.Controls.Add(_webStatus);
        _webPortRow = Row(new Label { Text = T("Port:"), AutoSize = true, Margin = new Padding(23, 3, 8, 3) }, _webPortBox, _webPortApply, _webOpen);
        grid.Controls.Add(_webPortRow);
        AddWebUiAbout(grid);
        var section = Foldable("web-ui", Group(T("Web Management UI"), grid), OreIcons.Web, openAtFirst: true);

        _webPortBox.Text = _main.WebUiPort.ToString(CultureInfo.InvariantCulture);
        _webUiOnBox.Checked = _main.WebUiOn;
        _webUiOnBox.CheckedChanged += async (_, _) =>
        {
            if (_main.WebUiOn == _webUiOnBox.Checked) return;
            if (_webUiOnBox.Checked && _webUsers.Users().Count == 0)
            {
                // The first time: the wizard, from start to finish. The switch is saved on only once the wizard gets that far,
                // so BDS Manager closed halfway never starts a web UI nobody can sign in to.
                await SetUpWebUiAsync();
                return;
            }
            _main.WebUiOn = _webUiOnBox.Checked;
            SaveSettings();
            if (!_main.WebUiOn) await StopWebUiAsync();
            else await StartWebUiAsync(askFirewall: true);
        };
        _webPortApply.Click += async (_, _) => await ApplyWebPortAsync();
        _webOpen.Click += async (_, _) => await OpenWebUiAsync();
        _webPortBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await ApplyWebPortAsync(); } };
        _webUi.Logged += line => _appLog.Write(line.Level, "Web UI: " + line.Message);
        _webUi.Crashed += code => RunOnUi(() => WebUiCrashed(code));
        WireWebBridge();
        ShowWebUi(T("Off"), Ore.Muted);
        _webTab = TabWith(T("Web Management"), OreIcons.Web, section, BuildWebHttpsGroup(), BuildWebUsersGroup());
        FitWebUsers(_webTab);
        return _webTab;
    }

    /// <summary>
    /// What the web pages can do and what only BDS Manager on this PC can, folded away behind a button. To be kept in step
    /// with the web pages (BdsManager.Web).
    /// </summary>
    private static void AddWebUiAbout(TableLayoutPanel grid)
    {
        static Label Say(string text, int below, bool heading = false) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(740, 0), Margin = new Padding(12, 0, 12, below), UseMnemonic = false,
            Font = heading ? Ore.Heading : null!, BackColor = Ore.PanelDark,
        };
        var about = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Ore.PanelDark,
            Padding = new Padding(0, 10, 0, 4), Margin = new Padding(23, 2, 3, 6), Visible = false,
        };
        about.Controls.Add(Say(T("Manage your servers from a browser on a phone or another PC. It covers everyday tasks. Everything else is done here, in BDS Manager on this PC."), 10));
        about.Controls.Add(Say(T("Available in the browser"), 4, heading: true));
        about.Controls.Add(Say(T("•  Instances: start, stop and restart each server, see its status, version, ports and player count, and change its colour\n•  Updates: check for and install Bedrock server updates, and set up automatic ones\n•  Players: see who is online, and who on an allowlist is offline\n•  Player Logs: see who joined today, when they left and how long they played\n•  Worlds: see every instance's worlds, and start or stop one\n•  Console: watch it live, send commands, and message players\n•  Recovery: automatic starts, the daily restart, and starting BDS Manager with Windows"), 10));
        about.Controls.Add(Say(T("Only in BDS Manager on this PC"), 4, heading: true));
        about.Controls.Add(Say(T("•  Creating, importing, renaming and deleting instances\n•  Creating, editing, importing, exporting, backing up and restoring worlds\n•  Managing allowlists and player permissions\n•  Server settings, ports, network and firewall rules\n•  Discord, themes and language\n•  Web Management accounts and the HTTPS certificate"), 10));
        about.Controls.Add(Say(T("BDS Manager must be running on this PC for the web pages to work."), 6));
        var button = new OreButton { Text = T("+ What can I do in the browser?"), AutoSize = true, Margin = new Padding(23, 4, 3, 6) };
        button.Click += (_, _) =>
        {
            about.Visible = !about.Visible;
            button.Text = about.Visible ? T("– What can I do in the browser?") : T("+ What can I do in the browser?");
        };
        grid.Controls.Add(button);
        grid.Controls.Add(about);
    }

    /// <summary>
    /// The first time the switch is turned on: the setup wizard, from start to finish. Closed before it is done, the switch
    /// goes off again, so a half set-up web UI never runs.
    /// </summary>
    private async Task SetUpWebUiAsync()
    {
        var ruleThere = await WebFirewallRuleAsync(_main.WebUiPort) == WebRule.Right;
        using var window = new WebUiSetupWindow(_webUsers.Users(), _main.WebUiPort, ruleThere, _appIcon)
        {
            Run = plan => RunWebUiSetupAsync(plan),
        };
        _webSetup = window;
        try { window.ShowDialog(this); }
        finally { _webSetup = null; }
        if (window.Succeeded) return;
        // Not finished: off again. What was done stays (an account made, the port), so the next try starts from there.
        _main.WebUiOn = false;
        SaveSettings();
        _webUiOnBox.Checked = false;
        if (_webUi.Running) await StopWebUiAsync();
        ShowWebUi(T("Off"), Ore.Muted);
        ShowWebUsers(force: true);
    }

    private WebUiSetupWindow? _webSetup;

    private async Task RunWebUiSetupAsync(WebUiSetupPlan plan)
    {
        if (_webSetup is not { } window) return;
        window.Begin(WebUiSetupStage.Account);
        try { _webUsers.Add(plan.Name, plan.Password, DateTime.UtcNow, email: plan.Email); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _appLog.Error($"Web UI: the main account could not be made: {ex.Message}");
            window.Fail(T("The Web Management UI was not set up"), T("The account could not be made.") + " " + ex.Message);
            return;
        }
        _appLog.Info("Web UI: the main account was made.");
        window.End(WebUiSetupStage.Account, T($"{plan.Name} can sign in"));
        ShowWebUsers(force: true);

        window.Begin(WebUiSetupStage.Port);
        _main.WebUiPort = plan.Port;
        _webPortBox.Text = plan.Port.ToString(CultureInfo.InvariantCulture);
        SaveSettings();
        window.End(WebUiSetupStage.Port, T($"Port {plan.Port}"));

        window.Begin(WebUiSetupStage.Firewall, T("Waiting for permission…"));
        if (await WebFirewallRuleAsync(plan.Port) == WebRule.Right) window.End(WebUiSetupStage.Firewall, T("The rule is there already"));
        else
        {
            var result = await FirewallRules.ApplyWebUiAsync(WebUiHost.ExePath, plan.Port);
            if (result.Outcome == FirewallOutcome.Updated)
            {
                _appLog.Info($"Web UI: firewall rule allows TCP {plan.Port} from any address.");
                window.End(WebUiSetupStage.Firewall, T($"TCP port {plan.Port} is open for BDS Manager's web server"));
            }
            else
            {
                if (result.Outcome == FirewallOutcome.Failed) _appLog.Warning($"Web UI: the firewall rule could not be made: {result.Error}");
                window.Warn(WebUiSetupStage.Firewall, T("Not added: it works on this PC only"),
                    T("The firewall rule was not added, so phones and other PCs can't connect yet. Turn the Web Management UI off and on to add it."));
            }
        }

        window.Begin(WebUiSetupStage.Start);
        _main.WebUiOn = true;
        SaveSettings();
        await StartWebUiAsync(askFirewall: false);
        if (!_webUi.Running)
        {
            window.Fail(T("The Web Management UI was not set up"), _webStatus.Text);
            return;
        }
        var local = await WebFirewallRuleAsync(plan.Port) == WebRule.Missing;
        var address = $"https://{(local ? "localhost" : WebUiAddress())}:{plan.Port}";
        window.End(WebUiSetupStage.Start, T($"Running at {address}"));
        window.Succeed(T("The Web Management UI Is Ready"),
            T($"Open {address} in a browser and sign in as {plan.Name}. The browser warns about the certificate the first time: it is BDS Manager's own, so continue to the page. A trusted certificate (Let's Encrypt) can be set up later."));
    }

    /// <summary>At start-up: with the switch on, the web server starts too. No prompt: a missing firewall rule is only shown.</summary>
    private Task StartWebUiAtLaunchAsync() => _main.WebUiOn ? StartWebUiAsync(askFirewall: false) : Task.CompletedTask;

    /// <summary>The firewall rule, looked at as BDS Manager starts (for that port), so the web server needn't wait for it.</summary>
    private (int Port, Task<WebRule> Rule)? _webRuleAtStart;

    /// <summary>
    /// With the switch on: reads the web UI's firewall rule in the background while the window is made. Reading it starts
    /// PowerShell, which takes a few seconds on some PCs, and the web server needs the answer before it starts.
    /// </summary>
    private void CheckWebRuleWhileStarting()
    {
        if (!_main.WebUiOn) return;
        var port = _main.WebUiPort;
        _webRuleAtStart = (port, Task.Run(() => WebFirewallRuleAsync(port)));
    }

    /// <summary>The rule for this port: the one read at start-up the first time, read again after that.</summary>
    private Task<WebRule> WebRuleForStartAsync(int port)
    {
        var early = _webRuleAtStart;
        _webRuleAtStart = null;
        return early is { } e && e.Port == port ? e.Rule : WebFirewallRuleAsync(port);
    }

    private void ShowWebUi(string text, Color colour)
    {
        _webStatus.Text = text;
        _webStatus.ForeColor = colour;
        _webPortRow.Visible = _webStatus.Visible = _main.WebUiOn;
        EnableWebPort();
    }

    /// <summary>The page can only be opened while the web server runs.</summary>
    private void EnableWebPort()
    {
        _webPortBox.Enabled = _webPortApply.Enabled = !_webBusy;
        _webOpen.Enabled = !_webBusy && _webUi.Running;
    }

    /// <summary>Open: the web pages in the browser of this PC, at the port in the box. One that was typed but not applied yet is applied first.</summary>
    private async Task OpenWebUiAsync()
    {
        await ApplyWebPortAsync();
        if (_webPortBox.Text.Trim() == _main.WebUiPort.ToString(CultureInfo.InvariantCulture) && !_webBusy && _webUi.Running) OpenWebPage(WebUiUrl());
    }

    /// <summary>Starts the web server: what it needs, its certificate, its firewall rule (one UAC prompt when asked), then the process.</summary>
    private async Task StartWebUiAsync(bool askFirewall)
    {
        if (_webBusy || _webUi.Running) return;
        _webBusy = true;
        try
        {
            CancelWebRestart();
            var port = _main.WebUiPort;
            // The web server's files, from inside BDS-Manager.exe: those of this version, also after it updated itself.
            try
            {
                if (await Task.Run(WebUiHost.ProtectFolder)) _appLog.Info("Web UI: the webui folder of the Data folder is now closed to other Windows users of this PC.");
            }
            catch (Exception ex) when (ex is IOException or SystemException)
            {
                _appLog.Warning($"Web UI: the webui folder could not be closed to other Windows users of this PC: {ex.Message}");
            }
            try
            {
                if (await Task.Run(WebUiHost.UnpackFiles) is > 0 and var written)
                    _appLog.Info($"Web UI: {written} file(s) of the web server written to the webui folder of the Data folder.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _appLog.Warning($"Web UI: the web server's files could not be written to the webui folder: {ex.Message}");
            }
            if (!File.Exists(WebUiHost.ExePath))
            {
                _appLog.Warning($"Web UI: {WebUiHost.ExeName} is not in the webui folder of the Data folder.");
                ShowWebUi(T("Stopped: the web part of BDS Manager is missing from the Data\\webui folder."), Ore.Orange);
                return;
            }
            if (!WebUiHost.AspNetCoreInstalled())
            {
                _appLog.Warning("Web UI: the ASP.NET Core Runtime is not installed.");
                ShowWebUi(T($"Stopped: it needs Microsoft's ASP.NET Core Runtime {Environment.Version.Major}, which is not installed on this PC."), Ore.Orange);
                return;
            }
            if (WebUiHost.PortTaken(port))
            {
                _appLog.Warning($"Web UI: port {port} is in use.");
                ShowWebUi(T($"Stopped: port {port} is used by another program. Choose another port."), Ore.Orange);
                return;
            }
            ShowWebUi(T("Starting…"), Ore.Muted);
            if (EnsureWebCertificate() is not { } password)
            {
                ShowWebUi(T("Stopped: its certificate could not be made."), Ore.Red);
                return;
            }
            // A rule from before that lets only the local network in still works: it is widened when the switch is turned on.
            var rule = await WebRuleForStartAsync(port);
            var ruleMissing = rule == WebRule.Missing;
            if (rule != WebRule.Right && askFirewall)
            {
                var result = await FirewallRules.ApplyWebUiAsync(WebUiHost.ExePath, port);
                if (result.Outcome == FirewallOutcome.Updated) { ruleMissing = false; _appLog.Info($"Web UI: firewall rule allows TCP {port} from any address."); }
                else if (result.Outcome == FirewallOutcome.Failed) _appLog.Warning($"Web UI: the firewall rule could not be made: {result.Error}");
            }
            _webLogId = _appLog.Begin("Web UI");
            try { _webUi.Start(port, password, localOnly: ruleMissing); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                _appLog.End(_webLogId, completed: false);
                _appLog.Error($"Web UI: could not start: {ex.Message}");
                ShowWebUi(T("Stopped: the web server could not be started."), Ore.Red);
                return;
            }
            var thumbprint = WebUiHost.Thumbprint(WebUiHost.CertificatePath, password) ?? "";
            for (var i = 0; i < 20 && _webUi.Running; i++)
            {
                if (await WebUiHost.AnswersAsync(port, thumbprint)) break;
                await Task.Delay(500);
            }
            if (!_webUi.Running) return; // it crashed: WebUiCrashed says so
            _webLocalOnly = ruleMissing;
            ShowWebUiRunning();
            HeldAtStartup("sending the web server its pages", WebServerStarted); // the instances and consoles, for its pages
            Log($"Web Management UI is running at {WebUiUrl()}.");
        }
        finally
        {
            _webBusy = false;
            EnableWebPort();
        }
    }

    private async Task StopWebUiAsync()
    {
        WebServerStopped();
        CancelWebRestart();
        _webCrashes.Reset();
        if (_webUi.Running)
        {
            await _webUi.StopAsync();
            _appLog.End(_webLogId);
            Log("Web Management UI is off.");
        }
        ShowWebUi(T("Off"), Ore.Muted);
    }

    /// <summary>The web server stopped by itself: started again after a wait, as a crashed server is, unless the port is taken.</summary>
    private void WebUiCrashed(int code)
    {
        WebServerStopped();
        _appLog.End(_webLogId, completed: false);
        _ = _webUi.StopAsync(); // what is left of the process
        if (!_main.WebUiOn || _exiting || IsDisposed) return;
        if (code == WebUiHost.ExitPortInUse)
        {
            ShowWebUi(T($"Stopped: port {_main.WebUiPort} is used by another program. Choose another port."), Ore.Orange);
            return;
        }
        _appLog.Warning($"Web UI: stopped unexpectedly (exit code {code}).");
        if (_webCrashes.Next(DateTime.Now) is not { } wait)
        {
            Log($"The Web Management UI stopped unexpectedly {CrashRestarts.MaxPerHour} times within an hour, so it is left off.");
            ShowWebUi(T($"Stopped: it stopped unexpectedly {CrashRestarts.MaxPerHour} times within an hour. Turn the switch off and on to try again."), Ore.Red);
            return;
        }
        var seconds = (int)wait.TotalSeconds;
        Log($"The Web Management UI stopped unexpectedly. It starts again in {seconds} seconds.");
        ShowWebUi(T($"Stopped unexpectedly: it starts again in {seconds} seconds."), Ore.Orange);
        _webRestartTimer = new System.Windows.Forms.Timer { Interval = (int)wait.TotalMilliseconds };
        _webRestartTimer.Tick += async (_, _) =>
        {
            CancelWebRestart();
            if (_main.WebUiOn && !_exiting) await StartWebUiAsync(askFirewall: false);
        };
        _webRestartTimer.Start();
    }

    private void CancelWebRestart()
    {
        _webRestartTimer?.Stop();
        _webRestartTimer?.Dispose();
        _webRestartTimer = null;
    }

    /// <summary>A new port: the firewall rule is changed in place (one UAC prompt) and the web server starts again on it.</summary>
    private async Task ApplyWebPortAsync()
    {
        if (!int.TryParse(_webPortBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            Prompt.Show(this, new TaskDialogPage { Caption = T("Port"), Heading = T("Enter a port from 1 to 65535."), Icon = TaskDialogIcon.Warning, Buttons = { TaskDialogButton.OK } });
            _webPortBox.Text = _main.WebUiPort.ToString(CultureInfo.InvariantCulture);
            return;
        }
        if (port == _main.WebUiPort) return;
        var wasRunning = _webUi.Running;
        if (wasRunning) await StopWebUiAsync();
        _main.WebUiPort = port;
        SaveSettings();
        _appLog.Info($"Web UI: port changed to {port}.");
        if (_main.WebUiOn) await StartWebUiAsync(askFirewall: true);
    }

    /// <summary>The certificate's password, making a new self-signed certificate if there is none that can be read.</summary>
    private string? EnsureWebCertificate()
    {
        var password = WebUiSecret.Unprotect(_main.WebUiCertificateKey);
        if (password != null && File.Exists(WebUiHost.CertificatePath) && WebUiHost.Thumbprint(WebUiHost.CertificatePath, password) != null) return password;
        try
        {
            var (names, addresses) = WebUiHost.ThisPc();
            password = WebUiHost.MakeSelfSignedCertificate(WebUiHost.CertificatePath, names, addresses, DateTimeOffset.Now);
            _main.WebUiCertificateKey = WebUiSecret.Protect(password);
            SaveSettings();
            _appLog.Info("Web UI: made a self-signed certificate.");
            return password;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            _appLog.Error($"Web UI: the certificate could not be made: {ex.Message}");
            return null;
        }
    }

    private enum WebRule { Missing, LocalNetworkOnly, Right }

    /// <summary>
    /// Whether the web UI's firewall rule is there for this port and program, and whether it lets any address in (or, as it
    /// was made before, only the local network). Read without administrator rights.
    /// </summary>
    private static async Task<WebRule> WebFirewallRuleAsync(int port)
    {
        var rules = await FirewallRules.QueryAsync(null);
        var rule = rules?.FirstOrDefault(r => r.Name == FirewallRules.WebUiRuleName && r.Enabled && r.Inbound && r.Allow
            && r.Protocol.Equals("TCP", StringComparison.OrdinalIgnoreCase) && FirewallRules.Covers(r.LocalPort, port)
            && string.Equals(r.Program, WebUiHost.ExePath, StringComparison.OrdinalIgnoreCase));
        return rule == null ? WebRule.Missing
            : string.Equals(rule.RemoteAddress, "Any", StringComparison.OrdinalIgnoreCase) ? WebRule.Right : WebRule.LocalNetworkOnly;
    }

    /// <summary>The web server listens on this PC only: its firewall rule is missing.</summary>
    private bool _webLocalOnly;

    /// <summary>Where the running web server is reached: its Let's Encrypt name, or this PC's address (localhost if only from here).</summary>
    private string WebUiUrl() => $"https://{(_webLocalOnly ? "localhost" : _main.WebUiHttps?.Name ?? WebUiAddress())}:{_main.WebUiPort}";

    private void ShowWebUiRunning()
    {
        var (address, port) = (WebUiUrl(), _main.WebUiPort);
        if (_webLocalOnly) ShowWebUi(T($"Running at {address}, but only on this PC: the firewall rule for port {port} is missing. Turn the switch off and on to add it."), Ore.Orange);
        else ShowWebUi(T($"Running at {address}"), Ore.Green);
    }

    /// <summary>The address to show: this PC's first local network address.</summary>
    private static string WebUiAddress() =>
        WebUiHost.ThisPc().Addresses.FirstOrDefault(a => !IPAddress.IsLoopback(a))?.ToString() ?? "localhost";
}
