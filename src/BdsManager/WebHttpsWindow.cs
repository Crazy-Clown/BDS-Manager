namespace BdsManager;

/// <summary>What the HTTPS setup was told, and what of it differs from the setup there was (everything, the first time).</summary>
internal sealed record WebHttpsPlan(string Token, DateTime? TokenExpiresUtc, CloudflareZone Zone, string Name, string Address, bool Staging,
    WebHttpsChange Changes = WebHttpsChange.All);

/// <summary>What was changed in an existing setup. Only what it needs is done again.</summary>
[Flags]
internal enum WebHttpsChange
{
    None = 0,
    Token = 1,
    /// <summary>Another address of this PC: the A record is pointed at it.</summary>
    Address = 2,
    /// <summary>Another name or domain: a new A record and a new certificate.</summary>
    Name = 4,
    /// <summary>The practice switch: a certificate from the other server.</summary>
    Staging = 8,
    All = Token | Address | Name | Staging,
}

internal static class WebHttpsChanges
{
    /// <summary>The stages these changes need: a new token alone needs none, only saving.</summary>
    public static IReadOnlyList<WebHttpsStage> Stages(WebHttpsChange changes)
    {
        List<WebHttpsStage> stages = [];
        if ((changes & (WebHttpsChange.Name | WebHttpsChange.Address)) != 0) stages.Add(WebHttpsStage.Record);
        if ((changes & (WebHttpsChange.Name | WebHttpsChange.Staging)) != 0) stages.AddRange([WebHttpsStage.Certificate, WebHttpsStage.Install]);
        if (stages.Count > 0) stages.Add(WebHttpsStage.Test);
        return stages;
    }
}

/// <summary>An address of this PC that the name can point at, and the network adapter it belongs to.</summary>
internal sealed record PcAddress(string Address, string Adapter);

/// <summary>The steps of the HTTPS setup that are done after Set Up, in their order.</summary>
internal enum WebHttpsStage { Record, Certificate, Install, Test }

