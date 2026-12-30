using System.ComponentModel;
using System.Diagnostics;

namespace BdsManager;

// Updates of BDS Manager itself, from GitHub: the check at start-up and every hour, the notice at the top of the
// window, and the Software updates rows on the About page.
public sealed partial class MainForm
{
    private static readonly TimeSpan AppUpdateInterval = TimeSpan.FromHours(1); // several versions can come out in a day
    private static readonly TimeSpan AppUpdateRetryDelay = TimeSpan.FromHours(1); // after a check that failed

    private readonly ToolTip _appUpdateTip = Ore.NewToolTip();
    private readonly OreCheckBox _appUpdateBox = new()
    {
        Text = T("Automatic Updates"),
        AutoSize = true,
        Switch = true,
        Anchor = AnchorStyles.Left, // level with Check Now
        Margin = new Padding(3, 2, 14, 4),
    };
    private readonly OreButton _appUpdateButton = new()
    {
        AutoSize = true,
        Visible = false,
        Kind = ButtonKind.Primary,
    };
    private readonly OreButton _appNotesButton = new() { Text = T("What's New"), AutoSize = true, Visible = false };
    private readonly OreButton _appCheckButton = new() { Text = T("Check Now"), AutoSize = true };

    /// <summary>The blue notice at the right of the header, shown while a newer version is available.</summary>
    private readonly OreButton _appUpdateNotice = new() { AutoSize = true, Visible = false, Kind = ButtonKind.Notice };

    private AppRelease? _appUpdate;       // a version newer than this one
    private bool _appUpdateChecked;       // a check has succeeded since BDS Manager started
    private bool _appUpdateFailed;        // the last check didn't succeed
    private bool _appUpdateChecking;
    private bool _appUpdateInstalling;
    private bool _appUpdateAsking;        // the question whether to install it is open, or about to be
    private DateTime _appUpdateCheckedAt; // the last check that succeeded
    private DateTime _nextAppUpdateCheck; // the first automatic check is due straight away
    private int _appUpdateFailures;       // before the first check that succeeded
    private bool _appUpdateLookedTwice;   // see CheckAppUpdateAsync
    private Task _appUpdateCheck = Task.CompletedTask;
    private readonly AppUpdateFiles _appUpdateFiles = new(); // versions downloaded ahead of time
    private CancellationTokenSource? _appUpdateAhead;        // while one is
    private string? _appUpdateAheadFailed;                   // the version it was last logged for that this didn't work

    /// <summary>The buttons and the Automatic updates box, under "Software updates" on the About page.</summary>
    private Control BuildAppUpdateControls()
    {
        var stack = Row(_appUpdateButton, _appNotesButton, _appCheckButton); // Automatic Updates is beside them, under the name
        _appUpdateTip.SetToolTip(_appUpdateBox, T("Checks GitHub for a new BDS Manager at start-up and every hour."));

        _appUpdateBox.Checked = _settings.CheckForAppUpdates;
        _appUpdateBox.CheckedChanged += async (_, _) =>
        {
            _settings.CheckForAppUpdates = _appUpdateBox.Checked;
            SaveSettings();
            Log(_appUpdateBox.Checked
                ? "Automatic updates of BDS Manager turned on: GitHub is checked at start-up and every hour."
                : "Automatic updates of BDS Manager turned off. Use Check Now on the About page to check yourself.");
            EnableAppAutoInstall();
            RefreshAppUpdate();
            await AutoCheckAppUpdateAsync(); // check now if one is due
        };
        _appCheckButton.Click += async (_, _) => await CheckAppUpdateAsync(asked: true);
        _appUpdateButton.Click += async (_, _) => await InstallAppUpdateAsync();
        _appNotesButton.Click += (_, _) => OpenReleasePage();
        _appUpdateNotice.Click += async (_, _) =>
        {
            ShowAppUpdate();
            await InstallAppUpdateAsync(); // looks for a newer one first, then asks
        };
        return stack;
    }

