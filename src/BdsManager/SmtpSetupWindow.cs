namespace BdsManager;

/// <summary>An instance in the SMTP Setup window.</summary>
/// <param name="Own">Its own mail server; null while it uses the one for all instances.</param>
internal sealed record SmtpInstance(string Name, Color Colour, SmtpSettings? Own);

/// <summary>"SMTP Setup": the mail server and sender of the email notifications. Test Settings asks for an address and sends an email there with what is typed, saved or not.
/// With "Apply to all instances" off, each instance can have settings of its own. What is typed for one is remembered while another is shown.</summary>
internal sealed class SmtpSetupWindow : OreForm
{
    private const int BoxWidth = 330;

    private const int ForAllKey = -1; // the settings for all instances, beside the numbers of the instances

    private readonly OreCheckBox _forAll = Switch(T("Apply to all instances"));
    private readonly Label _instanceLabel = new() { Text = T("Instance:"), Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 10, 3) };
    private readonly OreComboBox _instance;
    private readonly Label _inherits = new() { Text = T("This instance uses the settings for all instances until you change something here."), AutoSize = true, MaximumSize = new Size(460, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 4, 3, 6) };
    private readonly SmtpSettings _shared;
    private readonly IReadOnlyList<SmtpInstance> _instances;
    private readonly Dictionary<int, SmtpSettings> _changed = []; // what was typed and isn't on screen now, or is to be saved
    private int _shown;
    private bool _dirty;
    private bool _loading;
    private readonly OreTextBox _server = new() { Width = BoxWidth, MaxLength = 255 };
    private readonly OreNumberBox _port = new() { Minimum = 1, Maximum = 65535, Width = 150 };
    private readonly OreCheckBox _verify = Switch(T("Verify the SSL/TLS certificate of SMTP server"));
    private readonly OreCheckBox _authenticate = Switch(T("Authentication required"));
    private readonly OreTextBox _username = new() { Width = BoxWidth, MaxLength = 320 };
    private readonly OreTextBox _password = new() { Width = BoxWidth, MaxLength = 1000, UseSystemPasswordChar = true };
    private readonly OreCheckBox _secure = Switch(T("Secure connection (SSL/TLS) required"));
    private readonly OreTextBox _senderName = new() { Width = BoxWidth, MaxLength = 100 };
    private readonly OreTextBox _senderEmail = new() { Width = BoxWidth, MaxLength = 320 };
    private readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(540, 0), UseMnemonic = false, Margin = new Padding(6, 8, 3, 0) };
    private readonly OreButton _test = new() { Text = T("Test Settings"), AutoSize = true, Kind = ButtonKind.Caution, Anchor = AnchorStyles.Left };
    private readonly CancellationTokenSource _closed = new();
    private readonly Func<SmtpSettings, IReadOnlyList<string>, CancellationToken, Task> _send;
    private readonly Func<IReadOnlyList<string>, IReadOnlyList<string>?> _askTo;
    private IReadOnlyList<string> _recipients;
    private bool _testing;
    private bool _passed;

    /// <summary>Whether the settings for all instances are used for every instance.</summary>
    public bool ForAll => _forAll.Checked;

    /// <summary>After OK: the changed settings for all instances, or null if they stay as they were.</summary>
    public SmtpSettings? ChangedShared => _changed.GetValueOrDefault(ForAllKey);

    /// <summary>After OK: the changed settings of the instances, by their place in the list.</summary>
    public IEnumerable<(int Instance, SmtpSettings Settings)> ChangedInstances => _changed.Where(c => c.Key != ForAllKey).Select(c => (c.Key, c.Value));

    /// <summary>What is typed for the one shown.</summary>
    private SmtpSettings Typed => new()
    {
        Server = _server.Text.Trim(), Port = (int)_port.Value, VerifyCertificate = _verify.Checked,
        Authenticate = _authenticate.Checked, Username = _username.Text.Trim(),
        ProtectedPassword = _password.Text.Length > 0 ? WebUiSecret.Protect(_password.Text) : "",
        Secure = _secure.Checked, SenderName = _senderName.Text.Trim(), SenderEmail = _senderEmail.Text.Trim(),
    };

    internal static string TestSubject => T("Test message from BDS-Manager Notification System");
    internal static string TestBody => T("You've successfully configured your BDS-Manager Email Notification System.\n\nEnsure to select the options you'd like to enable for notification, under Server, Email Notification Configuration within the BDS-Manager app.\n\nHappy Mining!");

    /// <param name="shared">The settings for all instances.</param>
    /// <param name="forAll">Whether those are used for every instance.</param>
    /// <param name="open">The instance to begin with, by its place in the list.</param>
    /// <param name="recipients">Who the emails go to, as chosen on the Server page: the addresses the test starts with.</param>
    /// <param name="send">Sends the test email to these addresses.</param>
    /// <param name="askTo">Asks where the test email goes, starting with these addresses; null if it isn't sent after all.</param>
    public SmtpSetupWindow(SmtpSettings shared, bool forAll, IReadOnlyList<SmtpInstance> instances, int open, IReadOnlyList<string> recipients, Icon icon,
        Func<SmtpSettings, IReadOnlyList<string>, CancellationToken, Task> send,
        Func<IReadOnlyList<string>, IReadOnlyList<string>?>? askTo = null)
    {
        _send = send;
        _recipients = recipients;
        _shared = shared;
        _instances = instances;
        _askTo = askTo ?? AskTo;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("SMTP Setup");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _forAll.Checked = forAll;
        if (instances.Count == 0) _inherits.Text = T("There are no instances yet. New ones use these settings until you give them their own here.");
        _instance = new()
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = BoxWidth, MinimumSize = new Size(BoxWidth, 0), AccessibleName = T("Instance the SMTP settings apply to"),
            ColourOf = i => i < _instances.Count ? _instances[i].Colour : null,
        };
        _instance.Items.AddRange([.. instances.Select(i => i.Name)]);
        if (instances.Count > 0) _instance.SelectedIndex = Math.Clamp(open, 0, instances.Count - 1);

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var row = 0; // each in a row of its own number, so none moves when others are hidden
        void Field(string label, Control box, int indent = 0)
        {
            box.AccessibleName = label.TrimEnd(':', '：', ' ');
            grid.Controls.Add(new Label { Text = label, Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6 + indent, 3, 10, 3) }, 0, row);
            grid.Controls.Add(box, 1, row++);
        }
        void Line(Control control)
        {
            grid.Controls.Add(control, 0, row++);
            grid.SetColumnSpan(control, 2);
        }
        Line(_forAll);
        grid.Controls.Add(_instanceLabel, 0, row);
        grid.Controls.Add(_instance, 1, row++);
        Line(_inherits);
        Field(T("SMTP server:"), _server);
        Field(T("SMTP port:"), _port);
        Line(_verify);
        Line(_authenticate);
        Field(T("Username:"), _username, indent: 30);
        Field(T("Password:"), _password, indent: 30);
        Line(_secure);
        Field(T("Sender name:"), _senderName);
        Field(T("Sender email:"), _senderEmail);

        var save = new OreButton { Text = T("Save"), AutoSize = true, Kind = ButtonKind.Primary, MinimumSize = new Size(100, 0) };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(100, 0) };
        var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        right.Controls.AddRange([cancel, save]);
        var buttons = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.Controls.Add(_test);
        buttons.Controls.Add(right);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(grid);
        stack.Controls.Add(_result);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = save;
        CancelButton = cancel;

        Display();
        _forAll.CheckedChanged += (_, _) => SwitchTo();
        _instance.SelectedIndexChanged += (_, _) => SwitchTo();
        _authenticate.CheckedChanged += (_, _) => EnableAccount();
        foreach (var box in new[] { _server, _username, _password, _senderName, _senderEmail }) box.TextChanged += (_, _) => Changed();
        foreach (var box in new[] { _verify, _authenticate, _secure }) box.CheckedChanged += (_, _) => Changed();
        _port.ValueChanged += (_, _) => Changed();
        _test.Click += async (_, _) => await TestAsync();
        save.Click += (_, _) => { if (Keep()) DialogResult = DialogResult.OK; };
        ActiveControl = _server;
        TitleStrip.OnTopOf(this, OreIcons.Email);
        ResumeLayout();
    }

    private static OreCheckBox Switch(string text) => new() { Text = text, AutoSize = true, Switch = true, Margin = new Padding(6, 8, 3, 8) };

    private void EnableAccount() => _username.Enabled = _password.Enabled = _authenticate.Checked;

    /// <summary>Another instance, or all: what was typed is remembered, and theirs shown.</summary>
    private void SwitchTo()
    {
        Remember();
        Display();
    }

    private void Remember()
    {
        if (_dirty) _changed[_shown] = Typed;
        _dirty = false;
    }

    /// <summary>Shows the settings for all instances or those of the instance chosen.</summary>
    private void Display()
    {
        _shown = _forAll.Checked || _instances.Count == 0 ? ForAllKey : _instance.SelectedIndex;
        var shared = _changed.GetValueOrDefault(ForAllKey) ?? _shared;
        var own = _changed.GetValueOrDefault(_shown) ?? (_shown == ForAllKey ? shared : _instances[_shown].Own);
        var settings = own ?? shared;
        _loading = true;
        _server.Text = settings.Server;
        _port.Value = Math.Clamp(settings.Port, 1, 65535);
        _verify.Checked = settings.VerifyCertificate;
        _authenticate.Checked = settings.Authenticate;
        _username.Text = settings.Username;
        _password.Text = WebUiSecret.Unprotect(settings.ProtectedPassword) ?? "";
        _secure.Checked = settings.Secure;
        _senderName.Text = settings.SenderName;
        _senderEmail.Text = settings.SenderEmail;
        _loading = false;
        _instanceLabel.Visible = _instance.Visible = _shown != ForAllKey;
        _inherits.Visible = own == null || (_instances.Count == 0 && !_forAll.Checked);
        EnableAccount();
        _passed = false;
        _test.Enabled = true;
        _result.Text = "";
    }

    /// <summary>
    /// Whether everything changed can be saved; if not, shows the first that can't, and why. What was changed on the other
    /// side of "Apply to all instances" isn't in use, so it is only left out if it can't be saved.
    /// </summary>
    private bool Keep()
    {
        Remember();
        if ((_forAll.Checked || (_instances.Count == 0 && _changed.ContainsKey(ForAllKey))) && !Check()) return false;
        foreach (var (key, settings) in _changed.OrderBy(c => c.Key).ToList())
        {
            if (Problem(settings) is not { } problem) continue;
            if (_forAll.Checked || key == ForAllKey)
            {
                _changed.Remove(key);
                continue;
            }
            _instance.SelectedIndex = key;
            Say(problem, Ore.Orange);
            return false;
        }
        return true;
    }

    /// <summary>Other settings than those tested: they can be tested again.</summary>
    private void Changed()
    {
        if (_testing || _loading) return; // the boxes are greyed out during a test
        _dirty = true;
        if (_shown != ForAllKey) _inherits.Visible = false;
        _passed = false;
        _test.Enabled = true;
        _result.Text = "";
    }

    private void Say(string text, Color colour)
    {
        _result.ForeColor = colour;
        _result.Text = text;
    }

    /// <summary>Whether what is typed can be used; if not, says why.</summary>
    private bool Check()
    {
        var problem = Problem(Typed);
        if (problem != null) Say(problem, Ore.Orange);
        return problem == null;
    }

    private static string? Problem(SmtpSettings typed) =>
        typed.Server.Length == 0 ? T("Type the name of the SMTP server.")
            : typed.Authenticate && typed.Username.Length == 0 ? T("Type the username, or turn off Authentication required.")
            : !SmtpSettings.IsAddress(typed.SenderEmail) ? T("Type a sender email such as name@example.com.")
            : null;

    private IReadOnlyList<string>? AskTo(IReadOnlyList<string> first)
    {
        using var window = new TestEmailDialog(first, Icon!);
        return window.ShowDialog(this) == DialogResult.OK ? window.Recipients : null;
    }

    private async Task TestAsync()
    {
        if (_testing || _passed || !Check()) return;
        var typed = Typed;
        if (_askTo(EmailSender.To(typed, _recipients)) is not { Count: > 0 } to) return;
        _recipients = to; // where another test starts
        _testing = true;
        Freeze(true);
        Say(T("Sending a test email…"), Ore.Muted);
        try
        {
            await _send(typed, to, _closed.Token);
            if (IsDisposed || _closed.IsCancellationRequested) return;
            _passed = true;
            Say(T($"The test email was sent to {string.Join(", ", to)}."), Ore.Green);
        }
        catch (OperationCanceledException) { } // the window was closed
        catch (Exception ex) when (EmailSender.IsFailure(ex))
        {
            if (!IsDisposed) Say(EmailSender.Explain(ex), Ore.Orange);
        }
        finally
        {
            _testing = false;
            if (!IsDisposed) Freeze(false);
        }
    }

    /// <summary>Nothing can be changed while a test runs, so its result is about what is shown.</summary>
    private void Freeze(bool on)
    {
        foreach (var control in new Control[] { _instance, _server, _port, _verify, _authenticate, _secure, _senderName, _senderEmail }) control.Enabled = !on;
        if (on) _username.Enabled = _password.Enabled = false;
        else EnableAccount();
        _forAll.Enabled = !on;
        _test.Enabled = !on && !_passed;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed.Cancel();
        base.OnFormClosed(e);
    }
}
