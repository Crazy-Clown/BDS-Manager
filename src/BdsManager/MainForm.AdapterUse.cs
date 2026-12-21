using System.Net;
using System.Net.NetworkInformation;

namespace BdsManager;

// What the network interface chosen for an instance does. The Bedrock server has no setting for an adapter: it listens on all
// of them. So the rules in the Windows Firewall let players in through the chosen one only, the server doesn't start without
// it, and the addresses for the router are those of that adapter. An instance without a choice ("Default interface") can be reached
// through every adapter, as before.
//
// Answers of the server leave through the adapter Windows picks. With two connections to the internet that can be the other one.
public sealed partial class MainForm
{
    /// <summary>How long a start nobody is waiting for gives the adapter: after Windows has started, the network takes a while.</summary>
    private static readonly TimeSpan AdapterPatience = TimeSpan.FromSeconds(60);

    private readonly System.Windows.Forms.Timer _networkChangeTimer = new() { Interval = 4000 }; // several changes come at once
    private bool _watchingAdapters;
    private readonly Dictionary<string, string> _adapterStates = []; // as last logged

    /// <summary>For the log: what happened to the network of the instance at hand. "Network" finds all of it with the search on the Logs page.</summary>
    private void LogNetwork(string message) => Log(Here.Instance == null ? $"Network: {message}" : $"Network [{HereName}]: {message}");

    /// <summary>Logs each adapter that was connected, disconnected or got another address since the last time.</summary>
    private void LogAdapterChanges()
    {
        var first = _adapterStates.Count == 0;
        var now = _adapters.ToDictionary(a => a.Id, a => (a.Name, State: !a.Up ? "not connected" : $"connected, address {a.Ip ?? "none"}"));
        foreach (var (id, (name, state)) in now)
        {
            if (_adapterStates.TryGetValue(id, out var before) && before == state) continue;
            _adapterStates[id] = state;
            if (!first) Log($"Network: adapter {name}: {state}{(before == null ? "" : $" (before: {before})")}.");
        }
        foreach (var id in _adapterStates.Keys.Where(k => !now.ContainsKey(k)).ToList())
        {
            _adapterStates.Remove(id);
            Log("Network: an adapter was removed from this PC.");
        }
    }

    /// <summary>The name of the adapter chosen for the instance at hand, as the firewall rules need it; null if none is.</summary>
    private string? ChosenAdapterName => AdapterHere is not { } id ? null : _adapters.FirstOrDefault(a => a.Id == id)?.Name ?? _settings.NetworkAdapterName;

    /// <summary>The address to forward ports to for the instance at hand.</summary>
    private string? LocalIpHere => AdapterHere == null ? NetworkInfo.GetLocalIPv4()?.ToString() : AdapterOf()?.Ip;

    private FirewallEntry FirewallEntryHere(string program, int tcp, UdpPortRange? udp) => new(HereName, program, tcp, udp, ChosenAdapterName);

    /// <summary>What was chosen, and whether it is put into effect, next to the selector.</summary>
    private (string Text, Color Colour) AdapterUseShown()
    {
        if (AdapterHere is not { } id) return (T("Players can join through every adapter"), Ore.Muted);
        if (_adapters.Count > 0 && NetworkAdapters.ProblemOf(id, _adapters) != AdapterProblem.None) return (T("No connection: the server can't be started"), Ore.Red);
        if (!UsesFirewall) return (T("Not limited to it: BDS Manager doesn't use the Windows Firewall"), Ore.Orange);
        return _settings.Firewall is { } set && set.Adapter == id ? (T("Players can only join through this adapter"), Ore.Green)
            : (T("Not limited to it yet: click Update Firewall Rules"), Ore.Orange);
    }

    // ───────────────────────────── Before a start ─────────────────────────────

