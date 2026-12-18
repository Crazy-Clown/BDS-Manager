using BdsManager;

namespace BdsManager.Tests;

public sealed class AppLogTests : IDisposable
{
    private readonly string _logs = Path.Combine(Path.GetTempPath(), "bds-applog-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 17, 8, 0, 0);

    public void Dispose()
    {
        if (Directory.Exists(_logs)) Directory.Delete(_logs, recursive: true);
    }

    private AppLog NewLog() => new(_logs, () => _now);

    private string[] Today()
    {
        using var file = new FileStream(Path.Combine(_logs, AppLog.FolderName, "2026-12-17.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Lines_have_the_time_a_padded_level_and_the_message()
    {
        Assert.Equal("2026-12-17 08:00:00 | INFO    | Program started", AppLog.Line(_now, AppLogLevel.Info, "Program started"));
        Assert.Equal("2026-12-17 08:00:00 | WARNING | x", AppLog.Line(_now, AppLogLevel.Warning, "x"));
        Assert.Equal("2026-12-17 08:00:00 | ERROR   | x", AppLog.Line(_now, AppLogLevel.Error, "x"));
    }

    [Fact]
    public void A_normal_run_starts_and_shuts_down_and_leaves_no_session()
    {
        using (var log = NewLog())
        {
            log.Start();
            _now = _now.AddSeconds(5);
            var id = log.Begin("Update BDS");
            _now = _now.AddMinutes(2);
            log.End(id);
            log.End(id); // only once
            log.Stop();
        }
        Assert.Equal(
        [
            "2026-12-17 08:00:00 | INFO    | Program started",
            "2026-12-17 08:00:05 | INFO    | Process started: Update BDS",
            "2026-12-17 08:02:05 | INFO    | Process completed: Update BDS",
            "2026-12-17 08:02:05 | INFO    | Program shut down normally",
        ], Today());
        Assert.False(File.Exists(Path.Combine(_logs, AppLog.FolderName, AppLog.SessionFileName)));
    }

    [Fact]
    public void A_run_that_was_cut_off_is_reported_with_its_unfinished_processes_at_the_next_start()
    {
        using (var log = NewLog())
        {
            log.Start();
            var done = log.Begin("Import world");
            log.Begin("World backup");
            log.End(done);
            // no Stop: BDS Manager was cut off
        }
        _now = _now.AddMinutes(5);
        using (var log = NewLog())
        {
            log.Start();
            log.Stop();
        }
        var lines = Today();
        Assert.Contains("| ERROR   | Unexpected shutdown detected", lines[4]);
        Assert.Equal("2026-12-17 08:05:00 | INFO    | Program restarted", lines[5]);
        Assert.Equal("2026-12-17 08:05:00 | WARNING | Previous process did not finish: World backup", lines[6]);
        Assert.Equal("2026-12-17 08:05:00 | INFO    | Program shut down normally", lines[7]);
        Assert.Equal(8, lines.Length);
    }

    [Fact]
    public void A_failed_process_is_an_error_and_one_still_running_at_shutdown_a_warning()
    {
        using var log = NewLog();
        log.Start();
        log.End(log.Begin("Load world"), completed: false);
        log.Begin("Export world");
        log.Stop();
        var lines = Today();
        Assert.EndsWith("| ERROR   | Process failed: Load world", lines[2]);
        Assert.EndsWith("| WARNING | Process did not finish: Export world", lines[4]);
        Assert.EndsWith("| INFO    | Program shut down normally", lines[5]);
    }
}