    /// <summary>Opens the About page with the update button ready to press.</summary>
    private void ShowAppUpdate()
    {
        _tabs.SelectedTab = _aboutTab;
        _aboutTab!.AutoScrollPosition = Point.Empty;
        _aboutTab.ScrollControlIntoView(_appUpdateButton);
        _appUpdateButton.Focus();
    }

    private void OpenReleasePage()
    {
        if (_appUpdate is not { } release) return;
        try { Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception ex) { Error(T($"Couldn't open the web page: {ex.Message}\n\n{release.Page}")); }
    }

    private void RefreshAppUpdate()
    {
        var (text, colour) =
            _appUpdateInstalling ? (T($"Updating to version {_appUpdate?.Text}…"), (Color?)null) :
            _appUpdateChecking ? (T("Checking GitHub…"), Ore.Muted) :
            _appUpdate is { } update ? (T($"Version {update.Text} is available") + (AppAutoInstallComing ? T($", installed automatically after {_main.AppUpdateQuietTime} with no players") : ""), Ore.Orange) :
            _appUpdateFailed ? (T("Couldn't check GitHub (no internet connection?)"), Ore.Orange) :
            _appUpdateChecked ? (T("Up to date"), Ore.Green) :
            (T("Not checked yet"), (Color?)null);
        if (_appUpdateChecked && !_appUpdateChecking && !_appUpdateInstalling && _settings.LastAppUpdateCheck is { } at)
            text += T($", last checked {at:g}");
        SetAbout("Software updates", text, colour);

        var available = _appUpdate != null;
        _appUpdateButton.Text = T($"Update to {_appUpdate?.Text}…");
        _appUpdateNotice.Text = T($"BDS Manager {_appUpdate?.Text} available");
        // Buttons hidden when the window opens aren't scaled with it, so they take their height from the one that was.
        _appUpdateButton.MinimumSize = _appNotesButton.MinimumSize = new Size(0, _appCheckButton.Height);
        _appUpdateButton.Visible = _appNotesButton.Visible = _appUpdateNotice.Visible = available;
        _appUpdateButton.Enabled = !_appUpdateInstalling;
        _appCheckButton.Enabled = _trayAppUpdate.Enabled = !_appUpdateChecking && !_appUpdateInstalling;
    }

    /// <summary>The check at start-up, once BDS Manager has settled.</summary>
    private async Task CheckAppUpdateOnceAsync(Task settled)
    {
        await settled;
        if (!_exiting && !IsDisposed) await ForAsync(null, AutoCheckAppUpdateAsync);
    }

    /// <summary>At start-up and every minute after: checks GitHub if automatic updates are on and an hour has passed.</summary>
    private async Task AutoCheckAppUpdateAsync()
    {
        if (_settings.CheckForAppUpdates && DateTime.Now >= _nextAppUpdateCheck) await CheckAppUpdateAsync();
    }

    /// <summary>The tray menu's check: opens the window and says what was found, or offers the update.</summary>
    private async Task CheckAppUpdateFromTrayAsync()
    {
        if (_appUpdateChecking || _appUpdateInstalling) return;
        ShowMainWindow();
        await CheckAppUpdateAsync(asked: true);
        if (_appUpdateFailed) Error(T("Couldn't check GitHub (no internet connection?)"));
        else if (_appUpdate == null) Info(T($"You have the latest version of BDS Manager, {AppUpdate.Current}."));
        else
        {
            ShowAppUpdate();
            await InstallAppUpdateAsync(); // asks first
        }
    }

    /// <summary>
    /// Looks for a newer BDS Manager. Never opens a window: the notice and the About page show the result. While a check is
    /// going on, this waits for that one.
    /// </summary>
    /// <param name="asked">Not one of the checks every hour, which only log what is new.</param>
    private Task CheckAppUpdateAsync(bool asked = false)
    {
        if (_appUpdateInstalling) return Task.CompletedTask;
        return _appUpdateChecking ? _appUpdateCheck : _appUpdateCheck = LookForAppUpdateAsync(asked);
    }

