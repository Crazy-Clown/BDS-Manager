namespace BdsManager;

/// <summary>
/// Lets the players list of the Permissions page work for an instance that doesn't exist yet: it gets a folder of its own
/// with the two list files, which start with the players chosen so far. Once the changes are applied there,
/// <see cref="Result"/> says who is planned now.
/// </summary>
internal sealed class PlannedPlayersHost : IPlayerListHost, IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"BDS-Manager-players-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);                 // XUID → gamertag
    private readonly Dictionary<string, string> _waiting = new(StringComparer.OrdinalIgnoreCase);     // gamertag → level

    /// <summary>The changes were saved to the list files.</summary>
    public event Action? Applied;

    /// <summary>Whether only players on the allowlist can join, as set in the list's window.</summary>
    public bool AllowList { get; private set; }

    /// <param name="world">The world the new instance starts with.</param>
    public PlannedPlayersHost(string world, string defaultPermission, bool allowList, IReadOnlyList<PlannedPlayer> players)
    {
        LoadedWorld = world;
        AllowList = allowList;
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, ServerProperties.FileName), $"{NewWorldDialog.DefaultPermission}={defaultPermission}\n");
        PlayerLists.WriteAllowlist(Path.Combine(_folder, PlayerLists.AllowlistFile), players.Where(p => p.Allowlisted).Select(p => new AllowlistEntry(p.Name, p.Xuid, false)), null);
        PlayerLists.WritePermissions(Path.Combine(_folder, PlayerLists.PermissionsFile), [], null);
        foreach (var player in players)
            if (player.Xuid != null) _known[player.Xuid] = player.Name;
        foreach (var player in players)
            if (player.Permission != null) _waiting[player.Name] = player.Permission;
            else if (!player.Allowlisted) _waiting[player.Name] = BdsManager.WaitingPermissions.ListedOnly;
    }

    /// <summary>
    /// Who is in the lists now. A permission can only wait for a gamertag, so a player known by XUID alone can't be
    /// planned: Nameless counts those.
    /// </summary>
    public (List<PlannedPlayer> Players, int Nameless) Result()
    {
        var allowlist = PlayerLists.ReadAllowlist(Path.Combine(_folder, PlayerLists.AllowlistFile));
        var names = new Dictionary<string, string>(_known, StringComparer.Ordinal);
        foreach (var entry in allowlist)
            if (entry.Xuid is { } xuid) names[xuid] = entry.Name;

        var players = new List<PlannedPlayer>();
        void Set(string name, Func<PlannedPlayer, PlannedPlayer> change, bool add = true)
        {
            var index = players.FindIndex(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                if (add) players.Add(change(new PlannedPlayer(name, null, false)));
            }
            else players[index] = change(players[index]);
        }
        foreach (var entry in allowlist) Set(entry.Name, p => p with { Allowlisted = true });
        var nameless = 0;
        foreach (var entry in PlayerLists.ReadPermissions(Path.Combine(_folder, PlayerLists.PermissionsFile)))
            if (names.TryGetValue(entry.Xuid, out var name)) Set(name, p => p with { Permission = entry.Permission });
            else nameless++;
        foreach (var (name, level) in _waiting) Set(name, p => level == BdsManager.WaitingPermissions.ListedOnly ? p : p with { Permission = level });
        foreach (var (xuid, name) in names) Set(name, p => p with { Xuid = xuid }, add: false);
        return (players, nameless);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public string? ServerDirectory => _folder;
    public string ReloadServerList(string command) => "";
    public void Log(string message) { }
    public IReadOnlyDictionary<string, string> KnownPlayers() => _known;
    public IReadOnlyDictionary<string, string> WaitingPermissions() => _waiting;

    public void KeepPlayers(IReadOnlyDictionary<string, string> players)
    {
        foreach (var (xuid, name) in players) _known[xuid] = name;
    }

    public void ForgetPlayers(IReadOnlyCollection<string> xuids, IReadOnlyCollection<string> names)
    {
        foreach (var xuid in xuids) _known.Remove(xuid);
        foreach (var name in names) _waiting.Remove(name);
    }

    public void ChangeWaitingPermissions(IReadOnlyDictionary<string, string?> changes)
    {
        foreach (var (name, level) in changes)
            if (level == null) _waiting.Remove(name);
            else _waiting[name] = level;
    }

    public IReadOnlySet<string>? JoinedThisWorld() => null;
    public string? LoadedWorld { get; }
    public bool PlayersPerWorld => true; // nothing to tell about other worlds
    public void SeparatePlayersPerWorld() { }
    public void ShowWorlds() { }
    public bool? AllowListEnabled() => AllowList;

    public bool SetAllowListEnabled(bool enabled)
    {
        AllowList = enabled;
        return true;
    }

    public void PlayerListsChanged() => Applied?.Invoke();
    public string BackupDirectory(string reason) => Path.Combine(_folder, "backup");
    public IReadOnlyDictionary<string, string> OnlinePlayers() => new Dictionary<string, string>();
    public IReadOnlyDictionary<string, PlayerTimes> PlayerTimes() => new Dictionary<string, PlayerTimes>();
    public void ShowHistory(string xuid, string name) { }
    public bool OnlineKnown => true;
    public bool CanKick => false;
    public string? Kick(string player, string reason) => null;
}

