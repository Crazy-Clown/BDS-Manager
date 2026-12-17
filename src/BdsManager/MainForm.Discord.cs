namespace BdsManager;

// "Discord Webhook Integration" on the Server page: posts what happens with the server in a channel of the user's own Discord
// server, through a webhook. Each instance has its own. Messages never have IP addresses, XUIDs or folders in them.
public sealed partial class MainForm
{
    private const int MaxDiscordAddressLength = 400;
    private const int MaxAnnouncementLength = 400;
    private static readonly TimeSpan DiscordExitWait = TimeSpan.FromSeconds(5);

    private readonly Label _discordStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, Margin = new Padding(4, 4, 4, 8) };
    private readonly OreButton _discordSetUpButton = new() { AutoSize = true };
    private readonly OreButton _discordTestButton = new() { Text = T("Send Test Message"), AutoSize = true };
    private readonly OreButton _discordRemoveButton = new() { Text = T("Disconnect Discord"), AutoSize = true };
    private readonly OreCheckBox _discordEnabledBox = KeepRunningSwitch(T("Enable module"));
    private readonly OreCheckBox _discordStartStopBox = KeepRunningSwitch(T("Server start and stop"));
    private readonly OreCheckBox _discordCrashBox = KeepRunningSwitch(T("Crashes"));
    private readonly OreCheckBox _discordPlayersBox = KeepRunningSwitch(T("Players joining and leaving"));
    private readonly OreCheckBox _discordBackupBox = KeepRunningSwitch(T("Failed backups"));
    private readonly OreCheckBox _discordUpdateBox = KeepRunningSwitch(T("Bedrock server updates"));
    private readonly OreCheckBox _discordAppUpdateBox = KeepRunningSwitch(T("BDS Manager updates"));
    private readonly OreCheckBox _discordRestartBox = KeepRunningSwitch(T("Daily restart warnings"));
    private readonly OreCheckBox _discordFirstTimeBox = KeepRunningSwitch(T("First-time players"));
    private readonly OreCheckBox _discordSayBox = KeepRunningSwitch(T("Console \"say\" messages"));
    private readonly OreButton _announceButton = new() { Text = T("Announce…"), AutoSize = true };
    private readonly DiscordSender _discord;

    /// <summary>The server that is online according to Discord: its world, and the settings of its instance (another one may be open by the time it has stopped).</summary>
    private (string World, DiscordSettings Settings)? _discordOnline;
    private bool _discordBackSoon; // the server is stopped only to start again, which was posted already
    private bool _discordTesting;

    private OreCheckBox[] DiscordChoices =>
    [
        _discordStartStopBox, _discordCrashBox, _discordPlayersBox, _discordBackupBox, _discordUpdateBox,
        _discordAppUpdateBox, _discordRestartBox, _discordFirstTimeBox, _discordSayBox,
    ];

    private OreSection BuildDiscordGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(new Label { Text = T("Configure a Discord channel to receive various supported BDS Manager notifications."), AutoSize = true, Margin = new Padding(4, 4, 4, 2) });
        grid.Controls.Add(_discordStatus);
        grid.Controls.Add(Row(_discordSetUpButton, _discordTestButton, _discordRemoveButton));
        grid.Controls.Add(Row(_discordEnabledBox));
        _discordEnabledBox.CheckedChanged += (_, _) => SetDiscordEnabled(_discordEnabledBox.Checked);
        grid.Controls.Add(new Label { Text = T("Post messages about:"), AutoSize = true, Margin = new Padding(4, 8, 4, 2) });
        // Two columns of the same width, filled from top to bottom.
        var choices = Grid(2);
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.Margin = Padding.Empty;
        var rows = (DiscordChoices.Length + 1) / 2;
        for (var i = 0; i < DiscordChoices.Length; i++)
        {
            choices.Controls.Add(Row(DiscordChoices[i]), i / rows, i % rows);
            DiscordChoices[i].CheckedChanged += (_, _) => SetDiscordChoices();
        }
        grid.Controls.Add(choices);
        ShowDiscord();
        _discordSetUpButton.Click += async (_, _) => await SetUpDiscordAsync();
        _discordTestButton.Click += async (_, _) => await TestDiscordAsync(_settings.Discord.ReadAddress());
        _discordRemoveButton.Click += (_, _) => DisconnectDiscord();
        return Group(T("Discord Webhook Integration"), grid);
    }

    // ───────────────────────────── The settings ─────────────────────────────

    private void ShowDiscord()
    {
        var showing = _showingInstance;
        _showingInstance = true;
        var discord = _settings.Discord;
        _discordEnabledBox.Checked = discord.Enabled;
        _discordStartStopBox.Checked = discord.StartStop;
        _discordCrashBox.Checked = discord.Crashes;
        _discordPlayersBox.Checked = discord.Players;
        _discordBackupBox.Checked = discord.FailedBackups;
        _discordUpdateBox.Checked = discord.Updates;
        _discordAppUpdateBox.Checked = discord.AppUpdates;
        _discordRestartBox.Checked = discord.RestartWarnings;
        _discordFirstTimeBox.Checked = discord.FirstTime;
        _discordSayBox.Checked = discord.Announcements;
        _showingInstance = showing;

        var address = discord.ReadAddress();
        var ready = address != null;
        var unreadable = !ready && discord.ProtectedAddress.Length > 0;
        _discordStatus.Text = ready && _discord.IsGone(address!)
            ? T("Discord no longer knows this webhook, so nothing is posted. Copy its URL again, or make a new one.")
            : ready && !discord.Enabled ? T("Paused. Nothing is posted until you switch this on again; the webhook and your choices are kept.")
            : ready ? T("Connected. Messages about this server are posted in the Discord channel you chose.")
            : unreadable ? T("The webhook address was saved on another PC or by another Windows user, so it can't be read here. Set up Discord again.")
            : "";
        _discordStatus.Visible = _discordStatus.Text.Length > 0;
        _discordSetUpButton.Text = ready ? T("Change Webhook…") : T("Set Up Discord…");
        _discordSetUpButton.Kind = ready ? ButtonKind.Secondary : ButtonKind.Primary;
        _discordSetUpButton.Enabled = _settings.CurrentInstance != null && !_discordTesting;
        _discordTestButton.Enabled = ready && !_discordTesting;
        _discordRemoveButton.Enabled = (ready || unreadable) && !_discordTesting;
        _discordEnabledBox.Enabled = ready;
        foreach (var box in DiscordChoices) box.Enabled = ready && discord.Enabled;
    }

    private void SetDiscordEnabled(bool on)
    {
        if (_showingInstance || _settings.Discord.Enabled == on) return;
        _settings.Discord.Enabled = on;
        SaveSettings();
        Log(on ? "Messages are posted on Discord again." : "Messages on Discord are paused.");
        ShowDiscord();
    }

    private void SetDiscordChoices()
    {
        if (_showingInstance) return;
        var discord = _settings.Discord;
        discord.StartStop = _discordStartStopBox.Checked;
        discord.Crashes = _discordCrashBox.Checked;
        discord.Players = _discordPlayersBox.Checked;
        discord.FailedBackups = _discordBackupBox.Checked;
        discord.Updates = _discordUpdateBox.Checked;
        discord.AppUpdates = _discordAppUpdateBox.Checked;
        discord.RestartWarnings = _discordRestartBox.Checked;
        discord.FirstTime = _discordFirstTimeBox.Checked;
        discord.Announcements = _discordSayBox.Checked;
        SaveSettings();
    }

    private async Task SetUpDiscordAsync()
    {
        var input = new PromptInput(T("Webhook URL:"), MaxDiscordAddressLength);
        while (true)
        {
            var save = new TaskDialogButton(T("Save and Send Test Message")); // a button belongs to one question only
            var answer = Prompt.Show(this, new TaskDialogPage
            {
                Heading = T("Set up Discord Webhook Integration"),
                Text = T("In Discord, on a PC or in a browser:\n\n" +
                         "1. Point at the channel for the messages and click its gear (Edit Channel).\n" +
                         "2. Click Integrations, then Webhooks, then New Webhook.\n" +
                         "3. Click the new webhook, then Copy Webhook URL, and paste it below.\n\n" +
                         "You need the Manage Webhooks permission on that Discord server. Anyone who has the URL can post in the channel, so keep it to yourself. " +
                         "BDS Manager saves it encrypted on this PC."),
                Buttons = { save, TaskDialogButton.Cancel },
                DefaultButton = save,
                AllowCancel = true,
            }, input);
            if (answer != save) return;
            if (DiscordWebhook.Normalize(input.Text) is { } address)
            {
                _settings.Discord.ProtectedAddress = DiscordWebhook.Protect(address);
                _settings.Discord.Enabled = true;
                SaveSettings();
                Log("Discord notifications are set up for this instance.");
                ShowDiscord();
                await TestDiscordAsync(address);
                return;
            }
            Error(T("This isn't the URL of a Discord webhook. It starts with https://discord.com/api/webhooks/ followed by a number and a long code."));
        }
    }

    private async Task TestDiscordAsync(string? address)
    {
        if (address == null || _discordTesting) return;
        _discordTesting = true;
        ShowDiscord();
        DiscordResult result;
        try
        {
            var name = DiscordWebhook.Bold(_settings.CurrentInstance?.Name ?? "");
            result = await _discord.TestAsync(address, "👋 " + T($"This is a test message from BDS Manager. Messages about {name} appear here."));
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

    private void DisconnectDiscord()
    {
        if (!Prompt.YesNo(this, T("BDS Manager forgets the webhook URL and posts nothing more for this instance. The webhook itself stays on Discord until you delete it there."),
                TaskDialogIcon.Warning, T("Disconnect Discord?"), yesIsDefault: false)) return;
        _settings.Discord.ProtectedAddress = "";
        SaveSettings();
        Log("Discord notifications are off for this instance: the webhook address was removed.");
        ShowDiscord();
    }

    // ───────────────────────────── The messages ─────────────────────────────

    private void PostOnDiscord(DiscordSettings settings, bool wanted, string text)
    {
        if (wanted && settings.PostTo() is { } address) _discord.Post(address, text);
    }

    private string DiscordWorld() => DiscordWebhook.Bold(RunningWorldName() ?? ActiveWorldName() ?? _settings.CurrentInstance?.Name ?? "");

    private void DiscordServerOnline()
    {
        if (_runningOnce) return;
        var world = DiscordWorld();
        _discordOnline = (world, _settings.Discord);
        _discordBackSoon = false;
        PostOnDiscord(_settings.Discord, _settings.Discord.StartStop, "🟢 " +
            (_settings.InstalledVersion is { } version ? T($"{world} is online (version {version}).") : T($"{world} is online.")));
    }

    /// <summary>The server is about to be stopped and started again, by itself.</summary>
    private void DiscordBackSoon(bool update)
    {
        if (_discordOnline is not var (world, settings)) return;
        _discordBackSoon = true;
        PostOnDiscord(settings, settings.StartStop, "🔄 " +
            (update ? T($"{world} is being updated and will be back soon.") : T($"{world} is restarting and will be back soon.")));
    }

    private void DiscordRestartWarning(int minutes)
    {
        var world = DiscordWorld();
        PostOnDiscord(_settings.Discord, _settings.Discord.RestartWarnings, "⏰ " +
            (minutes == 1 ? T($"{world} restarts in 1 minute.") : T($"{world} restarts in {minutes} minutes.")));
    }

    private void DiscordServerStopped()
    {
        if (_discordOnline is var (world, settings) && !_discordBackSoon) PostOnDiscord(settings, settings.StartStop, "⚪ " + T($"{world} is offline."));
        _discordOnline = null;
        _discordBackSoon = false;
    }

    /// <param name="attempt">Which time within an hour it is started again; null if it stays stopped.</param>
    private void DiscordServerCrashed(int? attempt)
    {
        var (world, settings) = _discordOnline ?? (DiscordWorld(), _settings.Discord);
        _discordOnline = null; // no "offline" after this
        _discordBackSoon = false;
        var most = CrashRestarts.MaxPerHour;
        PostOnDiscord(settings, settings.Crashes, "🔴 " + (attempt != null
            ? T($"{world} stopped unexpectedly and is being started again (attempt {attempt} of {most}).")
            : T($"{world} stopped unexpectedly and stays stopped.")));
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
        if (firstTime && _settings.Discord.FirstTime)
        {
            PostOnDiscord(_settings.Discord, true, "🎉 " + T($"{player} joined for the first time ({count} online)."));
            return;
        }
        PostOnDiscord(_settings.Discord, _settings.Discord.Players, line.Contains("disconnected", StringComparison.OrdinalIgnoreCase)
            ? "⬅️ " + T($"{player} left ({count} online).") : "➡️ " + T($"{player} joined ({count} online)."));
    }

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordBackupFailed(string world)
    {
        var name = DiscordWebhook.Bold(world);
        PostOnDiscord(_settings.Discord, _settings.Discord.FailedBackups, "⚠️ " + T($"The backup of {name} failed. The Logs page of BDS Manager shows why."));
    }

    private void DiscordUpdateFound(ServerRelease release)
    {
        var discord = _settings.Discord;
        if (!discord.Updates || discord.UpdatePosted == release.DisplayText || discord.PostTo() == null) return;
        discord.UpdatePosted = release.DisplayText;
        SaveSettings();
        var (version, installed) = (release.DisplayText, InstalledText);
        PostOnDiscord(discord, true, "🆕 " + T($"Version {version} of the Bedrock server is available (installed: {installed})."));
    }

    private void DiscordUpdated(ServerRelease release)
    {
        var version = release.DisplayText;
        PostOnDiscord(_settings.Discord, _settings.Discord.Updates, "✅ " + T($"The server was updated to version {version}."));
    }

    private void DiscordAppUpdateFound(AppRelease release)
    {
        var discord = _settings.Discord;
        if (!discord.AppUpdates || discord.AppUpdatePosted == release.Text || discord.PostTo() == null) return;
        discord.AppUpdatePosted = release.Text;
        SaveSettings();
        var (version, installed) = (release.Text, AppUpdate.Current);
        PostOnDiscord(discord, true, "🆕 " + T($"BDS Manager {version} is available (installed: {installed}).") + $" {release.Page.AbsoluteUri}");
    }

    private void DiscordAppUpdated()
    {
        var version = AppUpdate.Current;
        PostOnDiscord(_settings.Discord, _settings.Discord.AppUpdates, "✅ " + T($"BDS Manager was updated to version {version}."));
    }

    // ───────────────────────────── Announcements ─────────────────────────────

    /// <summary>A command typed in the console was sent: "say" also goes to Discord, if that is on.</summary>
    private void DiscordConsoleCommand(string command)
    {
        if (DiscordWebhook.Announcement(command) is { } text) PostOnDiscord(_settings.Discord, _settings.Discord.Announcements, "📢 " + text);
    }

    /// <summary>The Announce button: a message of the user's own for the players, in the game chat, on Discord or both. On Discord also while the server is stopped.</summary>
    private void Announce()
    {
        var address = _settings.Discord.PostTo();
        var inGame = _server is { IsRunning: true, HasStarted: true, IsStopping: false };
        if (!inGame && address == null)
        {
            Info(T("There is nowhere to send an announcement: the server isn't running, and Discord is paused or not set up on the Server page."));
            return;
        }

        var both = new TaskDialogRadioButton(T("In the game chat and on Discord")) { Checked = true };
        var gameOnly = new TaskDialogRadioButton(T("Only in the game chat"));
        var discordOnly = new TaskDialogRadioButton(T("Only on Discord"));
        var send = new TaskDialogButton(T("Send Announcement"));
        var page = new TaskDialogPage
        {
            Heading = T("Announce something"),
            Text = T("This message will be posted within the in-game server chat, and also to your Discord Channel if your Discord Webhook Integration is set up.") +
                (inGame ? "" : "\n\n" + T("The server isn't running, so it can't appear in the game chat now.")),
            Buttons = { send, TaskDialogButton.Cancel },
            DefaultButton = send,
            AllowCancel = true,
        };
        if (inGame && address != null) foreach (var choice in (TaskDialogRadioButton[])[both, gameOnly, discordOnly]) page.RadioButtons.Add(choice);
        var input = new PromptInput(T("Your message:"), MaxAnnouncementLength);
        if (Prompt.Show(this, page, input) != send) return;
        var command = "say " + input.Text.Trim();
        if (DiscordWebhook.Announcement(command) is not { } text) return; // nothing typed

        var toGame = inGame && !(address != null && discordOnly.Checked);
        var toDiscord = address != null && !(inGame && gameOnly.Checked);
        if (toGame)
        {
            if (_server.SendCommand(command)) Log($"> {command}");
            else Log("The server is not running under BDS Manager, so the announcement was not sent to the game chat.");
        }
        if (!toDiscord) return;
        _discord.Post(address!, "📢 " + text);
        Log($"Announced on Discord: {text}");
    }

    /// <summary>BDS Manager is closing: posts what is still to be said, for a few seconds at most.</summary>
    private void FinishDiscord()
    {
        DiscordServerStopped(); // if the window closes before the end of the server was noticed
        _discord.Finish(DiscordExitWait);
        _discord.Dispose();
    }
}
