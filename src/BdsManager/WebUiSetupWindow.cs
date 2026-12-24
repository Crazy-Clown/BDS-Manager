using System.Globalization;

namespace BdsManager;

/// <summary>What the setup of the Web Management UI was told.</summary>
internal sealed record WebUiSetupPlan(string Name, string? Email, string Password, int Port);

/// <summary>The steps of setting up the Web Management UI, in their order.</summary>
internal enum WebUiSetupStage { Account, Port, Firewall, Start }

/// <summary>
/// The first time the Web Management UI is turned on: everything it needs, from start to finish, step by step like New World.
/// The main account (Admin, with a password of the user's choice), the port, the firewall rule (one UAC prompt), then it
/// starts and is checked. HTTPS with Let's Encrypt gets its own steps here later. Closed without finishing, the switch goes off again.
/// </summary>
internal sealed class WebUiSetupWindow : WizardWindow<WebUiSetupStage>
{
    private readonly SetupStep _accountStep = new(T("Main account"), OreIcons.Permissions, choices: true);
    private readonly SetupStep _portStep = new(T("Port"), OreIcons.Network, choices: true);
    private readonly SetupStep _firewallStep = new(T("Firewall rule"), OreIcons.Network, choices: false);
    private readonly SetupStep _startStep = new(T("Start"), OreIcons.Web, choices: false);
    private readonly OreTextBox _name = new() { Width = 260, MaxLength = WebUserStore.MaxNameLength, Text = "Admin" };
    private readonly OreTextBox _email = new() { Width = 260, MaxLength = 254, PlaceholderText = T("Optional") };
    private readonly OreTextBox _password = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly OreTextBox _again = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly OreTextBox _port = new() { Width = 120, MaxLength = 5 };
    private readonly OreButton _go = new() { AutoSize = true, Kind = ButtonKind.Primary };
    private readonly IReadOnlyList<WebUser> _existing;
    private readonly bool _ruleThere;
    private readonly int _rulePort;

    /// <summary>Does it all and tells this window how it goes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<WebUiSetupPlan, Task>? Run { private get; init; }

    private SetupStep[] Editable => [_accountStep, _portStep];

    /// <param name="ruleThere">The firewall rule for <paramref name="port"/> is there already: no UAC prompt.</param>
    public WebUiSetupWindow(IReadOnlyList<WebUser> existing, int port, bool ruleThere, Icon icon)
    {
        _existing = existing;
        _ruleThere = ruleThere;
        _rulePort = port;
        _port.Text = port.ToString(CultureInfo.InvariantCulture);
        Add(_accountStep, T("Name"), _name, T("The account you sign in with from a phone or browser. More accounts can be added later, on the Web Management page."));
        Add(_accountStep, T("Email"), _email, WebUserDialog.EmailNote);
        _password.PlaceholderText = WebUserDialog.PasswordRule;
        Add(_accountStep, T("Password"), _password);
        Add(_accountStep, T("Password again"), _again);
        Add(_portStep, T("Port"), _port, T("Phones and browsers reach BDS Manager at this port: https://this-pc:8080. 8080 suits most networks; change it only if another program uses it."));
        _go.Click += async (_, _) => await GoAsync();
        PreviousButton.Click += (_, _) => { if (OpenStep is { } open && Array.IndexOf(Editable, open) is > 0 and var at) Toggle(Editable[at - 1]); };
        foreach (var box in new[] { _name, _email, _password, _again, _port }) box.TextChanged += (_, _) => Check();
        Build(T("Set Up the Web Management UI"), icon, [_accountStep, _portStep, _firewallStep, _startStep],
            new Dictionary<WebUiSetupStage, SetupStep>
            {
                [WebUiSetupStage.Account] = _accountStep, [WebUiSetupStage.Port] = _portStep,
                [WebUiSetupStage.Firewall] = _firewallStep, [WebUiSetupStage.Start] = _startStep,
            }, null, [], _go);
        Heading.Text = T("Set Up the Web Management UI");
        Intro.Text = T("Control BDS Manager from a phone or a browser on your network. This is everything it needs, step by step. Nothing is changed before you click Set Up.");
        Check();
        ShowSteps();
    }

