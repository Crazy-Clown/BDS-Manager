namespace BdsManager;

// The backups that are running: the notice in the header and the window with all of them. And the versions of the server
// on minecraft.net, for the notices of updates in Instance Management.
public sealed partial class MainForm
{
    private readonly List<BackupActivity> _activeBackups = [];
    private readonly BackupNotice _backupNotice = new();
    private readonly System.Windows.Forms.Timer _backupTimer = new() { Interval = 120 };
    private ActiveBackupsWindow? _backupsWindow;

    private static readonly TimeSpan ShowFinishedBackup = TimeSpan.FromSeconds(4);

    private void SetUpActiveBackups()
    {
        _backupNotice.Click += (_, _) => ShowActiveBackups();
        _backupTimer.Tick += (_, _) => For(null, FollowBackups);
        Disposed += (_, _) => { _backupTimer.Dispose(); _backupsWindow?.Dispose(); };
    }

    /// <summary>Adds a backup of the instance at hand. One the user asked for opens the window; a scheduled one only shows the notice.</summary>
    private BackupActivity AddActiveBackup(string world, string type, bool scheduled, Action cancel)
    {
        var backup = new BackupActivity(HereName, HereColour, world, type, cancel);
        _activeBackups.Add(backup);
        Here.Backup = backup;
        FollowBackups();
        _backupTimer.Start();
        if (!scheduled && Visible && WindowState != FormWindowState.Minimized) ShowActiveBackups();
        return backup;
    }

    /// <summary>It has ended: with a result it stays in the window for a moment, without one it goes away at once.</summary>
    private void EndActiveBackup(BackupActivity backup, string? result)
    {
        Here.Backup = null;
        if (result == null) _activeBackups.Remove(backup);
        else backup.Finish(result);
        FollowBackups();
    }

    private void ShowActiveBackups()
    {
        if (_activeBackups.Count == 0) return;
        _backupsWindow ??= new ActiveBackupsWindow(_appIcon);
        _backupsWindow.Show(_activeBackups);
        _backupsWindow.Open(this);
    }

    private void FollowBackups()
    {
        // While others are still running the window stays; the finished ones leave it one by one.
        _activeBackups.RemoveAll(b => b.Result != null && (DateTime.Now - b.Ended > ShowFinishedBackup || _backupsWindow is not { Visible: true }));
        _backupNotice.Show([.. _activeBackups.Where(b => b.Result == null)]);
        if (_activeBackups.Count > 0)
        {
            if (_backupsWindow is { Visible: true } window) window.Show(_activeBackups);
            return;
        }
        _backupTimer.Stop();
        _backupsWindow?.Hide();
        _backupsWindow?.Show([]);
    }

    // ───────────────────────────── The instance a window is about ─────────────────────────────

    private Color HereColour => Here.Instance is { } instance ? InstanceColours.Of(instance) : Ore.Muted;

    /// <summary>For the top of a window about the instance at hand. Null if there is only one.</summary>
    private (string, Color)? HereMark => AllInstances.Count > 1 && Here.Instance is { } instance ? (instance.Name, InstanceColours.Of(instance)) : null;

    /// <summary>The instance a question is about: the one it is asked for, else the one it names, else the one the page shows.</summary>
    private (string, Color)? InstanceOf(TaskDialogPage page)
    {
        if (AllInstances.Count < 2) return null;
        var asked = AtHand.Value?.Instance ?? NamedIn(page.Heading) ?? NamedIn(page.Text) ?? (_instanceBar.Visible ? _main.CurrentInstance : null);
        return asked == null ? null : (asked.Name, InstanceColours.Of(asked));

        Instance? NamedIn(string? text) => text == null ? null
            : AllInstances.Where(i => text.Contains($"\"{i.Name}\"") || text.Contains(InstanceLineOf(i.Name)) || text.Contains(i.Folder)).ToList() is [var one] ? one : null;
    }

    private static string InstanceLineOf(string name) => T($"Instance: {name}");

    // ───────────────────────────── Updates of each instance ─────────────────────────────

    private readonly Dictionary<bool, (ServerRelease Release, DateTime At)> _releases = []; // the latest official one and the latest Preview
    private readonly Dictionary<bool, DateTime> _releasesTried = [];

    private readonly Dictionary<bool, Task<ServerRelease>> _releaseLookups = [];

    /// <summary>
    /// The latest official or Preview server. It is the same for all instances: everything that needs it shares one look at
    /// minecraft.net, and an answer that isn't older than <paramref name="maxAge"/>.
    /// </summary>
    private async Task<ServerRelease> LookUpReleaseAsync(bool preview, TimeSpan maxAge)
    {
        if (_releases.TryGetValue(preview, out var known) && DateTime.Now - known.At < maxAge) return known.Release;
        if (!_releaseLookups.TryGetValue(preview, out var lookup)) _releaseLookups[preview] = lookup = UpdateChecker.GetLatestAsync(Http, preview);
        try
        {
            var release = await lookup;
            NoteRelease(release);
            return release;
        }
        finally
        {
            if (_releaseLookups.TryGetValue(preview, out var last) && last == lookup) _releaseLookups.Remove(preview);
        }
    }

