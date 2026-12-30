namespace BdsManager;

// "Discord Webhook Integration" on the Server page: posts what happens with the server on the user's own Discord server, through
// webhooks. Each instance can have two: one for a public channel (for the players) and one for a private channel (for the admins),
// each with its own choice of messages. Messages never have IP addresses, XUIDs or folders in them.
public sealed partial class MainForm
{
    private const int MaxDiscordAddressLength = 400;
    private static readonly TimeSpan DiscordExitWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EmailExitWait = TimeSpan.FromSeconds(20); // a mail server can take more than 5 seconds for one email

    /// <summary>The part of the section for one of the two channels of the instance.</summary>
    private sealed class DiscordPanel(bool isPrivate)
    {
        public bool IsPrivate => isPrivate;
        public string Title { get; } = isPrivate ? T("Private Admin Notifications") : T("Public Server Notifications");
        public Label Status { get; } = new() { AutoSize = true, Anchor = AnchorStyles.Left, MaximumSize = new Size(760, 0), UseMnemonic = false, Margin = new Padding(4, 2, 4, 6) };
        public OreButton SetUp { get; } = new() { AutoSize = true };
        public OreButton Test { get; } = new() { Text = T("Send Test Message"), AutoSize = true };
        public OreButton Remove { get; } = new() { Text = T("Disconnect Discord"), AutoSize = true };
        public List<(DiscordEvent What, OreCheckBox Box)> Choices { get; } = [.. DiscordSettings.EventsOf(isPrivate).Select(e => (e, KeepRunningSwitch(DiscordEventName(e))))];
    }

    private readonly OreCheckBox _discordOnBox = KeepRunningSwitch(T("Enable Module"));
    private readonly TableLayoutPanel _discordBody = Grid(1); // what the Settings window shows
    private OreSection? _discordSection;
    private readonly OreButton _discordSettingsButton = new() { Text = T("Settings…"), AutoSize = true };
    private OreForm? _discordWindow;
    private readonly InstanceChoice _discordChoice = new() { OnlyNames = true, Width = 330, MinimumSize = new Size(330, 0), AccessibleName = T("Instance the Discord settings apply to"), Margin = new Padding(3, 2, 3, 2) };
    private FlowLayoutPanel? _discordChoiceRow;
    /// <summary>The instance the Settings window shows and changes, chosen at its top; null while it is closed, when that is the instance that is open.</summary>
    private Instance? _discordInstance;
    private readonly OreCheckBox _discordColouredBox = KeepRunningSwitch(T("Messages in the colour of the instance"));
    private readonly DiscordPanel _discordPublic = new(false), _discordPrivate = new(true);
    private readonly OreCheckBox _discordPostBox = new() { Text = T("Post on Discord"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 5, 3, 3) };
    private readonly DiscordSender _discord;

    private bool _discordTesting;

    private DiscordPanel[] DiscordPanels => [_discordPublic, _discordPrivate];

    /// <summary>The text of the switch for a kind of message.</summary>
    internal static string DiscordEventName(DiscordEvent what) => what switch
    {
        DiscordEvent.Online => T("Server online"),
        DiscordEvent.Offline => T("Server offline"),
        DiscordEvent.Joined => T("Player joined"),
        DiscordEvent.Left => T("Player left"),
        DiscordEvent.FirstTime => T("First-time players"),
        DiscordEvent.Say => T("Console social messages"),
        DiscordEvent.RestartWarning => T("Daily restart warnings"),
        DiscordEvent.Crash => T("Server crashes"),
        DiscordEvent.BackupSucceeded => T("Backup succeeded"),
        DiscordEvent.BackupFailed => T("Backup failed"),
        DiscordEvent.ServerUpdate => T("Bedrock server updates"),
        DiscordEvent.AppUpdateAvailable => T("BDS Manager updates available"),
        DiscordEvent.AppUpdateSucceeded => T("BDS Manager update succeeded"),
        DiscordEvent.AppUpdateFailed => T("BDS Manager update failed"),
        DiscordEvent.WebUiProblem => T("Web Management UI problems"),
        _ => what.ToString(),
    };

