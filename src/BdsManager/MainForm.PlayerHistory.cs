using System.Globalization;
using System.Text;

namespace BdsManager;

// "Player history" on the Logs page: every visit of a player to the server of the open instance.
public sealed partial class MainForm
{
    private const int MaxVisitsShown = 1000;
    private static readonly int[] HistoryDays = [30, 90, 365, 0]; // in the order of the drop-down; 0 is without a limit

    private readonly OreComboBox _historyPlayerBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = T("Player") };
    private readonly OreComboBox _historyWorldBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = T("World") };
    private readonly OreButton _historyExportButton = new() { Text = T("Export…"), AutoSize = true };
    private readonly OreButton _historyClearButton = new() { Text = T("Clear History…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreListView _historyList = new() { Dock = DockStyle.Fill };
    private readonly Label _historySummary = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 8) };
    private readonly OreCheckBox _historySwitch = new() { Text = T("Keep a history of player logs for"), AutoSize = true, Switch = true };
    private readonly OreComboBox _historyDaysBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, AccessibleName = T("How long visits are kept") };
    private readonly System.Windows.Forms.Timer _historyTimer = new() { Interval = 60_000 };
    private bool _fillingHistory;

    private sealed record HistoryPlayer(string? Xuid, string Name) { public override string ToString() => Name; }
    private sealed record HistoryWorld(string? World, string Name) { public override string ToString() => Name; }

    private OreSection BuildHistoryGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _historyWorldBox.Margin = new Padding(10, 3, 10, 3);
        grid.Controls.Add(Row(_historyPlayerBox, _historyWorldBox, _historyExportButton, _historyClearButton), 0, 0);
        foreach (var title in new[] { T("Player"), T("World"), T("Joined"), T("Left"), T("Time online") }) _historyList.Columns.Add(title, 150);
        grid.Controls.Add(new OreFrame(_historyList), 0, 1);
        grid.Controls.Add(_historySummary, 0, 2);
        grid.Controls.Add(Row(_historySwitch, _historyDaysBox), 0, 3);
        _historyDaysBox.Items.AddRange([T("30 days"), T("90 days"), T("1 year"), T("No limit")]); // as HistoryDays
        ShowHistorySettings();

        _historyPlayerBox.SelectedIndexChanged += (_, _) => { if (!_fillingHistory) FillHistoryList(); };
        _historyWorldBox.SelectedIndexChanged += (_, _) => { if (!_fillingHistory) FillHistoryList(); };
        _historyExportButton.Click += (_, _) => ExportHistory();
        _historyClearButton.Click += (_, _) => ClearHistory();
        _historySwitch.CheckedChanged += (_, _) => SetKeepHistory(_historySwitch.Checked);
        _historyDaysBox.SelectedIndexChanged += (_, _) => SetHistoryDays();
        _historyTimer.Tick += (_, _) => For(null, () =>
        {
            foreach (var run in _runs.Values) run.History?.StillOnline(DateTime.UtcNow);
            ReportHistoryProblem();
            if (_historyList.SelectedItems.Count == 0) RefreshHistoryIfShown(); // the time of those online
        });
        _historyTimer.Start();
        var group = WithPicture(Group(T("Player history"), grid), OreIcons.Players);
        group.AutoSize = false; // fills the page
        return group;
    }

    private void ShowHistorySettings()
    {
        if (Elsewhere) return;
        var showing = _showingInstance;
        _showingInstance = true;
        _historySwitch.Checked = _settings.KeepPlayerHistory;
        _historyDaysBox.SelectedIndex = Math.Max(0, Array.IndexOf(HistoryDays, _settings.PlayerHistoryDays));
        _historyDaysBox.Enabled = _settings.KeepPlayerHistory;
        _showingInstance = showing;
    }

    // ───────────────────────────── Following the visits ─────────────────────────────

    /// <summary>Reads the history of the instance that is open now.</summary>
    private void OpenHistory()
    {
        if (_history == null && _settings.CurrentInstance != null)
        {
            _history = new PlayerHistory(ServerDataDirectory, DateTime.UtcNow, _settings.PlayerHistoryDays);
            _historyProblemLogged = false;
        }
        ReportHistoryProblem();
        ShowHistorySettings();
        RefreshHistoryIfShown();
    }

    private void ReportHistoryProblem()
    {
        if (_history?.Problem is not { } problem || _historyProblemLogged) return;
        _historyProblemLogged = true;
        Log($"The player history could not be read or saved completely: {problem}");
    }

    private void NoteVisit(string line)
    {
        if (_history is not { } history || PlayerLists.ParsePlayerLine(line) is not { } player) return;
        if (line.Contains("disconnected", StringComparison.OrdinalIgnoreCase)) history.Left(player.Xuid, DateTime.UtcNow);
        else if (_settings.KeepPlayerHistory) history.Joined(player.Xuid, player.Name, RunningWorldName() ?? "", DateTime.UtcNow);
        ReportHistoryProblem();
        RefreshHistoryIfShown();
    }

    /// <summary>The server stopped: nobody can be on it any more.</summary>
    private void EndVisits()
    {
        _history?.EveryoneLeft(DateTime.UtcNow);
        RefreshHistoryIfShown();
    }

    /// <summary>Once, with the first version that has a history: fills it from the log files of the last 30 days.</summary>
    private async Task FillHistoryFromLogsAsync()
    {
        if (_settings.PlayerHistoryFromLogs) return;
        var until = DateTime.Now; // from now on the visits are followed anyway
        var instances = AllInstances.ToList();
        var folder = _activityLog.Directory;
        try
        {
            var found = await Task.Run(() =>
            {
                var visits = LogFiles.Visits(LogFiles.List(folder).Reverse().Select(d => (d.Day, (IEnumerable<string>)LogFiles.Read(d.Path))), until);
                var worlds = instances.Select(i => WorldFolders(i.Folder)).ToList();
                return instances.Select((_, i) => LogFiles.Of(i, visits, worlds)).ToList();
            });
            var added = 0;
            for (var i = 0; i < instances.Count; i++)
            {
                if (found[i].Count == 0 || !AllInstances.Contains(instances[i])) continue;
                var history = instances[i] == _settings.CurrentInstance ? _history : new PlayerHistory(Store.FolderOf(instances[i]), DateTime.UtcNow, 0);
                added += history?.Import(found[i]) ?? 0;
            }
            _settings.PlayerHistoryFromLogs = true;
            SaveSettings();
            if (added == 0) return;
            Log($"The player history on the Logs page begins with {added} visit(s) found in the log files.");
            HistoryChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"The log files could not be read for the player history: {ex.Message}"); }

        static IReadOnlyCollection<string> WorldFolders(string server) =>
            Path.Combine(server, "worlds") is var worlds && Directory.Exists(worlds) ? [.. new DirectoryInfo(worlds).GetDirectories().Select(w => w.Name)] : [];
    }

    // ───────────────────────────── The list ─────────────────────────────

    private void RefreshHistoryIfShown()
    {
        if (!Elsewhere && _tabs.SelectedTab == _logsTab && _logsChoice.SelectedIndex == 0) RefreshHistory();
    }

    private void HistoryChanged()
    {
        ReportHistoryProblem();
        RefreshHistoryIfShown();
        ReloadPlayersPanel(); // it shows when they were last on
    }

    private void RefreshHistory()
    {
        var player = _historyPlayerBox.SelectedItem as HistoryPlayer;
        ShowHistoryOf(player?.Xuid, player?.Name, (_historyWorldBox.SelectedItem as HistoryWorld)?.World);
    }

    private void ShowHistoryOf(string? player, string? name, string? world)
    {
        var visits = _history?.Visits ?? [];
        _fillingHistory = true;
        // By their newest name: a player can change it.
        var players = visits.GroupBy(v => v.Xuid).Select(g => new HistoryPlayer(g.Key, g.First().Name)).ToList();
        if (player != null && players.All(p => p.Xuid != player)) players.Add(new HistoryPlayer(player, name ?? player));
        Fill(_historyPlayerBox, players.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Prepend(new HistoryPlayer(null, T("All players"))), p => p.Xuid == player);
        Fill(_historyWorldBox, visits.Select(v => v.World).Where(w => w.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(w => new HistoryWorld(w, w)).Prepend(new HistoryWorld(null, T("All worlds"))), w => w.World == world);
        _fillingHistory = false;
        FillHistoryList();

        static void Fill<TItem>(OreComboBox box, IEnumerable<TItem> items, Predicate<TItem> selected) where TItem : class
        {
            if (box.DroppedDown) return; // someone is choosing
            var all = items.ToList();
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.AddRange([.. all]);
            box.SelectedIndex = Math.Max(0, all.FindIndex(selected));
            box.EndUpdate();
        }
    }

    /// <summary>The visits chosen with the two drop-downs, the newest first.</summary>
    private List<Visit> ChosenVisits()
    {
        var player = (_historyPlayerBox.SelectedItem as HistoryPlayer)?.Xuid;
        var world = (_historyWorldBox.SelectedItem as HistoryWorld)?.World;
        return [.. (_history?.Visits ?? []).Where(v => (player == null || v.Xuid == player) && (world == null || v.World == world))];
    }

    private void FillHistoryList()
    {
        var now = DateTime.UtcNow;
        var visits = ChosenVisits();
        _historyList.BeginUpdate();
        _historyList.Items.Clear();
        foreach (var v in visits.Take(MaxVisitsShown))
        {
            var item = new ListViewItem([v.Name, v.World.Length > 0 ? v.World : "—", LocalTime(v.Joined),
                v.Left is { } left ? LocalTime(left) : T("Online now"), SystemSummary.FormatDuration(v.Length(now))]) { UseItemStyleForSubItems = false };
            foreach (ListViewItem.ListViewSubItem cell in item.SubItems) cell.ForeColor = Ore.Text;
            if (v.Left == null) item.SubItems[3].ForeColor = Ore.Green;
            _historyList.Items.Add(item);
        }
        _historyList.FitColumns();
        _historyList.EndUpdate();

        var (count, players) = (visits.Count, visits.Select(v => v.Xuid).Distinct().Count());
        var total = SystemSummary.FormatDuration(visits.Aggregate(TimeSpan.Zero, (sum, v) => sum + v.Length(now)));
        _historySummary.Text = _history == null ? T("No instance is open")
            : count > 0 ? T($"{count} visit(s) · {players} player(s) · {total} in all") + (count > MaxVisitsShown ? " · " + T($"the newest {MaxVisitsShown} are shown") : "")
            : _settings.KeepPlayerHistory ? T("No player data yet. They appear here once players join the server while BDS Manager runs it.")
            : T("No visits: the history is turned off.");
        _historyExportButton.Enabled = count > 0;
        _historyClearButton.Enabled = _history?.Visits.Any(v => v.Left != null) == true;
        _historySwitch.Enabled = _history != null;
        _historyDaysBox.Enabled = _history != null && _settings.KeepPlayerHistory;
    }

    private static string LocalTime(DateTime utc) => utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    // ───────────────────────────── Settings, Clear History and Export ─────────────────────────────

    private void SetKeepHistory(bool on)
    {
        if (_showingInstance || _settings.KeepPlayerHistory == on) return;
        _settings.KeepPlayerHistory = on;
        SaveSettings();
        Log(on ? "The history of players is on." : "The history of players is off. The visits in it stay until you clear them.");
        if (!on) _history?.EveryoneLeft(DateTime.UtcNow);
        else if (_server.IsRunning)
            foreach (var (xuid, name) in _players.OnlinePlayers) _history?.Joined(xuid, name, RunningWorldName() ?? "", DateTime.UtcNow);
        HistoryChanged();
    }

    private void SetHistoryDays()
    {
        if (_showingInstance || _historyDaysBox.SelectedIndex < 0) return;
        var days = HistoryDays[_historyDaysBox.SelectedIndex];
        if (days == _settings.PlayerHistoryDays) return;
        var count = _history?.OlderThan(DateTime.UtcNow, days) ?? 0;
        if (count > 0 && Ask(T($"{count} visit(s) are older than that and will be deleted.\n\nDelete them?"), MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            ShowHistorySettings();
            return;
        }
        _settings.PlayerHistoryDays = days;
        SaveSettings();
        _history?.Prune(DateTime.UtcNow, days);
        Log((days == 0 ? "The history of players is kept without a limit." : $"The history of players is kept for {days} days.") +
            (count > 0 ? $" Deleted {count} older visit(s)." : ""));
        HistoryChanged();
    }

    private void ClearHistory()
    {
        if (_history == null || _settings.CurrentInstance is not { Name: var name }) return;
        if (Ask(T($"This deletes the whole player history of \"{name}\", for every player and world. It can't be undone.\n\nDelete it?"), MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _history?.Clear();
        Log($"Cleared the player history of \"{name}\".");
        HistoryChanged();
    }

    private void ExportHistory()
    {
        string target;
        using (var dialog = new SaveFileDialog
        {
            Title = T("Export Player History"),
            Filter = T("Spreadsheet (*.csv)|*.csv"),
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"BDS player history {DateTime.Now:yyyy-MM-dd}.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            target = dialog.FileName;
        }
        var visits = ChosenVisits();
        try
        {
            var separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator is [var one] ? one : ','; // the one Excel expects here
            File.WriteAllText(target, PlayerHistory.Csv(visits, DateTime.UtcNow, separator), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Log($"Exported {visits.Count} visit(s) to {target}.");
            _historySummary.Text = T($"Exported {visits.Count} visit(s) to {target}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(T($"The player history could not be exported.\n\n{ex.Message}")); }
    }

    // ───────────────────────────── For the Permissions page ─────────────────────────────

    IReadOnlyDictionary<string, PlayerTimes> IPlayerListHost.PlayerTimes() => _history?.Times(DateTime.UtcNow) ?? new Dictionary<string, PlayerTimes>();

    void IPlayerListHost.ShowHistory(string xuid, string name)
    {
        _tabs.SelectedTab = _logsTab;
        if (_tabs.SelectedTab != _logsTab) return; // changes that aren't applied yet kept the page open
        _logsChoice.SelectedIndex = 0;
        ShowHistoryOf(xuid, name, null);
    }
}
