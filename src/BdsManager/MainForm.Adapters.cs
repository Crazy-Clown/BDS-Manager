using System.Diagnostics;

namespace BdsManager;

// "Advanced Network Settings" on the Network Settings page: the network adapters of this PC, their addresses, and how to change
// those. Also where the network interface of each instance is chosen. What that choice does is in MainForm.AdapterUse.cs.
public sealed partial class MainForm
{
    private readonly OreListView _adapterList = new() { MultiSelect = false };
    private readonly FactTiles _adapterFacts = new() { PerLine = 3 };
    private readonly OreButton _adapterIpButton = new() { Text = T("Change IP Settings…"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _adapterDhcpButton = new() { Text = T("Use DHCP"), AutoSize = true, AccessibleDescription = T("Let the router give this adapter its address") };
    private readonly OreButton _adapterTestButton = new() { Text = T("Test Connection"), AutoSize = true };
    private readonly OreButton _adapterAssignButton = new() { Text = T("Choose for Instance…"), AutoSize = true };
    private readonly ContextMenuStrip _adapterMenu = new();
    private readonly ContextMenuStrip _adapterAssignMenu = new();
    private readonly ToolStripMenuItem _menuAdapterIp = new(T("Change IP Settings…"));
    private readonly ToolStripMenuItem _menuAdapterDhcp = new(T("Use DHCP"));
    private readonly ToolStripMenuItem _menuAdapterTest = new(T("Test Connection"));
    private readonly ToolStripMenuItem _menuAdapterAssign = new(T("Choose for Instance"));
    private readonly ToolStripMenuItem _menuAdapterCopy = new(T("Copy Details"));
    private readonly System.Windows.Forms.Timer _adapterTimer = new() { Interval = 2000 };
    private readonly Dictionary<string, (long Received, long Sent, long At)> _adapterBytes = [];
    private readonly Dictionary<string, (double Down, double Up)> _adapterRates = [];
    private IReadOnlyList<NetworkAdapter> _adapters = [];
    private NetworkAdapter? _primaryAdapter;
    private bool _readingAdapters, _showingAdapters;
    private OreFrame _adapterFrame = null!;

    private OreSection BuildAdaptersGroup()
    {
        var all = Grid(1);
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddSeveralAdapters(all);
        var grid = _adapterInfo; // what is only there while the switch is on
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.Controls.Add(grid);
        var note = PlainLabel(T("The network adapters of this PC. Select one to see and change its settings, or right-click it."));
        note.ForeColor = Ore.Muted;
        grid.Controls.Add(note);
        foreach (var title in new[] { T("Adapter"), T("Status"), T("IP address"), T("Assignment"), T("Subnet mask"), T("Gateway"), T("DNS servers") }) _adapterList.Columns.Add(title, 100);
        _adapterList.AccessibleName = T("Network Adapters");
        _adapterFrame = new OreFrame(_adapterList) { Height = 90 };
        grid.Controls.Add(_adapterFrame);
        grid.Controls.Add(_adapterFacts);
        grid.Controls.Add(Row(_adapterIpButton, _adapterDhcpButton, _adapterTestButton, _adapterAssignButton));
        var adapters = new OreButton { Text = T("Network Adapters"), AutoSize = true, Shield = true, AccessibleDescription = T("Opens the network connections of Windows") };
        var firewall = new OreButton { Text = T("Windows Firewall"), AutoSize = true, Shield = true, AccessibleDescription = T("Opens Windows Defender Firewall, where the inbound rules are") };
        var native = Row(NameLabel(T("Native OS Management:")), adapters, firewall);
        native.Margin = new Padding(0, 8, 0, 0);
        grid.Controls.Add(native);

        _adapterIpButton.Click += async (_, _) => await ChangeIpAsync(SelectedAdapter);
        _adapterDhcpButton.Click += async (_, _) => await UseDhcpAsync(SelectedAdapter);
        _adapterTestButton.Click += (_, _) => TestAdapter(SelectedAdapter);
        _adapterAssignButton.Click += (_, _) =>
        {
            FillAssignMenu(_adapterAssignMenu.Items);
            _adapterAssignMenu.Show(_adapterAssignButton, new Point(0, _adapterAssignButton.Height));
        };
        adapters.Click += (_, _) => OpenInWindows("ncpa.cpl", asAdministrator: true);
        firewall.Click += (_, _) => OpenInWindows("wf.msc", asAdministrator: true);
        BuildAdapterMenu();

        _adapterList.SelectedIndexChanged += (_, _) => { if (!_showingAdapters) ShowAdapterFacts(); };
        _adapterList.DoubleClick += async (_, _) => await ChangeIpAsync(SelectedAdapter);
        _adapterList.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || _adapterList.HitTest(e.Location).Item is not { } hit) return;
            hit.Selected = true;
            ShowAdapterMenu(e.Location);
        };
        _adapterList.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Apps && !(e.KeyCode == Keys.F10 && e.Shift) || _adapterList.SelectedItems.Count == 0) return;
            e.Handled = e.SuppressKeyPress = true;
            ShowAdapterMenu(_adapterList.SelectedItems[0].Bounds.Location + new Size(20, 10));
        };

        _adapterTimer.Tick += async (_, _) =>
        {
            if (Visible && WindowState != FormWindowState.Minimized && (_tabs.SelectedTab == _networkTab || _tabs.SelectedTab == _serverTab)) await ReadAdaptersAsync();
        };
        _adapterTimer.Start();
        WatchAdapters();
        Shown += async (_, _) => await TimeStartupAsync("reading the network adapters", ReadAdaptersAsync); // the Server page shows the address
        _tabs.SelectedIndexChanged += async (_, _) => { if (_tabs.SelectedTab == _networkTab) await ReadAdaptersAsync(); };
        Disposed += (_, _) =>
        {
            _adapterTimer.Dispose();
            _adapterMenu.Dispose();
            _adapterAssignMenu.Dispose();
        };
        return _adaptersSection = Foldable("network-adapters", Group(T("Advanced Network Settings (Experimental)"), all), OreIcons.ThisPc, openAtFirst: true);
    }

    private void BuildAdapterMenu()
    {
        var adapters = new ToolStripMenuItem(T("Network Adapters"));
        var firewall = new ToolStripMenuItem(T("Windows Firewall"));
        _adapterMenu.Items.AddRange([_menuAdapterIp, _menuAdapterDhcp, _menuAdapterTest, _menuAdapterAssign, _menuAdapterCopy, new ToolStripSeparator(), adapters, firewall]);
        _menuAdapterIp.Click += async (_, _) => await ChangeIpAsync(SelectedAdapter);
        _menuAdapterDhcp.Click += async (_, _) => await UseDhcpAsync(SelectedAdapter);
        _menuAdapterTest.Click += (_, _) => TestAdapter(SelectedAdapter);
        _menuAdapterCopy.Click += (_, _) => CopyAdapter();
        adapters.Click += (_, _) => OpenInWindows("ncpa.cpl", asAdministrator: true);
        firewall.Click += (_, _) => OpenInWindows("wf.msc", asAdministrator: true);
    }

    private void ShowAdapterMenu(Point at)
    {
        if (SelectedAdapter is not { } adapter) return;
        _menuAdapterDhcp.Enabled = CanUseDhcp(adapter);
        FillAssignMenu(_menuAdapterAssign.DropDownItems);
        _menuAdapterAssign.Enabled = AllInstances.Count > 0;
        _adapterMenu.Show(_adapterList, at);
    }

    /// <summary>The instances, with a tick at those this adapter is for.</summary>
    private void FillAssignMenu(ToolStripItemCollection items)
    {
        items.Clear();
        if (SelectedAdapter is not { } adapter) return;
        foreach (var instance in AllInstances)
        {
            var item = new ToolStripMenuItem(instance.Name.Replace("&", "&&")) { Checked = For(RunOf(instance), () => AdapterHere) == adapter.Id };
            item.Click += async (_, _) => await ForAsync(RunOf(instance), () => ChooseAdapterAsync(adapter));
            items.Add(item);
        }
        items.Add(new ToolStripSeparator());
        foreach (var instance in AllInstances)
        {
            var item = new ToolStripMenuItem(T($"{instance.Name.Replace("&", "&&")}: default interface, through every adapter")) { Checked = For(RunOf(instance), () => AdapterHere) == null };
            item.Click += async (_, _) => await ForAsync(RunOf(instance), () => ChooseAdapterAsync(null));
            items.Add(item);
        }
    }

    // ───────────────────────────── Reading ─────────────────────────────

    private NetworkAdapter? SelectedAdapter =>
        _adapterList.SelectedItems.Count == 0 ? null : _adapters.FirstOrDefault(a => a.Id == (string)_adapterList.SelectedItems[0].Tag!);

    private async Task ReadAdaptersAsync()
    {
        if (_readingAdapters) return;
        _readingAdapters = true;
        try
        {
            var (adapters, primary) = await Task.Run(ReadAdaptersWithPrimary);
            if (_exiting || IsDisposed) return;
            var now = Stopwatch.GetTimestamp();
            foreach (var adapter in adapters)
            {
                if (_adapterBytes.TryGetValue(adapter.Id, out var before))
                {
                    var seconds = Stopwatch.GetElapsedTime(before.At, now).TotalSeconds;
                    if (seconds < 0.5) continue; // too short to tell
                    if (seconds > 10) _adapterRates.Remove(adapter.Id); // the page wasn't shown for a while
                    else _adapterRates[adapter.Id] = (Math.Max(0, adapter.Received - before.Received) * 8 / seconds, Math.Max(0, adapter.Sent - before.Sent) * 8 / seconds);
                }
                _adapterBytes[adapter.Id] = (adapter.Received, adapter.Sent, now);
            }
            static string Addresses(IEnumerable<NetworkAdapter> of, NetworkAdapter? first) => string.Join("|", of.Select(a => $"{a.Id} {a.Name} {a.Up} {a.Ip} {a.Gateway}")) + first?.Id;
            var moved = Addresses(_adapters, _primaryAdapter) != Addresses(adapters, primary);
            (_adapters, _primaryAdapter) = (adapters, primary);
            For(null, ShowAdapters);
            if (moved)
            {
                RefreshInstances(); // the router section has the addresses
                _networkChangeTimer.Start();
            }
        }
        finally { _readingAdapters = false; }
    }

    private static (IReadOnlyList<NetworkAdapter> Adapters, NetworkAdapter? Primary) ReadAdaptersWithPrimary()
    {
        var read = NetworkAdapters.Read();
        return (read, NetworkAdapters.Primary(read, NetworkInfo.GetLocalIPv4()?.ToString()));
    }

    private static string AssignmentOf(NetworkAdapter adapter) => adapter.Configured.Dhcp ? "DHCP" : T("Static");
    private static string MaskOf(NetworkAdapter adapter) => adapter.Addresses.FirstOrDefault(a => a.Ip == adapter.Ip) is { } used ? $"{used.Mask} (/{IpSettings.PrefixLength(used.Mask)})" : "—";
    private static string DnsOf(NetworkAdapter adapter) => adapter.Dns.Count == 0 ? "—" : string.Join(", ", adapter.Dns);
    private static string StatusOf(NetworkAdapter adapter) => adapter.Up ? T("Connected") : T("Not connected");
    private string RateOf(NetworkAdapter adapter) =>
        !adapter.Up ? "—" : _adapterRates.TryGetValue(adapter.Id, out var rate) ? $"↓ {NetworkAdapters.Rate(rate.Down)}   ↑ {NetworkAdapters.Rate(rate.Up)}" : "…";

    private void ShowAdapters()
    {
        _showingAdapters = true;
        try { FillAdapterList(); }
        finally { _showingAdapters = false; }
        ShowAdapterFacts();
        For(null, ShowAddresses);
        foreach (var run in _runs.Values.Where(r => r.Net?.Section != null)) For(run, ShowAdapterHere);
    }

    /// <summary>Fills the list again only if something in it changed, so it doesn't flicker.</summary>
    private void FillAdapterList()
    {
        var rows = _adapters.Select(a => (a.Id, a.Up, Cells: new[] { a.Name, StatusOf(a), a.Ip ?? "—", AssignmentOf(a), a.Addresses.FirstOrDefault(i => i.Ip == a.Ip)?.Mask ?? "—", a.Gateway ?? "—", DnsOf(a) })).ToList();
        static string Line(string id, IEnumerable<string> cells) => id + "\t" + string.Join("\t", cells);
        var shown = _adapterList.Items.Cast<ListViewItem>().Select(i => Line((string)i.Tag!, i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text)));
        if (shown.SequenceEqual(rows.Select(r => Line(r.Id, r.Cells)))) return;

        var selected = _adapterList.SelectedItems.Count > 0 ? (string)_adapterList.SelectedItems[0].Tag! : _primaryAdapter?.Id;
        _adapterList.BeginUpdate();
        _adapterList.Items.Clear();
        foreach (var (id, up, cells) in rows)
        {
            var item = new ListViewItem(cells) { Tag = id, UseItemStyleForSubItems = false };
            foreach (ListViewItem.ListViewSubItem cell in item.SubItems) cell.ForeColor = up ? Ore.Text : Ore.Faint;
            if (up) item.SubItems[1].ForeColor = Ore.Green;
            _adapterList.Items.Add(item);
            item.Selected = id == selected;
        }
        _adapterList.EndUpdate();
        _adapterList.FitColumns();
        var wide = _adapterList.Columns.Cast<ColumnHeader>().Sum(c => c.Width) > _adapterList.Width;
        _adapterFrame.Height = LogicalToDeviceUnits(26 * Math.Clamp(rows.Count, 1, 10) + 34) + (wide ? SystemInformation.HorizontalScrollBarHeight : 0);
    }

    /// <summary>What the list has no room for, about the selected adapter.</summary>
    private void ShowAdapterFacts()
    {
        var adapter = SelectedAdapter;
        _adapterIpButton.Enabled = _adapterTestButton.Enabled = adapter != null;
        _adapterAssignButton.Enabled = adapter != null && AllInstances.Count > 0;
        _adapterDhcpButton.Enabled = adapter != null && CanUseDhcp(adapter);
        _adapterFacts.Visible = adapter != null;
        if (adapter == null) return;
        var instances = AllInstances.Where(i => For(RunOf(i), () => AdapterHere) == adapter.Id).Select(i => i.Name).ToList();
        List<(string, string, Color)> facts =
        [
            (T("Device"), adapter.Description, MetricsPanel.ServerColour), (T("Throughput"), RateOf(adapter), MetricsPanel.CpuColour),
            (T("Link speed"), adapter.Speed > 0 ? NetworkAdapters.Rate(adapter.Speed) : "—", MetricsPanel.CpuColour),
            (T("Hardware address"), adapter.Mac.Length > 0 ? adapter.Mac : "—", MetricsPanel.ServerColour),
            (T("Default for the internet"), adapter.Id == _primaryAdapter?.Id ? T("Yes") : T("No"), MetricsPanel.PlayersColour),
        ];
        if (SeveralAdapters) facts.Add((T("Chosen for"), instances.Count > 0 ? string.Join(", ", instances) : "—", MetricsPanel.MemoryColour));
        _adapterFacts.Set(facts);
    }

    private void CopyAdapter()
    {
        if (SelectedAdapter is not { } adapter) return;
        var lines = new[]
        {
            (T("Adapter"), adapter.Name), (T("Device"), adapter.Description), (T("Status"), StatusOf(adapter)), (T("IP address"), adapter.Ip ?? "—"), (T("Assignment"), AssignmentOf(adapter)),
            (T("Subnet mask"), MaskOf(adapter)), (T("Gateway"), adapter.Gateway ?? "—"), (T("DNS servers"), DnsOf(adapter)), (T("Hardware address"), adapter.Mac),
        };
        try { Clipboard.SetText(string.Join(Environment.NewLine, lines.Select(l => $"{l.Item1}: {l.Item2}"))); }
        catch (System.Runtime.InteropServices.ExternalException) { } // another program is using the clipboard
    }

    // ───────────────────────────── The interface of an instance ─────────────────────────────

    /// <summary>The adapter of the instance at hand: the chosen one, or the one Windows uses. Null if the chosen one is gone.</summary>
    private NetworkAdapter? AdapterOf() => NetworkAdapters.For(AdapterHere, _adapters, _primaryAdapter);

    private void AddAdapterRows(Action<string, Control> addRow, Action<Control> addBelow, InstanceRun run)
    {
        var net = Net;
        addRow(T("Network interface:"), Row(net.AdapterBox, net.AdapterHint));
        addBelow(net.PathNotice);
        addBelow(net.AdapterFacts);
        addBelow(Row(net.AdapterIpButton, net.AdapterTestButton));
        net.AdapterBox.SelectedIndexChanged += async (_, _) =>
        {
            if (_showingAdapters || net.AdapterBox.SelectedIndex is var i && (i < 0 || i >= net.AdapterIds.Count)) return;
            var id = net.AdapterIds[net.AdapterBox.SelectedIndex];
            if (id.Length == 0) await ForAsync(run, () => ChooseAdapterAsync(null));
            else if (_adapters.FirstOrDefault(a => a.Id == id) is { } chosen) await ForAsync(run, () => ChooseAdapterAsync(chosen));
        };
        net.AdapterIpButton.Click += async (_, _) => await ChangeIpAsync(For(run, AdapterOf));
        net.AdapterTestButton.Click += (_, _) => TestAdapter(For(run, AdapterOf));
    }

    /// <param name="adapter">Null for every adapter.</param>
    private async Task ChooseAdapterAsync(NetworkAdapter? adapter)
    {
        if (!UseAdapter(adapter)) return;
        For(null, () => { ShowAdapterFacts(); ShowAddresses(); });
        RefreshInternet();
        if (ServerExePath is not { } program || !File.Exists(program)) return;
        if (UsesFirewall) await UpdateFirewallAsync();
        ShowAdapterHere();
        if (_settings.AutoUpdatePublicIp && HasInternetHere) await KeepPublicIpAsync();
        await WarnAboutSeparateInternetAsync();
    }

    /// <summary>Notes the choice for the instance at hand; the firewall rules come after it. False if it is the one it has.</summary>
    private bool UseAdapter(NetworkAdapter? adapter)
    {
        if (_settings.NetworkAdapter == adapter?.Id) return false;
        (_settings.NetworkAdapter, _settings.NetworkAdapterName, _settings.NetworkAdapterIp) = (adapter?.Id, adapter?.Name, adapter?.Ip);
        Here.AdapterLost = false;
        SaveSettings();
        LogNetwork(adapter == null ? $"\"{HereName}\" has no network interface of its own any more: players can join through every adapter."
            : $"The network interface chosen for \"{HereName}\" is {adapter.Name}: the server only starts while it is connected, and the firewall lets players in through it only.");
        if (Elsewhere == false) _aboutPublicIp = null;
        ShowAdapterHere();
        return true;
    }

    private string DefaultInterface => _primaryAdapter is { Name: var primary } ? T($"Default interface ({primary})") : T("Default interface");

    /// <summary>What a new instance can use. An adapter without a connection can be chosen too: the server then starts once it has one.</summary>
    private List<InterfaceChoice> InterfaceChoices() => !SeveralAdapters ? [] : // then the window doesn't ask
    [
        new(null, DefaultInterface, T("Players can join through every adapter"), Ore.Muted),
        .. _adapters.Select(a => NetworkAdapters.ProblemOf(a.Id, _adapters) != AdapterProblem.None ? new InterfaceChoice(a, a.Name, T("No connection: the server can't be started"), Ore.Red)
            : !UsesFirewall ? new(a, $"{a.Name} ({a.Ip})", T("Not limited to it: BDS Manager doesn't use the Windows Firewall"), Ore.Orange)
            : new(a, $"{a.Name} ({a.Ip})", T("Players can only join through this adapter"), Ore.Green)),
    ];

    private void ShowAdapterHere()
    {
        var (net, adapter) = (Net, AdapterOf());
        net.AdapterBox.Visible = SeveralAdapters;
        List<string> ids = ["", .. _adapters.Select(a => a.Id)];
        List<string> names = [DefaultInterface, .. _adapters.Select(a => a.Name)];
        if (adapter == null && AdapterHere is { } gone)
        {
            ids.Add(gone);
            names.Add(T($"{_settings.NetworkAdapterName} (not found)"));
        }
        if (!net.AdapterBox.DroppedDown)
        {
            var showing = _showingAdapters;
            _showingAdapters = true;
            try
            {
                if (!net.AdapterBox.Items.Cast<string>().SequenceEqual(names))
                {
                    net.AdapterBox.Items.Clear();
                    net.AdapterBox.Items.AddRange([.. names]);
                }
                net.AdapterIds = ids;
                var chosen = ids.IndexOf(AdapterHere ?? "");
                if (net.AdapterBox.SelectedIndex != chosen) net.AdapterBox.SelectedIndex = chosen;
            }
            finally { _showingAdapters = showing; }
        }
        // Without a choice it only says which one it is: what is shown and changed below belongs to that adapter.
        (net.AdapterHint.Text, net.AdapterHint.ForeColor) = SeveralAdapters ? AdapterUseShown() : (DefaultInterface, Ore.Text);
        ShowSectionSummary();
        ShowInternetPath();
        net.AdapterIpButton.Enabled = net.AdapterTestButton.Enabled = adapter != null;
        var colour = Here.Instance is { } instance ? InstanceColours.Of(instance) : MetricsPanel.ServerColour;
        net.AdapterFacts.Set([
            (T("Private IP address"), adapter?.Ip ?? "—", colour), (T("Subnet mask"), adapter == null ? "—" : MaskOf(adapter), colour), (T("Gateway"), adapter?.Gateway ?? "—", colour),
            (T("DNS servers"), adapter == null ? "—" : DnsOf(adapter), colour), (T("Assignment"), adapter == null ? "—" : $"{AssignmentOf(adapter)}  ·  {StatusOf(adapter)}", colour),
            (T("Throughput"), adapter == null ? "—" : RateOf(adapter), colour),
        ]);
    }

    // ───────────────────────────── Changing and testing ─────────────────────────────

    private static bool CanUseDhcp(NetworkAdapter adapter) => !adapter.Configured.Dhcp || adapter.Configured.Dns.Count > 0;

    /// <summary>Puts a strip on top of the window that names the instances which chose the adapter.</summary>
    private T AboutAdapter<T>(T window, NetworkAdapter adapter) where T : Form => TitleStrip.OnTopOf(window, OreIcons.ThisPc,
        about: [.. AllInstances.Where(i => For(RunOf(i), () => AdapterHere) == adapter.Id).Select(i => (i.Name, InstanceColours.Of(i)))]);

    private async Task ChangeIpAsync(NetworkAdapter? adapter)
    {
        if (adapter == null) return;
        using var dialog = AboutAdapter(new IpSettingsDialog(adapter, _adapters, startStatic: true, _runs.Values.Any(r => r.Server.IsRunning), _appIcon), adapter);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Settings is { } settings) await SetIpAsync(adapter, settings);
    }

    private async Task UseDhcpAsync(NetworkAdapter? adapter)
    {
        if (adapter == null || !CanUseDhcp(adapter)) return;
        var text = T($"Let the router give \"{adapter.Name}\" its address and DNS servers?\n\nIt can get another address than {adapter.Ip ?? "—"}. The port forwarding rules in your router then need the new one, and players may be disconnected for a moment.\n\nWindows asks for an administrator. BDS Manager then tests the connection, and puts the earlier settings back if it doesn't work.");
        if (Ask(text) == DialogResult.Yes) await SetIpAsync(adapter, new IpSettings(true, [], null, []));
    }

    private async Task SetIpAsync(NetworkAdapter adapter, IpSettings settings)
    {
        string? outcome;
        using (var window = AboutAdapter(new ConnectionWindow(adapter, settings, _appIcon), adapter))
        {
            window.ShowDialog(this);
            outcome = window.Outcome;
        }
        if (outcome != null) Log($"Network: the IP settings of {adapter.Name} ({(settings.Dhcp ? "DHCP" : settings.Addresses[0].Ip)}) {outcome}.");
        await ReadAdaptersAsync();
        foreach (var run in _runs.Values.Where(r => r.Net?.Section != null).ToList()) For(run, () => RefreshInternet()); // the router steps have this PC's address
    }

    private void TestAdapter(NetworkAdapter? adapter)
    {
        if (adapter == null) return;
        using var window = AboutAdapter(new ConnectionWindow(adapter, null, _appIcon), adapter);
        window.ShowDialog(this);
    }
}
