using BdsManager;
using Microsoft.Win32;

namespace BdsManager.Tests;

public sealed class KeepRunningTests
{
    private static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0);
    private static readonly DateTime Four = new(2026, 12, 17, 4, 0, 0);

    private static RestartSchedule At4(RestartWithPlayers withPlayers) => new(4 * 60, withPlayers, Noon);

    // ── Crashes ──

    [Fact]
    public void A_server_that_keeps_crashing_is_left_stopped_after_three_restarts_in_an_hour()
    {
        var crashes = new CrashRestarts();

        Assert.Equal(TimeSpan.FromSeconds(10), crashes.Next(Noon));
        Assert.Equal(TimeSpan.FromSeconds(30), crashes.Next(Noon.AddMinutes(1)));
        Assert.Equal(TimeSpan.FromSeconds(60), crashes.Next(Noon.AddMinutes(2)));
        Assert.Null(crashes.Next(Noon.AddMinutes(4)));
        Assert.Null(crashes.Next(Noon.AddMinutes(59)));
    }

    [Fact]
    public void Crashes_long_ago_dont_count_and_neither_do_those_before_the_user_started_the_server()
    {
        var crashes = new CrashRestarts();
        for (var i = 0; i < 4; i++) crashes.Next(Noon.AddMinutes(i));

        Assert.Equal(TimeSpan.FromSeconds(10), crashes.Next(Noon.AddHours(3)));

        for (var i = 0; i < 4; i++) crashes.Next(Noon.AddHours(3));
        crashes.Reset();
        Assert.Equal(TimeSpan.FromSeconds(10), crashes.Next(Noon.AddHours(3)));
    }

    // ── The daily restart ──

    [Fact]
    public void The_restart_is_at_the_next_time_of_day()
    {
        Assert.Equal(Four, At4(RestartWithPlayers.Warn).Due);
        Assert.Equal(Noon.Date.AddHours(13), new RestartSchedule(13 * 60, RestartWithPlayers.Warn, Noon).Due);
        Assert.Equal(Noon.AddDays(1), new RestartSchedule(12 * 60, RestartWithPlayers.Warn, Noon).Due);
    }

    [Theory]
    [InlineData(RestartWithPlayers.Warn)]
    [InlineData(RestartWithPlayers.Wait)]
    [InlineData(RestartWithPlayers.Skip)]
    public void An_empty_server_restarts_once_without_warnings(RestartWithPlayers withPlayers)
    {
        var schedule = At4(withPlayers);

        Assert.Equal([(Four, new RestartAction(RestartStep.Restart))], Run(schedule, Four.AddHours(-1), Four.AddHours(1), _ => 0));
        Assert.Equal(Four.AddDays(1), schedule.Due);
    }

    [Fact]
    public void Players_are_warned_three_times_and_then_the_server_restarts()
    {
        Assert.Equal(
        [
            (Four.AddMinutes(-10), new RestartAction(RestartStep.Warn, 10)),
            (Four.AddMinutes(-5), new RestartAction(RestartStep.Warn, 5)),
            (Four.AddMinutes(-1), new RestartAction(RestartStep.Warn, 1)),
            (Four, new RestartAction(RestartStep.Restart)),
        ], Run(At4(RestartWithPlayers.Warn), Four.AddHours(-1), Four.AddHours(1), _ => 2));
    }

    [Fact]
    public void Someone_who_joins_just_before_still_gets_a_minute()
    {
        var joined = Four.AddSeconds(-20);

        Assert.Equal(
        [
            (Four, new RestartAction(RestartStep.Warn, 1)),
            (Four.AddMinutes(1), new RestartAction(RestartStep.Restart)),
        ], Run(At4(RestartWithPlayers.Warn), Four.AddHours(-1), Four.AddHours(1), now => now < joined ? 0 : 1));
    }

    [Fact]
    public void A_warning_never_gives_the_wrong_time()
    {
        // Chosen three minutes before: the warnings of 10 and 5 minutes are past.
        var schedule = new RestartSchedule(4 * 60, RestartWithPlayers.Warn, Four.AddMinutes(-3));

        Assert.Equal(Four.AddMinutes(-1), Run(schedule, Four.AddMinutes(-3), Four.AddSeconds(-2), _ => 1).Single().At);
    }

    [Fact]
    public void Waiting_restarts_as_soon_as_everyone_has_left()
    {
        var left = Four.AddHours(3);

        Assert.Equal(
        [
            (Four, new RestartAction(RestartStep.Wait)),
            (left, new RestartAction(RestartStep.Restart)),
        ], Run(At4(RestartWithPlayers.Wait), Four.AddHours(-1), Four.AddHours(5), now => now < left ? 1 : 0));
    }

    [Fact]
    public void Skipping_leaves_the_server_alone_until_the_next_day()
    {
        var schedule = At4(RestartWithPlayers.Skip);

        Assert.Equal([(Four, new RestartAction(RestartStep.Skip))], Run(schedule, Four.AddHours(-1), Four.AddHours(5), now => now < Four.AddHours(1) ? 1 : 0));
        Assert.Equal(Four.AddDays(1), schedule.Due);
    }

    [Fact]
    public void A_time_that_passed_while_the_PC_slept_is_left_out()
    {
        var schedule = At4(RestartWithPlayers.Warn);

        Assert.Equal(RestartStep.Missed, schedule.Next(Four.AddHours(4), 0).Step);
        Assert.Equal(Four.AddDays(1), schedule.Due);
        Assert.Equal(RestartStep.None, schedule.Next(Four.AddHours(4), 0).Step);
    }

    [Fact]
    public void A_stopped_server_has_nothing_to_restart()
    {
        var schedule = At4(RestartWithPlayers.Warn);

        schedule.Reset(Four.AddMinutes(1));

        Assert.Equal(RestartStep.None, schedule.Next(Four.AddMinutes(2), 0).Step);
        Assert.Equal(Four.AddDays(1), schedule.Due);
    }

    private static List<(DateTime At, RestartAction Action)> Run(RestartSchedule schedule, DateTime from, DateTime to, Func<DateTime, int> online)
    {
        List<(DateTime, RestartAction)> done = [];
        for (var now = from; now < to; now = now.AddSeconds(2))
            if (schedule.Next(now, online(now)) is { Step: not RestartStep.None } action) done.Add((now, action));
        return done;
    }

    // ── The settings ──

    [Fact]
    public void Settings_out_of_range_are_made_usable()
    {
        var settings = new AppSettings { DailyRestartMinute = 5000, DailyRestartWithPlayers = (RestartWithPlayers)9 };

        Assert.Equal(1439, settings.DailyRestartMinute);
        Assert.Equal(RestartWithPlayers.Warn, settings.DailyRestartWithPlayers);
        Assert.False(new AppSettings().DailyRestart);
        Assert.False(new AppSettings().RestartAfterCrash);
        Assert.Equal(240, new AppSettings().DailyRestartMinute);
    }

    // ── Start with Windows (in a registry key of the test's own) ──

    [Fact]
    public void Starting_with_Windows_follows_Task_Manager_and_a_moved_program()
    {
        var root = $@"Software\BDS-Manager-Test-{Guid.NewGuid():N}";
        var exe = Environment.ProcessPath!;
        try
        {
            var start = new WindowsStart(exe, root);
            Assert.False(start.IsOn);
            Assert.False(start.FollowMove());

            start.Set(true);
            Assert.True(start.IsOn);
            using (var run = Registry.CurrentUser.OpenSubKey(root + @"\Run"))
                Assert.Equal($"\"{exe}\" --minimized --start-server", run!.GetValue("BDS Manager"));

            // Turned off in Task Manager, then on again here.
            using (var approved = Registry.CurrentUser.CreateSubKey(root + @"\Explorer\StartupApproved\Run"))
                approved.SetValue("BDS Manager", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
            Assert.False(start.IsOn);
            start.Set(true);
            Assert.True(start.IsOn);

            // Another copy doesn't take it over while this one is there.
            Assert.False(new WindowsStart(@"C:\Elsewhere\BDS-Manager.exe", root).FollowMove());
            new WindowsStart(@"C:\Gone " + Guid.NewGuid() + @"\BDS-Manager.exe", root).Set(true);
            Assert.True(start.FollowMove());
            Assert.True(start.IsOn);

            start.Set(false);
            Assert.False(start.IsOn);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }
}
