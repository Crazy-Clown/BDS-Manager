namespace BdsManager;

// The Server Metrics page. It is off until the user turns it on with the switch. Then: on top all servers together and this PC, below it a section for each instance in its colour.
// Those begin paused, and are paused while their server is stopped: what is paused isn't measured.
public sealed partial class MainForm
{
    private static readonly TimeSpan MetricsEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StorageEvery = TimeSpan.FromMinutes(5);

    private readonly MetricHistory _metrics = new(); // of all servers together
    private readonly MetricReader _metricReader = new();
    private readonly System.Windows.Forms.Timer _metricsTimer = new() { Interval = (int)MetricsEvery.TotalMilliseconds };
    private readonly TableLayoutPanel _metricSections = new() { ColumnCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
    private readonly OreCheckBox _metricsOnBox = KeepRunningSwitch(T("Server Metrics on"));
    private MetricsPanel? _metricsPanel;
    private OreSection? _metricsAll;
    private OrePage? _metricsTab;
    private List<(Instance Instance, string Name, int? Colour)> _metricsShown = [];
    private bool _readingStorage;

    private OrePage BuildMetricsTab()
    {
        _metricsPanel = new MetricsPanel(_metrics, MetricsEvery, _main.PausedMetrics, T("All Instances"));
        _metricsPanel.Show(true, null, null);
        _metricsPanel.PauseChanged += (_, _) =>
        {
            _main.PausedMetrics = [.. _metricsPanel.Paused];
            SaveSettings();
            ShowPerformance(); // the storage may be out of date
        };
        _metricsPanel.AllClicked += () =>
        {
            var pause = AnyFollowed;
            foreach (var instance in AllInstances) RunOf(instance).MetricsPanel?.SetAllPaused(pause);
            ShowPerformance();
        };
        _metricSections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _metricsAll = WithPicture(Group(T("All Instances"), _metricsPanel), OreIcons.Performance);
        var about = PlainLabel(T("Shows how busy your servers and this PC are, with graphs of the last 10 minutes. While it is off, nothing is measured."));
        about.ForeColor = Ore.Muted;
        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(Row(_metricsOnBox));
        grid.Controls.Add(about);
        grid.SizeChanged += (_, _) => about.MaximumSize = new Size(Math.Max(100, grid.ClientSize.Width - 12), 0);
        _metricsTab = TabWith(T("Server Metrics"), OreIcons.Performance, WithPicture(Group(T("Server Metrics"), grid), OreIcons.Settings), _metricsAll, _metricSections);
        BuildMetricSections();
        _metricsTimer.Tick += (_, _) => For(null, MeasurePerformance);
        _metricsOnBox.Checked = _main.MetricsOn;
        _metricsOnBox.CheckedChanged += (_, _) => For(null, () =>
        {
            _main.MetricsOn = _metricsOnBox.Checked;
            SaveSettings();
            Log(_main.MetricsOn ? "Server Metrics is on." : "Server Metrics is off: nothing is measured.");
            ApplyMetricsOn();
        });
        ApplyMetricsOn();
        _tabs.SelectedIndexChanged += (_, _) => ShowPerformance();
        return _metricsTab;
    }

    private void ApplyMetricsOn()
    {
        _metricsTimer.Enabled = _metricsAll!.Visible = _metricSections.Visible = _main.MetricsOn;
        ShowPerformance();
    }

    /// <summary>The user follows something of an instance.</summary>
    private bool AnyFollowed => AllInstances.Any(i => RunOf(i).MetricsPanel is { } panel && panel.Paused.Count() < MetricsPanel.Cards.Count);

    /// <summary>Gives every instance a section. Nothing happens if they are all there, with the right name and colour.</summary>
    private void BuildMetricSections()
    {
        var wanted = AllInstances.Select(i => (i, i.Name, i.Colour)).ToList();
        if (_metricsTab == null || wanted.SequenceEqual(_metricsShown)) return;
        _metricsShown = wanted;
        _metricSections.SuspendLayout();
        _metricSections.Controls.Clear();
        _metricSections.RowStyles.Clear();
        foreach (var instance in AllInstances)
        {
            var section = RunOf(instance).MetricsSection ??= MakeMetricSection(RunOf(instance));
            section.Text = RunOf(instance).MetricsPanel!.About = instance.Name;
            section.Mark = InstanceColours.Of(instance);
            _metricSections.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _metricSections.Controls.Add(section);
        }
        _metricSections.ResumeLayout(performLayout: true);
        ShowPerformance();
    }

    private OreSection MakeMetricSection(InstanceRun run) => For(run, () =>
    {
        // Saved is what is followed, so a new instance begins with everything paused.
        var panel = new MetricsPanel(run.Metrics, MetricsEvery, MetricsPanel.Cards.Except(_settings.FollowedMetrics), HereName) { WholePc = false };
        panel.PauseChanged += (_, _) => For(run, () =>
        {
            _settings.FollowedMetrics = [.. MetricsPanel.Cards.Except(panel.Paused)];
            SaveSettings();
            For(null, ShowPerformance);
        });
        panel.AllClicked += () => panel.SetAllPaused(panel.Paused.Count() < MetricsPanel.Cards.Count);
        var section = Group("", panel);
        section.MakeCollapsible();
        section.Collapsed = _settings.MetricsFolded;
        section.CollapsedChanged += (_, _) => For(run, () =>
        {
            _settings.MetricsFolded = section.Collapsed;
            SaveSettings();
            if (!section.Collapsed) BeginInvoke(() => ShowWhole(section));
            For(null, ShowPerformance);
        });
        FitToScreen(section);
        run.MetricsPanel = panel;
        return section;
    });

    private void MeasurePerformance()
    {
        bool AllNeeds(string card) => _metricsPanel?.IsPaused(card) == false;
        var now = DateTime.Now;
        var pc = _metricReader.Pc();
        double? cpus = 0, memories = 0;
        var players = 0;
        foreach (var instance in AllInstances)
        {
            var run = RunOf(instance);
            // A server started outside BDS Manager is measured too, but who is online there isn't known.
            var process = run.Server.ProcessId ?? run.External?.Id;
            if (process == null)
            {
                run.MetricReader.Server(null);
                continue;
            }
            bool Follows(string card) => run.MetricsPanel?.IsPaused(card) == false;
            var needed = AllNeeds(MetricsPanel.Cpu) || AllNeeds(MetricsPanel.Memory) || Follows(MetricsPanel.Cpu) || Follows(MetricsPanel.Memory);
            var (cpu, memory) = run.MetricReader.Server(needed ? process : null);
            if (cpu is { } c) cpus += c;
            if (memory is { } m) memories += m;
            var online = run.Server.IsRunning ? run.Players.OnlineCount : (int?)null;
            players += online ?? 0;
            if (run.MetricsPanel is { } panel && panel.Paused.Count() < MetricsPanel.Cards.Count)
                run.Metrics.Add(new MetricSample(now, Follows(MetricsPanel.Cpu) ? cpu : null, Follows(MetricsPanel.Memory) ? memory : null,
                    Follows(MetricsPanel.Players) ? online : null, null)); // the whole PC is only in the section of all
        }
        _metrics.Add(new MetricSample(now, AllNeeds(MetricsPanel.Cpu) ? cpus : null, AllNeeds(MetricsPanel.Memory) ? memories : null,
            AllNeeds(MetricsPanel.Players) ? players : null, AllNeeds(MetricsPanel.Cpu) ? pc : null));
        ShowPerformance();
    }

    private bool MetricsVisible => _main.MetricsOn && _metricsTab != null && _tabs.SelectedTab == _metricsTab && Visible && WindowState != FormWindowState.Minimized;

    private void ShowPerformance()
    {
        if (!MetricsVisible || _metricsPanel is not { } all) return;
        int? most = null;
        var running = 0;
        foreach (var instance in AllInstances)
        {
            var run = RunOf(instance);
            if (run.MetricsPanel is not { } panel) continue;
            var runs = run.Server.IsRunning || run.External != null;
            var max = For(run, MaxPlayers);
            if (runs) (running, most) = (running + 1, (most ?? 0) + (max ?? 0));
            panel.Show(runs, max, run.Storage?.Use);
            var none = panel.Paused.Count() == MetricsPanel.Cards.Count;
            panel.SetBar(runs ? none ? T("Resume All") : T("Pause All") : null,
                !runs ? T("Paused while the server is stopped.") : none ? T("Paused. Resume what you want to follow.") : "");
            var latest = run.Metrics.Latest;
            var parts = new List<string>();
            if (latest?.ServerCpu is { } cpu) parts.Add($"{T("Processor")}: {cpu:0} %");
            if (latest?.ServerMemory is { } memory) parts.Add($"{T("Memory")}: {SystemSummary.FormatBytes((long)memory)}");
            run.MetricsSection!.SetSummary(!runs ? T("Stopped") : none ? T("Paused") : string.Join("  ·  ", parts), runs && !none ? Ore.Green : Ore.Muted);
        }
        var count = AllInstances.Count;
        _metricsAll?.SetBeside(count == 0 ? "" : T($"{running} of {count} running"), running > 0 ? Ore.Green : Ore.Muted);
        var known = AllInstances.Select(i => RunOf(i).Storage?.Use).OfType<StorageUse>().ToList();
        var sum = known.Count == 0 || AllInstances.Any(i => RunOf(i).Storage == null && Directory.Exists(i.Folder)) ? null
            : known.MinBy(u => u.DriveSize > 0 ? (double)u.DriveFree / u.DriveSize : 1)! with { // the fullest drive, if there are several
                Worlds = known.Sum(u => u.Worlds), Backups = known.Sum(u => u.Backups), Server = known.Sum(u => u.Server) };
        all.Show(true, most, sum);
        all.SetBar(count == 0 ? null : AnyFollowed ? T("Pause All Instances") : T("Resume All Instances"), T("All servers together, and this PC. The instances are below."));
        _ = ReadStorageAsync();
    }

    /// <summary>The sizes of the folders, read one instance after the other in the background now and then, while the page shows them.</summary>
    private async Task ReadStorageAsync()
    {
        if (_readingStorage) return;
        _readingStorage = true;
        try
        {
            foreach (var instance in AllInstances.ToList())
            {
                var run = RunOf(instance);
                var shown = run.MetricsPanel?.IsPaused(MetricsPanel.Storage) == false && run.MetricsSection?.Collapsed == false && (run.Server.IsRunning || run.External != null);
                if (!shown && _metricsPanel?.IsPaused(MetricsPanel.Storage) != false) continue;
                if (run.Storage is { } known && DateTime.Now - known.At < StorageEvery || !Directory.Exists(instance.Folder)) continue;
                var backups = For(run, () => BackupRoot);
                var use = await Task.Run(() => StorageUse.Read(instance.Folder, backups));
                run.Storage = (use, DateTime.Now);
                if (!MetricsVisible) return;
            }
        }
        finally { _readingStorage = false; }
    }
}
