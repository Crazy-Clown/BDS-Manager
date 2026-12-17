namespace BdsManager;

// "Discord Webhook Integration" on the Server page: posts what happens with the server in a channel of the user's own Discord
// server, through a webhook: one for all instances, or one for each, or a mix. Messages never have IP addresses, XUIDs or folders in them.
public sealed partial class MainForm
{
    private const int MaxDiscordAddressLength = 400;
    private const int MaxAnnouncementLength = 400;
    private static readonly TimeSpan DiscordExitWait = TimeSpan.FromSeconds(5);

    private readonly Label _discordStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, Margin = new Padding(4, 4, 4, 8) };
    private readonly OreButton _discordSetUpButton = new() { AutoSize = true };
    private readonly OreButton _discordTestButton = new() { Text = T("Send Test Message"), AutoSize = true };
    private readonly OreButton _discordRemoveButton = new() { Text = T("Disconnect Discord"), AutoSize = true };
    private readonly OreCheckBox _discordOnBox = KeepRunningSwitch(T("Post messages on Discord"));
    private readonly OreCheckBox _discordEnabledBox = KeepRunningSwitch(T("Post messages of this instance"));
    private readonly TableLayoutPanel _discordBody = Grid(1); // everything below the main switch
    private OreSection? _discordSection;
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

    private bool _discordTesting;

    private OreCheckBox[] DiscordChoices =>
    [
        _discordStartStopBox, _discordCrashBox, _discordPlayersBox, _discordBackupBox, _discordUpdateBox,
        _discordAppUpdateBox, _discordRestartBox, _discordFirstTimeBox, _discordSayBox,
    ];

    // Whose settings the section shows: those of all instances, or of one of them. It needn't be the open one.
    private OreComboBox _discordForBox = null!;
    private readonly List<Instance?> _discordFor = [];
    private readonly Label _discordForLabel = new() { Text = T("Settings for:"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 4, 4, 4) };
    private readonly Label _discordForNote = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 4, 4) };
    private readonly OreCheckBox _discordSharedWebhookBox = KeepRunningSwitch(T("Use the webhook of all instances"));
    private readonly OreCheckBox _discordSharedChoicesBox = KeepRunningSwitch(T("Use the message choices of all instances"));
    private readonly OreCheckBox _discordColouredBox = KeepRunningSwitch(T("Messages in the colour of the instance"));
    private readonly OreButton _discordTakeButton = new() { AutoSize = true, Visible = false };
    private readonly FactTiles _discordOverview = new();
    private Instance? _discordInstance;
    private bool _discordAll;

    private OreSection BuildDiscordGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.Controls.Add(Row(_discordOnBox));
        all.Controls.Add(_discordBody);
        var grid = _discordBody;
        grid.Margin = Padding.Empty;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(new Label { Text = T("Configure a Discord channel to receive various supported BDS Manager notifications."), AutoSize = true, Margin = new Padding(4, 4, 4, 2) });
        _discordForBox = new OreComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 330, Margin = new Padding(4), AccessibleName = T("Settings for:"),
            ColourOf = i => i < _discordFor.Count && _discordFor[i] is { } instance ? InstanceColours.Of(instance) : null,
        };
        grid.Controls.Add(Row(_discordForLabel, _discordForBox));
        grid.Controls.Add(_discordForNote);
        grid.Controls.Add(_discordOverview);
        grid.Controls.Add(Row(_discordSharedWebhookBox));
        grid.Controls.Add(_discordStatus);
        grid.Controls.Add(Row(_discordSetUpButton, _discordTestButton, _discordRemoveButton, _discordTakeButton));
        grid.Controls.Add(Row(_discordEnabledBox));
        grid.Controls.Add(Row(_discordColouredBox));
        grid.Controls.Add(new Label { Text = T("Post messages about:"), AutoSize = true, Margin = new Padding(4, 8, 4, 2) });
        grid.Controls.Add(Row(_discordSharedChoicesBox));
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
        _discordInstance = _main.CurrentInstance;
        ShowDiscord();
        _discordForBox.SelectedIndexChanged += (_, _) =>
        {
            if (_showingInstance || _discordForBox.SelectedIndex is not (>= 0 and var i) || i >= _discordFor.Count) return;
            (_discordAll, _discordInstance) = (_discordFor[i] == null, _discordFor[i] ?? _discordInstance);
            ShowDiscord();
            if (_discordFor[i] is { } chosen) FollowChoice(chosen);
        };
        _discordSetUpButton.Click += async (_, _) => await SetUpDiscordAsync();
        _discordTestButton.Click += async (_, _) => await TestDiscordAsync();
        _discordRemoveButton.Click += (_, _) => DisconnectDiscord();
        _discordTakeButton.Click += (_, _) => TakeDiscordForAll();
        _discordOnBox.CheckedChanged += (_, _) => For(null, () => SwitchDiscord(_discordOnBox.Checked));
        _discordEnabledBox.CheckedChanged += (_, _) => SetDiscordEnabled(_discordEnabledBox.Checked);
        _discordColouredBox.CheckedChanged += (_, _) => ChangeDiscord(d => d.Coloured = _discordColouredBox.Checked);
        _discordSharedWebhookBox.CheckedChanged += (_, _) => ChangeDiscord(d =>
        {
            d.SharedChoices ??= d.UsesSharedChoices; // the other choice stays as it is
            d.SharedWebhook = _discordSharedWebhookBox.Checked;
        }, _discordSharedWebhookBox.Checked ? "posts to the webhook of all instances now" : "has a webhook of its own now");
        _discordSharedChoicesBox.CheckedChanged += (_, _) => ChangeDiscord(d =>
        {
            d.SharedWebhook ??= d.UsesSharedWebhook;
            d.SharedChoices = _discordSharedChoicesBox.Checked;
            if (!_discordSharedChoicesBox.Checked) d.TakeChoices(_main.SharedDiscord); // begins with what was shown
        });
        return _discordSection = Group(T("Discord Webhook Integration"), all);
    }

    /// <summary>The main switch. With one instance, its own switch from before version 4.1 counts too.</summary>
    private bool DiscordOn => _main.SharedDiscord.Enabled && (AllInstances.Count != 1 || DiscordOf(AllInstances[0]).Enabled);

    /// <summary>Off: nothing is posted for any instance, and the section is folded in. The webhooks and choices are kept.</summary>
    private void SwitchDiscord(bool on)
    {
        if (_showingInstance || DiscordOn == on) return;
        _main.SharedDiscord.Enabled = on;
        if (on && AllInstances.Count == 1) For(RunOf(AllInstances[0]), () =>
        {
            _settings.Discord.Enabled = true;
            SaveSettings();
        });
        SaveSettings();
        Log(on ? "Discord is on: messages are posted again." : "Discord is off: nothing is posted for any instance. The webhooks and choices are kept.");
        ShowDiscord();
        if (_discordSection is not { } section) return;
        section.Collapsed = !on;
        if (on) BeginInvoke(() => ShowWhole(section));
    }

    // ───────────────────────────── The settings ─────────────────────────────

    private DiscordSettings DiscordOf(Instance instance) => For(RunOf(instance), () => _settings.Discord);

    /// <summary>The settings for all instances can only be chosen if there are several, or if they are in use from that time.</summary>
    private bool DiscordForAllThere => AllInstances.Count > 1 || _main.SharedDiscord.ProtectedAddress.Length > 0;

    /// <summary>The settings the section shows.</summary>
    private DiscordSettings DiscordShown => _discordAll ? _main.SharedDiscord : _discordInstance is { } instance ? DiscordOf(instance) : _main.Discord;

    /// <summary>Changes what the section shows, and saves it.</summary>
    private void ChangeDiscord(Action<DiscordSettings> change, string? log = null)
    {
        if (_showingInstance) return;
        change(DiscordShown);
        SaveDiscord();
        if (log != null && !_discordAll) Log($"Discord: \"{_discordInstance?.Name}\" {log}.");
        ShowDiscord();
    }

    private void SaveDiscord() => For(_discordAll || _discordInstance == null ? null : RunOf(_discordInstance), SaveSettings);

    /// <summary>Where the messages of the instance at hand go, and which ones are wanted.</summary>
    private (string? Address, DiscordSettings Choices) DiscordHere => DiscordSettings.Target(_settings.Discord, _main.SharedDiscord);

    private void ShowDiscord()
    {
        if (Elsewhere) return;
        if (_discordInstance == null || !AllInstances.Contains(_discordInstance)) _discordInstance = _main.CurrentInstance;
        var several = DiscordForAllThere;
        if (!several || _discordInstance == null) _discordAll = _discordAll && several;
        var (shared, own) = (_main.SharedDiscord, DiscordShown);
        // With one instance there is nothing to share.
        var sharesWebhook = !_discordAll && several && own.UsesSharedWebhook;
        var sharesChoices = !_discordAll && several && own.UsesSharedChoices;
        var (from, choices) = (sharesWebhook ? shared : own, sharesChoices ? shared : own);

        var showing = _showingInstance;
        _showingInstance = true;
        ShowDiscordInstances(several);
        _discordOnBox.Checked = _discordBody.Visible = DiscordOn;
        _discordSection?.SetSummary(DiscordOn ? "" : T("Off"), Ore.Muted);
        _discordEnabledBox.Visible = !_discordAll && AllInstances.Count > 1; // for all, or the only one, there is the main switch
        _discordEnabledBox.Checked = own.Enabled;
        _discordSharedWebhookBox.Checked = sharesWebhook;
        _discordSharedChoicesBox.Checked = sharesChoices;
        _discordColouredBox.Checked = shared.Coloured;
        _discordStartStopBox.Checked = choices.StartStop;
        _discordCrashBox.Checked = choices.Crashes;
        _discordPlayersBox.Checked = choices.Players;
        _discordBackupBox.Checked = choices.FailedBackups;
        _discordUpdateBox.Checked = choices.Updates;
        _discordAppUpdateBox.Checked = choices.AppUpdates;
        _discordRestartBox.Checked = choices.RestartWarnings;
        _discordFirstTimeBox.Checked = choices.FirstTime;
        _discordSayBox.Checked = choices.Announcements;
        _showingInstance = showing;

        var address = from.ReadAddress();
        var ready = address != null;
        var unreadable = !ready && from.ProtectedAddress.Length > 0;
        _discordStatus.Text = ready && _discord.IsGone(address!)
            ? T("Discord no longer knows this webhook, so nothing is posted. Copy its URL again, or make a new one.")
            : ready && !own.Enabled ? T("Paused. Nothing is posted until you switch this on again; the webhook and your choices are kept.")
            : ready && _discordAll ? T("Connected. Instances that use this webhook post in the Discord channel you chose.")
            : ready && sharesWebhook ? T("Connected. Messages about this instance are posted through the webhook of all instances.")
            : ready ? T("Connected. Messages about this server are posted in the Discord channel you chose.")
            : unreadable ? T("The webhook address was saved on another PC or by another Windows user, so it can't be read here. Set up Discord again.")
            : sharesWebhook ? T("There is no webhook for all instances yet. Choose \"All instances\" above to set one up, or switch this off to give this instance its own.")
            : "";
        _discordStatus.Visible = _discordStatus.Text.Length > 0;
        _discordSetUpButton.Text = ready ? T("Change Webhook…") : T("Set Up Discord…");
        _discordSetUpButton.Kind = ready ? ButtonKind.Secondary : ButtonKind.Primary;
        _discordSetUpButton.Visible = _discordRemoveButton.Visible = !sharesWebhook;
        _discordSetUpButton.Enabled = (_discordAll || _discordInstance != null) && !_discordTesting;
        _discordTestButton.Enabled = ready && !_discordTesting;
        _discordRemoveButton.Enabled = (ready || unreadable) && !_discordTesting;
        var source = _discordAll && shared.ProtectedAddress.Length == 0 ? AllInstances.Find(i => DiscordOf(i).ReadAddress() != null) : null;
        _discordTakeButton.Visible = source != null;
        if (source != null)
        {
            var name = source.Name;
            _discordTakeButton.Text = T($"Use the Webhook of \"{name}\"");
        }
        _discordEnabledBox.Enabled = ready;
        _discordColouredBox.Enabled = ready || _discordAll;
        foreach (var box in DiscordChoices) box.Enabled = !sharesChoices && (_discordAll || ready && own.Enabled);
    }

    /// <summary>The list of instances, and what each of them does while all are shown.</summary>
    private void ShowDiscordInstances(bool several)
    {
        _discordForLabel.Visible = _discordForBox.Visible = _discordForNote.Visible = several;
        _discordSharedWebhookBox.Visible = _discordSharedChoicesBox.Visible = several && !_discordAll;
        _discordColouredBox.Visible = _discordOverview.Visible = several && _discordAll;
        if (!several) return;

        var wanted = new Instance?[] { null }.Concat(AllInstances).ToList();
        var names = wanted.Select(i => i == null ? T("All instances") : i.Name).ToList();
        if (!_discordForBox.Items.Cast<string>().SequenceEqual(names) || !_discordFor.SequenceEqual(wanted))
        {
            _discordFor.Clear();
            _discordFor.AddRange(wanted);
            _discordForBox.Items.Clear();
            _discordForBox.Items.AddRange([.. names]);
        }
        _discordForBox.SelectedIndex = _discordAll ? 0 : _discordFor.IndexOf(_discordInstance);
        _discordForBox.Invalidate(); // a colour may have changed
        _discordForNote.Text = _discordAll
            ? T("One webhook and one choice of messages for every instance. An instance can have its own of each: choose it above.")
            : T("What you change here is for this instance only.");
        if (!_discordAll) return;
        _discordOverview.Set([.. AllInstances.Select(i =>
        {
            var own = DiscordOf(i);
            var (address, _) = DiscordSettings.Target(own, _main.SharedDiscord);
            var does = !own.Enabled || !_main.SharedDiscord.Enabled ? T("Paused")
                : address == null ? T("No webhook")
                : (own.UsesSharedWebhook ? T("Shared webhook") : T("Own webhook")) + "  ·  " + (own.UsesSharedChoices ? T("shared choices") : T("own choices"));
            return (i.Name, does, InstanceColours.Of(i));
        })]);
    }

    private void SetDiscordEnabled(bool on)
    {
        if (_showingInstance || DiscordShown.Enabled == on) return;
        ChangeDiscord(d => d.Enabled = on);
        var whose = $"for \"{_discordInstance?.Name}\"";
        Log(on ? $"Messages are posted on Discord again {whose}." : $"Messages on Discord are paused {whose}.");
    }

    private void SetDiscordChoices() => ChangeDiscord(discord =>
    {
        discord.StartStop = _discordStartStopBox.Checked;
        discord.Crashes = _discordCrashBox.Checked;
        discord.Players = _discordPlayersBox.Checked;
        discord.FailedBackups = _discordBackupBox.Checked;
        discord.Updates = _discordUpdateBox.Checked;
        discord.AppUpdates = _discordAppUpdateBox.Checked;
        discord.RestartWarnings = _discordRestartBox.Checked;
        discord.FirstTime = _discordFirstTimeBox.Checked;
        discord.Announcements = _discordSayBox.Checked;
    });

    /// <summary>The webhook and choices one instance has become those of all.</summary>
    private void TakeDiscordForAll()
    {
        if (AllInstances.Find(i => DiscordOf(i).ReadAddress() != null) is not { } source) return;
        var shared = _main.SharedDiscord;
        For(RunOf(source), () =>
        {
            var own = _settings.Discord;
            shared.ProtectedAddress = own.ProtectedAddress;
            shared.TakeChoices(own);
            (own.SharedWebhook, own.SharedChoices) = (true, true);
            SaveSettings();
        });
        Log($"Discord: the webhook of \"{source.Name}\" is for all instances now.");
        ShowDiscord();
    }

    /// <summary>The instance whose settings the section shows, for the top of a question; null for all.</summary>
    private (string, Color)? DiscordMarkShown => !_discordAll && _discordInstance is { } instance && AllInstances.Count > 1 ? (instance.Name, InstanceColours.Of(instance)) : null;

    private async Task SetUpDiscordAsync()
    {
        var input = new PromptInput(T("Webhook URL:"), MaxDiscordAddressLength);
        while (true)
        {
            var save = new TaskDialogButton(T("Save and Send Test Message")); // a button belongs to one question only
            var answer = Prompt.Show(this, new TaskDialogPage
            {
                Heading = _discordAll ? T("Set up Discord for all instances") : T("Set up Discord Webhook Integration"),
                Text = T("In Discord, on a PC or in a browser:\n\n" +
                         "1. Point at the channel for the messages and click its gear (Edit Channel).\n" +
                         "2. Click Integrations, then Webhooks, then New Webhook.\n" +
                         "3. Click the new webhook, then Copy Webhook URL, and paste it below.\n\n" +
                         "You need the Manage Webhooks permission on that Discord server. Anyone who has the URL can post in the channel, so keep it to yourself. " +
                         "BDS Manager saves it encrypted on this PC."),
                Buttons = { save, TaskDialogButton.Cancel },
                DefaultButton = save,
                AllowCancel = true,
            }, input, general: true, about: DiscordMarkShown);
            if (answer != save) return;
            if (DiscordWebhook.Normalize(input.Text) is { } address)
            {
                var several = DiscordForAllThere;
                ChangeDiscord(d =>
                {
                    if (!_discordAll) (d.SharedChoices, d.SharedWebhook) = (several && d.UsesSharedChoices, false);
                    d.ProtectedAddress = DiscordWebhook.Protect(address);
                    d.Enabled = true;
                });
                Log(_discordAll ? "Discord notifications are set up for all instances." : $"Discord notifications are set up for \"{_discordInstance?.Name}\".");
                await TestDiscordAsync();
                return;
            }
            Error(T("This isn't the URL of a Discord webhook. It starts with https://discord.com/api/webhooks/ followed by a number and a long code."));
        }
    }

    private async Task TestDiscordAsync()
    {
        var own = DiscordShown;
        if (_discordTesting || (!_discordAll && DiscordForAllThere && own.UsesSharedWebhook ? _main.SharedDiscord : own).ReadAddress() is not { } address) return;
        _discordTesting = true;
        ShowDiscord();
        DiscordResult result;
        try
        {
            var name = DiscordWebhook.Bold(_discordInstance?.Name ?? "");
            result = _discordAll
                ? await _discord.TestAsync(address, "👋 " + T("This is a test message from BDS Manager. Messages about your instances appear here."))
                : await _discord.TestAsync(address, "👋 " + T($"This is a test message from BDS Manager. Messages about {name} appear here."), DiscordMarkOf(_discordInstance));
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
        var page = new TaskDialogPage
        {
            Heading = T("Disconnect Discord?"),
            Text = _discordAll
                ? T("BDS Manager forgets the webhook URL, and the instances that use it post nothing more. Those with a webhook of their own keep it. The webhook itself stays on Discord until you delete it there.")
                : T("BDS Manager forgets the webhook URL and posts nothing more for this instance. The webhook itself stays on Discord until you delete it there."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, general: true, about: DiscordMarkShown) != TaskDialogButton.Yes) return;
        var several = DiscordForAllThere;
        ChangeDiscord(d =>
        {
            if (!_discordAll) (d.SharedChoices, d.SharedWebhook) = (several && d.UsesSharedChoices, several ? false : null);
            d.ProtectedAddress = "";
        });
        Log(_discordAll ? "Discord: the webhook of all instances was removed." : $"Discord notifications are off for \"{_discordInstance?.Name}\": the webhook address was removed.");
    }

    // ───────────────────────────── The messages ─────────────────────────────

    /// <summary>With several instances, a message has the name and colour of the one it is about. Null if it has none.</summary>
    private DiscordMark? DiscordMarkOf(Instance? instance) =>
        instance != null && AllInstances.Count > 1 && _main.SharedDiscord.Coloured ? new(instance.Name, InstanceColours.Of(instance).ToArgb() & 0xFFFFFF) : null;

    /// <summary>Posts a message about the instance at hand, if it is one of those that are wanted.</summary>
    private void PostOnDiscord(Func<DiscordSettings, bool> wanted, string text)
    {
        var (address, choices) = DiscordHere;
        if (address == null || !wanted(choices)) return;
        if (DiscordMarkOf(Here.Instance) is { } mark) _discord.Post(address, text, mark);
        else _discord.Post(address, AllInstances.Count > 1 && Here.Instance is { } instance ? $"{text}  ·  {DiscordWebhook.Bold(instance.Name)}" : text);
    }

    /// <summary>The channels of all instances, each once.</summary>
    private List<string> DiscordChannels(Func<DiscordSettings, bool> wanted) =>
        [.. AllInstances.Select(i => DiscordSettings.Target(DiscordOf(i), _main.SharedDiscord)).Where(t => t.Address != null && wanted(t.Choices)).Select(t => t.Address!).Distinct()];

    private string DiscordWorld() => DiscordWebhook.Bold(RunningWorldName() ?? ActiveWorldName() ?? _settings.CurrentInstance?.Name ?? "");

    private void DiscordServerOnline()
    {
        if (_runningOnce) return;
        var world = DiscordWorld();
        _discordOnline = world;
        _discordBackSoon = false;
        PostOnDiscord(d => d.StartStop, "🟢 " +
            (_settings.InstalledVersion is { } version ? T($"{world} is online (version {version}).") : T($"{world} is online.")));
    }

    /// <summary>The server is about to be stopped and started again, by itself.</summary>
    private void DiscordBackSoon(bool update)
    {
        if (_discordOnline is not { } world) return;
        _discordBackSoon = true;
        PostOnDiscord(d => d.StartStop, "🔄 " +
            (update ? T($"{world} is being updated and will be back soon.") : T($"{world} is restarting and will be back soon.")));
    }

    private void DiscordRestartWarning(int minutes)
    {
        var world = DiscordWorld();
        PostOnDiscord(d => d.RestartWarnings, "⏰ " +
            (minutes == 1 ? T($"{world} restarts in 1 minute.") : T($"{world} restarts in {minutes} minutes.")));
    }

    private void DiscordServerStopped()
    {
        if (_discordOnline is { } world && !_discordBackSoon) PostOnDiscord(d => d.StartStop, "⚪ " + T($"{world} is offline."));
        _discordOnline = null;
        _discordBackSoon = false;
    }

    /// <param name="attempt">Which time within an hour it is started again; null if it stays stopped.</param>
    private void DiscordServerCrashed(int? attempt)
    {
        var world = _discordOnline ?? DiscordWorld();
        _discordOnline = null; // no "offline" after this
        _discordBackSoon = false;
        var most = CrashRestarts.MaxPerHour;
        PostOnDiscord(d => d.Crashes, "🔴 " + (attempt != null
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
        if (firstTime && DiscordHere.Choices.FirstTime)
        {
            PostOnDiscord(_ => true, "🎉 " + T($"{player} joined for the first time ({count} online)."));
            return;
        }
        PostOnDiscord(d => d.Players, line.Contains("disconnected", StringComparison.OrdinalIgnoreCase)
            ? "⬅️ " + T($"{player} left ({count} online).") : "➡️ " + T($"{player} joined ({count} online)."));
    }

    /// <summary>Without the reason, which may name folders of this PC.</summary>
    private void DiscordBackupFailed(string world)
    {
        var name = DiscordWebhook.Bold(world);
        PostOnDiscord(d => d.FailedBackups, "⚠️ " + T($"The backup of {name} failed. The Logs page of BDS Manager shows why."));
    }

    private void DiscordUpdateFound(ServerRelease release)
    {
        var own = _settings.Discord;
        if (own.UpdatePosted == release.DisplayText || DiscordHere is not { Address: not null, Choices.Updates: true }) return;
        own.UpdatePosted = release.DisplayText;
        SaveSettings();
        var (version, installed) = (release.DisplayText, InstalledText);
        PostOnDiscord(_ => true, "🆕 " + T($"Version {version} of the Bedrock server is available (installed: {installed})."));
    }

    private void DiscordUpdated(ServerRelease release)
    {
        var version = release.DisplayText;
        PostOnDiscord(d => d.Updates, "✅ " + T($"The server was updated to version {version}."));
    }

    /// <summary>About BDS Manager itself: once in each channel, however many instances post there.</summary>
    private void DiscordAppUpdateFound(AppRelease release) => For(null, () =>
    {
        var shared = _main.SharedDiscord;
        if (shared.AppUpdatePosted == release.Text || _main.Discord.AppUpdatePosted == release.Text || DiscordChannels(d => d.AppUpdates) is not { Count: > 0 } channels) return;
        shared.AppUpdatePosted = release.Text;
        SaveSettings();
        var (version, installed) = (release.Text, AppUpdate.Current);
        foreach (var address in channels) _discord.Post(address, "🆕 " + T($"BDS Manager {version} is available (installed: {installed}).") + $" {release.Page.AbsoluteUri}");
    });

    private void DiscordAppUpdated()
    {
        var version = AppUpdate.Current;
        foreach (var address in DiscordChannels(d => d.AppUpdates)) _discord.Post(address, "✅ " + T($"BDS Manager was updated to version {version}."));
    }

    // ───────────────────────────── Announcements ─────────────────────────────

    /// <summary>A command typed in the console was sent: "say" also goes to Discord, if that is on.</summary>
    private void DiscordConsoleCommand(string command)
    {
        if (DiscordWebhook.Announcement(command) is { } text) PostOnDiscord(d => d.Announcements, "📢 " + text);
    }

    /// <summary>
    /// The Announce button: a message of the user's own for the players of the instances chosen in the window, in their game chats,
    /// on Discord or both. On Discord also while a server is stopped.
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
        foreach (var (webhook, about) in AnnounceDialog.ChannelsOf(targets, dialog.OnDiscord))
        {
            if (about.Count == 1) For(RunOf(instances[about[0]]), () => PostOnDiscord(_ => true, "📢 " + text));
            // About all who post there, so without a name; otherwise it says which ones it is for.
            else _discord.Post(webhook, "📢 " + text + (about.Count == AllInstances.Count(i => For(RunOf(i), () => WebhookHere) == webhook) ? "" : "  ·  " + string.Join(", ", about.Select(i => DiscordWebhook.Bold(targets[i].Name)))));
            Log($"Announced on Discord for {string.Join(", ", about.Select(i => targets[i].Name))}: {text}");
        }
    }

    /// <summary>What a message for the instance at hand can be sent to.</summary>
    private AnnounceTarget AnnounceTargetOf(Instance instance)
    {
        var online = _players.OnlineCount;
        return new AnnounceTarget(instance.Name, InstanceColours.Of(instance), T($"Players: {online}"),
            WebhookHere, _settings.Discord.UsesSharedWebhook && AllInstances.Count > 1 ? T("Shared webhook") : T("Own webhook"));
    }

    /// <summary>Where the instance at hand posts on Discord; null if nowhere now.</summary>
    private string? WebhookHere => DiscordHere.Address is { } address && !_discord.IsGone(address) ? address : null;

    /// <summary>BDS Manager is closing: posts what is still to be said, for a few seconds at most.</summary>
    private void FinishDiscord()
    {
        foreach (var run in _runs.Values) For(run, DiscordServerStopped); // if the window closes before the end of the server was noticed
        _discord.Finish(DiscordExitWait);
        _discord.Dispose();
    }
}
