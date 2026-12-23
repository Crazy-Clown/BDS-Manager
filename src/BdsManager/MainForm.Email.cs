namespace BdsManager;

// "Email Notification Configuration" on the Server page: emails about what happens, through the user's own mail server.
// So far there is one: a new version of BDS Manager, switched on in the Bedrock Server Updater panel. What is done and what
// goes wrong is written in the log of BDS Manager (Data\logs\BDS-Manager logs).
public sealed partial class MainForm
{
    private const int EmailChoiceCount = 8;

    private readonly OreCheckBox _emailOnBox = KeepRunningSwitch(T("Enable Email Notifications"));
    private readonly OreButton _smtpButton = new() { Text = T("SMTP Setup"), AutoSize = true, Margin = new Padding(16, 3, 3, 3) };
    private readonly OreCheckBox _emailAppUpdatesBox = KeepRunningSwitch(T("Email notification for BDS Manager Updates"));
    private OreSection? _emailSection;
    private TableLayoutPanel? _emailBody;
    private readonly OreTextBox _emailToBox = new()
    {
        Multiline = true, AcceptsReturn = true, Size = new Size(460, 84), MinimumSize = new Size(460, 84), MaxLength = 4000, AccessibleName = T("Deliver to"),
        PlaceholderText = "name@example.com, admin@example.com",
    };
    private readonly Label _emailToProblem = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(4, 2, 3, 2), Visible = false };
    private readonly OreTextBox _emailPrefixBox = new() { Width = 460, MinimumSize = new Size(460, 34), /* laid out while hidden, it would shrink */ MaxLength = 60, AccessibleName = T("Subject prefix") };
    private readonly Label _emailSubjectExample = new() { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 3, 6) };
    private readonly System.Windows.Forms.Timer _emailTyped = new() { Interval = 1000 };
    private bool _emailSending;

    private OreSection BuildEmailGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.Controls.Add(Row(_emailOnBox, _smtpButton));

        // Shown while the module is on.
        var body = _emailBody = Grid(1);
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.Margin = new Padding(0, 8, 0, 0);
        var fields = Grid(2);
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.Margin = Padding.Empty;
        var toLabel = NameLabel(T("Deliver to:"));
        toLabel.Margin = toLabel.Margin with { Top = 12 };
        var prefixLabel = NameLabel(T("Subject prefix:"));
        prefixLabel.Margin = prefixLabel.Margin with { Top = 12 };
        fields.Controls.Add(toLabel, 0, 0);
        fields.Controls.Add(_emailToBox, 1, 0);
        fields.Controls.Add(new Label { Text = T("Press Enter or type a comma between addresses. Left empty, emails go to the sender email in SMTP Setup."), AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 3, 2) }, 1, 1);
        fields.Controls.Add(_emailToProblem, 1, 2);
        fields.Controls.Add(prefixLabel, 0, 3);
        fields.Controls.Add(_emailPrefixBox, 1, 3);
        fields.Controls.Add(_emailSubjectExample, 1, 4);
        body.Controls.Add(fields);
        _emailToBox.Text = string.Join(Environment.NewLine, _main.EmailRecipients);
        _emailPrefixBox.Text = _main.EmailSubjectPrefix;
        ShowEmailSubject();

        // Placeholders: these switches do nothing yet and aren't saved.
        var choices = Grid(4);
        for (var i = 0; i < 4; i++) choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        choices.Margin = new Padding(0, 8, 0, 0);
        for (var i = 0; i < EmailChoiceCount; i++) choices.Controls.Add(Row(KeepRunningSwitch(T($"Dummy option {i + 1}"))), i % 4, i / 4);
        body.Controls.Add(choices);
        all.Controls.Add(body);

        _emailSection = Group(T("Email Notification Configuration"), all);
        ShowEmail();
        _emailOnBox.CheckedChanged += (_, _) => For(null, () => SwitchEmail(_emailOnBox.Checked));
        _emailAppUpdatesBox.CheckedChanged += (_, _) => For(null, () => SwitchEmailAppUpdates(_emailAppUpdatesBox.Checked));
        // Saved when typing pauses, and when the box is left; only then is what isn't an address pointed out.
        _emailTyped.Tick += (_, _) => For(null, () => SaveEmailTexts(left: false));
        foreach (var box in new[] { _emailToBox, _emailPrefixBox })
        {
            box.TextChanged += (_, _) => { _emailTyped.Stop(); _emailTyped.Start(); _emailToProblem.Visible = false; ShowEmailSubject(); };
            box.Leave += (_, _) => For(null, () => SaveEmailTexts(left: true));
        }
        _smtpButton.Click += (_, _) => For(null, SetUpSmtp);
        return _emailSection;
    }

    private void ShowEmailSubject() =>
        _emailSubjectExample.Text = T($"Example subject: {EmailSender.Subject(_emailPrefixBox.Text, T($"BDS Manager update available: {"4.11.0"}"))}");

    private void SaveEmailTexts(bool left)
    {
        _emailTyped.Stop();
        var (good, bad) = EmailSender.ReadRecipients(_emailToBox.Text);
        if (left)
        {
            _emailToProblem.Text = bad.Count > 0 ? T($"Not an email address, so left out: {string.Join(", ", bad)}") : "";
            _emailToProblem.Visible = bad.Count > 0;
        }
        var prefix = _emailPrefixBox.Text.Trim();
        if (good.SequenceEqual(_main.EmailRecipients) && prefix == _main.EmailSubjectPrefix) return;
        _main.EmailRecipients = good;
        _main.EmailSubjectPrefix = prefix;
        SaveSettings();
    }

    private void ShowEmail()
    {
        _emailOnBox.Checked = _emailBody!.Visible = _main.EmailModule;
        _emailAppUpdatesBox.Checked = _main.EmailAppUpdates;
        _emailSection!.SetSummary(_main.EmailModule ? "" : T("Off"), Ore.Muted);
    }

    private void SwitchEmail(bool on)
    {
        if (_main.EmailModule == on) return;
        _main.EmailModule = on;
        SaveSettings();
        _appLog.Info(on ? "SMTP: email notifications were turned on" : "SMTP: email notifications were turned off; the SMTP settings are kept");
        ShowEmail();
    }

    /// <summary>"Email notification for BDS Manager Updates". It needs the module and a mail server, so says so if they aren't there yet.</summary>
    private void SwitchEmailAppUpdates(bool on)
    {
        if (_main.EmailAppUpdates == on) return;
        _main.EmailAppUpdates = on;
        SaveSettings();
        _appLog.Info($"SMTP: emails about new versions of BDS Manager were turned {(on ? "on" : "off")}");
        if (on && !(_main.EmailModule && _main.Smtp.Ready))
            Prompt.Message(this, T("Emails are sent once Email Notification Configuration, further down on this page, is on and its SMTP Setup is filled in."), TaskDialogIcon.Information);
    }

    private void SetUpSmtp()
    {
        SaveEmailTexts(left: true); // the test goes to what is typed now
        using var window = new SmtpSetupWindow(_main.Smtp, _main.EmailRecipients, _appIcon, (settings, cancel) =>
            EmailSender.SendAsync("the test email", settings, _main.EmailRecipients, SmtpSetupWindow.TestSubject, SmtpSetupWindow.TestBody, _appLog, cancel));
        if (window.ShowDialog(this) != DialogResult.OK) return;
        _main.Smtp = window.Settings;
        SaveSettings();
        _appLog.Info($"SMTP: the settings were saved ({_main.Smtp.Server}:{_main.Smtp.Port})");
    }

    /// <summary>One email for each new version of BDS Manager. One that couldn't be sent is tried again at the next check.</summary>
    private async Task EmailAppUpdateFoundAsync(AppRelease release)
    {
        if (_emailSending || !_main.EmailAppUpdates || _main.EmailAppUpdateSent == release.Text) return;
        if (!_main.EmailModule || !_main.Smtp.Ready)
        {
            _appLog.Warning($"SMTP: no email about BDS Manager {release.Text}: {(_main.EmailModule ? "SMTP Setup isn't filled in" : "email notifications are off")}");
            return;
        }
        _emailSending = true;
        try
        {
            var (version, installed) = (release.Text, AppUpdate.Current);
            await EmailSender.SendAsync($"the email about BDS Manager {version}", _main.Smtp, _main.EmailRecipients,
                EmailSender.Subject(_main.EmailSubjectPrefix, T($"BDS Manager update available: {version}")),
                T($"BDS Manager {version} is available (installed: {installed}).") + $"\n\n{release.Page.AbsoluteUri}", _appLog);
            _main.EmailAppUpdateSent = version;
            SaveSettings();
        }
        catch (Exception ex) when (EmailSender.IsFailure(ex)) { } // it is in the log
        finally { _emailSending = false; }
    }
}