/// <summary>
/// Let's Encrypt for the Web Management UI: a trusted certificate for a name such as bds.example.com, on a domain that is on
/// Cloudflare. The token is checked and the zones it can edit are listed; then the name, the A record (DNS only, pointing at
/// this PC on the local network), the certificate (a DNS-01 challenge: no port is opened to the internet), putting it in
/// the web server and a test from this PC.
/// </summary>
internal sealed class WebHttpsWindow : WizardWindow<WebHttpsStage>
{
    private readonly SetupStep _cloudflareStep = new(T("Cloudflare"), OreIcons.Network, choices: true);
    private readonly SetupStep _nameStep = new(T("Name"), OreIcons.Web, choices: true);
    private readonly SetupStep _recordStep = new(T("DNS record"), OreIcons.Network, choices: false);
    private readonly SetupStep _certificateStep = new(T("Certificate"), OreIcons.Permissions, choices: false);
    private readonly SetupStep _installStep = new(T("Web server"), OreIcons.Web, choices: false);
    private readonly SetupStep _testStep = new(T("Test"), OreIcons.Web, choices: false);
    private readonly OreTextBox _token = new() { Width = 420, UseSystemPasswordChar = true };
    private readonly OreButton _check = new() { Text = T("Check Token"), AutoSize = true };
    private readonly OreButton _openTokens = new() { Text = T("Open Cloudflare API Tokens"), AutoSize = true };
    private readonly Label _checked = Note("");
    private readonly OreComboBox _zone = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly OreTextBox _label = new() { Width = 200, MaxLength = 63, Text = "bds" };
    private readonly Label _preview = Note("");
    private readonly OreComboBox _address = new() { Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly OreCheckBox _staging = Switch(T("Practice run with Let's Encrypt's test server"));
    private readonly OreButton _go = new() { AutoSize = true, Kind = ButtonKind.Primary };
    private readonly IReadOnlyList<PcAddress> _addresses;
    private readonly int _port;
    private readonly string? _wantedZone;
    private readonly WebHttps? _before;
    private readonly string _beforeToken;
    private IReadOnlyList<CloudflareZone> _zones = [];
    private string? _checkedToken, _tokenProblem;
    private DateTime? _tokenExpires;
    private bool _checking;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<WebHttpsPlan, Task>? Run { private get; init; }

    private SetupStep[] Editable => [_cloudflareStep, _nameStep];

    /// <param name="before">The setup of an earlier time, to start from; null the first time.</param>
    /// <param name="token">The token kept from then, if it can still be read.</param>
    public WebHttpsWindow(WebHttps? before, string? token, IReadOnlyList<PcAddress> addresses, int port, Action<string> openPage, Icon icon)
    {
        _addresses = addresses;
        _port = port;
        _wantedZone = before?.ZoneName;
        (_before, _beforeToken) = (before, token ?? "");
        _token.Text = token ?? "";
        if (before is { ZoneName.Length: > 0 })
            _label.Text = string.Equals(before.Name, before.ZoneName, StringComparison.OrdinalIgnoreCase) ? ""
                : before.Name.EndsWith("." + before.ZoneName, StringComparison.OrdinalIgnoreCase) ? before.Name[..^(before.ZoneName.Length + 1)] : _label.Text;
        _staging.Checked = before?.Staging == true;
        foreach (var a in addresses) _address.Items.Add($"{a.Address}  ·  {a.Adapter}");
        var keep = addresses.ToList().FindIndex(a => a.Address == before?.Address);
        if (_address.Items.Count > 0) _address.SelectedIndex = Math.Max(0, keep);

        Add(_cloudflareStep, T("API token"), _token,
            T("In Cloudflare: My Profile → API Tokens → Create Token → the \"Edit zone DNS\" template. Under Zone Resources, choose only your domain. Create the token and paste it here. Choose no expiry date and no IP filter, so renewals keep working. BDS Manager keeps it encrypted, for this Windows user only."));
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([_check, _openTokens]);
        _cloudflareStep.Body.Controls.Add(buttons);
        _cloudflareStep.Body.Controls.Add(_checked);

        Add(_nameStep, T("Domain"), _zone);
        Add(_nameStep, T("Name"), _label);
        _nameStep.Body.Controls.Add(Note(T("Leave it empty to use the domain itself.")));
        _nameStep.Body.Controls.Add(_preview);
        Add(_nameStep, T("Address of this PC"), _address,
            T("The name points at this address on your local network. Reserve it for this PC in your router, so it stays the same. If it changes anyway, BDS Manager updates the name."));
        _nameStep.Body.Controls.Add(_staging);
        _nameStep.Body.Controls.Add(Note(T("For trying the setup out: browsers don't trust the test server's certificates, and its limits are higher.")));

        var agreement = Note(before == null
            ? T("Let's Encrypt issues the certificate for free. By clicking Set Up you accept the Let's Encrypt Subscriber Agreement.")
            : T("Let's Encrypt issues the certificate for free. By clicking Apply Changes you accept the Let's Encrypt Subscriber Agreement."));
        _check.Click += async (_, _) => await CheckTokenAsync();
        _openTokens.Click += (_, _) => openPage(CloudflareApi.TokensPage);
        _go.Click += async (_, _) => await GoAsync();
        PreviousButton.Click += (_, _) => { if (OpenStep is { } open && Array.IndexOf(Editable, open) is > 0 and var at) Toggle(Editable[at - 1]); };
        _token.TextChanged += (_, _) => { _tokenProblem = null; Check(); };
        foreach (var box in new Control[] { _label, _zone, _address }) box.TextChanged += (_, _) => Check();
        _zone.SelectedIndexChanged += (_, _) => Check();
        _address.SelectedIndexChanged += (_, _) => Check();
        _staging.CheckedChanged += (_, _) => Check();
        Build(T("Set Up Let's Encrypt"), icon, [_cloudflareStep, _nameStep, _recordStep, _certificateStep, _installStep, _testStep],
            new Dictionary<WebHttpsStage, SetupStep>
            {
                [WebHttpsStage.Record] = _recordStep, [WebHttpsStage.Certificate] = _certificateStep,
                [WebHttpsStage.Install] = _installStep, [WebHttpsStage.Test] = _testStep,
            }, null, [agreement], _go);
        Heading.Text = T("Set Up Let's Encrypt");
        Intro.Text = T("A trusted certificate for the Web Management UI, so browsers no longer warn. It needs a domain on Cloudflare, such as example.com; the Web Management UI gets a name in it, such as bds.example.com. No port is opened to the internet. Nothing is changed before you click Set Up.");
        if (Managing)
        {
            Text = Heading.Text = T("Let's Encrypt Setup");
            Intro.Text = T("The setup as it is. Change what you need, then click Apply Changes: only what changed is done again. Another address only updates the DNS record; another name, or the practice switch, gets a new certificate.");
        }
        Check();
        ShowSteps();
    }

    /// <summary>An existing setup is opened to look at or change: Apply Changes or Close, no going through it all again.</summary>
    private bool Managing => _before != null;

    /// <summary>What differs from the setup there was; everything the first time.</summary>
    private WebHttpsChange Changes()
    {
        if (_before == null) return WebHttpsChange.All;
        var changes = WebHttpsChange.None;
        if (_token.Text.Trim() != _beforeToken) changes |= WebHttpsChange.Token;
        var zone = Zone?.Name ?? _wantedZone ?? "";
        if (WebHttps.LabelProblem(NamePart) != null || !string.Equals(WebHttps.FullName(NamePart, zone), _before.Name, StringComparison.OrdinalIgnoreCase))
            changes |= WebHttpsChange.Name;
        if (Address?.Address != _before.Address) changes |= WebHttpsChange.Address; // also when this PC no longer has the address
        if (_staging.Checked != _before.Staging) changes |= WebHttpsChange.Staging;
        return changes;
    }

    private CloudflareZone? Zone => _zone.SelectedIndex is >= 0 and var i && i < _zones.Count ? _zones[i] : null;

    private string NamePart => _label.Text.Trim().ToLowerInvariant();

    private PcAddress? Address => _address.SelectedIndex is >= 0 and var i && i < _addresses.Count ? _addresses[i] : null;

    private bool TokenOk => _checkedToken != null && _checkedToken == _token.Text.Trim() && _zones.Count > 0;

    private string? CloudflareProblem() =>
        _token.Text.Trim().Length == 0 ? T("Paste the API token.")
        : _checking ? T("Checking the token…")
        : _tokenProblem ?? (TokenOk ? null : T("Click Check Token."));

    private string? NameProblem()
    {
        if (!TokenOk || Zone == null) return _checking ? T("Waiting for the token check: the domains come from it…") : T("Check the token first.");
        return WebHttps.LabelProblem(NamePart) switch
        {
            "too long" => T("The name can be at most 63 characters long."),
            "characters" => T("Use only letters, digits and hyphens, not at the start or the end."),
            _ => Address == null ? T("This PC has no network address to point the name at.") : null,
        };
    }

    /// <summary>"Token expires on 2027-03-01" or "The token doesn't expire".</summary>
    internal static string TokenExpiryText(DateTime? expiresUtc)
    {
        if (expiresUtc is not { } expires) return T("The token doesn't expire");
        var day = expires.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture);
        return T($"Token expires on {day}");
    }

