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
    private readonly OreTextBox _logSearchBox = new() { Width = 170, PlaceholderText = T("Search"), AccessibleName = T("Search") };
    private readonly OreButton _logOpenButton = new() { Text = T("Open in Windows"), AutoSize = true };
    private readonly OreButton _logFolderButton = new() { Text = T("Open Folder"), AutoSize = true };
    private readonly OreButton _logArchiveButton = new() { Text = T("Archived Logs"), AutoSize = true, AccessibleDescription = T("Open the folder with the logs of deleted instances in File Explorer") };
    private readonly OreComboBox _logSourceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 440, AccessibleName = T("Log files to show"), Visible = false, Margin = new Padding(3, 0, 3, 8) };
    private IReadOnlyList<LogArchive> _logArchives = []; // in the drop-down, after the current files
    private readonly OreButton _logRefreshButton = new() { Text = T("Refresh"), AutoSize = true };
    private readonly Label _logSummary = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
    private readonly OreComboBox _logKeepBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, AccessibleName = T("How long log files are kept") };
    private string _logSizes = ""; // of the file shown and of all of them
    private readonly TextBox _logFileBox = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 10f),
        BorderStyle = BorderStyle.None,
    };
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
        stack.Controls.Add(_logsChoice, 0, 0);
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
        _logFilterBox.Items.AddRange([T("Everything"), T("Server only"), T("BDS Manager only"), T("Warnings and errors")]); // as LogFilter
        _logFilterBox.SelectedIndex = 0;
        var top = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
        foreach (var c in new Control[] { _logFilterBox, _logSearchBox, _logOpenButton, _logFolderButton, _logArchiveButton, _logRefreshButton })
        {
            c.Anchor = AnchorStyles.Left; // centred on the line
            top.Controls.Add(c);
        }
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
        grid.Controls.Add(keep, 0, 4);
        grid.SetColumnSpan(keep, 2);

        _logDays.SelectedIndexChanged += async (_, _) => { if (!_fillingLogDays && SelectedLog != null) await ReadLogAsync(toEnd: false); };
        _logDays.DoubleClick += (_, _) => OpenLogInWindows();
        _logFilterBox.SelectedIndexChanged += (_, _) => ShowLogLines(toEnd: false);
        _logSearchBox.TextChanged += (_, _) => { _logSearchTimer.Stop(); _logSearchTimer.Start(); };
        _logSearchTimer.Tick += (_, _) => { _logSearchTimer.Stop(); For(null, () => ShowLogLines(toEnd: false)); };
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
        _settings.LogDays = _activityLog.DaysToKeep = days;
        SaveSettings();
        try { _activityLog.Prune(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"Older log files could not be deleted: {ex.Message}"); }
        Log((days == 0 ? "Log files are kept without a limit." : $"Log files are kept for {days} days.") + (count > 0 ? $" Deleted {count} older file(s)." : ""));
        RefreshLogsPage();
    }

    private LogDay? SelectedLog => _logDays.SelectedItems.Count > 0 ? (LogDay)_logDays.SelectedItems[0].Tag! : null;

    /// <summary>Opens Data\logs\archive, with a folder for each deleted instance whose logs were archived, in File Explorer.</summary>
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
            _logSourceBox.Items.Add(T($"Archive: {name}"));
        }
        _logSourceBox.SelectedIndex = archives.ToList().FindIndex(a => a.Folder.Equals(shown, StringComparison.OrdinalIgnoreCase)) + 1;
        _logSourceBox.Visible = archives.Count > 0;
        _fillingLogDays = false;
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
        await ReadLogAsync(toEnd: SelectedLog?.Day == DateTime.Today); // today's newest lines are the interesting ones
    }

    private async Task ReadLogAsync(bool toEnd)
    {
        var reading = ++_logReading;
        _logOpenButton.Enabled = SelectedLog != null;
        string[] lines = [];
        string? problem = null;
        if (SelectedLog is { } log)
        {
            try { lines = await Task.Run(() => LogFiles.Read(log.Path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }
        }
        if (reading != _logReading || IsDisposed) return;
        _logLines = lines;
        ShowLogLines(toEnd);
        if (problem != null) _logSummary.Text = problem;
    }

    /// <summary>Shows the lines chosen with the drop-down and the search box.</summary>
    private void ShowLogLines(bool toEnd)
    {
        var lines = LogFiles.Filter(_logLines, (LogFilter)Math.Max(0, _logFilterBox.SelectedIndex), _logSearchBox.Text.Trim()).ToList();
        var shown = lines.Count > MaxLogLinesShown ? lines[^MaxLogLinesShown..] : lines;
        _logFileBox.Text = string.Join(Environment.NewLine, shown);
        _logFileBox.SelectionStart = toEnd ? _logFileBox.TextLength : 0;
        _logFileBox.ScrollToCaret();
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
