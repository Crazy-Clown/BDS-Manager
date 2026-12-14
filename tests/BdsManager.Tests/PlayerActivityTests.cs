using BdsManager;

namespace BdsManager.Tests;

public sealed class PlayerActivityTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0);
    private const string SteveIn = "[2026-12-13 12:00:00:000 INFO] Player connected: Steve, xuid: 2535412345678901";
    private const string SteveSpawned = "[2026-12-13 12:00:05:000 INFO] Player Spawned: Steve xuid: 2535412345678901, pfid: abc";
    private const string SteveOut = "[2026-12-13 12:30:00:000 INFO] Player disconnected: Steve, xuid: 2535412345678901, pfid: abc";
    private const string AlexIn = "[2026-12-13 12:00:00:000 INFO] Player connected: Alex, xuid: 2535499999999999";
    private const string AlexOut = "[2026-12-13 12:00:00:000 INFO] Player disconnected: Alex, xuid: 2535499999999999, pfid: x";

    [Fact]
    public void Quiet_time_counts_from_when_watching_started()
    {
        var activity = new PlayerActivity(T0);

        Assert.Equal(TimeSpan.Zero, activity.QuietFor(T0));
        Assert.Equal(TimeSpan.FromMinutes(90), activity.QuietFor(T0.AddMinutes(90)));
    }

    [Fact]
    public void A_player_online_stops_the_clock_and_leaving_restarts_it()
    {
        var activity = new PlayerActivity(T0);

        Assert.True(activity.OnLine(SteveIn, T0.AddMinutes(100)));
        Assert.Equal(1, activity.OnlineCount);
        Assert.Equal(TimeSpan.Zero, activity.QuietFor(T0.AddMinutes(500)));

        Assert.True(activity.OnLine(SteveOut, T0.AddMinutes(120)));
        Assert.Equal(0, activity.OnlineCount);
        Assert.Equal(TimeSpan.FromMinutes(89), activity.QuietFor(T0.AddMinutes(209)));
        Assert.Equal(TimeSpan.FromMinutes(90), activity.QuietFor(T0.AddMinutes(210)));
    }

    [Fact]
    public void The_names_online_follow_joins_and_leaves_and_a_stop_clears_them()
    {
        var activity = new PlayerActivity(T0);
        activity.OnLine(SteveIn, T0);
        activity.OnLine(AlexIn, T0);
        activity.OnLine(SteveSpawned, T0); // the same Steve, not a second one
        Assert.Equal(["Alex", "Steve"], activity.OnlineNames);

        activity.OnLine(SteveOut, T0.AddMinutes(5));
        Assert.Equal(["Alex"], activity.OnlineNames);

        activity.ServerStopped(T0.AddMinutes(6));
        Assert.Empty(activity.OnlineNames);
    }

    [Fact]
    public void The_clock_restarts_only_when_the_last_player_leaves()
    {
        var activity = new PlayerActivity(T0);
        activity.OnLine(SteveIn, T0);
        activity.OnLine(AlexIn, T0.AddMinutes(1));

        activity.OnLine(AlexOut, T0.AddMinutes(10));
        Assert.Equal(TimeSpan.Zero, activity.QuietFor(T0.AddMinutes(200))); // Steve is still on

        activity.OnLine(SteveOut, T0.AddMinutes(20));
        Assert.Equal(T0.AddMinutes(20), activity.NoPlayersSince);
    }

    [Fact]
    public void Spawned_after_connected_is_the_same_player_and_other_lines_are_ignored()
    {
        var activity = new PlayerActivity(T0);
        activity.OnLine(SteveIn, T0);

        Assert.False(activity.OnLine(SteveSpawned, T0.AddSeconds(5)));
        Assert.False(activity.OnLine("[INFO] Server started.", T0.AddSeconds(6)));
        Assert.Equal(1, activity.OnlineCount);
    }

    [Fact]
    public void A_disconnect_without_a_connect_changes_nothing()
    {
        var activity = new PlayerActivity(T0);

        Assert.False(activity.OnLine(SteveOut, T0.AddMinutes(80)));
        Assert.Equal(T0, activity.NoPlayersSince); // the quiet time isn't reset by a player we never saw join
    }

    [Fact]
    public void Stopping_the_server_clears_everyone()
    {
        var activity = new PlayerActivity(T0);
        activity.OnLine(SteveIn, T0);

        activity.ServerStopped(T0.AddMinutes(30));

        Assert.Equal(0, activity.OnlineCount);
        Assert.Equal(TimeSpan.FromMinutes(90), activity.QuietFor(T0.AddMinutes(120)));
    }

    [Fact]
    public void Players_reported_by_list_restart_the_clock()
    {
        var activity = new PlayerActivity(T0);

        activity.PlayersReported(2, T0.AddMinutes(95));
        Assert.Equal(TimeSpan.FromMinutes(5), activity.QuietFor(T0.AddMinutes(100)));

        activity.PlayersReported(0, T0.AddMinutes(200)); // nobody: nothing changes
        Assert.Equal(T0.AddMinutes(95), activity.NoPlayersSince);
    }

    [Theory]
    [InlineData("There are 0/10 players online:", 0)]
    [InlineData("[2026-12-13 12:00:00:000 INFO] There are 3/10 players online:", 3)]
    [InlineData("Player connected: Steve, xuid: 2535412345678901", null)]
    [InlineData("", null)]
    public void Reads_the_count_from_the_list_reply(string line, int? expected) =>
        Assert.Equal(expected, PlayerActivity.ParseListCount(line));
}
