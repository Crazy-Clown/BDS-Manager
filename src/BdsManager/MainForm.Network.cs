namespace BdsManager;

// Network Settings page with several instances: which servers run and on which ports, and a section with the network settings
// of each instance. What is in such a section is in MainForm.Internet.cs.
public sealed partial class MainForm
{
    private readonly FactTiles _runningPorts = new();
    private readonly Label _runningPortsNote = PlainLabel("");
    private readonly NoticeBox _portClashes = new();
    private readonly TableLayoutPanel _networkSections = Grid(1);
    private List<(Instance, string, int?)> _networkShown = [];

    /// <summary>The box on top: a tile for every server that runs, in its colour, with its ports.</summary>
    private OreSection BuildRunningPortsGroup()
    {
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _runningPortsNote.ForeColor = Ore.Muted;
        grid.Controls.Add(_runningPortsNote);
        grid.Controls.Add(_runningPorts);
        grid.Controls.Add(_portClashes);
        AddFirewallUse(grid);
        grid.Controls.Add(Row(_showPortsBox));
        _showPortsBox.Checked = _main.ShowPortsAtStart;
        _showPortsBox.CheckedChanged += (_, _) => For(null, () =>
        {
            _main.ShowPortsAtStart = _showPortsBox.Checked;
            SaveSettings();
        });
        return WithPicture(Group(T("Basic Network Settings"), grid), OreIcons.PublicAccess);
    }

    private OreSection BuildNetworkSettingsGroup()
    {
        _networkSections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        BuildNetworkSections();
        return Foldable("network-instances", Group(T("Network Instance Settings"), _networkSections), OreIcons.Settings, openAtFirst: true);
    }

    /// <summary>Gives every instance a section. Nothing happens if they are all there, with the right name and colour.</summary>
    private void BuildNetworkSections()
    {
        var wanted = AllInstances.Select(i => (i, i.Name, i.Colour)).ToList();
        if (wanted.SequenceEqual(_networkShown)) return;
        _networkShown = wanted;
        _networkSections.SuspendLayout();
        _networkSections.Controls.Clear();
        _networkSections.RowStyles.Clear();
        foreach (var instance in AllInstances)
        {
            var run = RunOf(instance);
            var section = For(run, () =>
            {
                if (Net.Section is { } built) return built;
                var made = Group("", BuildNetworkFields(run));
                made.BackColor = Ore.PanelLight;
                made.MakeCollapsible();
                made.Collapsed = true; // its title says the ports; Network on its card unfolds it
                FitToScreen(made);
                Net.Section = made;
                return made;
            });
            section.Text = instance.Name;
            section.Mark = InstanceColours.Of(instance);
            _networkSections.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _networkSections.Controls.Add(section);
            For(run, () => { RefreshInternet(); ShowAdapterHere(); });
        }
        if (AllInstances.Count == 0) _networkSections.Controls.Add(PlainLabel(T("There are no instances yet.")));
        _networkSections.ResumeLayout(performLayout: true);
    }

    /// <summary>
    /// Windows Forms enlarges what is in the window for the scale of the screen when the window is made. What is added
    /// later needs the same.
    /// </summary>
    private void FitToScreen(Control added)
    {
        var scale = AutoScaleDimensions.Width / 96f;
        if (scale > 1) added.Scale(new SizeF(scale, scale));
    }

    /// <summary>Goes to the network settings of one instance.</summary>
    private void ShowNetworkOf(Instance instance)
    {
        ShowMainWindow();
        BuildNetworkSections();
        _tabs.SelectedTab = _networkTab;
        if (_tabs.SelectedTab != _networkTab) return; // changes that aren't applied yet kept the page open
        foreach (var (key, outer, _) in _foldable)
            if (key == "network-instances") outer.Collapsed = false;
        if (RunOf(instance).Net?.Section is not { } section) return;
        section.Collapsed = false;
        BeginInvoke(() => ToTopOfNetworkPage(section));
    }

    private void ToTopOfNetworkPage(OreSection section)
    {
        var top = _networkTab.PointToClient(section.PointToScreen(Point.Empty)).Y;
        _networkTab.AutoScrollPosition = new Point(0, -_networkTab.AutoScrollPosition.Y + top - LogicalToDeviceUnits(8));
    }

    /// <summary>What the title of the section at hand says while it is folded in: the address of this PC on the interface of the instance, and its ports.</summary>
    private void ShowSectionSummary()
    {
        var parts = new[] { Net.Ports.Running ? T("Running") : null, AdapterOf()?.Ip is { } ip ? $"IP {ip}" : null, Net.Ports.Text };
        Net.Section?.SetSummary(string.Join("  ·  ", parts.Where(p => !string.IsNullOrEmpty(p))), Net.Ports.Running ? Ore.Green : Ore.Muted);
    }

