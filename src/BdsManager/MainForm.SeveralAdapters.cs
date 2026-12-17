namespace BdsManager;

// "Let each instance use its own network interface", at the top of Advanced Network Settings. Most PCs have one network, so it
// is off at first: every instance then uses the default interface, and the section has nothing but the switch. Turning it off
// keeps what was chosen for each instance, for when it is turned on again.
public sealed partial class MainForm
{
    private readonly OreCheckBox _severalAdaptersBox = KeepRunningSwitch(T("Let each instance use its own network interface"));
    private readonly Label _severalAdaptersNote = new() { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 2, 4, 10) };
    private readonly TableLayoutPanel _adapterInfo = Grid(1);
    private OreSection? _adaptersSection;
    private bool _changingSeveralAdapters;

    /// <summary>Until it was settled, on if an interface was chosen for an instance before there was this switch.</summary>
    private bool SeveralAdapters => _main.SeveralAdapters ??= AllInstances.Any(i => For(RunOf(i), () => _settings.NetworkAdapter) != null);

    /// <summary>The ID of the network interface the instance at hand has to itself; null if it uses the default one.</summary>
    private string? AdapterHere => SeveralAdapters ? _settings.NetworkAdapter : null;

    private void AddSeveralAdapters(TableLayoutPanel grid)
    {
        grid.Controls.Add(Row(_severalAdaptersBox));
        grid.Controls.Add(_severalAdaptersNote);
        grid.SizeChanged += (_, _) => _severalAdaptersNote.MaximumSize = new Size(Math.Max(100, grid.ClientSize.Width - 12), 0);
        _severalAdaptersBox.CheckedChanged += async (_, _) =>
        {
            if (!_changingSeveralAdapters && _severalAdaptersBox.Checked != SeveralAdapters) await ForAsync(null, () => UseSeveralAdaptersAsync(_severalAdaptersBox.Checked));
        };
        ShowSeveralAdapters();
    }

    private void ShowSeveralAdapters()
    {
        _changingSeveralAdapters = true;
        _severalAdaptersBox.Checked = SeveralAdapters;
        _changingSeveralAdapters = false;
        _severalAdaptersNote.Text = SeveralAdapters
            ? T("Choose the network interface of an instance in its own section on this page, or when you create it.")
            : T("Every instance uses the default interface of this PC. Turn this on if the PC has several networks and a server should only use one of them.");
        _adapterInfo.Visible = SeveralAdapters;
    }

    private async Task UseSeveralAdaptersAsync(bool several)
    {
        if (AnyBusy || _runs.Values.Any(r => r.StartChecking))
        {
            ShowSeveralAdapters();
            Info(T("Please wait for the current task to finish."));
            return;
        }
        if (several && !ConfirmExperimental())
        {
            ShowSeveralAdapters();
            return;
        }
        // Only those for which something was chosen change; the others use the default interface either way.
        var changed = AllInstances.Where(i => For(RunOf(i), () => _settings.NetworkAdapter) != null).ToList();
        if (changed.Count > 0)
        {
            var names = string.Join(", ", changed.Select(i => For(RunOf(i), () => $"{i.Name} ({_settings.NetworkAdapterName})")));
            var question = several
                ? T($"Use the network interfaces chosen before?\n\n{names}\n\nPlayers can then only join these servers through them, and the servers only start while they are connected.")
                : T($"Use the default interface for every instance?\n\nThese have a network interface of their own now:\n{names}\n\nPlayers can then join them through every adapter. The choices are kept for when you turn this on again.");
            if (UsesFirewall) question += "\n\n" + T("The Windows Firewall rules of these instances are changed with it. Windows may ask for permission.");
            if (Ask(question) != DialogResult.Yes)
            {
                ShowSeveralAdapters();
                return;
            }
        }
        if (!several && !await StopAllForDefaultInterfaceAsync())
        {
            ShowSeveralAdapters();
            return;
        }
        _main.SeveralAdapters = several;
        SaveSettings();
        Log(several ? "Network: each instance can use its own network interface." : "Network: every instance uses the default network interface. What was chosen for an instance is kept.");
        ShowSeveralAdapters();
        if (_adaptersSection is { } section)
        {
            section.Collapsed = !several; // without the switch there is nothing to see in it
            if (several)
            {
                ShowAdapters(); // the instances above get a line more or less, which moves it
                BeginInvoke(() => ToTopOfNetworkPage(section));
            }
        }
        _aboutPublicIp = null;
        if (changed.Count > 0 && await UsesFirewallAsync()) await SetFirewallOfAsync(changed);
        await CheckChosenAdaptersAsync();
        foreach (var instance in changed)
            await ForAsync(RunOf(instance), async () =>
            {
                if (ServerDirectory != null && _settings.AutoUpdatePublicIp && HasInternetHere) await KeepPublicIpAsync();
            });
    }

    /// <summary>Before anything about adapters is shown: that this is an experimental feature, and what to know for it.</summary>
    private bool ConfirmExperimental()
    {
        var on = new TaskDialogButton(T("Turn On"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Network"),
            Heading = T("This is an experimental feature"),
            Text = T("You may have problems with the network configuration and the connections of your servers or this PC. Use it at your own risk.") + "\n\n" +
                   T("Advanced knowledge of networking is recommended: IP addresses, gateways, firewall rules and port forwarding.") + "\n\n" +
                   T("If something doesn't work, turn it off again: every instance then uses the default interface. IP settings you changed for an adapter stay as you set them."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { on, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        };
        return Prompt.Show(this, page, general: true) == on;
    }

    /// <summary>
    /// Every server has to be off while one that runs goes back from its own interface to the default one: says so and stops them,
    /// if the user agrees. False if one still runs. If those that run use the default interface already, nothing changes for them.
    /// </summary>
    private async Task<bool> StopAllForDefaultInterfaceAsync()
    {
        var running = AllInstances.Where(i => InfoOf(i).Running).Select(RunOf).ToList();
        if (!running.Any(r => For(r, () => AdapterHere) != null)) return true;
        var (names, online) = (InstanceNames(running), OnlineOn(running));
        var stop = new TaskDialogButton(T("Stop Servers and Turn Off"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Network"),
            Heading = T("All servers have to be stopped first"),
            Text = T($"These are running: {names}") + "\n\n" +
                   T("BDS Manager can stop them safely now and then use the default interface for every instance. Start them again yourself afterwards.") +
                   (online.Count == 0 ? "" : "\n\n" + WhoIsDisconnected(online.Count)),
            Icon = TaskDialogIcon.Warning,
            Buttons = { stop, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
            AllowCancel = true,
        };
        var players = online.Count == 0 ? null : new PromptPlayers(online, T("They can join again once the server is running again."));
        if (Prompt.Show(this, page, general: true, players: players) != stop) return false;
        if (!await StopAllAsync(T("Using the default interface for every instance"), [.. online.Select(p => p.Name)])) return false;
        foreach (var run in running) // those started outside BDS Manager
            if (!await ForAsync(run, async () => ServerDirectory is not { } folder || await StopExternalServersAsync(folder))) return false;
        return true;
    }

    /// <summary>Sets the firewall rules of several instances at once, so Windows asks only once. If it isn't done, the page shows so and the next start asks.</summary>
    private async Task SetFirewallOfAsync(IReadOnlyList<Instance> instances)
    {
        List<(InstanceRun Run, FirewallEntry Entry, UdpPortRange? Udp)> wanted = [];
        foreach (var run in instances.Select(RunOf))
            For(run, () =>
            {
                if (ServerExePath is not { } program || !File.Exists(program)) return;
                if (!TryGetFirewallUdpPorts(out var udp, out _)) udp = null;
                wanted.Add((run, FirewallEntryHere(program, ServerPortInFile(), udp), udp));
            });
        if (wanted.Count == 0) return;
        var result = await FirewallRules.ApplyAsync([.. wanted.Select(w => w.Entry)]);
        if (result.Outcome == FirewallOutcome.Updated)
        {
            foreach (var (run, entry, udp) in wanted)
                For(run, () =>
                {
                    RememberFirewall(entry.Program, entry.Tcp, udp);
                    LogNetwork($"Windows Firewall rules set for {ChosenAdapterName ?? "every adapter"}.");
                });
            return;
        }
        var cancelled = result.Outcome == FirewallOutcome.Cancelled;
        Log(cancelled ? "Network: the Windows Firewall rules were not changed: the permission prompt was cancelled." : $"Network: the Windows Firewall rules could not be set: {result.Error}");
        if (!cancelled) Error(T($"The Windows Firewall rules could not be set.\n\n{result.Error}"));
    }
}
