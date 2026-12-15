using System.ComponentModel;
using System.Diagnostics;

namespace BdsManager;

// Updates of BDS Manager itself, from GitHub: the check at start-up and every 24 hours, the notice at the top of the
// window, and the Software updates rows on the About tab.
public sealed partial class MainForm
{
    private static readonly TimeSpan AppUpdateInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan AppUpdateRetryDelay = TimeSpan.FromHours(1); // after a check that failed

    private readonly CheckBox _appUpdateBox = new()
    {
        Text = "Automatic updates: check GitHub when BDS Manager starts, and every 24 hours",
        AutoSize = true,
        Margin = new Padding(3, 2, 3, 4),
    };
    private readonly Button _appUpdateButton = new()
    {
        AutoSize = true,
        Visible = false,
        Font = new Font(SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont, FontStyle.Bold),
    };
    private readonly Button _appNotesButton = new() { Text = "What's New", AutoSize = true, Visible = false };
    private readonly Button _appCheckButton = new() { Text = "Check Now", AutoSize = true };

    /// <summary>The notice beside the server path at the top, shown while a newer version is available.</summary>
    private readonly Button _appUpdateNotice = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Visible = false,
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(0, 95, 184),
        ForeColor = Color.White,
        Cursor = Cursors.Hand,
        Margin = new Padding(6, 0, 3, 2),
        Anchor = AnchorStyles.Right,
    };

    private AppRelease? _appUpdate;       // a version newer than this one
    private bool _appUpdateChecked;       // a check has succeeded since BDS Manager started
    private bool _appUpdateFailed;        // the last check didn't succeed
    private bool _appUpdateChecking;
    private bool _appUpdateInstalling;
    private DateTime _nextAppUpdateCheck; // the first automatic check is due straight away

    /// <summary>The buttons and the Automatic updates box, under "Software updates" on the About tab.</summary>
    private Control BuildAppUpdateControls()
    {
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
        };
        stack.Controls.Add(Row(_appUpdateButton, _appNotesButton, _appCheckButton));
        stack.Controls.Add(_appUpdateBox);

        _appUpdateNotice.FlatAppearance.BorderSize = 0;
        _appUpdateBox.Checked = _settings.CheckForAppUpdates;
        _appUpdateBox.CheckedChanged += async (_, _) =>
        {
            _settings.CheckForAppUpdates = _appUpdateBox.Checked;
            SaveSettings();
            Log(_appUpdateBox.Checked
                ? "Automatic updates of BDS Manager turned on: GitHub is checked at start-up and every 24 hours."
                : "Automatic updates of BDS Manager turned off. Use Check Now on the About tab to check yourself.");
            await AutoCheckAppUpdateAsync(); // check now if one is due
        };
        _appCheckButton.Click += async (_, _) => await CheckAppUpdateAsync();
        _appUpdateButton.Click += async (_, _) => await InstallAppUpdateAsync();
        _appNotesButton.Click += (_, _) => OpenReleasePage();
        _appUpdateNotice.Click += (_, _) => ShowAppUpdate();
        return stack;
    }

    /// <summary>Opens the About tab with the update button ready to press.</summary>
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
        catch (Win32Exception ex) { Error($"Couldn't open the web page: {ex.Message}\n\n{release.Page}"); }
    }

    private void RefreshAppUpdate()
    {
        var (text, colour) =
            _appUpdateInstalling ? ($"Updating to version {_appUpdate?.Text}…", (Color?)null) :
            _appUpdateChecking ? ("Checking GitHub…", SystemColors.GrayText) :
            _appUpdate is { } update ? ($"Version {update.Text} is available", Theme.Orange) :
            _appUpdateFailed ? ("Couldn't check GitHub (no internet connection?)", Theme.Orange) :
            _appUpdateChecked ? ("Up to date", Theme.Green) :
            ("Not checked yet", (Color?)null);
        if (_appUpdateChecked && !_appUpdateChecking && !_appUpdateInstalling && _settings.LastAppUpdateCheck is { } at)
            text += $", last checked {at:g}";
        SetAbout("Software updates", text, colour);

        var available = _appUpdate != null;
        _appUpdateButton.Text = $"Update to {_appUpdate?.Text}…";
        _appUpdateNotice.Text = $"BDS Manager {_appUpdate?.Text} available";
        // Buttons hidden when the window opens aren't scaled with it, so they take their height from the one that was.
        _appUpdateButton.MinimumSize = _appNotesButton.MinimumSize = new Size(0, _appCheckButton.Height);
        _appUpdateButton.Visible = _appNotesButton.Visible = _appUpdateNotice.Visible = available;
        _appUpdateButton.Enabled = !_appUpdateInstalling;
        _appCheckButton.Enabled = !_appUpdateChecking && !_appUpdateInstalling;
    }

    /// <summary>At start-up and every minute after: checks GitHub if automatic updates are on and 24 hours have passed.</summary>
    private async Task AutoCheckAppUpdateAsync()
    {
        if (_settings.CheckForAppUpdates && DateTime.Now >= _nextAppUpdateCheck) await CheckAppUpdateAsync();
    }

    /// <summary>Looks for a newer BDS Manager. Never opens a window: the notice and the About tab show the result.</summary>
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
            _nextAppUpdateCheck = DateTime.Now + AppUpdateInterval;
            _settings.LastAppUpdateCheck = DateTime.Now;
            SaveSettings();
            if (_appUpdate == null) Log("BDS Manager is up to date.");
            else if (latest.Version != known) Log($"BDS Manager {latest.Text} is available (this is {AppUpdate.Current}). Update it on the About tab.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
        {
            _appUpdateFailed = true;
            Log($"Couldn't check for a new version of BDS Manager: {ex.Message}");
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
        if (_busy)
        {
            Info("Please wait for the current download, install or backup to finish first.");
            return;
        }

        var update = new TaskDialogButton("Update Now");
        var page = new TaskDialogPage
        {
            Heading = $"Update BDS Manager to version {release.Text}?",
            Text = $"You have version {AppUpdate.Current}. BDS Manager downloads the new version from GitHub " +
                   $"({SystemSummary.FormatBytes(release.Size)}), replaces {Path.GetFileName(exe)} and restarts.\n\n" +
                   (_server.IsRunning ? "The Bedrock server is stopped safely first and started again afterwards. " : "") +
                   "Your settings, worlds and backups are kept.",
            Icon = TaskDialogIcon.Information,
            Buttons = { update, new TaskDialogButton("Not Now") },
            DefaultButton = update,
        };
        if (Prompt.Show(this, page) != update || _busy) return;

        _appUpdateInstalling = true;
        SetBusy(true);
        RefreshAppUpdate();
        var serverStopped = false;
        string? problem = null;
        try
        {
            Log($"Downloading BDS Manager {release.Text}…");
            using (var cancel = new CancellationTokenSource())
            using (var window = new BackupProgressForm($"Updating BDS Manager to {release.Text}", "Downloading the new version…",
                       "Nothing is changed until the download is complete and has been checked.", _appIcon, cancel.Cancel))
            {
                window.Show(this);
                try { await AppUpdate.DownloadAsync(Http, release, exe, new DownloadSteps(window), cancel.Token); }
                finally { window.Finish(); }
            }
            Log("Downloaded and checked.");

            if (_server.IsRunning)
            {
                if (!await StopServerAsync("Updating BDS Manager"))
                {
                    Log("The update of BDS Manager was postponed.");
                    return;
                }
                serverStopped = true;
            }

            List<string> arguments = [AppUpdate.UpdatedArgument];
            if (serverStopped) arguments.Add(AppUpdate.StartServerArgument);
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
            problem = ex is UnauthorizedAccessException
                ? "BDS Manager can't write to the folder it runs from. Run it as administrator, or download the new version from GitHub yourself (What's New)."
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
                if (serverStopped) StartServer(interactive: false);
            }
        }
        if (_exiting) Close();
        else if (problem != null) Error($"BDS Manager wasn't updated. You still have version {AppUpdate.Current}.\n\n{problem}");
    }

    /// <summary>Shows download progress in the progress window.</summary>
    private sealed class DownloadSteps(IProgress<BackupProgress> window) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            window.Report(new BackupProgress("Downloading the new version", value.BytesRead, value.TotalBytes ?? 0, null));
    }
}
