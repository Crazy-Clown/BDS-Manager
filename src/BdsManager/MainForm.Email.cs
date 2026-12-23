using System.Globalization;

namespace BdsManager;

// "Email Notification Configuration" on the Server page: emails about what happens, through the user's own mail server.
// They go out at the same moments as the messages on Discord (MainForm.Discord.cs), for what is switched on behind Send
// Triggers. What is done and what goes wrong is written in the log of BDS Manager (Data\logs\BDS-Manager logs).
public sealed partial class MainForm
{
    private readonly OreCheckBox _emailOnBox = KeepRunningSwitch(T("Enable Email Notifications"));
    private readonly OreButton _smtpButton = new() { Text = T("SMTP Setup"), AutoSize = true, Margin = new Padding(16, 3, 3, 3) };
    private readonly OreButton _triggersButton = new() { Text = T("Send Triggers"), AutoSize = true, Margin = new Padding(8, 3, 3, 3) };
    private readonly OreCheckBox _emailAppUpdatesBox = KeepRunningSwitch(T("Email notification for BDS Manager Updates"));
    private OreSection? _emailSection;
    private TableLayoutPanel? _emailBody;
    private readonly OreTextBox _emailToBox = new()
    {
        Multiline = true, AcceptsReturn = true, Size = new Size(460, 84), MinimumSize = new Size(460, 84), MaxLength = 4000, AccessibleName = T("Deliver to"),
        PlaceholderText = "name@example.com, admin@example.com",
    };
    private readonly Label _emailToProblem = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(4, 2, 3, 2), Visible = false };
    private readonly OreCheckBox _emailWebUsersBox = KeepRunningSwitch(T("Also send to Web UI users"));
    private readonly OreTextBox _emailPrefixBox = new() { Width = 460, MinimumSize = new Size(460, 34), /* laid out while hidden, it would shrink */ MaxLength = 60, AccessibleName = T("Subject prefix") };
    private readonly Label _emailSubjectExample = new() { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 3, 6) };
    private readonly System.Windows.Forms.Timer _emailTyped = new() { Interval = 1000 };
    private readonly HashSet<string> _emailsPending = []; // the versions an email is on its way about
    private EmailQueue? _emailQueue;
    private EmailQueue _emails => _emailQueue ??= new(_appLog);

    private OreSection BuildEmailGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.Controls.Add(Row(_emailOnBox, _smtpButton, _triggersButton));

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
        fields.Controls.Add(_emailWebUsersBox, 1, 3);
        fields.Controls.Add(new Label { Text = T("Web UI users with an email address in their account get every notification too. If Deliver to is empty, only they get them."), AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 3, 8) }, 1, 4);
        fields.Controls.Add(prefixLabel, 0, 5);
        fields.Controls.Add(_emailPrefixBox, 1, 5);
        fields.Controls.Add(_emailSubjectExample, 1, 6);
        body.Controls.Add(fields);
        _emailToBox.Text = string.Join(Environment.NewLine, _main.EmailRecipients);
        _emailWebUsersBox.Checked = _main.EmailWebUsers;
        _emailPrefixBox.Text = _main.EmailSubjectPrefix;
        ShowEmailSubject();

        all.Controls.Add(body);

        _emailSection = Group(T("Email Notification Configuration"), all);
        ShowEmail();
        _emailOnBox.CheckedChanged += (_, _) => For(null, () => SwitchEmail(_emailOnBox.Checked));
        _emailWebUsersBox.CheckedChanged += (_, _) => For(null, () => SwitchEmailWebUsers(_emailWebUsersBox.Checked));
        _emailAppUpdatesBox.CheckedChanged += (_, _) => For(null, () => SwitchEmailAppUpdates(_emailAppUpdatesBox.Checked));
        // Saved when typing pauses, and when the box is left; only then is what isn't an address pointed out.
        _emailTyped.Tick += (_, _) => For(null, () => SaveEmailTexts(left: false));
        foreach (var box in new[] { _emailToBox, _emailPrefixBox })
        {
            box.TextChanged += (_, _) => { _emailTyped.Stop(); _emailTyped.Start(); _emailToProblem.Visible = false; ShowEmailSubject(); };
            box.Leave += (_, _) => For(null, () => SaveEmailTexts(left: true));
        }
        _smtpButton.Click += (_, _) => For(null, SetUpSmtp);
        _triggersButton.Click += (_, _) => For(null, ShowTriggers);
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
        _emailAppUpdatesBox.Checked = EmailTrigger(DiscordEvent.AppUpdateAvailable);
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

    private void SwitchEmailWebUsers(bool on)
    {
        if (_main.EmailWebUsers == on) return;
        _main.EmailWebUsers = on;
        SaveSettings();
        _appLog.Info($"SMTP: sending to the web UI users with an email address was turned {(on ? "on" : "off")}");
    }

    /// <summary>"Email notification for BDS Manager Updates". It needs the module and a mail server, so says so if they aren't there yet.</summary>
    private void SwitchEmailAppUpdates(bool on)
    {
        if (EmailTrigger(DiscordEvent.AppUpdateAvailable) == on) return;
        SwitchTrigger(DiscordEvent.AppUpdateAvailable, on);
        if (on && !(_main.EmailModule && SmtpForApp.Ready))
            Prompt.Message(this, T("Emails are sent once Email Notification Configuration, further down on this page, is on and its SMTP Setup is filled in."), TaskDialogIcon.Information);
    }

    private bool EmailTrigger(DiscordEvent what) => _main.EmailTriggers.Contains(what.ToString());

    private void SwitchTrigger(DiscordEvent what, bool on)
    {
        if (EmailTrigger(what) == on) return;
        _main.EmailTriggers = on ? [.. _main.EmailTriggers, what.ToString()] : [.. _main.EmailTriggers.Where(t => t != what.ToString())];
        SaveSettings();
        _appLog.Info($"SMTP: the trigger {what} was turned {(on ? "on" : "off")}");
        ShowEmail(); // one of them has a switch in the Bedrock Server Updater panel too
    }

    private void ShowTriggers()
    {
        using var window = new SendTriggersWindow(EmailTrigger, (what, on) => For(null, () => SwitchTrigger(what, on)), _appIcon);
        window.ShowDialog(this);
    }

    private void SetUpSmtp()
    {
        SaveEmailTexts(left: true); // the test starts with the addresses typed now
        var instances = AllInstances;
        var shown = AllInfo.Select(i => new SmtpInstance(i.Name, i.Colour, For(RunOf(i.Instance), () => _settings.OwnSmtp))).ToList();
        using var window = new SmtpSetupWindow(_main.Smtp, !_main.SmtpPerInstance, shown, _main.CurrentInstance is { } open ? instances.IndexOf(open) : 0, _main.EmailRecipients, _appIcon, (settings, to, cancel) =>
            EmailSender.SendAsync("the test email", settings, to, SmtpSetupWindow.TestSubject, SmtpSetupWindow.TestBody, _appLog, cancel));
        if (window.ShowDialog(this) != DialogResult.OK) return;
        if (_main.SmtpPerInstance == window.ForAll)
        {
            _main.SmtpPerInstance = !window.ForAll;
            _appLog.Info(window.ForAll ? "SMTP: the settings apply to all instances" : "SMTP: each instance can have its own settings");
        }
        if (window.ChangedShared is { } shared)
        {
            _main.Smtp = shared;
            _appLog.Info($"SMTP: the settings for all instances were saved ({shared.Server}:{shared.Port})");
        }
        SaveSettings();
        foreach (var (index, own) in window.ChangedInstances)
        {
            if (!AllInstances.Contains(instances[index])) continue; // deleted meanwhile
            For(RunOf(instances[index]), () =>
            {
                _settings.OwnSmtp = own;
                SaveSettings();
            });
            _appLog.Info($"SMTP: the settings of an instance were saved ({own.Server}:{own.Port})");
        }
    }

    /// <summary>
    /// The mail server for emails about BDS Manager itself, which belong to no instance: the one for all instances. If only
    /// instances have one, that of the open instance, else of the first that has one.
    /// </summary>
    private SmtpSettings SmtpForApp
    {
        get
        {
            if (_main.Smtp.Ready || !_main.SmtpPerInstance) return _main.Smtp;
            var open = _main.CurrentInstance;
            return AllInstances.OrderByDescending(i => i == open).Select(i => For(RunOf(i), () => _settings.OwnSmtp)).FirstOrDefault(s => s is { Ready: true }) ?? _main.Smtp;
        }
    }

    private bool EmailWanted(DiscordEvent what) => _main.EmailModule && EmailTrigger(what);

    /// <summary>Sends an email about something that happened with the instance at hand, or with BDS Manager itself, if that is wanted.</summary>
    /// <param name="subject">The event, for the subject; its name and that of the instance if null.</param>
    /// <param name="done">Called afterwards on the window's thread, with whether it was sent.</param>
    /// <returns>False if no email is sent.</returns>
    private bool EmailAbout(DiscordEvent what, string text, string? subject = null, bool aboutApp = false, Action<bool>? done = null)
    {
        if (!EmailWanted(what)) return false;
        var instance = aboutApp ? null : Here.Instance;
        var smtp = aboutApp ? SmtpForApp : _main.SmtpPerInstance && _settings.OwnSmtp is { Ready: true } own ? own : _main.Smtp;
        if (!smtp.Ready)
        {
            _appLog.Warning($"SMTP: the trigger {what} sent no email: SMTP Setup isn't filled in");
            return false;
        }
        subject ??= DiscordEventName(what) + (instance != null ? $": {instance.Name}" : "");
        var body = text + "\n\n" + (instance != null ? $"{T("Instance:")} {instance.Name}\n" : "") + DateTime.Now.ToString("g", CultureInfo.CurrentCulture);
        _emails.Add($"the {what} email", smtp, EmailSender.WithUsers(_main.EmailRecipients, _main.EmailWebUsers ? _webUsers.Users() : []), EmailSender.Subject(_main.EmailSubjectPrefix, subject), body,
            done == null ? null : sent => RunOnUi(() => done(sent)));
        return true;
    }

    /// <summary>One email for each new version of BDS Manager. One that couldn't be sent is tried again at the next check.</summary>
    private void EmailAppUpdateFound(AppRelease release)
    {
        var (version, installed) = (release.Text, AppUpdate.Current);
        if (_main.EmailAppUpdateSent == version || !_emailsPending.Add(version)) return;
        if (!EmailAbout(DiscordEvent.AppUpdateAvailable, T($"BDS Manager {version} is available (installed: {installed}).") + $"\n{release.Page.AbsoluteUri}",
            T($"BDS Manager update available: {version}"), aboutApp: true, done: sent => For(null, () =>
            {
                _emailsPending.Remove(version);
                if (!sent) return;
                _main.EmailAppUpdateSent = version;
                SaveSettings();
            }))) _emailsPending.Remove(version);
    }

    /// <summary>The same for each new version of the Bedrock server, for the instance at hand.</summary>
    private void EmailServerUpdateFound(ServerRelease release)
    {
        var (run, version, installed) = (Here, release.DisplayText, InstalledText);
        var key = $"{run.Instance?.Name}|{version}";
        if (_settings.EmailServerUpdateSent == version || !_emailsPending.Add(key)) return;
        if (!EmailAbout(DiscordEvent.ServerUpdate, T($"Version {version} of the Bedrock server is available (installed: {installed})."), done: sent => For(run, () =>
            {
                _emailsPending.Remove(key);
                if (!sent) return;
                _settings.EmailServerUpdateSent = version;
                SaveSettings();
            }))) _emailsPending.Remove(key);
    }
}
