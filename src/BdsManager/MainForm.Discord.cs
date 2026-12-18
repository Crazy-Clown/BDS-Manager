namespace BdsManager;

// "Discord Webhook Integration" on the Server page: posts what happens with the server on the user's own Discord server, through
// webhooks. Each instance can have two: one for a public channel (for the players) and one for a private channel (for the admins),
// each with its own choice of messages. Messages never have IP addresses, XUIDs or folders in them.
public sealed partial class MainForm
{
    private const int MaxDiscordAddressLength = 400;
    private const int MaxAnnouncementLength = 400;
    private static readonly TimeSpan DiscordExitWait = TimeSpan.FromSeconds(5);

    /// <summary>The part of the section for one of the two channels of the instance.</summary>
    private sealed class DiscordPanel(bool isPrivate)
    {
        public bool IsPrivate => isPrivate;
        public string Title { get; } = isPrivate ? T("Private Admin Notifications") : T("Public Server Notifications");
        public Label Status { get; } = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, Margin = new Padding(4, 2, 4, 6) };
        public OreButton SetUp { get; } = new() { AutoSize = true };
        public OreButton Test { get; } = new() { Text = T("Send Test Message"), AutoSize = true };
        public OreButton Remove { get; } = new() { Text = T("Disconnect Discord"), AutoSize = true };
        public List<(DiscordEvent What, OreCheckBox Box)> Choices { get; } = [.. DiscordSettings.EventsOf(isPrivate).Select(e => (e, KeepRunningSwitch(DiscordEventName(e))))];
    }

    private readonly OreCheckBox _discordOnBox = KeepRunningSwitch(T("Enable Module"));
    private readonly TableLayoutPanel _discordBody = Grid(1); // everything below the main switch
    private OreSection? _discordSection;
    private readonly Label _discordInstanceLabel = new() { AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, Margin = new Padding(4, 6, 4, 2) };
    private readonly OreCheckBox _discordColouredBox = KeepRunningSwitch(T("Messages in the colour of the instance"));
    private readonly DiscordPanel _discordPublic = new(false), _discordPrivate = new(true);
    private readonly OreButton _announceButton = new() { Text = T("Announce…"), AutoSize = true };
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
        DiscordEvent.Say => T("Console \"say\" messages"),
        DiscordEvent.RestartWarning => T("Daily restart warnings"),
        DiscordEvent.Crash => T("Server crashes"),
        DiscordEvent.BackupSucceeded => T("Backup succeeded"),
        DiscordEvent.BackupFailed => T("Backup failed"),
        DiscordEvent.ServerUpdate => T("Bedrock server updates"),
        DiscordEvent.AppUpdateAvailable => T("BDS Manager updates available"),
        DiscordEvent.AppUpdateSucceeded => T("BDS Manager update succeeded"),
        DiscordEvent.AppUpdateFailed => T("BDS Manager update failed"),
        _ => what.ToString(),
    };

    private OreSection BuildDiscordGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.Controls.Add(Row(_discordOnBox));
        all.Controls.Add(_discordBody);
        var grid = _discordBody;
        grid.Margin = Padding.Empty;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(new Label
        {
            Text = T("Each instance can post in two Discord channels: a public one for your players and a private one for your admins. Each has its own webhook and its own notifications."),
            AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(4, 4, 4, 2),
        });
        grid.Controls.Add(_discordInstanceLabel);
        grid.Controls.Add(Row(_discordColouredBox));
        foreach (var panel in DiscordPanels) BuildDiscordPanel(grid, panel);
        ShowDiscord();
        _discordOnBox.CheckedChanged += (_, _) => For(null, () => SwitchDiscord(_discordOnBox.Checked));
        _discordColouredBox.CheckedChanged += (_, _) => ChangeDiscord(d => d.Coloured = _discordColouredBox.Checked);
        return _discordSection = Group(T("Discord Webhook Integration"), all);
    }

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
        panel.Test.Click += async (_, _) => await TestDiscordAsync(panel, _main.CurrentInstance);
        panel.Remove.Click += (_, _) => DisconnectDiscord(panel);
    }

    /// <summary>"Enable Module". Off: nothing is posted for any instance, and the section is folded in. The webhooks and choices are kept.</summary>
    private void SwitchDiscord(bool on)
    {
        if (_showingInstance || _main.DiscordModule == on) return;
        _main.DiscordModule = on;
        SaveSettings();
        Log(on ? "The Discord module is on: messages are posted." : "The Discord module is off: nothing is posted for any instance. The webhooks and choices are kept.");
        ShowDiscord();
        if (_discordSection is not { } section) return;
        section.Collapsed = !on;
        if (on) BeginInvoke(() => ShowWhole(section));
    }

    // ───────────────────────────── The settings ─────────────────────────────

    private DiscordSettings DiscordOf(Instance instance) => For(RunOf(instance), () => _settings.Discord);

    /// <summary>The settings the section shows: those of the instance that is open.</summary>
    private DiscordSettings DiscordShown => _main.CurrentInstance is { } instance ? DiscordOf(instance) : _main.Discord;

    /// <summary>Changes the settings of the open instance, and saves them.</summary>
    private void ChangeDiscord(Action<DiscordSettings> change)
    {
        if (_showingInstance || _main.CurrentInstance is not { } instance) return;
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

    private void ShowDiscord()
    {
        if (Elsewhere) return;
        var instance = _main.CurrentInstance;
        var own = DiscordShown;
        var on = _main.DiscordModule;
        var several = AllInstances.Count > 1 && instance != null;

        var showing = _showingInstance;
        _showingInstance = true;
        _discordOnBox.Checked = _discordBody.Visible = on;
        _discordSection?.SetSummary(on ? "" : T("Off"), Ore.Muted);
        _discordInstanceLabel.Visible = _discordColouredBox.Visible = several;
        if (instance != null)
        {
            _discordInstanceLabel.Text = T("Instance:") + " " + instance.Name;
            _discordInstanceLabel.ForeColor = InstanceColours.Of(instance);
        }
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
        if (_main.CurrentInstance is not { } instance) return;
        var input = new PromptInput(T("Webhook URL:"), MaxDiscordAddressLength);
        while (true)
        {
            var save = new TaskDialogButton(T("Save and Send Test Message")); // a button belongs to one question only
            var answer = Prompt.Show(this, new TaskDialogPage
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
            Error(T("This isn't the URL of a Discord webhook. It starts with https://discord.com/api/webhooks/ followed by a number and a long code."));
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
            Info(T("The test message was sent. Look for it in your Discord channel."));
            return;
        }
        Log($"The test message could not be posted on Discord: {result.Detail}");
        Error(result.Answer switch
        {
            DiscordAnswer.Gone => T("Discord doesn't know this webhook. It may have been deleted, or the URL wasn't copied completely. Copy it again and use Change Webhook…"),
            DiscordAnswer.Wait => T("Discord is receiving too many messages for this channel just now. Try again in a minute."),
            DiscordAnswer.Unreachable => T($"Discord could not be reached. Check the internet connection and try again.\n\n{result.Detail}"),
            _ => T($"Discord didn't take the message.\n\n{result.Detail}"),
        });
    }

    private void DisconnectDiscord(DiscordPanel panel)
    {
        if (_main.CurrentInstance is not { } instance) return;
        var page = new TaskDialogPage
        {
            Heading = panel.IsPrivate ? T("Disconnect the private admin notifications?") : T("Disconnect the public server notifications?"),
            Text = T("BDS Manager forgets this webhook URL and posts nothing more through it for this instance. Your choices are kept. The webhook itself stays on Discord until you delete it there."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, general: true, about: DiscordAbout(instance)) != TaskDialogButton.Yes) return;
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

    private string DiscordWorld() => DiscordWebhook.Bold(RunningWorldName() ?? ActiveWorldName() ?? _settings.CurrentInstance?.Name ?? "");

    private void DiscordServerOnline()
    {
        if (_runningOnce) return;
        var world = DiscordWorld();
        _discordOnline = world;
        _discordBackSoon = false;
        PostOnDiscord(DiscordEvent.Online, "🟢 " +
            (_settings.InstalledVersion is { } version ? T($"{world} is online (version {version}).") : T($"{world} is online.")));
    }

    /// <summary>The server is about to be stopped and started again, by itself. This takes the place of "offline".</summary>
    private void DiscordBackSoon(bool update)
    {
        if (_discordOnline is not { } world) return;
        _discordBackSoon = true;
        PostOnDiscord(DiscordEvent.Offline, "🔄 " +
            (update ? T($"{world} is being updated and will be back soon.") : T($"{world} is restarting and will be back soon.")));
    }

    private void DiscordRestartWarning(int minutes)
    {
        var world = DiscordWorld();
        PostOnDiscord(DiscordEvent.RestartWarning, "⏰ " +
            (minutes == 1 ? T($"{world} restarts in 1 minute.") : T($"{world} restarts in {minutes} minutes.")));
    }

    private void DiscordServerStopped()
    {
        if (_discordOnline is { } world && !_discordBackSoon) PostOnDiscord(DiscordEvent.Offline, "⚪ " + T($"{world} is offline."));
        _discordOnline = null;
        _discordBackSoon = false;
    }

    /// <param name="attempt">Which time within an hour it is started again; null if it stays stopped.</param>
    private void DiscordServerCrashed(int? attempt)
    {
        var known = _discordOnline;
        var world = known ?? DiscordWorld();
        _discordOnline = null; // no "offline" after this
        _discordBackSoon = false;
        var most = CrashRestarts.MaxPerHour;
        var told = DiscordAddresses(DiscordEvent.Crash);
        foreach (var address in told)
            PostTo(address, "🔴 " + (attempt != null
                ? T($"{world} stopped unexpectedly and is being started again (attempt {attempt} of {most}).")
                : T($"{world} stopped unexpectedly and stays stopped.")));
        // A channel without crashes, such as the public one, still hears that the server is away, if it was told it was online.
        if (known == null) return;
        foreach (var address in DiscordAddresses(DiscordEvent.Offline).Except(told))
            PostTo(address, attempt != null ? "🔄 " + T($"{world} is restarting and will be back soon.") : "⚪ " + T($"{world} is offline."));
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

    private void DiscordBackupSaved(string world)
    {
        var name = DiscordWebhook.Bold(world);
        PostOnDiscord(DiscordEvent.BackupSucceeded, "💾 " + T($"The backup of {name} was saved."));
    }

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordBackupFailed(string world)
    {
        var name = DiscordWebhook.Bold(world);
        PostOnDiscord(DiscordEvent.BackupFailed, "⚠️ " + T($"The backup of {name} failed. The Logs page of BDS Manager shows why."));
    }

    private void DiscordUpdateFound(ServerRelease release)
    {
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
        PostOnDiscord(DiscordEvent.ServerUpdate, "✅ " + T($"The server was updated to version {version}."));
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
        foreach (var address in DiscordChannels(DiscordEvent.AppUpdateSucceeded)) _discord.Post(address, "✅ " + T($"BDS Manager was updated to version {version}."));
    }

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordAppUpdateFailed(AppRelease release)
    {
        var (version, installed) = (release.Text, AppUpdate.Current);
        foreach (var address in DiscordChannels(DiscordEvent.AppUpdateFailed))
            _discord.Post(address, "⚠️ " + T($"BDS Manager could not be updated to version {version}. It still runs version {installed}."));
    }

    // ───────────────────────────── Announcements ─────────────────────────────

    /// <summary>A command typed in the console was sent: "say" also goes to Discord, where that is on.</summary>
    private void DiscordConsoleCommand(string command)
    {
        if (DiscordWebhook.Announcement(command) is { } text) PostOnDiscord(DiscordEvent.Say, "📢 " + text);
    }

    /// <summary>
    /// The Announce button: a message of the user's own for the players of the instances chosen in the window, in their game chats,
    /// in their public or private channels on Discord, or several of these.
    /// </summary>
    private void Announce()
    {
        // Only those that are up now: the others have no players to write to.
        var instances = AllInstances.Where(i => RunOf(i).Server is { IsRunning: true, HasStarted: true, IsStopping: false }).ToList();
        if (instances.Count == 0)
        {
            Info(T("No server is running, so there is nobody to send an announcement to. Start a server first."));
            return;
        }
        var targets = instances.Select(i => For(RunOf(i), () => AnnounceTargetOf(i))).ToList();
        using var dialog = new AnnounceDialog(targets, _main.CurrentInstance is { } open ? instances.IndexOf(open) : -1, MaxAnnouncementLength, _appIcon);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var command = "say " + dialog.Message;
        if (DiscordWebhook.Announcement(command) is not { } text) return;

        foreach (var i in dialog.InChat)
            For(RunOf(instances[i]), () => Log(_server.SendCommand(command) ? $"> {command}" : "The server is not running under BDS Manager, so the announcement was not sent to the game chat."));
        foreach (var (webhook, about) in AnnounceDialog.ChannelsOf(targets, dialog.OnPublic, dialog.OnPrivate))
        {
            if (about.Count == 1) For(RunOf(instances[about[0]]), () => PostTo(webhook, "📢 " + text));
            // About all who post there, so without a name; otherwise it says which ones it is for.
            else _discord.Post(webhook, "📢 " + text + (about.Count == AllInstances.Count(i => For(RunOf(i), () => AnnounceAddress(false) == webhook || AnnounceAddress(true) == webhook))
                ? "" : "  ·  " + string.Join(", ", about.Select(i => DiscordWebhook.Bold(targets[i].Name)))));
            Log($"Announced on Discord for {string.Join(", ", about.Select(i => targets[i].Name))}: {text}");
        }
    }

    /// <summary>What a message for the instance at hand can be sent to.</summary>
    private AnnounceTarget AnnounceTargetOf(Instance instance)
    {
        var online = _players.OnlineCount;
        return new AnnounceTarget(instance.Name, InstanceColours.Of(instance), T($"Players: {online}"), AnnounceAddress(false), AnnounceAddress(true));
    }

    /// <summary>The webhook of a channel of the instance at hand that an announcement can go to; null if there is none now.</summary>
    private string? AnnounceAddress(bool isPrivate) =>
        _main.DiscordModule && _settings.Discord.Channel(isPrivate).ReadAddress() is { } address && !_discord.IsGone(address) ? address : null;

    /// <summary>BDS Manager is closing: posts what is still to be said, for a few seconds at most.</summary>
    private void FinishDiscord()
    {
        foreach (var run in _runs.Values) For(run, DiscordServerStopped); // if the window closes before the end of the server was noticed
        _discord.Finish(DiscordExitWait);
        _discord.Dispose();
    }
}
