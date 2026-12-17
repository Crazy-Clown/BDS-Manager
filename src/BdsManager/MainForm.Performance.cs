namespace BdsManager;

// "Server Metrics" at the bottom of the Server page: how busy the server and this PC are, followed while BDS Manager runs.
public sealed partial class MainForm
{
    private static readonly TimeSpan MetricsEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StorageEvery = TimeSpan.FromMinutes(5);

    private readonly MetricHistory _metrics = new();
    private readonly MetricReader _metricReader = new();
    private readonly System.Windows.Forms.Timer _metricsTimer = new() { Interval = (int)MetricsEvery.TotalMilliseconds };
    private MetricsPanel? _metricsPanel;
    private (string Folder, StorageUse? Use, DateTime At)? _storage;
    private bool _readingStorage;

    private OreSection BuildPerformanceGroup()
    {
        _metricsPanel = new MetricsPanel(_metrics, MetricsEvery, _settings.PausedMetrics);
        _metricsPanel.PauseChanged += (_, _) =>
        {
            _settings.PausedMetrics = [.. _metricsPanel.Paused];
            SaveSettings();
            ShowPerformance(); // the storage may be out of date
        };
        _metricsTimer.Tick += (_, _) => MeasurePerformance();
        _metricsTimer.Start();
        return Group(T("Server Metrics"), _metricsPanel);
    }

    private void MeasurePerformance()
    {
        // For a server started outside BDS Manager, who is online isn't known.
        var (cpu, memory) = _metricReader.Server(_server.ProcessId ?? _external?.Id);
        var pc = _metricReader.Pc();
        bool Follows(string card) => _metricsPanel?.IsPaused(card) != true;
        _metrics.Add(new MetricSample(DateTime.Now, Follows(MetricsPanel.Cpu) ? cpu : null, Follows(MetricsPanel.Memory) ? memory : null,
            Follows(MetricsPanel.Players) && _server.IsRunning ? _players.OnlineCount : null, Follows(MetricsPanel.Cpu) ? pc : null));
        ShowPerformance();
    }

    private void ShowPerformance()
    {
        if (_metricsPanel is not { Visible: true } panel || WindowState == FormWindowState.Minimized) return;
        panel.Show(_server.IsRunning || _external != null, MaxPlayers(), _storage is { } known && known.Folder == ServerDirectory ? known.Use : null);
        _ = ReadStorageAsync();
    }

    /// <summary>The sizes of the folders, read in the background now and then while the section is shown.</summary>
    private async Task ReadStorageAsync()
    {
        if (_readingStorage || _metricsPanel?.IsPaused(MetricsPanel.Storage) == true || ServerDirectory is not { } folder || !Directory.Exists(folder)) return;
        if (_storage is { } known && known.Folder == folder && DateTime.Now - known.At < StorageEvery) return;
        _readingStorage = true;
        try
        {
            var backups = BackupRoot;
            var use = await Task.Run(() => StorageUse.Read(folder, backups));
            _storage = (folder, use, DateTime.Now);
        }
        finally { _readingStorage = false; }
    }

    /// <summary>Another instance was opened: its graphs begin empty.</summary>
    private void ResetPerformance()
    {
        _metrics.Clear();
        _metricsPanel?.Forget();
        ShowPerformance();
    }
}
