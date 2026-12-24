using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BdsManager;

// Web Management → HTTPS Certificate: the self-signed certificate, or a trusted one from Let's Encrypt for a name on a
// domain on Cloudflare (WebHttps). The setup is a wizard (WebHttpsWindow). Afterwards, once an hour: the certificate is
// renewed when it is due, and put in the running web server without a restart. When this PC's address changes, the name's
// A record follows it. What fails is logged, shown here, and posted once on Discord.
public sealed partial class MainForm
{
    private readonly Label _httpsStatus = new() { AutoSize = true, MaximumSize = new Size(760, 0), Margin = new Padding(3, 2, 3, 6), UseMnemonic = false };
    // Off: the self-signed certificate, on this PC's address (browsers warn once). On: a trusted one for a name on the user's own domain.
    private readonly OreCheckBox _httpsSwitch = new() { Text = T("Enable Cloudflare hosted domain support via API and LetsEncrypt Certificate"), AutoSize = true, Switch = true };
    private bool _httpsShowing; // the switch is being set to match the settings, not clicked
    private readonly OreButton _httpsRenew = new() { Text = T("Renew Now"), AutoSize = true };
    private readonly OreButton _httpsChange = new() { Text = T("Change Setup…"), AutoSize = true };
    private readonly System.Windows.Forms.Timer _httpsTimer = new() { Interval = 60 * 60 * 1000 };
    private readonly System.Windows.Forms.Timer _httpsAddressTimer = new() { Interval = 15_000 };
    private WebHttpsWindow? _httpsSetup;
    private bool _httpsBusy;