    private void Check()
    {
        var cloudflare = CloudflareProblem();
        _cloudflareStep.Show(cloudflare != null ? SetupState.Problem : SetupState.Ready,
            cloudflare ?? (_zones.Count == 1 ? T("The token works · 1 domain") : T($"The token works · {_zones.Count} domains")) + Dot + TokenExpiryText(_tokenExpires));
        var soon = TokenOk && _tokenExpires is { } expires && expires - DateTime.UtcNow <= TimeSpan.FromDays(30);
        _checked.Text = cloudflare != null && _tokenProblem != null ? _tokenProblem
            : TokenOk ? T($"Domains it can edit: {string.Join(", ", _zones.Select(z => z.Name))}")
                + (soon ? "\n" + T("The token expires within 30 days. Make one without an expiry date, so renewals keep working.") : "")
            : "";
        _checked.ForeColor = _tokenProblem != null ? Ore.Red : soon ? Ore.Orange : Ore.Muted;
        _check.Enabled = !_checking && _token.Text.Trim().Length > 0;
        var name = NameProblem();
        var full = Zone is { } zone && WebHttps.LabelProblem(NamePart) == null ? WebHttps.FullName(NamePart, zone.Name) : null;
        _preview.Text = full != null ? T($"The Web Management UI will be at https://{full}:{_port}") : "";
        _nameStep.Show(name != null ? SetupState.Problem : SetupState.Ready, name ?? $"{full}  →  {Address!.Address}" + (_staging.Checked ? Dot + T("practice run") : ""));
        _recordStep.Show(SetupState.Ready, full != null ? T($"An A record for {full}, DNS only, pointing at this PC") : T("An A record for the name, DNS only, pointing at this PC"));
        _certificateStep.Show(SetupState.Ready, T("From Let's Encrypt, checked with a TXT record that is removed right after. About a minute."));
        _installStep.Show(SetupState.Ready, T("Used by the web server at once, without a restart. It renews by itself before it ends."));
        _testStep.Show(SetupState.Ready, T("Opened from this PC by its name, as a browser would."));
        ShowButton();
    }