    private void ShowRunningPorts(IReadOnlyList<InstanceInfo> all)
    {
        var running = all.Where(i => i.Running).ToList();
        _runningPortsNote.Text = running.Count == 0 ? T("No server is running. The ports of each instance are in its settings below.")
            : running.Count == 1 ? T("1 server is running, on these ports:") : T($"{running.Count} servers are running, on these ports:");
        _runningPorts.Visible = running.Count > 0;
        _runningPorts.Set([.. running.Select(i => (i.Name, $"TCP {i.Tcp}" + (i.Ports.Udp != null ? $"  ·  UDP {i.Udp}" : ""), i.Colour))]);
        foreach (var info in all)
            if (RunOf(info.Instance) is { Net.Section: not null } run)
                For(run, () =>
                {
                    Net.Ports = (info.Running, $"TCP {info.Tcp}" + (info.Ports.Udp != null ? $"  ·  UDP {info.Udp}" : ""));
                    ShowSectionSummary();
                });

        // Instances that can't run at the same time.
        var clashes = new List<(string What, List<string> Names)>();
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++)
                foreach (var what in all[i].Ports.ClashesWith(all[j].Ports))
                {
                    // Three that share a port are one line, not three pairs.
                    var found = clashes.Find(c => c.What == what && (c.Names.Contains(all[i].Name) || c.Names.Contains(all[j].Name)));
                    if (found.Names == null) clashes.Add(found = (what, []));
                    foreach (var name in new[] { all[i].Name, all[j].Name }) if (!found.Names.Contains(name)) found.Names.Add(name);
                }
        if (clashes.Count > 0)
            _portClashes.Set(T("These servers can't run at the same time"),
                T("Each server needs its own unique port configuration. Change the ports in the settings below, or just start both: BDS Manager then offers free ports for the second one."),
                [.. clashes.Select(c => (c.What == InstancePorts.ShownOnLan ? T("Shown on the local network") : c.What, string.Join(", ", c.Names)))]);
        _portClashes.Visible = clashes.Count > 0;
    }

    /// <summary>Before new ports are written: warns if another instance has them. True to go ahead.</summary>
    private bool ConfirmPortsFree(IReadOnlyDictionary<string, string> current, Dictionary<string, string> changes)
    {
        var after = new Dictionary<string, string>(current);
        foreach (var (key, value) in changes) after[key] = value;
        var (before, mine) = (InstancePorts.Of(current), InstancePorts.Of(after));
        var lines = new List<string>();
        foreach (var other in AllInstances.Where(i => i != Here.Instance && Instances.HasServer(i.Folder)))
        {
            var theirs = For(RunOf(other), PortsHere);
            var added = mine.ClashesWith(theirs).Except(before.ClashesWith(theirs)).ToList(); // only what these changes bring
            if (added.Count > 0) lines.Add($"\"{other.Name}\": {string.Join(", ", added)}");
        }
        if (lines.Count == 0) return true;
        var listed = string.Join("\n", lines);
        return Ask(T($"Another instance uses the same ports:\n{listed}\n\nThey can't run at the same time then. Use these ports anyway?"), MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    // ───────────────────────────── Windows' own windows ─────────────────────────────

    /// <param name="asAdministrator">Windows asks for permission first. Without it, its firewall only shows that the rules can't be opened.</param>
    private void OpenInWindows(string file, bool asAdministrator = false)
    {
        var path = Path.Combine(Environment.SystemDirectory, file);
        var start = file == "ncpa.cpl" && asAdministrator ? new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "control.exe"), file)
            : file.EndsWith(".msc") ? new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mmc.exe"), $"\"{path}\"") : new System.Diagnostics.ProcessStartInfo(path);
        start.UseShellExecute = true;
        if (asAdministrator) start.Verb = "runas";
        try { System.Diagnostics.Process.Start(start)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // the permission prompt was declined
        catch (System.ComponentModel.Win32Exception ex) { Error(T($"Windows couldn't open {file}.\n\n{ex.Message}")); }
    }

    /// <summary>
    /// Shows the rule of the instance at hand for TCP or UDP as Windows has it, and opens the Windows Firewall to change it.
    /// Windows has no way to open its window at one rule, so the name is copied and the way to it is told.
    /// </summary>
    private async Task ShowFirewallRuleAsync(string protocol)
    {
        if (ServerExePath is not { } program) return;
        var (tcpButton, udpButton) = (Net.TcpRuleButton, Net.UdpRuleButton);
        tcpButton.Enabled = udpButton.Enabled = false;
        IReadOnlyList<FirewallRuleInfo>? rules;
        try { rules = await FirewallRules.QueryAsync(program); }
        finally { tcpButton.Enabled = udpButton.Enabled = true; }
        if (_exiting) return;
        if (rules == null)
        {
            Error(T("The Windows Firewall rules couldn't be read."));
            return;
        }

        var found = FirewallRules.Of(rules, HereName, program, protocol);
        var name = HereName;
        var open = new TaskDialogButton(found.Count == 0 ? T("Open Windows Firewall") : T("Copy Name and Open Windows Firewall"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = found.Count == 0 ? T($"There is no {protocol} rule for \"{name}\" yet") : found[0].Name,
            Text = found.Count == 0 ? T("Update Firewall Rules on the Network Settings page makes the rules of this instance.")
                : string.Join("\n\n", found.Select((r, i) => (i == 0 ? "" : r.Name + "\n") + Describe(r))) + "\n\n" +
                  T($"To find it in Windows Firewall, click Inbound Rules on the left. The rules are sorted by name; Filter by Group on the right, then {FirewallRules.GroupName}, shows only those of BDS Manager."),
            Icon = found.Count == 0 || found.Any(r => !r.Enabled || !r.Allow) ? TaskDialogIcon.Warning : TaskDialogIcon.Shield,
            Buttons = { open, TaskDialogButton.Close },
            DefaultButton = open,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, about: HereMark) != open) return;
        if (found.Count > 0)
        {
            try { Clipboard.SetText(found[0].Name); }
            catch (System.Runtime.InteropServices.ExternalException) { } // another program is using the clipboard
        }
        OpenInWindows("wf.msc", asAdministrator: true);

        static string Describe(FirewallRuleInfo rule) => string.Join("\n",
            T("Status:") + " " + (rule.Enabled ? T("On") : T("Off")) + ", " + (rule.Allow ? T("allows connections") : T("blocks connections")),
            T("Ports:") + $" {rule.Protocol} {rule.LocalPort}",
            T("Network adapter:") + " " + (rule.EveryAdapter ? T("All") : rule.Interface!.Replace("|", ", ")),
            T("Program:") + " " + (string.IsNullOrEmpty(rule.Program) ? "—" : rule.Program));
    }

    /// <summary>After an instance was renamed: its firewall rules have its old name, so this offers to change them.</summary>
    private async Task OfferFirewallRenameAsync(Instance instance) => await ForAsync(RunOf(instance), async () =>
    {
        if (!await UsesFirewallAsync()) return;
        if (_settings.Firewall is not { } set || set.Name == HereName || ServerExePath is not { } program || !File.Exists(program) || _busy) return;
        if (!TryGetFirewallUdpPorts(out var udp, out _)) udp = null;
        var (name, tcp, admin) = (HereName, ServerPortInFile(), FirewallRules.IsAdministrator());
        var update = new TaskDialogButton(T("Update Rules")) { ShowShieldIcon = !admin };
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = T($"Name the Windows Firewall rules after \"{name}\"?"),
            Text = T($"They are still called:\n{FirewallRules.TcpRuleName(set.Name)}\n\nPlayers can connect with either name. If you don't change them now, BDS Manager asks again when you start this server.") +
                   (admin ? "" : "\n\n" + FirewallPermissionText),
            Icon = TaskDialogIcon.Shield,
            Buttons = { update, new TaskDialogButton(T("Not Now")) },
            DefaultButton = update,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page) == update) await RepairFirewallAsync(program, tcp, udp);
    });

    /// <summary>Takes away the firewall rules of an instance that was deleted, if the user wants that.</summary>
    private async Task OfferFirewallRemovalAsync(string name, string program)
    {
        if (!await UsesFirewallAsync()) return;
        var admin = FirewallRules.IsAdministrator();
        var remove = new TaskDialogButton(T("Remove Rules")) { ShowShieldIcon = !admin };
        if (Prompt.Show(this, new TaskDialogPage
        {
            Caption = T("BDS Manager: Windows Firewall"),
            Heading = T($"Remove the Windows Firewall rules of \"{name}\" too?"),
            Text = T("Its server is gone, so they aren't needed any more.") + (admin ? "" : "\n\n" + FirewallPermissionText),
            Icon = TaskDialogIcon.Shield,
            Buttons = { remove, new TaskDialogButton(T("Keep Them")) },
            DefaultButton = remove,
            AllowCancel = true,
        }) != remove) return;
        var result = await FirewallRules.ApplyAsync([], [program]);
        Log(result.Outcome == FirewallOutcome.Updated ? $"Network: the Windows Firewall rules of \"{name}\" were removed."
            : $"Network: the Windows Firewall rules of \"{name}\" were not removed{(result.Error == null ? "" : $": {result.Error}")}.");
    }
}