    private OreSection BuildDiscordGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _discordSettingsButton.Margin = new Padding(16, 3, 3, 3);
        all.Controls.Add(Row(_discordOnBox, _discordSettingsButton));
        all.Controls.Add(new Label
        {
            Text = T("Each instance can post in two Discord channels: a public one for your players and a private one for your admins. Each has its own webhook and its own notifications."),
            AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(4, 4, 4, 2),
        });
        // The webhooks and the choice of messages are in a window of their own, behind Settings.
        var grid = _discordBody;
        grid.Margin = Padding.Empty;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(_discordChoiceRow = Row(NameLabel(T("Instance:")), _discordChoice));
        _discordChoice.Chosen += i => { _discordInstance = i; ShowDiscord(); };
        grid.Controls.Add(Row(_discordColouredBox));
        foreach (var panel in DiscordPanels) BuildDiscordPanel(grid, panel);
        _discordWindow = BuildDiscordWindow();
        ShowDiscord();
        _discordOnBox.CheckedChanged += (_, _) => For(null, () => SwitchDiscord(_discordOnBox.Checked));
        _discordSettingsButton.Click += (_, _) => ShowDiscordSettings();
        _discordColouredBox.CheckedChanged += (_, _) => ChangeDiscord(d => d.Coloured = _discordColouredBox.Checked);
        return _discordSection = Group(T("Discord Webhook Integration"), all);
    }

    /// <summary>The window behind Settings. It is made once and only hidden when it closes, so it keeps what it shows.</summary>
    private OreForm BuildDiscordWindow()
    {
        var window = new OreForm
        {
            Text = T("Discord Webhook Integration"), Icon = _appIcon, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AutoScaleDimensions = new SizeF(96F, 96F), AutoScaleMode = AutoScaleMode.Dpi,
        };
        var close = new OreButton { Text = T("Close"), AutoSize = true, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right, Margin = new Padding(3, 14, 3, 0), MinimumSize = new Size(110, 0) };
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // as wide as the row of buttons and the two columns of switches need, in every language
        stack.Controls.Add(_discordBody);
        stack.Controls.Add(close);
        window.Controls.Add(stack);
        window.CancelButton = close;
        TitleStrip.OnTopOf(window, OreIcons.Notifications);
        LangForms.Remember(window);
        return window;
    }

    private void ShowDiscordSettings()
    {
        if (!_main.DiscordModule || _discordWindow is not { IsDisposed: false, Visible: false } window) return;
        _discordInstance = _main.CurrentInstance; // opens on the instance that is open; another can be chosen at its top
        ShowDiscord(opening: true);
        try { window.ShowDialog(this); }
        finally
        {
            _discordInstance = null;
            if (!IsDisposed) ShowDiscord();
        }
    }

    /// <summary>Questions about Discord belong to the Settings window while that is open.</summary>
    private Form DiscordOwner => _discordWindow is { IsDisposed: false, Visible: true } window ? window : this;

    private void BuildDiscordPanel(TableLayoutPanel grid, DiscordPanel panel)
    {
        grid.Controls.Add(new Label { Text = panel.Title, AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, Margin = new Padding(4, 14, 4, 0) });
        grid.Controls.Add(new Label
        {
            Text = panel.IsPrivate
                ? T("For a channel only your admins can read: crashes, backups, updates and more.")
                : T("For the channel your players read: when the server is online, and who is playing."),
            AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 4, 2),
        });
        grid.Controls.Add(panel.Status);
        grid.Controls.Add(Row(panel.SetUp, panel.Test, panel.Remove));
        // Two columns of the same width, filled from top to bottom.
        var choices = Grid(2);
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.Margin = Padding.Empty;
        var rows = (panel.Choices.Count + 1) / 2;
        for (var i = 0; i < panel.Choices.Count; i++)
        {
            var (what, box) = panel.Choices[i];
            box.AccessibleName = $"{panel.Title}: {box.Text}";
            choices.Controls.Add(Row(box), i / rows, i % rows);
            box.CheckedChanged += (_, _) => ChangeDiscord(d => d.Channel(panel.IsPrivate).Set(what, box.Checked));
        }
        grid.Controls.Add(choices);
        foreach (var button in new[] { panel.SetUp, panel.Test, panel.Remove }) button.AccessibleName = $"{panel.Title}: {button.Text}";
        panel.SetUp.Click += async (_, _) => await SetUpDiscordAsync(panel);
        panel.Test.Click += async (_, _) => await TestDiscordAsync(panel, DiscordTarget);
        panel.Remove.Click += (_, _) => DisconnectDiscord(panel);
    }

    /// <summary>"Enable Module". Off: nothing is posted for any instance, and Settings can't be opened. The webhooks and choices are kept.</summary>
    private void SwitchDiscord(bool on)
    {
        if (_showingInstance || _main.DiscordModule == on) return;
        _main.DiscordModule = on;
        SaveSettings();
        Log(on ? "The Discord module is on: messages are posted." : "The Discord module is off: nothing is posted for any instance. The webhooks and choices are kept.");
        ShowDiscord();
    }

    // ───────────────────────────── The settings ─────────────────────────────

    private DiscordSettings DiscordOf(Instance instance) => For(RunOf(instance), () => _settings.Discord);

    /// <summary>The instance the Settings window is about: the one chosen at its top, else the one that is open.</summary>
    private Instance? DiscordTarget => _discordInstance is { } chosen && AllInstances.Contains(chosen) ? chosen : _main.CurrentInstance;

    /// <summary>The settings the section shows: those of <see cref="DiscordTarget"/>.</summary>
    private DiscordSettings DiscordShown => DiscordTarget is { } instance ? DiscordOf(instance) : _main.Discord;

    /// <summary>Changes the settings of <see cref="DiscordTarget"/>, and saves them.</summary>
    private void ChangeDiscord(Action<DiscordSettings> change)
    {
        if (_showingInstance || DiscordTarget is not { } instance) return;
        ChangeDiscordOf(instance, change);
    }

    private void ChangeDiscordOf(Instance instance, Action<DiscordSettings> change)
    {
        if (!AllInstances.Contains(instance)) return; // deleted while a question was open
        For(RunOf(instance), () =>
        {
            change(_settings.Discord);
            SaveSettings();
        });
        ShowDiscord();
    }

    /// <summary>
    /// What is in the Settings window is only filled in while it is open or about to be: laying it out and reading the
    /// webhooks takes a moment, which would be noticed each time another instance is opened.
    /// </summary>
    private void ShowDiscord(bool opening = false)
    {
        if (Elsewhere) return;
        var on = _main.DiscordModule;
        var showing = _showingInstance;
        _showingInstance = true;
        _discordOnBox.Checked = _discordSettingsButton.Enabled = _discordPostBox.Enabled = on;
        _discordPostBox.Checked = _main.ConsoleToDiscord;
        _discordSection?.SetSummary(on ? "" : T("Off"), Ore.Muted);
        _showingInstance = showing;
        if (!opening && _discordWindow is not { IsDisposed: false, Visible: true }) return;

        var instance = DiscordTarget;
        var own = DiscordShown;
        var several = AllInstances.Count > 1 && instance != null;
        _showingInstance = true;
        _discordChoiceRow!.Visible = _discordColouredBox.Visible = several;
        if (several && _discordInstance != null) _discordChoice.Show(AllInfo.Select(i => i with { IsOpen = i.Instance == instance }));
        _discordColouredBox.Checked = own.Coloured;
        foreach (var panel in DiscordPanels)
            foreach (var (what, box) in panel.Choices) box.Checked = own.Channel(panel.IsPrivate).Wants(what);
        _showingInstance = showing;

        foreach (var panel in DiscordPanels)
        {
            var channel = own.Channel(panel.IsPrivate);
            var address = channel.ReadAddress();
            var ready = address != null;
            var unreadable = !ready && channel.ProtectedAddress.Length > 0;
            panel.Status.Text = ready && _discord.IsGone(address!)
                ? T("Discord no longer knows this webhook, so nothing is posted. Copy its URL again, or make a new one.")
                : ready ? T("Connected. Messages about this server are posted in the Discord channel you chose.")
                : unreadable ? T("The webhook address was saved on another PC or by another Windows user, so it can't be read here. Set up Discord again.")
                : T("Not set up. Nothing is posted here.");
            panel.Status.ForeColor = ready || unreadable ? ForeColor : Ore.Muted;
            panel.SetUp.Text = ready ? T("Change Webhook…") : T("Set Up Discord Integration…");
            panel.SetUp.AccessibleName = $"{panel.Title}: {panel.SetUp.Text}";
            panel.SetUp.Kind = ready ? ButtonKind.Secondary : ButtonKind.Primary;
            panel.SetUp.Enabled = instance != null && !_discordTesting;
            panel.Test.Enabled = ready && !_discordTesting;
            panel.Remove.Enabled = (ready || unreadable) && !_discordTesting;
            foreach (var (_, box) in panel.Choices) box.Enabled = ready;
        }
    }

    /// <summary>The instance for the top of a question, if there are several.</summary>
    private (string, Color)? DiscordAbout(Instance instance) => AllInstances.Count > 1 ? (instance.Name, InstanceColours.Of(instance)) : null;

    private async Task SetUpDiscordAsync(DiscordPanel panel)
    {
        if (DiscordTarget is not { } instance) return;
        var input = new PromptInput(T("Webhook URL:"), MaxDiscordAddressLength);
        while (true)
        {
            var save = new TaskDialogButton(T("Save and Send Test Message")); // a button belongs to one question only
            var answer = Prompt.Show(DiscordOwner, new TaskDialogPage
            {
                Heading = panel.IsPrivate ? T("Set up private admin notifications") : T("Set up public server notifications"),
                Text = T("In Discord, on a PC or in a browser:\n\n" +
                         "1. Point at the channel for the messages and click its gear (Edit Channel).\n" +
                         "2. Click Integrations, then Webhooks, then New Webhook.\n" +
                         "3. Click the new webhook, then Copy Webhook URL, and paste it below.\n\n" +
                         "You need the Manage Webhooks permission on that Discord server. Anyone who has the URL can post in the channel, so keep it to yourself. " +
                         "BDS Manager saves it encrypted on this PC."),
                Buttons = { save, TaskDialogButton.Cancel },
                DefaultButton = save,
                AllowCancel = true,
            }, input, general: true, about: DiscordAbout(instance));
            if (answer != save) return;
            if (DiscordWebhook.Normalize(input.Text) is { } address)
            {
                ChangeDiscordOf(instance, d => d.Channel(panel.IsPrivate).ProtectedAddress = DiscordWebhook.Protect(address));
                Log($"Discord: the {(panel.IsPrivate ? "private admin" : "public server")} notifications are set up for \"{instance.Name}\".");
                await TestDiscordAsync(panel, instance);
                return;
            }
            Prompt.Message(DiscordOwner, T("This isn't the URL of a Discord webhook. It starts with https://discord.com/api/webhooks/ followed by a number and a long code."), TaskDialogIcon.Error);
        }
    }

    private async Task TestDiscordAsync(DiscordPanel panel, Instance? instance)
    {
        if (_discordTesting || instance == null || !AllInstances.Contains(instance)) return;
        var own = DiscordOf(instance);
        if (own.Channel(panel.IsPrivate).ReadAddress() is not { } address) return;
        _discordTesting = true;
        ShowDiscord();
        DiscordResult result;
        try
        {
            var name = DiscordWebhook.Bold(instance.Name);
            result = await _discord.TestAsync(address, "👋 " + (panel.IsPrivate
                ? T($"This is a test message from BDS Manager. Private admin notifications about {name} appear here.")
                : T($"This is a test message from BDS Manager. Public server notifications about {name} appear here.")), DiscordMarkOf(instance, own));
        }
        finally
        {
            _discordTesting = false;
            if (!IsDisposed) ShowDiscord();
        }
        if (IsDisposed || _exiting) return;
        if (result.Answer == DiscordAnswer.Sent)
        {
            Log("The test message was posted on Discord.");
            Prompt.Message(DiscordOwner, T("The test message was sent. Look for it in your Discord channel."), TaskDialogIcon.Information);
            return;
        }
        Log($"The test message could not be posted on Discord: {result.Detail}");
        Prompt.Message(DiscordOwner, result.Answer switch
        {
            DiscordAnswer.Gone => T("Discord doesn't know this webhook. It may have been deleted, or the URL wasn't copied completely. Copy it again and use Change Webhook…"),
            DiscordAnswer.Wait => T("Discord is receiving too many messages for this channel just now. Try again in a minute."),
            DiscordAnswer.Unreachable => T($"Discord could not be reached. Check the internet connection and try again.\n\n{result.Detail}"),
            _ => T($"Discord didn't take the message.\n\n{result.Detail}"),
        }, TaskDialogIcon.Error);
    }

    private void DisconnectDiscord(DiscordPanel panel)
    {
        if (DiscordTarget is not { } instance) return;
        var page = new TaskDialogPage
        {
            Heading = panel.IsPrivate ? T("Disconnect the private admin notifications?") : T("Disconnect the public server notifications?"),
            Text = T("BDS Manager forgets this webhook URL and posts nothing more through it for this instance. Your choices are kept. The webhook itself stays on Discord until you delete it there."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No,
            AllowCancel = true,
        };
        if (Prompt.Show(DiscordOwner, page, general: true, about: DiscordAbout(instance)) != TaskDialogButton.Yes) return;
        ChangeDiscordOf(instance, d => d.Channel(panel.IsPrivate).ProtectedAddress = "");
        Log($"Discord: the {(panel.IsPrivate ? "private admin" : "public server")} notifications are off for \"{instance.Name}\": the webhook address was removed.");
    }

    // ───────────────────────────── The messages ─────────────────────────────

    /// <summary>With several instances, a message has the name and colour of the one it is about, if that is wanted for it. Null if it has none.</summary>
    private DiscordMark? DiscordMarkOf(Instance? instance, DiscordSettings settings) =>
        instance != null && AllInstances.Count > 1 && settings.Coloured ? new(instance.Name, InstanceColours.Of(instance).ToArgb() & 0xFFFFFF) : null;

    /// <summary>Where a message of this kind about the instance at hand goes: its public channel, its private one, both or neither.</summary>
    private List<string> DiscordAddresses(DiscordEvent what) => _main.DiscordModule ? _settings.Discord.Addresses(what) : [];

    /// <summary>Posts a message about the instance at hand in each of its channels that wants this kind.</summary>
    private void PostOnDiscord(DiscordEvent what, string text)
    {
        foreach (var address in DiscordAddresses(what)) PostTo(address, text);
    }

    /// <summary>Posts a message about the instance at hand through one webhook.</summary>
    private void PostTo(string address, string text)
    {
        if (DiscordMarkOf(Here.Instance, _settings.Discord) is { } mark) _discord.Post(address, text, mark);
        else _discord.Post(address, AllInstances.Count > 1 && Here.Instance is { } instance ? $"{text}  ·  {DiscordWebhook.Bold(instance.Name)}" : text);
    }

    /// <summary>The channels of all instances that want this kind of message, each once.</summary>
    private List<string> DiscordChannels(DiscordEvent what) =>
        _main.DiscordModule ? [.. AllInstances.SelectMany(i => DiscordOf(i).Addresses(what)).Distinct()] : [];

    /// <summary>Says something about the instance at hand on Discord, with the name in bold, and in an email.</summary>
    private void Tell(DiscordEvent what, string icon, string name, Func<string, string> text)
    {
        PostOnDiscord(what, icon + " " + text(DiscordWebhook.Bold(name)));
        EmailAbout(what, text(name));
    }

    /// <summary>The same about BDS Manager itself: once in each channel, however many instances post there.</summary>
    private void TellAboutApp(DiscordEvent what, string icon, string text)
    {
        foreach (var address in DiscordChannels(what)) _discord.Post(address, icon + " " + text);
        EmailAbout(what, text, aboutApp: true);
    }

    private string WorldToTell() => RunningWorldName() ?? ActiveWorldName() ?? _settings.CurrentInstance?.Name ?? "";

    private void DiscordServerOnline()
    {
        if (_runningOnce) return;
        _discordOnline = WorldToTell();
        _discordBackSoon = false;
        Tell(DiscordEvent.Online, "🟢", _discordOnline,
            world => _settings.InstalledVersion is { } version ? T($"{world} is online (version {version}).") : T($"{world} is online."));
    }

    /// <summary>The server is about to be stopped and started again, by itself. This takes the place of "offline".</summary>
    private void DiscordBackSoon(bool update)
    {
        if (_discordOnline is not { } name) return;
        _discordBackSoon = true;
        Tell(DiscordEvent.Offline, "🔄", name,
            world => update ? T($"{world} is being updated and will be back soon.") : T($"{world} is restarting and will be back soon."));
    }

    private void DiscordRestartWarning(int minutes) =>
        Tell(DiscordEvent.RestartWarning, "⏰", WorldToTell(),
            world => minutes == 1 ? T($"{world} restarts in 1 minute.") : T($"{world} restarts in {minutes} minutes."));

    private void DiscordServerStopped()
    {
        if (_discordOnline is { } name && !_discordBackSoon) Tell(DiscordEvent.Offline, "⚪", name, world => T($"{world} is offline."));
        _discordOnline = null;
        _discordBackSoon = false;
    }

    /// <param name="attempt">Which time within an hour it is started again; null if it stays stopped.</param>
    private void DiscordServerCrashed(int? attempt)
    {
        var known = _discordOnline;
        var name = known ?? WorldToTell();
        _discordOnline = null; // no "offline" after this
        _discordBackSoon = false;
        var most = CrashRestarts.MaxPerHour;
        string Crashed(string world) => attempt != null
            ? T($"{world} stopped unexpectedly and is being started again (attempt {attempt} of {most}).")
            : T($"{world} stopped unexpectedly and stays stopped.");
        string Away(string world) => attempt != null ? T($"{world} is restarting and will be back soon.") : T($"{world} is offline.");
        var bold = DiscordWebhook.Bold(name);
        var told = DiscordAddresses(DiscordEvent.Crash);
        foreach (var address in told) PostTo(address, "🔴 " + Crashed(bold));
        if (EmailWanted(DiscordEvent.Crash)) EmailAbout(DiscordEvent.Crash, Crashed(name));
        // A channel without crashes, such as the public one, still hears that the server is away, if it was told it was online.
        if (known == null) return;
        foreach (var address in DiscordAddresses(DiscordEvent.Offline).Except(told)) PostTo(address, (attempt != null ? "🔄 " : "⚪ ") + Away(bold));
        if (!EmailWanted(DiscordEvent.Crash)) EmailAbout(DiscordEvent.Offline, Away(name));
    }

    /// <summary>True if this player hasn't been on any world of this instance before, as far as BDS Manager knows. Ask before the visit is noted.</summary>
    private bool IsFirstTime(string line) =>
        PlayerLists.ParsePlayerLine(line) is { } player && !line.Contains("disconnected", StringComparison.OrdinalIgnoreCase) &&
        !_settings.WorldJoined.Values.Any(joined => joined.Contains(player.Xuid)) && _history?.Visits.Any(v => v.Xuid == player.Xuid) != true;

    private void DiscordPlayer(string line, bool firstTime)
    {
        // When the server stops, everyone leaves: "offline" says enough.
        if (_runningOnce || _server.IsStopping || PlayerLists.ParsePlayerLine(line) is not { } found) return;
        var player = DiscordWebhook.Bold(found.Name);
        var count = MaxPlayers() is { } max ? $"{_players.OnlineCount}/{max}" : $"{_players.OnlineCount}";
        if (line.Contains("disconnected", StringComparison.OrdinalIgnoreCase))
        {
            PostOnDiscord(DiscordEvent.Left, "⬅️ " + T($"{player} left ({count} online)."));
            return;
        }
        // A first visit is said once in a channel, in place of "joined".
        var first = firstTime ? DiscordAddresses(DiscordEvent.FirstTime) : [];
        foreach (var address in first) PostTo(address, "🎉 " + T($"{player} joined for the first time ({count} online)."));
        foreach (var address in DiscordAddresses(DiscordEvent.Joined).Except(first)) PostTo(address, "➡️ " + T($"{player} joined ({count} online)."));
    }

    private void DiscordBackupSaved(string saved) =>
        Tell(DiscordEvent.BackupSucceeded, "💾", saved, name => T($"The backup of {name} was saved."));

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordBackupFailed(string failed) =>
        Tell(DiscordEvent.BackupFailed, "⚠️", failed, name => T($"The backup of {name} failed. The Logs page of BDS Manager shows why."));

    private void DiscordUpdateFound(ServerRelease release)
    {
        EmailServerUpdateFound(release);
        var own = _settings.Discord;
        if (own.UpdatePosted == release.DisplayText || DiscordAddresses(DiscordEvent.ServerUpdate).Count == 0) return;
        own.UpdatePosted = release.DisplayText;
        SaveSettings();
        var (version, installed) = (release.DisplayText, InstalledText);
        PostOnDiscord(DiscordEvent.ServerUpdate, "🆕 " + T($"Version {version} of the Bedrock server is available (installed: {installed})."));
    }

    private void DiscordUpdated(ServerRelease release)
    {
        var version = release.DisplayText;
        var text = T($"The server was updated to version {version}.");
        PostOnDiscord(DiscordEvent.ServerUpdate, "✅ " + text);
        EmailAbout(DiscordEvent.ServerUpdate, text);
    }

    /// <summary>About BDS Manager itself: once in each channel, however many instances post there.</summary>
    private void DiscordAppUpdateFound(AppRelease release) => For(null, () =>
    {
        if (_main.DiscordAppUpdatePosted == release.Text || DiscordChannels(DiscordEvent.AppUpdateAvailable) is not { Count: > 0 } channels) return;
        _main.DiscordAppUpdatePosted = release.Text;
        SaveSettings();
        var (version, installed) = (release.Text, AppUpdate.Current);
        foreach (var address in channels) _discord.Post(address, "🆕 " + T($"BDS Manager {version} is available (installed: {installed}).") + $" {release.Page.AbsoluteUri}");
    });

    private void DiscordAppUpdated()
    {
        var version = AppUpdate.Current;
        TellAboutApp(DiscordEvent.AppUpdateSucceeded, "✅", T($"BDS Manager was updated to version {version}."));
    }

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordAppUpdateFailed(AppRelease release)
    {
        var (version, installed) = (release.Text, AppUpdate.Current);
        TellAboutApp(DiscordEvent.AppUpdateFailed, "⚠️", T($"BDS Manager could not be updated to version {version}. It still runs version {installed}."));
    }

    // ───────────────────────────── Announcements ─────────────────────────────

    /// <summary>
    /// A message was sent from the Console page, as the "say" command it amounts to. It also goes to Discord if that is ticked there,
    /// to the channels of the instance that have these messages on. A colour it has becomes the colour of the message on Discord.
    /// </summary>
    private void DiscordConsoleCommand(string command)
    {
        if (DiscordWebhook.Announcement(command) is not { } text) return;
        // A title is marked, as it is not in the chat of the game.
        if (command.TrimStart().TrimStart('/').StartsWith("title ", StringComparison.OrdinalIgnoreCase)) text = "[TITLE] " + text;
        EmailAbout(DiscordEvent.Say, text); // whether or not it goes to Discord
        if (!_main.ConsoleToDiscord) return;
        var colour = ConsoleInput.Runs(command).FirstOrDefault(r => r.Colour != null).Colour;
        foreach (var address in DiscordAddresses(DiscordEvent.Say))
        {
            if (colour is { } shown) _discord.Post(address, "📢 " + text, new DiscordMark(Here.Instance?.Name ?? "BDS Manager", shown.ToArgb() & 0xFFFFFF));
            else PostTo(address, "📢 " + text);
        }
    }

    /// <summary>
    /// Before quitting, while the window can still move: says on Discord and by email that the servers are offline and waits, off the
    /// window's own thread, until that is sent. Left to <see cref="FinishDiscord"/>, the window stood still for as long.
    /// </summary>
    private async Task SendLastDiscordAsync()
    {
        foreach (var run in _runs.Values) For(run, DiscordServerStopped);
        await Task.WhenAll(Task.Run(() => _discord.Finish(DiscordExitWait)), Task.Run(() => _emails.Finish(EmailExitWait)));
    }

    /// <summary>BDS Manager is closing: sends what is still to be said, for a few seconds at most.</summary>
    private void FinishDiscord()
    {
        foreach (var run in _runs.Values) For(run, DiscordServerStopped); // if the window closes before the end of the server was noticed
        _discord.Finish(DiscordExitWait);
        _emails.Finish(DiscordExitWait);
        _discord.Dispose();
    }
}
