using BdsManager;

namespace BdsManager.Tests;

/// <summary>The log files in Data\logs, and picking warnings and errors out of the server console.</summary>
public sealed class ActivityLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 13, 16, 0, 0);

    public void Dispose() => TestFolders.Delete(_root);

    private ActivityLog NewLog() => new(Path.Combine(_root, "logs"), () => _now);

    [Fact]
    public void Lines_go_to_a_file_named_after_the_day()
    {
        using (var log = NewLog())
        {
            log.Write("[16:00:00] BDS Manager started.");
            log.Write("[2026-12-13 16:00:01:123 INFO] Server started.");
        }

        var file = Path.Combine(_root, "logs", "2026-12-13.log");
        Assert.Equal(["[16:00:00] BDS Manager started.", "[2026-12-13 16:00:01:123 INFO] Server started."], File.ReadAllLines(file));
    }

    [Fact]
    public void A_new_day_starts_a_new_file_and_later_runs_append()
    {
        using (var log = NewLog())
        {
            log.Write("first day");
            _now = _now.AddDays(1);
            log.Write("second day");
        }
        using (var log = NewLog()) log.Write("second day, again");

        Assert.Equal(["first day"], File.ReadAllLines(Path.Combine(_root, "logs", "2026-12-13.log")));
        Assert.Equal(["second day", "second day, again"], File.ReadAllLines(Path.Combine(_root, "logs", "2026-12-14.log")));
    }

    [Fact]
    public void Files_older_than_30_days_are_deleted_and_others_kept()
    {
        var dir = Path.Combine(_root, "logs");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "2026-11-13.log"), "31 days old");
        File.WriteAllText(Path.Combine(dir, "2026-11-14.log"), "30 days old");
        File.WriteAllText(Path.Combine(dir, "notes.log"), "not a daily log");

        using (var log = NewLog()) log.Write("today");

        Assert.False(File.Exists(Path.Combine(dir, "2026-11-13.log")));
        Assert.True(File.Exists(Path.Combine(dir, "2026-11-14.log")));
        Assert.True(File.Exists(Path.Combine(dir, "notes.log")));
    }

    [Theory]
    [InlineData(90, 1)]
    [InlineData(365, 0)]
    [InlineData(0, 0)] // no limit
    public void Log_files_are_kept_as_long_as_chosen(int days, int deleted)
    {
        var dir = Path.Combine(_root, "logs");
        Directory.CreateDirectory(dir);
        var old = Path.Combine(dir, "2026-01-01.log");
        File.WriteAllText(old, "");
        File.WriteAllText(Path.Combine(dir, "2026-10-01.log"), "");
        using var log = NewLog();
        log.DaysToKeep = days;
        Assert.Equal(deleted, log.OlderThan(days).Count);
        Assert.True(File.Exists(old)); // only looked at
        log.Write("today");
        Assert.Equal(deleted == 0, File.Exists(old));
        Assert.True(File.Exists(Path.Combine(dir, "2026-10-01.log")));
    }

    [Theory]
    [InlineData("[2026-12-13 16:50:02:004 WARN] Pack \"mobs\" uses an old format", false, "Pack \"mobs\" uses an old format")]
    [InlineData("[2026-12-13 16:51:10:500 ERROR] Failed to load level", true, "Failed to load level")]
    [InlineData("[2026-12-13 16:51:10 WARNING] Something odd", false, "Something odd")]
    public void Warnings_and_errors_are_found(string line, bool isError, string message)
    {
        var problem = ServerProblems.Parse(line, _now);

        Assert.NotNull(problem);
        Assert.Equal(isError, problem.IsError);
        Assert.Equal(message, problem.Message);
        Assert.Equal(line, problem.Line);
    }

    [Theory]
    [InlineData("[2026-12-13 16:44:26:152 INFO] Server started.")]
    [InlineData("[16:44:26] Backup failed: ERROR while copying")]
    [InlineData("[2026-12-13 16:54:20:511 WARN] Content logging to console is disabled.  Enable it with content-log-console-output-enabled=true in server.properties")]
    [InlineData("Quit correctly")]
    [InlineData("")]
    public void Other_lines_are_not_problems(string line) => Assert.Null(ServerProblems.Parse(line, _now));

    [Fact]
    public void The_time_comes_from_the_line()
    {
        var problem = ServerProblems.Parse("[2026-12-13 09:05:07:001 WARN] x", _now);
        Assert.Equal(new DateTime(2026, 12, 13, 9, 5, 7), problem!.Time);
    }

    private static readonly string[] Banner =
    [
        "================ ALLOW LIST WARNING ===================",
        "Allow list is enabled but contains no entries.",
        "Use allowlist add <playername> for you and your friends so that they can access the server, or modify allowlist.json manually.",
        "",
        "=======================================================",
    ];

    private ServerProblem Warn(string message, string level = "WARN") => ServerProblems.Parse($"[2026-12-15 20:13:20:123 {level}] {message}", _now)!;

    [Fact]
    public void The_empty_allowlist_banner_is_one_warning()
    {
        var banner = new EmptyAllowlistBanner();
        for (var i = 0; i < Banner.Length; i++)
        {
            Assert.True(banner.Includes(Warn(Banner[i]), out var complete), Banner[i]);
            Assert.Equal(i == Banner.Length - 1, complete);
        }
        Assert.False(banner.Includes(Warn(Banner[^1]), out _)); // over
        Assert.False(banner.Includes(Warn("Something odd"), out _));
    }

    [Fact]
    public void Other_problems_inside_the_banner_are_still_shown()
    {
        var banner = new EmptyAllowlistBanner();
        Assert.True(banner.Includes(Warn(Banner[0]), out _));
        Assert.False(banner.Includes(Warn("Something odd"), out _));
        Assert.False(banner.Includes(Warn("", "ERROR"), out _));
        Assert.True(banner.Includes(Warn(Banner[^1]), out var complete));
        Assert.True(complete);
    }
}
