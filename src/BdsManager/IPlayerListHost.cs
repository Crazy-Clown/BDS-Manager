namespace BdsManager;

/// <summary>What the players list needs from the main window.</summary>
public interface IPlayerListHost
{
    string? ServerDirectory { get; }

    /// <summary>Sends a reload command to the server if it's running; returns a sentence for the user saying what happened.</summary>
    string ReloadServerList(string command);

    void Log(string message);

    /// <summary>Players BDS Manager knows, XUID → gamertag (from the server's output and allowlist.json).</summary>
    IReadOnlyDictionary<string, string> KnownPlayers();

    /// <summary>Permissions chosen for players who haven't joined yet, gamertag → level (or <see cref="BdsManager.WaitingPermissions.ListedOnly"/>). They are saved once the player joins.</summary>
    IReadOnlyDictionary<string, string> WaitingPermissions();

    /// <summary>Keeps these players, XUID → gamertag, in the list of the loaded world when nothing else names them any more.</summary>
    void KeepPlayers(IReadOnlyDictionary<string, string> players);

    /// <summary>
    /// Forgets players removed from the list: that they were seen, and a permission waiting for them. With separate lists
    /// for each world, those known in another world stay known.
    /// </summary>
    void ForgetPlayers(IReadOnlyCollection<string> xuids, IReadOnlyCollection<string> names);

    /// <summary>Sets the permission waiting for these gamertags, or forgets it for null.</summary>
    void ChangeWaitingPermissions(IReadOnlyDictionary<string, string?> changes);

    /// <summary>
    /// XUIDs of those who joined the loaded world, when each world has its own lists: of the known players only they are
    /// listed, with those on the lists. Null to list everyone known.
    /// </summary>
    IReadOnlySet<string>? JoinedThisWorld();

    /// <summary>The loaded world, which the lists are for. Null if no world is loaded.</summary>
    string? LoadedWorld { get; }

    /// <summary>True if each world has its own allowlist and permissions.</summary>
    bool PlayersPerWorld { get; }

    /// <summary>
    /// Gives each world its own lists from now on; every other world keeps the lists in use until now. Throws if they can't be read.
    /// </summary>
    void SeparatePlayersPerWorld();

    /// <summary>Opens the Worlds page.</summary>
    void ShowWorlds();

    /// <summary>allow-list in server.properties: true, false, or null if it can't be read.</summary>
    bool? AllowListEnabled();

    /// <summary>Sets allow-list in server.properties; returns false (after telling the user) if it couldn't.</summary>
    bool SetAllowListEnabled(bool enabled);

    /// <summary>Called after a list changed, so the main window can update its summary.</summary>
    void PlayerListsChanged();

    string BackupDirectory(string reason);

    /// <summary>Players online now on the server BDS Manager runs, XUID → gamertag.</summary>
    IReadOnlyDictionary<string, string> OnlinePlayers();

    /// <summary>When players were last on and for how long in all, by XUID.</summary>
    IReadOnlyDictionary<string, PlayerTimes> PlayerTimes();

    /// <summary>Opens the Logs page with the visits of this player.</summary>
    void ShowHistory(string xuid, string name);

    /// <summary>False if the server runs outside BDS Manager, which can't see who is on it then.</summary>
    bool OnlineKnown { get; }

    /// <summary>True while BDS Manager runs the server, so a kick command can be sent to it.</summary>
    bool CanKick { get; }

    /// <summary>Kicks a player with a reason they see (may be empty). Returns null when sent, or what went wrong.</summary>
    string? Kick(string player, string reason);
}