    /// <summary>
    /// False if the adapter chosen for the instance has no connection: the server must not start, or it could be reached on
    /// another network. A start the user didn't ask for waits a while for it.
    /// </summary>
    private async Task<bool> AdapterReadyForStartAsync(bool interactive)
    {
        if (AdapterHere == null) return true;
        var until = DateTime.Now + (interactive ? TimeSpan.Zero : AdapterPatience);
        var waiting = false;
        while (true)
        {
            await ReadAdaptersNowAsync();
            if (_exiting) return false;
            if (AdapterHere is not { } id || NetworkAdapters.ProblemOf(id, _adapters) == AdapterProblem.None) return true;
            if (DateTime.Now >= until) return false;
            if (!waiting) LogNetwork($"Waiting up to {AdapterPatience.TotalSeconds:N0} seconds for the connection of {ChosenAdapterName}, the network interface of \"{HereName}\"…");
            waiting = true;
            await Task.Delay(3000);
        }
    }

    /// <summary>For the short run in the background that creates files: it asks nothing, but doesn't put the server on the wrong network either.</summary>
    private async Task<bool> NetworkReadyForFirstRunAsync(string program)
    {
        if (AdapterHere == null) return true;
        if (!await AdapterReadyForStartAsync(interactive: true)) return false;
        return !await UsesFirewallAsync() || (await CheckFirewallAsync(program)).Check?.State != FirewallState.WrongAdapter;
    }

    /// <summary>Reads the adapters, also if they are being read already: a start needs to know how it is now.</summary>
    private async Task ReadAdaptersNowAsync()
    {
        var (adapters, primary) = await Task.Run(ReadAdaptersWithPrimary);
        (_adapters, _primaryAdapter) = (adapters, primary);
    }

    /// <summary>Says why the server wasn't started, and goes to the network settings of the instance.</summary>
    private void RefuseStartWithoutAdapter(bool interactive)
    {
        if (Here.Instance is not { } instance || AdapterHere is not { } id) return;
        var (name, adapter) = (HereName, ChosenAdapterName ?? "—");
        var problem = NetworkAdapters.ProblemOf(id, _adapters);
        LogNetwork($"The server was not started: {adapter}, the network interface of \"{name}\", {(problem == AdapterProblem.Missing ? "isn't in this PC" : problem == AdapterProblem.NoAddress ? "has no IP address" : "has no connection")}.");
        _discordBackSoon = false;
        if (!interactive) Notify(10000, T("The server was not started"), T($"The connection of its network interface {adapter} is lost."), ToolTipIcon.Error);
        ShowMainWindow();
        var go = new TaskDialogButton(T("Go to Network Settings"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Network"),
            Heading = T($"The network connection of \"{name}\" is lost"),
            Text = (problem switch
                   {
                       AdapterProblem.Missing => T($"Its network interface, {adapter}, isn't in this PC any more."),
                       AdapterProblem.NoAddress => T($"Its network interface, {adapter}, is connected but has no IP address."),
                       _ => T($"Its network interface, {adapter}, is not connected."),
                   }) + "\n\n" + T("The server was not started, so that it can't be reached on the wrong network.") + "\n\n" +
                   (problem switch
                   {
                       AdapterProblem.Missing => T("Put the adapter back, or choose another network interface for this instance. Then start the server again."),
                       AdapterProblem.NoAddress => T("Check the router or the IP settings of the adapter, or choose another network interface for this instance. Then start the server again."),
                       _ => T("Check the cable or the Wi-Fi connection and that the adapter is turned on in Windows, or choose another network interface for this instance. Then start the server again."),
                   }),
            Icon = TaskDialogIcon.Error,
            Buttons = { go, TaskDialogButton.Cancel },
            DefaultButton = go,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page) == go) ShowNetworkOf(instance);
    }

    // ───────────────────────────── While it runs ─────────────────────────────

    private void WatchAdapters()
    {
        NetworkAddressChangedEventHandler changed = (_, _) => RunOnUi(() =>
        {
            _networkChangeTimer.Stop();
            _networkChangeTimer.Start();
        });
        NetworkChange.NetworkAddressChanged += changed;
        _networkChangeTimer.Tick += async (_, _) =>
        {
            _networkChangeTimer.Stop();
            await CheckChosenAdaptersAsync();
        };
        Shown += async (_, _) => await TimeStartupAsync("checking the chosen adapters", CheckChosenAdaptersAsync); // an address may have changed while BDS Manager was closed
        Disposed += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged -= changed;
            _networkChangeTimer.Dispose();
        };
    }

