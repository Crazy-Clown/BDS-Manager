using BdsManager;

namespace BdsManager.Tests;

public sealed class PlayerHistoryTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
    private const string Steve = "2535412345678901", Alex = "2535499999999999";
    private readonly string _folder = Directory.CreateTempSubdirectory("bds-history-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private PlayerHistory Open(DateTime? now = null, int keepDays = 365) => new(_folder, now ?? T0, keepDays);

    [Fact]
    public void Visits_are_kept_and_added_up()
    {
        var history = Open();
        history.Joined(Steve, "Steve", "Island", T0);
        history.Left(Steve, T0.AddMinutes(30));
        history.Joined(Steve, "Steve2", "Nether", T0.AddHours(1));
        history.Joined(Steve, "Steve2", "Nether", T0.AddHours(1).AddSeconds(5)); // "Player Spawned"
        history.Joined(Alex, "Alex", "Nether", T0.AddHours(1));

        var times = history.Times(T0.AddHours(2))[Steve];
        Assert.Equal((T0.AddHours(2), TimeSpan.FromMinutes(90), true), (times.LastSeen, times.Total, times.Online));

        history.EveryoneLeft(T0.AddHours(2));
        var again = Open();
        Assert.Equal(3, again.Visits.Count);
        Assert.Equal(new Visit(Steve, "Steve", "Island", T0, T0.AddMinutes(30)), again.Visits[^1]);
        Assert.Equal((T0.AddHours(2), TimeSpan.FromMinutes(90), false), (again.Times(T0.AddDays(1))[Steve].LastSeen, again.Times(T0.AddDays(1))[Steve].Total, again.Times(T0.AddDays(1))[Steve].Online));
        Assert.Null(again.Problem);
    }

    [Fact]
    public void A_visit_that_was_cut_off_ends_when_the_player_was_last_seen()
    {
        var history = Open();
        history.Joined(Steve, "Steve", "Island", T0);
        history.StillOnline(T0.AddMinutes(7));

        var visit = Assert.Single(Open(T0.AddDays(1)).Visits);
        Assert.Equal(T0.AddMinutes(7), visit.Left);
        Assert.Single(Open(T0.AddDays(1)).Visits); // and only once
    }

    [Fact]
    public void A_damaged_line_loses_only_itself()
    {
        var history = Open();
        history.Joined(Steve, "Steve", "Island", T0);
        history.Left(Steve, T0.AddMinutes(5));
        File.AppendAllText(Path.Combine(_folder, PlayerHistory.FileName), "{\"Xuid\":\"25354");

        history = Open();
        history.Joined(Alex, "Alex", "Island", T0.AddHours(1));
        history.Left(Alex, T0.AddHours(2));

        Assert.Equal(["Alex", "Steve"], Open().Visits.Select(v => v.Name));
    }

    [Fact]
    public void Old_visits_are_deleted_unless_there_is_no_limit()
    {
        var history = Open();
        history.Joined(Steve, "Steve", "Island", T0);
        history.Left(Steve, T0.AddHours(1));
        history.Joined(Alex, "Alex", "Island", T0.AddDays(20));
        history.Left(Alex, T0.AddDays(20).AddHours(1));
        var later = T0.AddDays(40);

        Assert.Equal(1, history.OlderThan(later, 30));
        Assert.Equal(0, history.OlderThan(later, 0));
        Assert.Equal(2, Open(later, 0).Visits.Count);
        Assert.Equal("Alex", Assert.Single(Open(later, 30).Visits).Name);
        Assert.Single(Open(later, 0).Visits); // gone from the file too
    }

    [Fact]
    public void Clearing_keeps_only_those_online()
    {
        var history = Open();
        history.Joined(Steve, "Steve", "Island", T0);
        history.Left(Steve, T0.AddHours(1));
        history.Joined(Alex, "Alex", "Island", T0);

        history.Clear();

        Assert.Equal("Alex", Assert.Single(history.Visits).Name);
        Assert.Empty(File.ReadAllText(Path.Combine(_folder, PlayerHistory.FileName)));
    }

    [Fact]
    public void Importing_twice_adds_nothing_new()
    {
        var history = Open();
        Visit[] found = [new(Steve, "Steve", "Island", T0, T0.AddHours(1)), new(Alex, "Alex", "", T0, T0.AddHours(1))];

        Assert.Equal(2, history.Import(found));
        Assert.Equal(0, history.Import(found));
        Assert.Equal(0, Open().Import([found[0] with { Joined = T0.AddSeconds(2) }]));
        Assert.Equal(2, Open().Visits.Count);
    }

    [Fact]
    public void The_spreadsheet_has_local_times_and_no_formulas()
    {
        var csv = PlayerHistory.Csv([new Visit(Steve, "Steve", "=1+1; \"x\"", T0, T0.AddMinutes(90)), new Visit(Alex, "Alex", "Island", T0, null)], T0.AddMinutes(10), ';');

        var joined = T0.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var left = T0.AddMinutes(90).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        Assert.Equal($"Player;XUID;World;Joined;Left;Minutes\r\nSteve;{Steve};\"'=1+1; \"\"x\"\"\";{joined};{left};90\r\nAlex;{Alex};Island;{joined};;10\r\n", csv);
    }

    // ── From the log files ──

    private static readonly DateTime Day = new(2026, 12, 13);
    private static readonly string[] Monday =
    [
        "[10:00:00] BDS Manager 3.17.0 started.",
        "[10:00:05] Server started (process 12).",
        "[2026-12-13 10:00:06:000 INFO] Level Name: Island",
        $"[2026-12-13 10:10:00:000 INFO] Player connected: Steve, xuid: {Steve}",
        $"[2026-12-13 10:10:05:000 INFO] Player Spawned: Steve xuid: {Steve}, pfid: abc",
        $"[2026-12-13 10:40:00:000 INFO] Player disconnected: Steve, xuid: {Steve}, pfid: abc",
        $"[2026-12-13 11:00:00:000 INFO] Player connected: Alex, xuid: {Alex}",
        "Quit correctly",
        "[11:30:00] Server stopped (exit code 0).",
        "[12:00:00] Server started (process 13, instance \"Two\").",
        "[2026-12-13 12:00:01:000 INFO] Level Name: Nether World",
        $"[2026-12-13 23:00:00:000 INFO] Player connected: Steve, xuid: {Steve}",
    ];
    private static readonly string[] Tuesday =
    [
        "[2026-12-14 00:30:00:000 INFO] Running AutoCompaction...",
        "[09:00:00] BDS Manager 3.17.0 started.",
        "[2026-12-14 09:30:00:000 INFO] Level Name: Island",
        $"[2026-12-14 09:40:00:000 INFO] Player connected: Alex, xuid: {Alex}",
    ];

    private static DateTime Utc(int day, int hour, int minute) => new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Local).ToUniversalTime();

    [Fact]
    public void Visits_are_found_in_the_log_files()
    {
        var visits = LogFiles.Visits([(Day, Monday), (Day.AddDays(1), Tuesday)], new DateTime(2026, 12, 14, 9, 35, 0));

        Assert.Equal(
        [
            new Visit(Steve, "Steve", "Island", Utc(13, 10, 10), Utc(13, 10, 40)),
            new Visit(Alex, "Alex", "Island", Utc(13, 11, 0), Utc(13, 11, 30)),
            new Visit(Steve, "Steve", "Nether World", Utc(13, 23, 0), Utc(14, 0, 30)), // cut off
        ], visits);
    }

    [Fact]
    public void Visits_from_the_log_files_go_to_the_only_instance_with_that_world()
    {
        Visit V(string world) => new(Steve, "Steve", world, T0, T0.AddHours(1));
        Visit[] all = [V("Island"), V("Both"), V("Nether"), V("Gone")];
        string[][] worlds = [["Island", "Both"], ["nether", "Both"]];

        Assert.Equal(["Island"], LogFiles.Of(0, all, worlds).Select(v => v.World));
        Assert.Equal(["Nether"], LogFiles.Of(1, all, worlds).Select(v => v.World));
        Assert.Equal(4, LogFiles.Of(0, all, [["Island"]]).Count); // only one instance: all are its own
    }

    [Fact]
    public void Log_lines_are_told_apart()
    {
        string[] lines =
        [
            "[10:00:00] Server started (process 12).",
            "NO LOG FILE! - [2026-12-13 10:00:01 INFO] Starting Server",
            "[2026-12-13 10:00:02:000 WARN] Something odd",
            "[10:00:03] Backup failed: no room",
            "Quit correctly",
        ];
        int[] Shown(LogFilter filter, string search = "") => [.. LogFiles.Filter(lines, filter, search).Select(l => Array.IndexOf(lines, l))];

        Assert.Equal([0, 1, 2, 3, 4], Shown(LogFilter.Everything));
        Assert.Equal([1, 2, 4], Shown(LogFilter.Server));
        Assert.Equal([0, 3], Shown(LogFilter.Manager));
        Assert.Equal([2, 3], Shown(LogFilter.Problems));
        Assert.Equal([0, 1], Shown(LogFilter.Everything, "server"));
    }

    [Fact]
    public void Player_events_are_the_joins_leaves_and_kicks()
    {
        string[] lines =
        [
            "[2026-12-13 10:00:01:000 INFO] Player connected: Steve, xuid: 2535400000000001",
            "[2026-12-13 10:00:02:000 INFO] Player Spawned: Steve xuid: 2535400000000001, pfid: 1",
            "[2026-12-13 10:00:03:000 INFO] Running AutoCompaction...",
            "[10:00:04] Kicked Steve: too loud (sent: kick Steve too loud)",
            "[10:00:05] Backup made.",
            "[2026-12-13 10:00:06:000 INFO] Player disconnected: Steve, xuid: 2535400000000001, pfid: 1",
        ];
        Assert.Equal([lines[0], lines[1], lines[3], lines[5]], LogFiles.Filter(lines, LogFilter.Players, ""));
    }

    [Fact]
    public void Only_daily_files_are_listed_also_while_one_is_written()
    {
        File.WriteAllText(Path.Combine(_folder, "notes.log"), "x");
        File.WriteAllText(Path.Combine(_folder, "2026-12-12.log"), "old");
        using var log = new ActivityLog(_folder, () => Day);
        log.Write("new line");

        var days = LogFiles.List(_folder);

        Assert.Equal([Day, Day.AddDays(-1)], days.Select(d => d.Day));
        Assert.True(days[0].Size > 8);
        Assert.Equal(["new line"], LogFiles.Read(days[0].Path));
    }
}
