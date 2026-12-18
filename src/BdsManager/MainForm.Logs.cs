using System.Diagnostics;
using System.Globalization;

namespace BdsManager;

// The Logs page: the player history (see MainForm.PlayerHistory.cs) and the daily log files.
public sealed partial class MainForm
{
    private const int MaxLogLinesShown = 20_000;

    private OrePage _logsTab = null!;
    private readonly OreChoice _logsChoice = new(T("Player history"), T("Log files")) { MinimumSize = new Size(440, 44), Margin = new Padding(3, 3, 3, 12) };
    private readonly OreListView _logDays = new() { Dock = DockStyle.Fill, MultiSelect = false };
    private readonly OreComboBox _logFilterBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, AccessibleName = T("Lines to show") };
    private readonly OreTextBox _logSearchBox = new() { Width = 300, PlaceholderText = T("Search"), AccessibleName = T("Search") };
    private readonly OreButton _logOpenButton = new() { Text = T("Open Log Externally"), AutoSize = true };
    private readonly OreButton _logDeleteButton = new() { Text = T("Delete Log Files"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _logFolderButton = new() { Text = T("Open Log Folder"), AutoSize = true };
    private readonly OreButton _logArchiveButton = new() { Text = T("Open Archived Logs"), AutoSize = true, AccessibleDescription = T("Open the folder with the logs of deleted instances in File Explorer") };
    private readonly OreButton _appLogButton = new()
    {
        Text = T("BDS Manager Logs"), AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(3, 3, 3, 12),
        AccessibleDescription = T("Open the folder with the log of BDS Manager itself in File Explorer"),
    };
    private readonly OreButton _purgeArchiveButton = new()
    {
        Text = T("Purge Archived Logs…"), AutoSize = true, Kind = ButtonKind.Destructive, Anchor = AnchorStyles.Right, Margin = new Padding(3, 3, 3, 12),
        AccessibleDescription = T("Delete the archived logs of all instances, after asking"),
    };
    private readonly OreComboBox _logSourceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 440, Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = T("Log files to show"), Visible = false, Margin = new Padding(3, 0, 3, 8) };
    private IReadOnlyList<LogArchive> _logArchives = []; // in the drop-down, after the current files
    private readonly OreButton _logRefreshButton = new() { Text = T("Refresh"), AutoSize = true };
    private readonly Label _logSummary = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
    private readonly OreComboBox _logKeepBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, AccessibleName = T("How long log files are kept") };
    private string _logSizes = ""; // of the file shown and of all of them
    private readonly ConsoleBox _logFileBox = new() { Dock = DockStyle.Fill };
    private readonly OreCheckBox _logDarkBox = new() { Text = T("Dark console"), AutoSize = true, Switch = true, Anchor = AnchorStyles.Left, Margin = new Padding(16, 5, 3, 3) };
    private readonly OreCheckBox _logNewestBox = new() { Text = T("Newest on top"), AutoSize = true, Switch = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 3, 3) };
    private readonly System.Windows.Forms.Timer _logSearchTimer = new() { Interval = 300 };
    private string[] _logLines = [];
    private bool _fillingLogDays;
    private int _logReading; // the newest request to read a file: an older one that finishes later is ignored

    private OrePage BuildLogsTab()
    {
        _logsTab = new OrePage(T("Logs"), OreIcons.Logs);
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var (history, files) = (BuildHistoryGroup(), BuildLogFilesGroup());
        files.Visible = false;
        body.Controls.Add(history);
        body.Controls.Add(files);
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_logsChoice, 0, 0);
        top.Controls.Add(_appLogButton, 1, 0);
        top.Controls.Add(_purgeArchiveButton, 2, 0);
        _appLogButton.Click += (_, _) => OpenAppLogFolder();
        _purgeArchiveButton.Click += async (_, _) => await PurgeLogArchiveAsync();
        stack.Controls.Add(top, 0, 0);
        stack.Controls.Add(body, 0, 1);
        _logsTab.Controls.Add(stack);

        foreach (var option in _logsChoice.Controls.OfType<RadioButton>())
            option.CheckedChanged += (_, _) =>
            {
                if (!option.Checked) return;
                history.Visible = _logsChoice.SelectedIndex == 0;
                files.Visible = !history.Visible;
                RefreshLogsPage();
            };
        _tabs.SelectedIndexChanged += (_, _) => RefreshLogsPage();
        return _logsTab;
    }

    /// <summary>Shows what there is now, if the page is open.</summary>
    private void RefreshLogsPage()
    {
        if (_tabs.SelectedTab != _logsTab) return;
        _purgeArchiveButton.Enabled = LogArchiveFiles().Count > 0;
        if (_logsChoice.SelectedIndex == 0) RefreshHistory();
        else RefreshLogDays();
    }

    private OreSection BuildLogFilesGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _logFilterBox.Items.AddRange([T("Everything"), T("Server only"), T("Player events"), T("BDS Manager only"), T("Warnings and errors")]); // as LogFilter
        _logFilterBox.SelectedIndex = 0;
        // The filter, a search box that takes the room left, and the folder buttons; "Open Log Externally" under "Archived Logs"
        var top = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2, Margin = new Padding(0, 0, 0, 4) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var c in new Control[] { _logFilterBox, _logFolderButton, _logOpenButton }) c.Anchor = AnchorStyles.Left;
        _logArchiveButton.Anchor = AnchorStyles.Left | AnchorStyles.Right; // as wide as the button under it
        _logSearchBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _logSearchBox.MinimumSize = new Size(240, 0);
        _logOpenButton.Anchor = AnchorStyles.Left | AnchorStyles.Right; // as wide as "Archived Logs"
        top.Controls.Add(_logFilterBox, 0, 0);
        top.Controls.Add(_logSearchBox, 1, 0);
        top.Controls.Add(_logFolderButton, 2, 0);
        top.Controls.Add(_logArchiveButton, 3, 0);
        top.Controls.Add(_logOpenButton, 3, 1);
        _logDeleteButton.Anchor = AnchorStyles.Left | AnchorStyles.Right; // as wide as "Open Log Folder"
        top.Controls.Add(_logDeleteButton, 2, 1);
        _logDeleteButton.Click += async (_, _) => await DeleteSelectedLogAsync();
        var switches = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        switches.Controls.AddRange([_logNewestBox, _logDarkBox]);
        top.Controls.Add(switches, 0, 1);
        top.SetColumnSpan(switches, 2);
        MatchConsoleToTheme();
        _logDarkBox.Checked = _settings.DarkConsole;
        _logDarkBox.CheckedChanged += (_, _) => SetDarkConsole(_logDarkBox.Checked);
        _logNewestBox.Checked = _main.LogNewestFirst;
        _logNewestBox.CheckedChanged += (_, _) =>
        {
            if (_main.LogNewestFirst == _logNewestBox.Checked) return;
            _main.LogNewestFirst = _logNewestBox.Checked;
            SaveSettings();
            ShowLogLines();
        };
        SameHeight(top);
        grid.Controls.Add(top, 0, 0);
        grid.SetColumnSpan(top, 2);
        grid.Controls.Add(_logSourceBox, 0, 1);
        grid.SetColumnSpan(_logSourceBox, 2);
        _logSourceBox.Items.Add(T("Current log files"));
        _logSourceBox.SelectedIndex = 0;
        _logSourceBox.SelectedIndexChanged += (_, _) => { if (!_fillingLogDays) RefreshLogDays(); };
        _logDays.Columns.Add(T("Day"), 110);
        _logDays.Columns.Add(T("Size"), 80);
        grid.Controls.Add(new OreFrame(_logDays), 0, 2);
        grid.Controls.Add(new OreFrame(_logFileBox), 1, 2);
        grid.Controls.Add(_logSummary, 0, 3);
        grid.SetColumnSpan(_logSummary, 2);
        _logKeepBox.Items.AddRange([T("30 days"), T("90 days"), T("1 year"), T("No limit")]); // as HistoryDays
        ShowLogDays();
        _logKeepBox.SelectedIndexChanged += (_, _) => SetLogDays();
        var keep = Row(new Label { Text = T("Keep log files for"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 3, 8, 3) }, _logKeepBox);
        // "Refresh" in the bottom right corner of the box
        var bottom = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        keep.Anchor = AnchorStyles.Left;
        _logRefreshButton.Anchor = AnchorStyles.Right;
        bottom.Controls.Add(keep, 0, 0);
        bottom.Controls.Add(_logRefreshButton, 1, 0);
        grid.Controls.Add(bottom, 0, 4);
        grid.SetColumnSpan(bottom, 2);

        _logDays.SelectedIndexChanged += async (_, _) => { if (!_fillingLogDays && SelectedLog != null) await ReadLogAsync(); };
        _logDays.DoubleClick += (_, _) => OpenLogInWindows();
        _logFilterBox.SelectedIndexChanged += (_, _) => ShowLogLines();
        _logSearchBox.TextChanged += (_, _) => { _logSearchTimer.Stop(); _logSearchTimer.Start(); };
        _logSearchTimer.Tick += (_, _) => { _logSearchTimer.Stop(); For(null, () => ShowLogLines()); };
        _logOpenButton.Click += (_, _) => OpenLogInWindows();
        _logFolderButton.Click += (_, _) => OpenLogsFolder();
        _logArchiveButton.Click += (_, _) => OpenLogArchive();
        _logRefreshButton.Click += (_, _) => RefreshLogDays();
        var group = WithPicture(Group(T("Log files"), grid), OreIcons.Logs);
        group.AutoSize = false; // fills the page
        return group;
    }

    private void ShowLogDays() => _logKeepBox.SelectedIndex = Math.Max(0, Array.IndexOf(HistoryDays, _settings.LogDays));

    private void SetLogDays()
    {
        if (_logKeepBox.SelectedIndex < 0 || HistoryDays[_logKeepBox.SelectedIndex] is var days && days == _settings.LogDays) return;
        var count = 0;
        try { count = _activityLog.OlderThan(days).Count; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (count > 0 && Ask(T($"{count} log file(s) are older than that and will be deleted.\n\nDelete them?"), MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            ShowLogDays();
            return;
        }
        _settings.LogDays = _activityLog.DaysToKeep = _appLog.DaysToKeep = days;
        SaveSettings();
        try { _activityLog.Prune(); _appLog.Prune(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"Older log files could not be deleted: {ex.Message}"); }
        Log((days == 0 ? "Log files are kept without a limit." : $"Log files are kept for {days} days.") + (count > 0 ? $" Deleted {count} older file(s)." : ""));
        RefreshLogsPage();
    }

    private LogDay? SelectedLog => _logDays.SelectedItems.Count > 0 ? (LogDay)_logDays.SelectedItems[0].Tag! : null;

    /// <summary>Opens Data\logs\content\archive, with a folder for each deleted instance whose logs were archived, in File Explorer.</summary>
    private string LogArchiveFolder => Path.Combine(_activityLog.Directory, InstanceLogs.ArchiveFolder);

    /// <summary>The files in the log archive, of all instances.</summary>
    private List<FileInfo> LogArchiveFiles()
    {
        try { return Directory.Exists(LogArchiveFolder) ? [.. new DirectoryInfo(LogArchiveFolder).EnumerateFiles("*", SearchOption.AllDirectories)] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Deletes the archived logs of all instances, after asking. The log files and the player history stay.</summary>
    private async Task PurgeLogArchiveAsync()
    {
        var files = LogArchiveFiles();
        if (files.Count == 0)
        {
            RefreshLogsPage();
            return;
        }
        var folder = LogArchiveFolder;
        var instances = Directory.GetDirectories(folder).Length;
        var size = SystemSummary.FormatBytes(files.Sum(f => f.Length));
        var count = files.Count;
        var bin = HasRecycleBin(folder);
        var purge = new TaskDialogButton(T("Purge Archived Logs"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Logs"),
            Heading = T("Purge the archived logs of all instances?"),
            Text = T($"The log archive has {count} file(s) of {instances} instance(s), {size} in all:\n{folder}") + "\n\n" +
                   (bin ? T("They are moved to the Recycle Bin.") : T("They are deleted for good: this drive has no Recycle Bin.")) + " " +
                   T("The current log files and the player history are kept."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { purge, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel, // only on purpose
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, general: true) != purge) return;
        try
        {
            await Task.Run(() =>
            {
                if (bin) RecycleBin.Delete(folder, isFolder: true);
                else Directory.Delete(folder, recursive: true);
            });
            Log($"Purged the archived logs of all instances: {count} file(s), {size}{(bin ? ", moved to the Recycle Bin" : "")}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log($"The archived logs could not all be purged: {ex.Message}");
            Error(T($"The archived logs could not all be purged.\n\n{ex.Message}"));
        }
        if (_logSourceBox.SelectedIndex > 0) _logSourceBox.SelectedIndex = 0; // an archive that was shown is gone
        RefreshLogsPage();
    }

    /// <summary>Deletes the log file of the day that is selected in the list, after asking.</summary>
    private async Task DeleteSelectedLogAsync()
    {
        if (SelectedLog is not { } log) return;
        var day = log.Day == DateTime.Today ? T("today") : log.Day.ToString("yyyy-MM-dd");
        var size = FormatSize(log.Size);
        var path = log.Path;
        var bin = HasRecycleBin(path);
        // Where there is a Recycle Bin, a tick chooses to pass it by: ticked unless it was taken away the last time.
        var forGood = bin ? new TaskDialogVerificationCheckBox(T("Delete for good, without the Recycle Bin")) { Checked = _main.LogDeleteForGood } : null;
        var delete = new TaskDialogButton(T("Delete Log Files"));
        var page = new TaskDialogPage
        {
            Caption = T("BDS Manager: Logs"),
            Heading = T($"Delete the log of {day}?"),
            Text = T($"This clears everything logged on that day ({size}):\n{path}") + "\n\n" +
                   (bin ? "" : T("It is deleted for good: this drive has no Recycle Bin.") + " ") +
                   T("The logs of other days and the player history are kept."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { delete, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel, // only on purpose
            AllowCancel = true,
            Verification = forGood,
        };
        if (Prompt.Show(this, page, general: true) != delete) return;
        if (forGood != null)
        {
            bin = !forGood.Checked;
            if (_main.LogDeleteForGood != forGood.Checked)
            {
                _main.LogDeleteForGood = forGood.Checked;
                SaveSettings();
            }
        }
        try
        {
            // Today's file is open for writing: it is closed first, and a new one starts with the next line.
            await Task.Run(() => _activityLog.WhileClosed(() =>
            {
                if (bin) RecycleBin.Delete(path, isFolder: false);
                else File.Delete(path);
            }));
            Log($"Deleted the log file {Path.GetFileName(path)} ({size}){(bin ? ", moved to the Recycle Bin" : "")}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log($"The log file {Path.GetFileName(path)} could not be deleted: {ex.Message}");
            Error(T($"The log file could not be deleted.\n\n{ex.Message}"));
        }
        RefreshLogsPage();
    }

    /// <summary>Opens logs\BDS-Manager logs, the log of BDS Manager itself, in File Explorer.</summary>
    private void OpenAppLogFolder()
    {
        Directory.CreateDirectory(_appLog.Directory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_appLog.Directory}\"") { UseShellExecute = true })?.Dispose();
    }

    private void OpenLogArchive()
    {
        var folder = Path.Combine(_activityLog.Directory, InstanceLogs.ArchiveFolder);
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
    }

    /// <summary>The folder whose files are listed: the current ones, or those of an archived instance or one of its worlds.</summary>
    private string ShownLogFolder => _logSourceBox.SelectedIndex is > 0 and var i && i <= _logArchives.Count ? _logArchives[i - 1].Folder : _activityLog.Directory;

    /// <summary>Fills the drop-down with the archives there are now, keeping the one shown. It is hidden while there are none.</summary>
    private void ListLogArchives()
    {
        var shown = ShownLogFolder;
        IReadOnlyList<LogArchive> archives = [];
        try { archives = InstanceLogs.Archives(_activityLog.Directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"The archived logs could not be listed: {ex.Message}"); }
        if (archives.SequenceEqual(_logArchives)) return;
        _fillingLogDays = true;
        _logArchives = archives;
        _logSourceBox.Items.Clear();
        _logSourceBox.Items.Add(T("Current log files"));
        foreach (var archive in archives)
        {
            var name = archive.Instance + (archive.World == null ? "" : "  ·  " + archive.World);
            _logSourceBox.Items.Add(T($"Archive: {name}") + ArchiveDetails(archive.Folder));
        }
        _logSourceBox.SelectedIndex = archives.ToList().FindIndex(a => a.Folder.Equals(shown, StringComparison.OrdinalIgnoreCase)) + 1;
        _logSourceBox.Visible = archives.Count > 0;
        _fillingLogDays = false;
    }

    /// <summary>When an archive was made and which days it has, to tell archives apart in the drop-down; empty if that can't be read.</summary>
    private static string ArchiveDetails(string folder)
    {
        try
        {
            var days = LogFiles.List(folder).Select(d => d.Day).Order().ToList();
            if (days.Count == 0) return "";
            var when = Directory.GetCreationTime(folder).ToString("yyyy-MM-dd HH:mm");
            var (first, last) = (days[0].ToString("yyyy-MM-dd"), days[^1].ToString("yyyy-MM-dd"));
            return "  ·  " + T($"archived {when}") + "  ·  " + (days.Count == 1 ? T($"log of {first}") : T($"logs from {first} to {last}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Lists the days there are files for, keeping the one that is shown; the newest one at first.</summary>
    private async void RefreshLogDays()
    {
        ListLogArchives();
        var shown = SelectedLog?.Day;
        IReadOnlyList<LogDay> days = [];
        try { days = LogFiles.List(ShownLogFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"The log files could not be listed: {ex.Message}"); }
        _fillingLogDays = true;
        _logDays.BeginUpdate();
        _logDays.Items.Clear();
        foreach (var day in days)
        {
            var text = day.Day == DateTime.Today ? T("Today") : day.Day.ToString("d", CultureInfo.CurrentCulture);
            _logDays.Items.Add(new ListViewItem([text, FormatSize(day.Size)]) { Tag = day });
        }
        var row = days.ToList().FindIndex(d => d.Day == shown);
        if (days.Count > 0) _logDays.Items[Math.Max(0, row)].Selected = true;
        _logDays.FitColumns();
        _logDays.EndUpdate();
        _fillingLogDays = false;
        var (files, total) = (days.Count, FormatSize(days.Sum(d => d.Size)));
        _logSizes = files == 0 ? "" : T($"all {files} log file(s): {total}");
        await ReadLogAsync(); // today's newest lines are the interesting ones
    }

    private async Task ReadLogAsync()
    {
        var reading = ++_logReading;
        _logOpenButton.Enabled = _logDeleteButton.Enabled = SelectedLog != null;
        string[] lines = [];
        string? problem = null;
        if (SelectedLog is { } log)
        {
            try { lines = await Task.Run(() => LogFiles.Read(log.Path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }
        }
        if (reading != _logReading || IsDisposed) return;
        _logLines = lines;
        ShowLogLines();
        if (problem != null) _logSummary.Text = problem;
    }

    /// <summary>Shows the lines chosen with the drop-down and the search box.</summary>
    private void ShowLogLines()
    {
        var lines = LogFiles.Filter(_logLines, (LogFilter)Math.Max(0, _logFilterBox.SelectedIndex), _logSearchBox.Text.Trim()).ToList();
        var shown = lines.Count > MaxLogLinesShown ? lines[^MaxLogLinesShown..] : lines;
        // The newest lines are always in view: at the end, or at the top if they come first.
        var newestFirst = _main.LogNewestFirst;
        _logFileBox.ShowAll(string.Join("\n", newestFirst ? shown.AsEnumerable().Reverse() : shown), toEnd: !newestFirst);
        var size = FormatSize(SelectedLog?.Size ?? 0);
        _logSummary.Text = (lines.Count == _logLines.Length ? T($"{lines.Count} line(s)") : T($"{lines.Count} of {_logLines.Length} lines")) +
            (shown.Count < lines.Count ? " · " + T($"the last {MaxLogLinesShown} are shown, Open in Windows has them all") : "") +
            (SelectedLog != null ? " · " + T($"this file: {size}") : "") + (_logSizes.Length > 0 ? " · " + _logSizes : "");
    }

    /// <summary>Opens the file in the program Windows uses for .log files.</summary>
    private void OpenLogInWindows()
    {
        if (SelectedLog is not { } log) return;
        try { Process.Start(new ProcessStartInfo(log.Path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { Error(T($"Windows could not open the file.\n\n{ex.Message}")); }
    }
}