    private async Task LookForAppUpdateAsync(bool asked)
    {
        _appUpdateChecking = true;
        _nextAppUpdateCheck = DateTime.Now + AppUpdateRetryDelay;
        RefreshAppUpdate();
        try
        {
            var latest = await AppUpdate.GetLatestAsync(Http);
            var known = _appUpdate?.Version;
            var first = !_appUpdateChecked;
            _appUpdate = latest.Version > AppUpdate.Current ? latest : null;
            _appUpdateChecked = true;
            _appUpdateFailed = false;
            // GitHub's answer can be a minute old, so one that says "no update" at start-up is asked for a second time.
            var second = _appUpdateLookedTwice;
            _appUpdateLookedTwice = true;
            _nextAppUpdateCheck = DateTime.Now + (second || _appUpdate != null ? AppUpdateInterval : TimeSpan.FromMinutes(2));
            _settings.LastAppUpdateCheck = _appUpdateCheckedAt = DateTime.Now;
            SaveSettings();
            if (_appUpdate == null)
            {
                if (asked || first || known != null) Log("BDS Manager is up to date.");
            }
            else if (latest.Version != known) Log($"BDS Manager {latest.Text} is available (this is {AppUpdate.Current}). Update it on the About page.");
            if (_appUpdate != null && _main.AppUpdateTried == latest.Text && latest.Version != known && AppAutoInstallOn)
                Log($"BDS Manager {latest.Text} couldn't be installed automatically before, so that isn't tried again. Update it on the About page.");
            if (_appUpdate != null)
            {
                DiscordAppUpdateFound(_appUpdate);
                EmailAppUpdateFound(_appUpdate);
                if (_main.CheckForAppUpdates) _ = GetAppUpdateAheadAsync(_appUpdate);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
        {
            var before = _appUpdateFailed;
            _appUpdateFailed = true;
            if (!_appUpdateChecked) // at start-up, perhaps before the network is there: again soon
            {
                _nextAppUpdateCheck = DateTime.Now + StartupRetryAfter(_appUpdateFailures) / 2; // looked at every minute, so at the next one
                if (_appUpdateFailures++ == 0) Log($"Couldn't check for a new version of BDS Manager, trying again every minute: {ex.Message}");
            }
            else if (asked || !before) Log($"Couldn't check for a new version of BDS Manager: {ex.Message}");
        }
        finally
        {
            _appUpdateChecking = false;
            RefreshAppUpdate();
        }
    }

    /// <summary>Downloads a new version ahead of time, in the background, so installing it doesn't have to wait for that.</summary>
    private async Task GetAppUpdateAheadAsync(AppRelease release)
    {
        if (_appUpdateAhead != null) return; // the next check comes back to it
        using var cancel = _appUpdateAhead = new CancellationTokenSource();
        try
        {
            if (await Task.Run(() => _appUpdateFiles.Has(release))) return;
            await _appUpdateFiles.GetAsync(Http, release, null, cancel.Token);
            Log($"BDS Manager {release.Text} was downloaded and is ready to install.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (cancel.IsCancellationRequested || _appUpdateAheadFailed == release.Text) return;
            _appUpdateAheadFailed = release.Text;
            Log($"BDS Manager {release.Text} couldn't be downloaded ahead of time, so that is done when it is installed: {ex.Message}");
        }
        finally { _appUpdateAhead = null; }
    }

    /// <summary>
    /// The newest version at this moment, so that never an older one is installed because it was the newest when it was found.
    /// The one that is known if GitHub can't be reached; null if there is nothing to update to any more.
    /// </summary>
    private async Task<AppRelease?> NewestAppUpdateAsync(AppRelease known)
    {
        AppRelease latest;
        try { latest = await AppUpdate.GetLatestAsync(Http, TimeSpan.FromSeconds(10)); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
        {
            Log($"GitHub couldn't be asked for a newer version, so BDS Manager {known.Text} is installed: {ex.Message}");
            return known;
        }
        if (latest.Version == known.Version) return latest;
        _appUpdate = latest.Version > AppUpdate.Current ? latest : null;
        RefreshAppUpdate();
        Log(_appUpdate == null ? "BDS Manager is up to date." : $"BDS Manager {latest.Text} is the newest version now, so that is installed instead of {known.Text}.");
        return _appUpdate;
    }

    /// <summary>
    /// After asking: looks for the newest version, downloads it, stops the server safely if BDS Manager runs it, then closes so the new
    /// version can take this one's place. The new version starts the servers again that ran.
    /// </summary>
    /// <param name="automatic">Without any question or window: see <see cref="TryAppAutoInstallAsync"/>.</param>
    private async Task InstallAppUpdateAsync(bool automatic = false)
    {
        if (Environment.ProcessPath is not { } exe || _appUpdateInstalling || _appUpdateAsking) return;
        if (AnyBusy)
        {
            if (!automatic) Info(T("Please wait for the current download, install or backup to finish first."));
            return;
        }
        if (automatic)
        {
            if (_appUpdate == null || _appUpdateChecking) return;
        }
        else
        {
            _appUpdateAsking = true;
            try
            {
                if (DateTime.Now - _appUpdateCheckedAt > TimeSpan.FromSeconds(3)) await CheckAppUpdateAsync(asked: true); // the question names the newest version
                if (_exiting || IsDisposed) return;
                if (_appUpdate is not { } offered)
                {
                    Info(T($"You have the latest version of BDS Manager, {AppUpdate.Current}."));
                    return;
                }
                if (AnyBusy || !ConfirmAppUpdate(offered, exe)) return;
            }
            finally { _appUpdateAsking = false; }
            if (_appUpdateChecking) await _appUpdateCheck;
        }
        if (_appUpdate is not { } release) return;

        _appUpdateInstalling = true;
        SetBusy(true, "Update BDS Manager");
        var here = Here;
        RefreshAppUpdate();
        List<InstanceRun> stopped = [];
        string? problem = null;
        try
        {
            _appUpdateAhead?.Cancel(); // its download is done here, with the progress shown
            if (await NewestAppUpdateAsync(release) is not { } newest) return;
            release = newest;
            if (await Task.Run(() => _appUpdateFiles.Has(release))) Log($"BDS Manager {release.Text} was downloaded before.");
            else Log($"Downloading BDS Manager {release.Text}…");
            if (automatic) await AppUpdate.PrepareAsync(Http, release, exe, _appUpdateFiles);
            else await DownloadAppUpdateAsync(release, exe);
            Log("Downloaded and checked.");

            // Someone may have joined, or something else started, while it downloaded.
            if (automatic && (!await NobodyOnlineAnywhereAsync() || RestartWouldDisturb(except: here)))
            {
                Log("The update of BDS Manager was postponed.");
                return;
            }
            if (!RunsAsService && RunningRuns is { Count: > 0 } running) // in the service they go on running
            {
                stopped = running;
                _main.StartAfterUpdate = [.. running.Select(r => r.Instance!.Name)]; // before they stop: also right if this is cut off
                SaveSettings();
                if (automatic) await StopForAppUpdateAsync(running);
                else if (!await StopAllAsync(T("Updating BDS Manager")))
                {
                    Log("The update of BDS Manager was postponed.");
                    return;
                }
            }

            await SendLastDiscordAsync(); // that the servers are offline, while the window can still move
            if (automatic)
            {
                _main.AppUpdateTried = release.Text;
                SaveSettings();
            }
            List<string> arguments = [AppUpdate.UpdatedArgument];
            if (stopped.Count > 0) arguments.Add(AppUpdate.StartServerArgument);
            if (ServiceLink.Headless) arguments.Add(ServiceStart.HeadlessArgument);
            else if (!Visible) arguments.Add("--minimized");
            if (RunsAsService) _serviceBye = ServiceMessage.ByeUpdating; // so the service doesn't start this version again meanwhile
            Log($"Closing so version {release.Text} can take over…");
            await Task.Run(() => AppUpdate.StartReplacing(exe, arguments)); // a virus scanner can hold this up for a while
            _exiting = true;
        }
        catch (OperationCanceledException)
        {
            Log("The update of BDS Manager was cancelled.");
            if (automatic) _appAutoInstallNotBefore = DateTime.Now + AutoInstallRetryDelay; // GitHub stopped answering
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            Log($"BDS Manager wasn't updated: {ex.Message}");
            if (!automatic || _appUpdateFailureTold != release.Text) DiscordAppUpdateFailed(release);
            if (automatic)
            {
                _appUpdateFailureTold = release.Text;
                _appAutoInstallNotBefore = DateTime.Now + AutoInstallRetryDelay;
                if (AppAutoInstallComing) Log("BDS Manager tries again in 30 minutes.");
            }
            problem = ex is UnauthorizedAccessException
                ? T("BDS Manager can't write to the folder it runs from. Run it as administrator, or download the new version from GitHub yourself (What's New).")
                : ex.Message;
        }
        finally
        {
            if (!_exiting)
            {
                _appUpdateInstalling = false;
                SetBusy(false);
                RefreshAppUpdate();
                _ = AppUpdate.CleanUpAsync(exe);
                if (_main.StartAfterUpdate.Count > 0)
                {
                    _main.StartAfterUpdate = []; // they are started again here
                    SaveSettings();
                }
                foreach (var run in stopped.Where(r => !r.Server.IsRunning)) For(run, () => StartServer(interactive: false));
            }
        }
        if (_exiting) Close();
        else if (problem != null && !automatic) Error(T($"BDS Manager wasn't updated. You still have version {AppUpdate.Current}.\n\n{problem}"));
    }

    private bool ConfirmAppUpdate(AppRelease release, string exe)
    {
        var update = new TaskDialogButton(T("Update Now"));
        var page = new TaskDialogPage
        {
            Heading = T($"Update BDS Manager to version {release.Text}?"),
            Text = T($"You have version {AppUpdate.Current}. BDS Manager downloads the new version from GitHub " +
                     $"({SystemSummary.FormatBytes(release.Size)}), replaces {Path.GetFileName(exe)} and restarts.\n\n") +
                   (RunsAsService ? T("The servers go on running in the service meanwhile. ") : RunningRuns.Count > 0 ? T("The Bedrock server is stopped safely first and started again afterwards. ") : "") +
                   T("Your settings, worlds and backups are kept."),
            Icon = TaskDialogIcon.Information,
            Buttons = { update, new TaskDialogButton(T("Not Now")) },
            DefaultButton = update,
        };
        return Prompt.Show(this, page, general: true) == update && !AnyBusy;
    }

    private async Task DownloadAppUpdateAsync(AppRelease release, string exe)
    {
        using var cancel = new CancellationTokenSource();
        using var window = new BackupProgressForm(T($"Updating BDS Manager to {release.Text}"), T("Downloading the new version…"),
            T("Nothing is changed until the download is complete and has been checked."), _appIcon, cancel.Cancel, picture: OreIcons.Updater);
        window.Show(this);
        try { await AppUpdate.PrepareAsync(Http, release, exe, _appUpdateFiles, new DownloadSteps(window), cancel.Token); }
        finally { window.Finish(); }
    }

    /// <summary>Shows download progress in the progress window.</summary>
    private sealed class DownloadSteps(IProgress<BackupProgress> window) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            window.Report(new BackupProgress(T("Downloading the new version"), value.BytesRead, value.TotalBytes ?? 0, null));
    }
}