    private async Task CheckTokenAsync()
    {
        var token = _token.Text.Trim();
        if (_checking || token.Length == 0) return;
        _checking = true;
        _tokenProblem = null;
        Check();
        try
        {
            using var api = new CloudflareApi(token);
            var check = await api.VerifyAsync();
            if (!check.Active) _tokenProblem = T("Cloudflare doesn't accept this token. Copy it again, or make a new one.");
            else
            {
                var zones = await api.ZonesAsync();
                if (zones.Count == 0) _tokenProblem = T("The token works, but it can't see any domain. Give it Zone Resources with your domain, and add the permission Zone · Zone · Read if the list stays empty.");
                else
                {
                    _zones = zones;
                    _checkedToken = token;
                    _tokenExpires = check.ExpiresUtc;
                    _zone.Items.Clear();
                    foreach (var zone in zones) _zone.Items.Add(zone.Name);
                    var at = zones.ToList().FindIndex(z => string.Equals(z.Name, _wantedZone, StringComparison.OrdinalIgnoreCase));
                    _zone.SelectedIndex = Math.Max(0, at);
                }
            }
        }
        catch (CloudflareException ex) { _tokenProblem = ex.TokenRefused ? T("Cloudflare doesn't accept this token. Copy it again, or make a new one.") : ex.Message; }
        finally
        {
            _checking = false;
            if (!IsDisposed) Check();
        }
    }

    private void ShowButton()
    {
        if (Managing)
        {
            // Close while nothing differs from the setup; Apply Changes once something does (and it can be done).
            var changed = Changes() != WebHttpsChange.None;
            var label = changed ? T("Apply Changes") : T("Close");
            if (_go.Text != label) _go.Text = label;
            _go.Enabled = !changed || (CloudflareProblem() == null && NameProblem() == null);
            if (!Working) Cancel.Visible = changed; // Cancel only makes sense with changes to forget
            PreviousButton.Visible = false;
            return;
        }
        var text = OpenStep != null ? T("Continue") : T("Set Up");
        if (_go.Text != text) _go.Text = text;
        _go.Enabled = OpenStep != null || (CloudflareProblem() == null && NameProblem() == null);
        PreviousButton.Visible = !Working && OpenStep is { } open && Array.IndexOf(Editable, open) > 0;
    }

    protected override void StepsToggled() => ShowButton();

    protected override void Opened(SetupStep step) => ActiveControl = step == _cloudflareStep ? _token : _label;

    /// <summary>It opens at the token the first time; an existing setup opens with all its steps folded. A token kept from before is checked by itself.</summary>
    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (OpenStep == null && !Working && !Managing) Toggle(_cloudflareStep, top: true);
        if (_token.Text.Length > 0) await CheckTokenAsync();
    }

    private async Task GoAsync()
    {
        if (Working) return;
        if (Managing)
        {
            var changes = Changes();
            if (changes == WebHttpsChange.None) { Close(); return; }
            if (!_go.Enabled || Run == null || Zone is not { } changedZone || Address is not { } changedAddress) return;
            if (OpenStep is { } folded) Toggle(folded);
            _go.Visible = false;
            Cancel.Visible = true;
            ShowProgress(WebHttpsChanges.Stages(changes), T("Applying the changes"),
                T("Only what changed is done again. Cloudflare and Let's Encrypt are asked over the internet."));
            await Run(new WebHttpsPlan(_checkedToken!, _tokenExpires, changedZone, WebHttps.FullName(NamePart, changedZone.Name), changedAddress.Address,
                _staging.Checked, changes));
            if (Working) Fail(T("The changes were not applied"), T("Something went wrong. BDS Manager's log on the Logs page has the details."));
            Cancel.Text = T("Close");
            return;
        }
        if (OpenStep is { } open)
        {
            var next = Array.IndexOf(Editable, open) + 1;
            if (next > 0 && next < Editable.Length) Toggle(Editable[next]);
            else Toggle(open);
            return;
        }
        if (!_go.Enabled || Run == null || Zone is not { } zone || Address is not { } address) return;
        _go.Visible = false;
        ShowProgress([WebHttpsStage.Record, WebHttpsStage.Certificate, WebHttpsStage.Install, WebHttpsStage.Test],
            T("Setting up Let's Encrypt"), T("This takes a minute or two. Cloudflare and Let's Encrypt are asked over the internet."));
        await Run(new WebHttpsPlan(_checkedToken!, _tokenExpires, zone, WebHttps.FullName(NamePart, zone.Name), address.Address, _staging.Checked));
        if (Working) Fail(T("Let's Encrypt was not set up"), T("Something went wrong. BDS Manager's log on the Logs page has the details."));
        Cancel.Text = T("Close");
    }
}