/// <summary>
/// The players list of the Permissions page in a window of its own, for a new instance: its Import… asks for the file
/// at once. It stays open when the changes are applied, so what was done can be read: Close goes back.
/// </summary>
internal sealed class PlayersImportWindow : OreForm
{
    private readonly PlayersPanel _panel;
    private readonly OreButton _close = new() { Text = T("Cancel"), AutoSize = true, Kind = ButtonKind.Destructive };
    private bool _cancelled;

    /// <summary>The changes were applied, so the lists are to be taken over.</summary>
    public bool WasApplied { get; private set; }

    public PlayersImportWindow(PlannedPlayersHost host, Icon? icon)
    {
        Text = T("Import Player Permissions");
        if (icon != null) Icon = icon;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(14);
        _panel = new PlayersPanel(host, forWizard: true) { ImportWithoutAsking = true };
        _panel.AddButton(_close); // in line with Apply Changes
        Controls.Add(_panel);
        _close.Click += (_, _) => { _cancelled = true; Close(); }; // nothing is taken over, and nothing is asked
        host.Applied += () =>
        {
            WasApplied = true;
            _panel!.Reload(); // the list as it is saved now, so nothing is left to ask about
            // Applied: back to the wizard at once, when the click that applied is done.
            if (IsHandleCreated) BeginInvoke(Close);
        };
        _panel.Listed += FitToList;
        // The window is there, complete, before the file is asked for.
        Shown += (_, _) =>
        {
            Refresh();
            var soon = new System.Windows.Forms.Timer { Interval = 300 };
            soon.Tick += (_, _) =>
            {
                soon.Dispose();
                if (!IsDisposed && Visible) _panel.StartImport();
            };
            soon.Start();
        };
        LangForms.Remember(this);
    }

    private bool _fitting;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClientSize = new Size(LogicalToDeviceUnits(1000), LogicalToDeviceUnits(560));
        _panel.Reload();
        FitToList();
        CenterToParent();
    }

    /// <summary>
    /// As high as its list and buttons take, so nothing has to be scrolled: the list shows every player, as far as the
    /// screen has room for them.
    /// </summary>
    private void FitToList()
    {
        if (_fitting || !IsHandleCreated) return;
        _fitting = true;
        try
        {
            var room = Screen.FromControl(this).WorkingArea.Height - LogicalToDeviceUnits(60);
            var chrome = Height - ClientSize.Height + Padding.Vertical;
            for (var rows = Math.Max(_panel.ListedCount, 8); rows >= 4; rows--)
            {
                _panel.FitList(rows);
                var height = _panel.GetPreferredSize(new Size(ClientSize.Width - Padding.Horizontal, 0)).Height;
                if (height + chrome > room && rows > 4) continue;
                ClientSize = new Size(ClientSize.Width, height + Padding.Vertical);
                break;
            }
            var area = Screen.FromControl(this).WorkingArea;
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }
        finally { _fitting = false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Changes that aren't applied: apply them, discard them, or stay.
        if (!_cancelled && !WasApplied && !_panel.ConfirmLeave()) e.Cancel = true;
        base.OnFormClosing(e);
    }
}
