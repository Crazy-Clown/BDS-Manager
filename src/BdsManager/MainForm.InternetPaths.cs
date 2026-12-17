namespace BdsManager;

// Whether the network interface chosen for an instance has another connection to the internet than the one Windows uses. Windows
// can then send the answers of the server out through the wrong one, and players from the internet can't join. Most PCs have one
// router for all adapters, so this is found out instead of asked, and only said if it matters. It never keeps a server from starting.
public sealed partial class MainForm
{
    /// <summary>By the two adapters and their addresses (see <see cref="PathKey"/>). What couldn't be found out isn't in it.</summary>
    private readonly Dictionary<string, InternetPath> _internetPaths = [];

    private static string PathKey(NetworkAdapter chosen, NetworkAdapter primary) => $"{chosen.Id} {chosen.Ip} {chosen.Gateway}|{primary.Id} {primary.Ip} {primary.Gateway}";

    /// <summary>The adapter of the instance at hand and the one Windows uses, if they are different ones that both have a router.</summary>
    private (NetworkAdapter Chosen, NetworkAdapter Primary)? PathsHere =>
        AdapterHere != null && AdapterOf() is { Up: true, Gateway: not null, Ip: not null } chosen && _primaryAdapter is { Up: true, Gateway: not null, Ip: not null } primary && chosen.Id != primary.Id
            ? (chosen, primary) : null;

    private bool SeparateInternetHere => PathsHere is { } paths && _internetPaths.GetValueOrDefault(PathKey(paths.Chosen, paths.Primary)) == InternetPath.Separate;

    /// <summary>Compares the routers of the chosen adapters with the one Windows uses; if they differ, the public addresses too. Can take some seconds.</summary>
    private async Task CheckInternetPathsAsync()
    {
        foreach (var (chosen, primary) in AllInstances.Select(i => For(RunOf(i), () => PathsHere)).OfType<(NetworkAdapter, NetworkAdapter)>().DistinctBy(p => PathKey(p.Item1, p.Item2)).ToList())
        {
            var (router, primaryRouter) = await Task.Run(() => (NetworkAdapters.AskForDevice(chosen.Gateway!, chosen.Ip!), NetworkAdapters.AskForDevice(primary.Gateway!, primary.Ip!)));
            var path = NetworkAdapters.ComparePaths(router, primaryRouter, null, null);
            if (path == InternetPath.Unknown)
            {
                try
                {
                    path = NetworkAdapters.ComparePaths(router, primaryRouter, (await LookUpPublicIpAsync((false, chosen.Id), TimeSpan.FromMinutes(10))).ToString(),
                        (await LookUpPublicIpAsync((false, ""), TimeSpan.FromMinutes(10))).ToString());
                }
                catch (InvalidOperationException) { } // no internet at the moment: looked at again when the network changes
            }
            if (_exiting || IsDisposed) return;
            var key = PathKey(chosen, primary);
            if (path == InternetPath.Unknown || _internetPaths.TryGetValue(key, out var before) && before == path) continue;
            _internetPaths[key] = path;
            Log(path == InternetPath.Same ? $"Network: {chosen.Name} and {primary.Name} use the same internet connection."
                : $"Network: {chosen.Name} and {primary.Name} seem to have separate internet connections. Players from the internet may not be able to join servers that use {chosen.Name}.");
        }
        foreach (var run in _runs.Values.Where(r => r.Net?.Section != null)) For(run, ShowInternetPath);
    }

    private void ShowInternetPath()
    {
        var notice = Net.PathNotice;
        if (SeparateInternetHere) notice.Set(SeparateInternetTitle, SeparateInternetText);
        notice.Visible = SeparateInternetHere;
    }

    private string SeparateInternetTitle => ChosenAdapterName is not { } adapter ? "" : T($"{adapter} may have its own internet connection");

    private string SeparateInternetText => _primaryAdapter is not { Name: var adapter } ? "" :
        T($"Players on your local network can join. Players from the internet may not be able to, because Windows can send the replies of the server out through the other connection, {adapter}. The default interface doesn't have this problem.");

    /// <summary>After an adapter was chosen for the instance at hand.</summary>
    private async Task WarnAboutSeparateInternetAsync()
    {
        await CheckInternetPathsAsync();
        if (!_exiting && SeparateInternetHere) Prompt.Message(this, SeparateInternetTitle + "\n\n" + SeparateInternetText, TaskDialogIcon.Warning);
    }
}
