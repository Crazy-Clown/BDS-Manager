using System.ComponentModel;
using System.Diagnostics;

namespace BdsManager;

// Updates of BDS Manager itself, from GitHub: the check at every start and, if switched on, every 24 hours, the notice at the top of the
// window, and the Software updates rows on the About page.
public sealed partial class MainForm
{
    private static readonly TimeSpan AppUpdateInterval = TimeSpan.FromHours(24);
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
    private bool _appStartCheckOwed = true; // the check at start-up, made whatever the switches say, is not finished yet
    private bool _appUpdateFailed;        // the last check didn't succeed
    private bool _appUpdateChecking;
    private bool _appUpdateInstalling;
    private DateTime _nextAppUpdateCheck; // the first automatic check is due straight away
    private int _appUpdateFailures;       // before the first check that succeeded
    private bool _appUpdateLookedTwice;   // see CheckAppUpdateAsync

    /// <summary>The buttons and the Automatic updates box, under "Software updates" on the About page.</summary>
    private Control BuildAppUpdateControls()
    {
        var stack = Row(_appUpdateButton, _appNotesButton, _appCheckButton); // Automatic Updates is beside them, under the name
        _appUpdateTip.SetToolTip(_appUpdateBox, T("Checks GitHub for a new BDS Manager every 24 hours. It is always checked when BDS Manager starts, also with this off."));

        _appUpdateBox.Checked = _settings.CheckForAppUpdates;
        _appUpdateBox.CheckedChanged += async (_, _) =>
        {
            _settings.CheckForAppUpdates = _appUpdateBox.Checked;
            SaveSettings();
            Log(_appUpdateBox.Checked
                ? "Automatic updates of BDS Manager turned on: GitHub is checked at start-up and every 24 hours."
                : "Automatic updates of BDS Manager turned off: GitHub is only checked at start-up. Use Check Now on the About page to check yourself.");
            await AutoCheckAppUpdateAsync(); // check now if one is due
        };
        _appCheckButton.Click += async (_, _) => await CheckAppUpdateAsync();
        _appUpdateButton.Click += async (_, _) => await InstallAppUpdateAsync();
        _appNotesButton.Click += (_, _) => OpenReleasePage();
        _appUpdateNotice.Click += (_, _) => ShowAppUpdate();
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
            _appUpdate is { } update ? (T($"Version {update.Text} is available"), Ore.Orange) :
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

    /// <summary>
    /// At start-up and every minute after: checks GitHub when a check is due. The one at start-up is always made, whatever
    /// "Check on startup" (Bedrock servers) and "Automatic Updates" say; the one every 24 hours only with "Automatic Updates" on.
    /// </summary>
    private async Task AutoCheckAppUpdateAsync()
    {
        if ((_appStartCheckOwed || _settings.CheckForAppUpdates) && DateTime.Now >= _nextAppUpdateCheck) await CheckAppUpdateAsync();
    }

    /// <summary>The tray menu's check: opens the window and says what was found, or offers the update.</summary>
    private async Task CheckAppUpdateFromTrayAsync()
    {
        if (_appUpdateChecking || _appUpdateInstalling) return;
        ShowMainWindow();
        await CheckAppUpdateAsync();
        if (_appUpdateFailed) Error(T("Couldn't check GitHub (no internet connection?)"));
        else if (_appUpdate == null) Info(T($"You have the latest version of BDS Manager, {AppUpdate.Current}."));
        else
        {
            ShowAppUpdate();
            await InstallAppUpdateAsync(); // asks first
        }
    }

    /// <summary>Looks for a newer BDS Manager. Never opens a window: the notice and the About page show the result.</summary>
    private async Task CheckAppUpdateAsync()
    {
        if (_appUpdateChecking || _appUpdateInstalling) return;
        _appUpdateChecking = true;
        _nextAppUpdateCheck = DateTime.Now + AppUpdateRetryDelay;
        RefreshAppUpdate();
        try
        {
            var latest = await AppUpdate.GetLatestAsync(Http);
            var known = _appUpdate?.Version;
            _appUpdate = latest.Version > AppUpdate.Current ? latest : null;
            _appUpdateChecked = true;
            _appUpdateFailed = false;
            // GitHub's answer can be a minute old, so one that says "no update" at start-up is asked for a second time.
            var second = _appUpdateLookedTwice;
            _appUpdateLookedTwice = true;
            if (second || _appUpdate != null) _appStartCheckOwed = false;
            _nextAppUpdateCheck = DateTime.Now + (second || _appUpdate != null ? AppUpdateInterval : TimeSpan.FromMinutes(2));
            _settings.LastAppUpdateCheck = DateTime.Now;
            SaveSettings();
            if (_appUpdate == null) Log("BDS Manager is up to date.");
            else if (latest.Version != known) Log($"BDS Manager {latest.Text} is available (this is {AppUpdate.Current}). Update it on the About page.");
            if (_appUpdate != null)
            {
                DiscordAppUpdateFound(_appUpdate);
                EmailAppUpdateFound(_appUpdate);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
        {
            _appUpdateFailed = true;
            if (!_appUpdateChecked) // at start-up, perhaps before the network is there: again soon
            {
                _nextAppUpdateCheck = DateTime.Now + StartupRetryAfter(_appUpdateFailures) / 2; // looked at every minute, so at the next one
                if (_appUpdateFailures++ == 0) Log($"Couldn't check for a new version of BDS Manager, trying again every minute: {ex.Message}");
            }
            else Log($"Couldn't check for a new version of BDS Manager: {ex.Message}");
        }
        finally
        {
            _appUpdateChecking = false;
            RefreshAppUpdate();
        }
    }

    /// <summary>
    /// After asking: downloads the new version, stops the server safely if BDS Manager runs it, then closes so the new
    /// version can take this one's place. The new version starts the server again.
    /// </summary>
    private async Task InstallAppUpdateAsync()
    {
        if (_appUpdate is not { } release || _appUpdateChecking || Environment.ProcessPath is not { } exe) return;
        if (AnyBusy)
        {
            Info(T("Please wait for the current download, install or backup to finish first."));
            return;
        }

        var update = new TaskDialogButton(T("Update Now"));
        var page = new TaskDialogPage
        {
            Heading = T($"Update BDS Manager to version {release.Text}?"),
            Text = T($"You have version {AppUpdate.Current}. BDS Manager downloads the new version from GitHub " +
                     $"({SystemSummary.FormatBytes(release.Size)}), replaces {Path.GetFileName(exe)} and restarts.\n\n") +
                   (RunningRuns.Count > 0 ? T("The Bedrock server is stopped safely first and started again afterwards. ") : "") +
                   T("Your settings, worlds and backups are kept."),
            Icon = TaskDialogIcon.Information,
            Buttons = { update, new TaskDialogButton(T("Not Now")) },
            DefaultButton = update,
        };
        if (Prompt.Show(this, page, general: true) != update || AnyBusy) return;

        _appUpdateInstalling = true;
        SetBusy(true, "Update BDS Manager");
        RefreshAppUpdate();
        List<InstanceRun> stopped = [];
        string? problem = null;
        try
        {
            Log($"Downloading BDS Manager {release.Text}…");
            using (var cancel = new CancellationTokenSource())
            using (var window = new BackupProgressForm(T($"Updating BDS Manager to {release.Text}"), T("Downloading the new version…"),
                       T("Nothing is changed until the download is complete and has been checked."), _appIcon, cancel.Cancel, picture: OreIcons.Updater))
            {
                window.Show(this);
                try { await AppUpdate.DownloadAsync(Http, release, exe, new DownloadSteps(window), cancel.Token); }
                finally { window.Finish(); }
            }
            Log("Downloaded and checked.");

            if (RunningRuns is { Count: > 0 } running)
            {
                stopped = running;
                if (!await StopAllAsync(T("Updating BDS Manager")))
                {
                    Log("The update of BDS Manager was postponed.");
                    return;
                }
                _main.StartAfterUpdate = [.. running.Select(r => r.Instance!.Name)];
                SaveSettings();
            }

            List<string> arguments = [AppUpdate.UpdatedArgument];
            if (stopped.Count > 0) arguments.Add(AppUpdate.StartServerArgument);
            if (!Visible) arguments.Add("--minimized");
            Log($"Closing so version {release.Text} can take over…");
            AppUpdate.StartReplacing(exe, arguments);
            _exiting = true;
        }
        catch (OperationCanceledException)
        {
            Log("The update of BDS Manager was cancelled.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            Log($"BDS Manager wasn't updated: {ex.Message}");
            DiscordAppUpdateFailed(release);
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
                foreach (var run in stopped.Where(r => !r.Server.IsRunning)) For(run, () => StartServer(interactive: false));
            }
        }
        if (_exiting) Close();
        else if (problem != null) Error(T($"BDS Manager wasn't updated. You still have version {AppUpdate.Current}.\n\n{problem}"));
    }

    /// <summary>Shows download progress in the progress window.</summary>
    private sealed class DownloadSteps(IProgress<BackupProgress> window) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            window.Report(new BackupProgress(T("Downloading the new version"), value.BytesRead, value.TotalBytes ?? 0, null));
    }
}