    private int? Port => int.TryParse(_port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is > 0 and < 65536 ? p : null;

    private string? Email => _email.Text.Trim() is { Length: > 0 } typed ? typed : null;

    private string? AccountProblem()
    {
        var name = _name.Text.Trim();
        return WebUserStore.NameProblem(name, _existing) switch
        {
            "empty" => T("Type a name."),
            "taken" => T($"There is an account named \"{name}\" already."),
            "too long" => T($"A name can be at most {WebUserStore.MaxNameLength} characters long."),
            null => WebUserDialog.EmailProblem(Email) is { } email ? email : _password.Text.Length == 0 ? T("Choose a password.") : WebUserDialog.PasswordProblem(_password.Text, _again.Text),
            _ => T("The name has characters that can't be used."),
        };
    }

    private string? PortProblem() =>
        Port is not { } port ? T("Enter a port from 1 to 65535.")
        : WebUiHost.PortTaken(port) ? T($"Port {port} is used by another program. Choose another port.") : null;

    /// <summary>Shows on each step what it does, or what is wrong with it.</summary>
    private void Check()
    {
        var account = AccountProblem();
        _accountStep.Show(account != null ? SetupState.Problem : SetupState.Ready, account ?? T($"{_name.Text.Trim()} · password chosen"));
        var port = PortProblem();
        _portStep.Show(port != null ? SetupState.Problem : SetupState.Ready, port ?? T($"Port {Port}"));
        _firewallStep.Show(SetupState.Ready, _ruleThere && Port == _rulePort
            ? T("The rule is there already")
            : T($"One UAC prompt adds a rule: TCP port {Port}, for BDS Manager's web server, from any address"));
        _startStep.Show(SetupState.Ready, T("Starts now, and whenever BDS Manager starts. It is checked from this PC."));
        ShowButton();
    }

    private void ShowButton()
    {
        var text = OpenStep != null ? T("Continue") : T("Set Up");
        if (_go.Text != text) _go.Text = text;
        _go.Enabled = OpenStep != null || (AccountProblem() == null && PortProblem() == null);
        PreviousButton.Visible = !Working && OpenStep is { } open && Array.IndexOf(Editable, open) > 0;
    }

    protected override void StepsToggled() => ShowButton();

    protected override void Opened(SetupStep step) => ActiveControl = step == _accountStep ? (_password.Text.Length == 0 && _name.Text.Length > 0 ? _password : _name) : _port;

    /// <summary>It opens at the account step, since the password has to be chosen.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (OpenStep == null && !Working) Toggle(_accountStep, top: true);
    }

    private async Task GoAsync()
    {
        if (Working) return;
        if (OpenStep is { } open)
        {
            // Continue: the next step, or back to all of them after the last one.
            var next = Array.IndexOf(Editable, open) + 1;
            if (next > 0 && next < Editable.Length) Toggle(Editable[next]);
            else Toggle(open);
            return;
        }
        if (!_go.Enabled || Run == null || Port is not { } port) return;
        _go.Visible = false;
        ShowProgress([WebUiSetupStage.Account, WebUiSetupStage.Port, WebUiSetupStage.Firewall, WebUiSetupStage.Start],
            T("Setting up the Web Management UI"), T("This takes a few seconds. Windows asks once for permission to add the firewall rule."));
        await Run(new WebUiSetupPlan(_name.Text.Trim(), Email, _password.Text, port));
        if (Working) Fail(T("The Web Management UI was not set up"), T("Something went wrong. BDS Manager's log on the Logs page has the details."));
        Cancel.Text = T("Close");
    }
}