    /// <summary>Tells the user if a running server lost its connection, or if an instance got another address: the router needs the new one.</summary>
    private async Task CheckChosenAdaptersAsync()
    {
        if (_watchingAdapters || _exiting || IsDisposed) return;
        _watchingAdapters = true;
        try
        {
            await ReadAdaptersNowAsync();
            if (_exiting || IsDisposed) return;
            LogAdapterChanges();
            foreach (var instance in AllInstances.ToList()) For(RunOf(instance), CheckChosenAdapter);
            For(null, ShowAdapters);
            RefreshInternet();
        }
        finally { _watchingAdapters = false; }
        await CheckInternetPathsAsync();
    }

    private void CheckChosenAdapter()
    {
        if (AdapterHere is not { } id)
        {
            Here.AdapterLost = false;
            return;
        }
        var (name, lost) = (ChosenAdapterName, NetworkAdapters.ProblemOf(id, _adapters) != AdapterProblem.None);
        if (lost)
        {
            if (Here.AdapterLost) return;
            Here.AdapterLost = true;
            if (!_server.IsRunning)
            {
                LogNetwork($"The connection of its network interface {name} is lost. The server isn't running, and can't be started until it is back.");
                return;
            }
            LogNetwork($"The connection of {name}, the network interface of \"{HereName}\", is lost. The server keeps running, but players can't reach it.");
            Notify(10000, T("The network connection is lost"), T($"Players can't reach the server: its network interface {name} has no connection."), ToolTipIcon.Warning);
            return;
        }
        if (Here.AdapterLost) LogNetwork($"The connection of {name}, the network interface of \"{HereName}\", is back.");
        Here.AdapterLost = false;
        if (AdapterOf()?.Ip is not { } ip || ip == _settings.NetworkAdapterIp) return;
        var before = _settings.NetworkAdapterIp;
        _settings.NetworkAdapterIp = ip;
        SaveSettings();
        if (before == null) return;
        LogNetwork($"{name}, the network interface of \"{HereName}\", has the address {ip} now instead of {before}. The firewall rules follow it by themselves; port forwarding in the router has to go to {ip}.");
        Notify(10000, T("The private IP address has changed"), T($"It is {ip} now instead of {before}. Change the port forwarding in your router, or players from the internet can't join."), ToolTipIcon.Warning);
    }

    // ───────────────────────────── The public address ─────────────────────────────

    /// <summary>
    /// Whose public address the instance at hand has: "" for the connection Windows uses, otherwise the adapter chosen for it.
    /// </summary>
    private (bool Ipv6, string Adapter) PublicIpKey =>
        (_settings.PublicIpV6, AdapterHere is { } id && id != _primaryAdapter?.Id && _adapters.Count > 0 ? id : "");

    /// <summary>False for an adapter that has no way to the internet, such as one for a local network only.</summary>
    private bool HasInternetHere => PublicIpKey.Adapter.Length == 0 || AdapterOf() is { Up: true, Gateway: not null };

    private async Task<IPAddress> AskPublicIpAsync(bool ipv6, string adapter)
    {
        if (adapter.Length == 0) return await NetworkInfo.GetPublicIpAsync(Http, ipv6);
        var chosen = _adapters.FirstOrDefault(a => a.Id == adapter);
        var from = ipv6 ? NetworkAdapters.PublicIpv6Of(adapter) : chosen is { Up: true, Gateway: not null, Ip: { } ip } ? IPAddress.Parse(ip) : null;
        if (from == null) throw new InvalidOperationException(T($"The network interface {chosen?.Name ?? "—"} has no connection to the internet, so it has no public IP address."));
        return await NetworkInfo.GetPublicIpThroughAsync(from);
    }

    /// <summary>The public address of the instance at hand: as last looked up; until then, the one in server.properties. Null if neither is known.</summary>
    private string? PublicIpHere() =>
        !HasInternetHere ? null :
        _publicIps.TryGetValue(PublicIpKey, out var known) ? known.Ip.ToString() : UdpPortsSetting.PublicIp(KnownProperties()) is { Length: > 0 } set ? set : null;
}