    private OreSection BuildWebHttpsGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_httpsStatus);
        grid.Controls.Add(Row(_httpsSwitch));
        grid.Controls.Add(Row(_httpsRenew, _httpsChange));
        _httpsSwitch.CheckedChanged += async (_, _) => await HttpsSwitchedAsync();
        _httpsChange.Click += async (_, _) => await SetUpWebHttpsAsync();
        _httpsRenew.Click += async (_, _) => await RenewWebCertificateAsync(force: true);

        // Once an hour, and a little after BDS Manager starts: a renewal that is due, and an address that changed.
        _httpsTimer.Tick += async (_, _) => await CheckWebHttpsAsync();
        _httpsTimer.Start();
        Shown += async (_, _) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            await CheckWebHttpsAsync();
        };
        // A new address: looked at once the network has settled.
        NetworkAddressChangedEventHandler changed = (_, _) => RunOnUi(() => { _httpsAddressTimer.Stop(); _httpsAddressTimer.Start(); });
        NetworkChange.NetworkAddressChanged += changed;
        _httpsAddressTimer.Tick += async (_, _) =>
        {
            _httpsAddressTimer.Stop();
            await UpdateWebAddressAsync();
        };
        Disposed += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged -= changed;
            _httpsTimer.Dispose();
            _httpsAddressTimer.Dispose();
        };
        ShowWebHttps();
        return Foldable("web-https", Group(T("HTTPS Certificate"), grid), OreIcons.Permissions, openAtFirst: true);
    }

    private static string Day(DateTime? utc) => utc is { } at ? at.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) : "—";

    private void ShowWebHttps()
    {
        var https = _main.WebUiHttps;
        string text;
        var colour = Ore.Muted;
        if (_httpsBusy) text = T("Getting a certificate from Let's Encrypt…");
        else if (https == null) text = T("To issue a trusted HTTPS certificate and utilize this feature, you will need a free Cloudflare account with a domain's DNS managed on it. BDS Manager will walk you through setting up your custom domain and implementing Let's Encrypt to match your domain on Cloudflare so your Web Management UI is trusted.");
        else
        {
            var (name, until, from) = (https.Name, Day(https.ExpiresUtc), Day(https.RenewFromUtc));
            text = T($"Let's Encrypt certificate for {name}, valid until {until}. It renews by itself from {from}, through your Cloudflare account.");
            colour = Ore.Green;
            if (https.Staging)
            {
                text += " " + T("It is a practice certificate from the test server: browsers don't trust it.");
                colour = Ore.Orange;
            }
            text += " " + WebHttpsWindow.TokenExpiryText(https.TokenExpiresUtc) + ".";
            if (https.TokenExpiresSoon(DateTime.UtcNow))
            {
                text += "\n" + T("The Cloudflare token expires within 30 days. Make a new one, without an expiry date, and use Change Setup…, or renewals stop.");
                colour = Ore.Orange;
            }
            if (https.Problem != null)
            {
                text += "\n" + T("The last renewal or address update failed. The Logs page shows why; it is tried again later.");
                colour = Ore.Orange;
            }
        }
        _httpsStatus.Text = text;
        _httpsStatus.ForeColor = colour;
        _httpsShowing = true;
        try { _httpsSwitch.Checked = https != null; }
        finally { _httpsShowing = false; }
        _httpsRenew.Visible = _httpsChange.Visible = https != null;
        _httpsSwitch.Enabled = _httpsRenew.Enabled = _httpsChange.Enabled = !_httpsBusy;
    }

    /// <summary>
    /// The switch: on opens the setup wizard, and stays on only if it got as far as a certificate; off asks first, then goes
    /// back to the self-signed certificate. Either way the web UI keeps answering on this PC's address.
    /// </summary>
    private async Task HttpsSwitchedAsync()
    {
        if (_httpsShowing || _httpsBusy) return;
        if (_httpsSwitch.Checked && _main.WebUiHttps == null) await SetUpWebHttpsAsync();
        else if (!_httpsSwitch.Checked && _main.WebUiHttps != null) await UseSelfSignedCertificateAsync();
        ShowWebHttps(); // what came of it: back on or off if the wizard was closed or the question answered No
    }

    // ───────────────────────────── The setup ─────────────────────────────

    private async Task SetUpWebHttpsAsync()
    {
        if (_httpsBusy) return;
        var before = _main.WebUiHttps;
        var token = before != null ? WebUiSecret.Unprotect(before.ProtectedToken) : null;
        var addresses = await Task.Run(PcAddresses);
        using var window = new WebHttpsWindow(before, token, addresses, _main.WebUiPort, OpenWebPage, _appIcon) { Run = RunWebHttpsSetupAsync };
        _httpsSetup = window;
        try { window.ShowDialog(this); }
        finally { _httpsSetup = null; }
        ShowWebHttps();
    }

    private async Task RunWebHttpsSetupAsync(WebHttpsPlan plan)
    {
        if (_httpsSetup is not { } window) return;
        _httpsBusy = true;
        ShowWebHttps();
        try
        {
            using var api = new CloudflareApi(plan.Token);
            var before = _main.WebUiHttps;
            var changes = before == null ? WebHttpsChange.All : plan.Changes; // the first time, everything
            var stages = WebHttpsChanges.Stages(changes);
            var failed = before == null ? T("Let's Encrypt was not set up") : T("The changes were not applied");

            // The same Let's Encrypt account as before, if there was one for the same server.
            var accountKey = before != null && before.Staging == plan.Staging ? WebUiSecret.Unprotect(before.ProtectedAccountKey) : null;
            var https = new WebHttps
            {
                Name = plan.Name, ZoneId = plan.Zone.Id, ZoneName = plan.Zone.Name, RecordId = before?.RecordId ?? "", Address = plan.Address,
                ProtectedToken = WebUiSecret.Protect(plan.Token),
                ProtectedAccountKey = WebUiSecret.Protect(accountKey ?? LetsEncrypt.NewAccountKey()),
                Staging = plan.Staging,
                TokenExpiresUtc = plan.TokenExpiresUtc, TokenCheckedUtc = DateTime.UtcNow,
                // Kept while the certificate stays the same.
                Thumbprint = before?.Thumbprint ?? "", IssuedUtc = before?.IssuedUtc, ExpiresUtc = before?.ExpiresUtc,
            };

            if (stages.Contains(WebHttpsStage.Record))
            {
                window.Begin(WebHttpsStage.Record);
                try
                {
                    var found = (await api.RecordsAsync(plan.Zone.Id, "A", plan.Name)).FirstOrDefault();
                    var record = found == null ? await api.CreateAsync(plan.Zone.Id, "A", plan.Name, plan.Address)
                        : found.Content == plan.Address ? found
                        : await api.UpdateAddressAsync(plan.Zone.Id, found.Id, plan.Address);
                    https.RecordId = record.Id;
                    _appLog.Info($"Web UI: Cloudflare A record {plan.Name} points at {plan.Address}{(found != null ? " (the record that was there)" : " (new record)")}.");
                }
                catch (CloudflareException ex)
                {
                    _appLog.Error($"Web UI: the A record {plan.Name} could not be set: {ex.Message}");
                    window.Fail(failed, T("Cloudflare didn't take the DNS record.") + "\n\n" + ex.Message);
                    return;
                }
                window.End(WebHttpsStage.Record, $"{plan.Name}  →  {plan.Address}");
            }

            var port = _main.WebUiPort;
            var address = $"https://{plan.Name}:{port}";
            if (!stages.Contains(WebHttpsStage.Certificate))
            {
                // A new token or address only: saved, and the certificate stays as it is.
                (https.Problem, https.ProblemUtc, https.ProblemPosted, https.ProblemIsAddress) = (null, null, false, false);
                _main.WebUiHttps = https;
                SaveSettings();
                _appLog.Info($"Web UI: Let's Encrypt setup changed ({changes}); the certificate stays.");
                if (stages.Contains(WebHttpsStage.Test)) await TestWebNameAsync(window, plan, address, port);
                window.Succeed(T("Changes Applied"), (changes & WebHttpsChange.Address) != 0
                    ? T($"{address} now points at {plan.Address}. The certificate stays as it was: it is for the name, not the address.")
                    : T("The new token is saved, and renewals use it from now on. The certificate stays as it was."));
                return;
            }

            window.Begin(WebHttpsStage.Certificate);
            IssuedCertificate issued;
            try { issued = await IssueWebCertificateAsync(https, api, step => window.Status(CertificateStepText(step), (int)step * 100 / 6)); }
            catch (Exception ex) when (ex is CertificateException or CloudflareException)
            {
                _appLog.Error($"Web UI: Let's Encrypt did not issue a certificate for {plan.Name}: {ex.Message}");
                window.Fail(failed, T("Let's Encrypt didn't issue the certificate.") + "\n\n" + ex.Message);
                return;
            }
            var until = Day(issued.ExpiresUtc);
            window.End(WebHttpsStage.Certificate, T($"Valid until {until}"));

            window.Begin(WebHttpsStage.Install);
            bool inUse;
            try { inUse = await InstallWebCertificateAsync(https, issued); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _appLog.Error($"Web UI: the certificate could not be saved: {ex.Message}");
                window.Fail(failed, T("The certificate could not be saved.") + "\n\n" + ex.Message);
                return;
            }
            window.End(WebHttpsStage.Install, inUse ? T("In use now") : T("Saved: the web server uses it when it starts"));
            _appLog.Info($"Web UI: Let's Encrypt certificate for {plan.Name}{(plan.Staging ? " (test server)" : "")}, valid until {issued.ExpiresUtc:u}.");
            Log($"The Web Management UI has a Let's Encrypt certificate for {plan.Name}.");

            await TestWebNameAsync(window, plan, address, port);
            var text = T($"Open {address} in a browser on any device on your network. The certificate renews by itself, with the Cloudflare token that BDS Manager keeps encrypted.");
            if (before != null && !string.Equals(before.Name, plan.Name, StringComparison.OrdinalIgnoreCase))
            {
                var old = before.Name;
                text += "\n\n" + T($"The DNS record {old} stays in Cloudflare: delete it there if you don't need it.");
            }
            window.Succeed(before == null ? T("Let's Encrypt Is Set Up") : T("Changes Applied"), text);
        }
        finally
        {
            _httpsBusy = false;
            ShowWebHttps();
            if (_webUi.Running) ShowWebUiRunning();
        }
    }

    /// <summary>The last stage: the name opened from this PC, as a browser on the network would.</summary>
    private async Task TestWebNameAsync(WebHttpsWindow window, WebHttpsPlan plan, string address, int port)
    {
        window.Begin(WebHttpsStage.Test);
        if (!_webUi.Running)
        {
            window.End(WebHttpsStage.Test, T("Not tested: the Web Management UI is off"), SetupState.Skipped);
            return;
        }
        var resolved = await WebHttpsTest.ResolveAsync(plan.Name);
        if (!resolved.Any(a => a.ToString() == plan.Address))
        {
            var name = plan.Name;
            var recordAddress = plan.Address;
            var problem = await WebHttpsTest.WhyNotFoundAsync(name, recordAddress, resolved);
            var foundHere = string.Join(", ", resolved);
            _appLog.Warning($"Web UI: this PC doesn't find {name} at {recordAddress} (it gets {(foundHere.Length > 0 ? foundHere : "no address")}): " + problem switch
            {
                NameProblem.Blocked => "public DNS has it, so the network blocks it (DNS rebinding protection).",
                NameProblem.OtherAddress => "public DNS has it, so an old answer or a local DNS record is in the way.",
                NameProblem.NotPublicYet => "public DNS doesn't have it yet.",
                _ => "public DNS could not be asked.",
            });
            var (title, text) = problem switch
            {
                NameProblem.Blocked => (T("Your network blocks the name"),
                    T($"The DNS record is right: public DNS gives {name} as {recordAddress}. This PC doesn't get that answer, so your router, firewall or a DNS filter such as Pi-hole blocks names that point into your own network (\"DNS rebinding protection\"). Allow your domain there, or add {name} there as a local DNS record. Other devices on your network probably have the same problem.")),
                NameProblem.OtherAddress => (T("This PC finds another address"),
                    T($"The DNS record is right: public DNS gives {name} as {recordAddress}. This PC still gets {foundHere}. It may remember the old address for a few minutes. If it stays like this, look for a local DNS record of {name} on your router or DNS filter, or in this PC's hosts file, and change it.")),
                NameProblem.NotPublicYet => (T("This PC doesn't find the name yet"),
                    T($"Public DNS doesn't give {recordAddress} for {name} yet. A new or changed record can take a few minutes to be known. If it stays like this, check the A record of {name} in Cloudflare.")),
                _ => (T("This PC doesn't find the name yet"),
                    T($"This PC can't find {name} yet. A new name can take a few minutes to be known. If it stays like this, the router or a DNS filter such as Pi-hole may block names that point into your own network (\"DNS rebinding protection\"): allow your domain there, or add the name there as a local DNS record.")),
            };
            window.Warn(WebHttpsStage.Test, title, text);
        }
        else if (_webLocalOnly)
        {
            // It listens on localhost only, so the name (this PC's network address) can't answer: no need to try.
            _appLog.Warning($"Web UI: {address} wasn't tested: the web server listens on this PC only, as its firewall rule is missing.");
            window.Warn(WebHttpsStage.Test, T("It answers on this PC only"),
                T($"The Web Management UI listens on this PC only, because its firewall rule for port {port} is missing, so other devices can't open {address} yet. Turn the Web Management UI switch off and on to add the rule."));
        }
        else if (await WebHttpsTest.OpenAsync(plan.Name, port, plan.Staging) is { } why)
        {
            why = why.TrimEnd().TrimEnd('.');
            _appLog.Warning($"Web UI: {address} didn't answer from this PC: {why}.");
            window.Warn(WebHttpsStage.Test, T("It didn't answer by its name"), T($"{address} didn't answer from this PC: {why}."));
        }
        else window.End(WebHttpsStage.Test, T($"{address} answers"));
    }

    private static string CertificateStepText(CertificateStep step) => step switch
    {
        CertificateStep.Account => T("Signing in to Let's Encrypt…"),
        CertificateStep.Order => T("Asking for a certificate…"),
        CertificateStep.Record => T("Adding the TXT record that proves the name is yours…"),
        CertificateStep.Waiting => T("Waiting until the TXT record can be seen on the internet…"),
        CertificateStep.Checking => T("Let's Encrypt is checking the TXT record…"),
        _ => T("Let's Encrypt is issuing the certificate…"),
    };

    // ───────────────────────────── Getting and using a certificate ─────────────────────────────

    private async Task<IssuedCertificate> IssueWebCertificateAsync(WebHttps https, CloudflareApi api, Action<CertificateStep> status)
    {
        if (WebUiSecret.Unprotect(https.ProtectedAccountKey) is not { } key)
        {
            // Encrypted on another PC or by another Windows user: a new account does as well.
            key = LetsEncrypt.NewAccountKey();
            https.ProtectedAccountKey = WebUiSecret.Protect(key);
        }
        return await LetsEncrypt.IssueAsync(https.Name, key, https.Staging, new CloudflareChallenge(api, https.ZoneId), status);
    }

    /// <summary>Saves the certificate and the settings, and gives it to the running web server. True if the web server uses it now.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    private async Task<bool> InstallWebCertificateAsync(WebHttps https, IssuedCertificate issued)
    {
        WebUiHost.WriteCertificate(issued.Pfx);
        _main.WebUiCertificateKey = WebUiSecret.Protect(issued.Password);
        (https.Thumbprint, https.IssuedUtc, https.ExpiresUtc) = (issued.Thumbprint, issued.IssuedUtc, issued.ExpiresUtc);
        (https.Problem, https.ProblemUtc, https.ProblemPosted, https.ProblemIsAddress) = (null, null, false, false);
        _main.WebUiHttps = https;
        SaveSettings();
        return await UseWebCertificateNowAsync(issued.Password, issued.Thumbprint);
    }

    /// <summary>The running web server takes the certificate in the file, without a restart; if it doesn't, it is started again.</summary>
    private async Task<bool> UseWebCertificateNowAsync(string password, string thumbprint)
    {
        if (!_webUi.Running) return false;
        if (_webUi.ReloadCertificate(password))
            for (var i = 0; i < 10; i++)
            {
                if (await WebUiHost.AnswersAsync(_main.WebUiPort, thumbprint)) return true;
                await Task.Delay(300);
            }
        _appLog.Warning("Web UI: the web server didn't take the new certificate, so it is started again.");
        await StopWebUiAsync();
        await StartWebUiAsync(askFirewall: false);
        return _webUi.Running;
    }

    // ───────────────────────────── Every hour ─────────────────────────────

    private async Task CheckWebHttpsAsync()
    {
        if (_exiting || IsDisposed) return;
        await CheckWebTokenAsync();
        await RenewWebCertificateAsync(force: false);
        await UpdateWebAddressAsync(readRecord: true);
    }

    /// <summary>
    /// Once a day: asks Cloudflare whether the token still works and when it expires. 30 days before it does, the app and
    /// Discord say so (once for each expiry date), since renewals stop with it.
    /// </summary>
    private async Task CheckWebTokenAsync()
    {
        if (_httpsBusy || _main.WebUiHttps is not { } https) return;
        var now = DateTime.UtcNow;
        if (https.TokenCheckDue(now) && WebUiSecret.Unprotect(https.ProtectedToken) is { } token)
        {
            try
            {
                using var api = new CloudflareApi(token);
                var check = await api.VerifyAsync();
                https.TokenCheckedUtc = now;
                if (!check.Active)
                {
                    WebHttpsFailed(https, "Cloudflare no longer accepts the token, so the certificate can't be renewed. Set up Let's Encrypt again with a new token.", TokenWarningText(https, refused: true));
                    return;
                }
                https.TokenExpiresUtc = check.ExpiresUtc;
                SaveSettings();
            }
            catch (CloudflareException ex) { _appLog.Warning($"Web UI: the Cloudflare token could not be checked: {ex.Message}"); } // tried again in an hour
        }
        if (https.TokenExpiresSoon(now) && https.TokenWarnedFor != https.TokenExpiresUtc)
        {
            _appLog.Warning($"Web UI: the Cloudflare token expires on {https.TokenExpiresUtc:u}. Make a new one and use Change Setup…, or renewals stop.");
            TellAboutApp(DiscordEvent.WebUiProblem, "⚠️", TokenWarningText(https, refused: false));
            https.TokenWarnedFor = https.TokenExpiresUtc;
            SaveSettings();
        }
        ShowWebHttps();
    }

    private static string TokenWarningText(WebHttps https, bool refused)
    {
        var (name, day) = (DiscordWebhook.Bold(https.Name), Day(https.TokenExpiresUtc));
        return refused
            ? T($"Cloudflare no longer accepts the token of the Web Management UI ({name}). Its certificate can't be renewed until a new token is set up in BDS Manager.")
            : T($"The Cloudflare token of the Web Management UI ({name}) expires on {day}. After that its certificate can't be renewed. Make a new token and use Change Setup… in BDS Manager.");
    }

    /// <param name="force">Renew Now: whether or not it is due.</param>
    private async Task RenewWebCertificateAsync(bool force)
    {
        if (_httpsBusy || _main.WebUiHttps is not { } https) return;
        var inUse = WebUiSecret.Unprotect(_main.WebUiCertificateKey) is { } password ? WebUiHost.Thumbprint(WebUiHost.CertificatePath, password) : null;
        if (!force && !https.RenewalDue(DateTime.UtcNow, inUse)) return;
        if (WebUiSecret.Unprotect(https.ProtectedToken) is not { } token)
        {
            WebHttpsFailed(https, "the certificate could not be renewed: the Cloudflare token can't be read by this Windows user on this PC. Set up Let's Encrypt again.", RenewalFailedText(https));
            return;
        }
        _httpsBusy = true;
        ShowWebHttps();
        try
        {
            using var api = new CloudflareApi(token);
            var issued = await IssueWebCertificateAsync(https, api, _ => { });
            var now = await InstallWebCertificateAsync(https, issued);
            _appLog.Info($"Web UI: Let's Encrypt renewed the certificate of {https.Name}, valid until {issued.ExpiresUtc:u}{(now ? "; in use now" : "")}.");
        }
        catch (Exception ex) when (ex is CertificateException or CloudflareException or IOException or UnauthorizedAccessException)
        {
            WebHttpsFailed(https, $"the certificate of {https.Name} could not be renewed: {ex.Message}", RenewalFailedText(https));
            if (force) Prompt.Message(this, T("The certificate could not be renewed.") + "\n\n" + ex.Message, TaskDialogIcon.Error);
        }
        finally
        {
            _httpsBusy = false;
            ShowWebHttps();
        }
    }

    private static string RenewalFailedText(WebHttps https)
    {
        var (name, until) = (DiscordWebhook.Bold(https.Name), Day(https.ExpiresUtc));
        return T($"The certificate of the Web Management UI ({name}) could not be renewed. It is valid until {until}. The Logs page of BDS Manager shows why.");
    }

    /// <summary>This PC has another address: the A record follows it. Only the record of the setup is changed.</summary>
    /// <param name="readRecord">
    /// The hourly check: Cloudflare's record is read even if this PC's address is the one noted, since an update that timed
    /// out may or may not have been made. Without it (a network change), Cloudflare is asked only when the address changed
    /// or the last update failed.
    /// </param>
    private async Task UpdateWebAddressAsync(bool readRecord = false)
    {
        if (_httpsBusy || _exiting || IsDisposed || _main.WebUiHttps is not { RecordId.Length: > 0 } https) return;
        var addresses = await Task.Run(PcAddresses);
        if (addresses.Count == 0) return; // no network just now
        // The address noted, as long as this PC still has it; otherwise the first one (that of the internet connection).
        var address = addresses.Any(a => a.Address == https.Address) ? https.Address : addresses[0].Address;
        // (Saved before ProblemIsAddress existed, an address problem is known by its words.)
        var failedBefore = https.Problem != null && (https.ProblemIsAddress || https.Problem.StartsWith("the A record", StringComparison.Ordinal));
        if (address == https.Address && !readRecord && !failedBefore) return;
        var name = DiscordWebhook.Bold(https.Name);
        var told = T($"The address of the Web Management UI ({name}) could not be updated in Cloudflare. The Logs page of BDS Manager shows why.");
        if (WebUiSecret.Unprotect(https.ProtectedToken) is not { } token)
        {
            WebHttpsFailed(https, "the A record could not be updated: the Cloudflare token can't be read by this Windows user on this PC. Set up Let's Encrypt again.", told, aboutAddress: true);
            return;
        }
        _httpsBusy = true;
        try
        {
            using var api = new CloudflareApi(token);
            var record = await api.RecordAsync(https.ZoneId, https.RecordId);
            if (record == null)
            {
                // Deleted in Cloudflare: made again, since the name is what the certificate is for.
                record = await api.CreateAsync(https.ZoneId, "A", https.Name, address);
                https.RecordId = record.Id;
                _appLog.Info($"Web UI: the A record {https.Name} was gone from Cloudflare, so it was made again, pointing at {address}.");
            }
            else if (record.Content != address)
            {
                await api.UpdateAddressAsync(https.ZoneId, https.RecordId, address);
                _appLog.Info($"Web UI: the A record {https.Name} pointed at {record.Content}, not at this PC ({address}), so it was updated.");
                Log($"The Web Management UI's name {https.Name} now points at {address}.");
            }
            https.Address = address;
            if (failedBefore) (https.Problem, https.ProblemUtc, https.ProblemPosted, https.ProblemIsAddress) = (null, null, false, false);
            SaveSettings();
        }
        catch (CloudflareException ex) { WebHttpsFailed(https, $"the A record {https.Name} could not be pointed at {address}: {ex.Message}", told, aboutAddress: true); }
        finally
        {
            _httpsBusy = false;
            ShowWebHttps();
            if (_webUi.Running) ShowWebUiRunning();
        }
    }

    /// <summary>Logged and shown; told on Discord and by email once, until it works again.</summary>
    private void WebHttpsFailed(WebHttps https, string problem, string discordText, bool aboutAddress = false)
    {
        _appLog.Warning("Web UI: " + problem);
        (https.Problem, https.ProblemUtc, https.ProblemIsAddress) = (problem, DateTime.UtcNow, aboutAddress);
        if (!https.ProblemPosted)
        {
            TellAboutApp(DiscordEvent.WebUiProblem, "⚠️", discordText);
            https.ProblemPosted = true;
        }
        SaveSettings();
        ShowWebHttps();
    }

    // ───────────────────────────── Back to self-signed ─────────────────────────────

    private async Task UseSelfSignedCertificateAsync()
    {
        if (_httpsBusy || _main.WebUiHttps is not { } https) return;
        var name = https.Name;
        var page = new TaskDialogPage
        {
            Heading = T("Remove the Let's Encrypt setup?"),
            Text = T($"Browsers warn about it again. BDS Manager forgets the Cloudflare token and stops renewing the Let's Encrypt certificate. The DNS record {name} stays in Cloudflare: delete it there if you don't need it."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page) != TaskDialogButton.Yes) return;
        _main.WebUiHttps = null;
        SaveSettings();
        try { File.Delete(WebUiHost.CertificatePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _appLog.Warning($"Web UI: the Let's Encrypt certificate file could not be deleted: {ex.Message}"); }
        _appLog.Info($"Web UI: back to a self-signed certificate; the Let's Encrypt certificate of {name} is no longer used.");
        if (_webUi.Running && EnsureWebCertificate() is { } password && WebUiHost.Thumbprint(WebUiHost.CertificatePath, password) is { } thumbprint)
            await UseWebCertificateNowAsync(password, thumbprint);
        ShowWebHttps();
        if (_webUi.Running) ShowWebUiRunning();
    }

    // ───────────────────────────── This PC ─────────────────────────────

    /// <summary>This PC's IPv4 addresses on its networks, those of the adapter with the internet connection first.</summary>
    private static IReadOnlyList<PcAddress> PcAddresses()
    {
        var (adapters, primary) = ReadAdaptersWithPrimary();
        return [.. adapters.Where(a => a.Up).OrderBy(a => a != primary)
            .SelectMany(a => a.Addresses.Select(x => new PcAddress(x.Ip, a.Name)))
            .Where(p => IPAddress.TryParse(p.Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(ip) && !p.Address.StartsWith("169.254.", StringComparison.Ordinal))
            .DistinctBy(p => p.Address)];
    }
}