    private static readonly TimeSpan SharedAnswer = TimeSpan.FromMinutes(10);

    private void NoteRelease(ServerRelease release)
    {
        if (_releases.TryGetValue(release.Preview, out var known) && ReferenceEquals(known.Release, release)) return; // the same answer, as old as it was
        _releases[release.Preview] = (release, DateTime.Now);
        RefreshInstances();
    }

    /// <summary>The newer version there is for the instance at hand; null if it has the latest. Second: whether that is known.</summary>
    private (string? Newer, bool Known) UpdateHere()
    {
        if (!_releases.TryGetValue(ServerIsPreview, out var latest) || !Version.TryParse(_settings.InstalledVersion, out var installed)) return (null, false);
        return (installed < latest.Release.Version ? latest.Release.VersionText : null, true);
    }

    /// <summary>Looks up the latest version of each kind that an instance with automatic checks has, once a day. Asks nothing.</summary>
    private async Task LookUpReleasesAsync()
    {
        var kinds = AllInstances.Where(i => Instances.HasServer(i.Folder)).Select(RunOf).Where(r => For(r, () => _settings.CheckForUpdatesOnStartup))
            .Select(r => For(r, () => ServerIsPreview)).Distinct().ToList();
        foreach (var preview in kinds)
        {
            if (_releases.TryGetValue(preview, out var known) && DateTime.Now - known.At < TimeSpan.FromDays(1)) continue;
            if (_releasesTried.TryGetValue(preview, out var tried) && DateTime.Now - tried < TimeSpan.FromMinutes(30)) continue;
            _releasesTried[preview] = DateTime.Now;
            try { await LookUpReleaseAsync(preview, SharedAnswer); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException) { } // tried again later
        }
    }

    /// <summary>The notice of an update on the card of an instance was clicked: shows that instance and offers the update.</summary>
    private async Task UpdateInstanceAsync(Instance instance)
    {
        if (RunOf(instance).Busy || RunOf(instance).StartChecking) return;
        if (instance != _main.CurrentInstance && !SwitchInstance(instance.Folder)) return;
        if (_releases.TryGetValue(ServerIsPreview, out var latest)) _latest = latest.Release;
        RefreshVersions();
        await ForAsync(null, OfferUpdateAsync);
    }

    /// <summary>The bar on top of a page, or Open on a card: shows another instance. Servers go on, and nothing is asked unless it has no server.</summary>
    /// <summary>Opens the Worlds page with the worlds of this instance.</summary>
    private Task ShowWorldsOfAsync(Instance instance) => ShowPageOfAsync(instance, InstancePage.Worlds);

    /// <summary>
    /// Opens a page for this instance. Most pages show the open instance, so it is opened first. Network Settings and Server
    /// Metrics have a section for every instance: there its section is unfolded and brought to the top.
    /// </summary>
    private async Task ShowPageOfAsync(Instance instance, InstancePage page)
    {
        if (page == InstancePage.Network)
        {
            ShowNetworkOf(instance);
            return;
        }
        ShowMainWindow();
        if (page == InstancePage.Metrics)
        {
            ShowMetricsOf(instance);
            return;
        }
        await ShowInstanceAsync(instance);
        if (instance != _main.CurrentInstance) return; // it couldn't be opened
        OrePage? tab = page switch
        {
            InstancePage.Console => _consoleTab, InstancePage.Worlds => _worldsTab, InstancePage.GameRules => _rulesTab, InstancePage.Permissions => _permissionsTab,
            InstancePage.Addons => _addonsTab, InstancePage.Backups => _backupsTab, _ => _logsTab,
        };
        if (page == InstancePage.Logs) _logsChoice.SelectedIndex = 1; // the log files, not the player history
        if (tab != null) _tabs.SelectedTab = tab;
    }

    /// <summary>The Server Metrics page; while the metrics are on, with the section of this instance unfolded at the top.</summary>
    private void ShowMetricsOf(Instance instance)
    {
        if (_metricsTab is not { } tab) return;
        BuildMetricSections();
        _tabs.SelectedTab = tab;
        if (!_main.MetricsOn || RunOf(instance).MetricsSection is not { } section) return;
        section.Collapsed = false;
        BeginInvoke(() =>
        {
            var top = tab.PointToClient(section.PointToScreen(Point.Empty)).Y;
            tab.AutoScrollPosition = new Point(0, -tab.AutoScrollPosition.Y + top - LogicalToDeviceUnits(8));
        });
    }

    private async Task ShowInstanceAsync(Instance instance)
    {
        if (instance == _main.CurrentInstance) return;
        if (Instances.HasServer(instance.Folder)) SwitchInstance(instance.Folder);
        else await OpenInstanceAsync(instance.Folder);
        RefreshInstances(); // also puts the choice back if it didn't change
    }
}
