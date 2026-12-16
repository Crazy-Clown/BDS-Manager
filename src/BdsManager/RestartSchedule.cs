namespace BdsManager;

/// <summary>What a scheduled restart does when players are online. Saved as numbers, and the order of the drop-down: don't reorder.</summary>
public enum RestartWithPlayers
{
    Warn,
    Wait,
    Skip,
}

public enum RestartStep
{
    None,
    /// <summary>Tell the players that the server restarts in <see cref="RestartAction.Minutes"/>.</summary>
    Warn,
    Restart,
    /// <summary>It is time, but players are online: restart once they have left. Reported once.</summary>
    Wait,
    /// <summary>It is time, but players are online: not today.</summary>
    Skip,
    /// <summary>The time passed while nothing could be done (the PC was asleep, say): not today.</summary>
    Missed,
}

public readonly record struct RestartAction(RestartStep Step, int Minutes = 0);

/// <summary>
/// The daily restart of a server, asked every few seconds what to do now. With <see cref="RestartWithPlayers.Warn"/>,
/// nobody is disconnected without a warning at least a minute before.
/// </summary>
public sealed class RestartSchedule
{
    /// <summary>When players are warned, in minutes before the restart; the last one first.</summary>
    private static readonly int[] WarnBefore = [1, 5, 10];

    /// <summary>A warning says how long is left, so it is left out rather than given much too late.</summary>
    private static readonly TimeSpan WarningWindow = TimeSpan.FromSeconds(30);

    /// <summary>A restart this late isn't done any more: 4 AM was chosen because nobody plays then.</summary>
    private static readonly TimeSpan TooLate = TimeSpan.FromMinutes(30);

    private readonly int _minuteOfDay;
    private readonly RestartWithPlayers _withPlayers;
    private int? _lastWarning;
    private bool _waiting;

    public RestartSchedule(int minuteOfDay, RestartWithPlayers withPlayers, DateTime now)
    {
        _minuteOfDay = minuteOfDay;
        _withPlayers = withPlayers;
        Due = NextAfter(now);
    }

    public DateTime Due { get; private set; }

    private DateTime NextAfter(DateTime now)
    {
        var today = now.Date.AddMinutes(_minuteOfDay);
        return today > now ? today : today.AddDays(1);
    }

    /// <summary>The server isn't running, so there is nothing to restart: the next time is the first one from now.</summary>
    public void Reset(DateTime now)
    {
        Due = NextAfter(now);
        _lastWarning = null;
        _waiting = false;
    }

    /// <summary>What to do now, with this many players online. Each step is returned once.</summary>
    public RestartAction Next(DateTime now, int playersOnline)
    {
        if (now < Due)
        {
            if (_withPlayers != RestartWithPlayers.Warn || playersOnline == 0) return default;
            foreach (var minutes in WarnBefore)
            {
                var late = now - Due.AddMinutes(-minutes);
                if (late < TimeSpan.Zero) continue;
                if (late > WarningWindow || _lastWarning <= minutes) return default;
                _lastWarning = minutes;
                return new(RestartStep.Warn, minutes);
            }
            return default;
        }

        if (!_waiting && now - Due > TooLate) return Done(RestartStep.Missed, now);
        if (playersOnline == 0) return Done(RestartStep.Restart, now);
        switch (_withPlayers)
        {
            case RestartWithPlayers.Skip:
                return Done(RestartStep.Skip, now);
            case RestartWithPlayers.Wait:
                if (_waiting) return default;
                _waiting = true;
                return new(RestartStep.Wait);
            default:
                if (_lastWarning == 1) return Done(RestartStep.Restart, now);
                // They joined just now, or the time was only just chosen: warn them first after all.
                _lastWarning = 1;
                Due = now.AddMinutes(1);
                return new(RestartStep.Warn, 1);
        }
    }

    private RestartAction Done(RestartStep step, DateTime now)
    {
        Reset(now);
        return new(step);
    }
}
