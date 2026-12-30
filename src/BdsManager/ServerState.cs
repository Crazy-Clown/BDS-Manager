using System.Text.Json;
using System.Text.Json.Serialization;

namespace BdsManager;

/// <summary>
/// What one BDS Manager has to tell the next about a server that goes on running in the service: who is on it, since when
/// nobody is, what was said on Discord, and what is planned. The service keeps it without knowing what is in it.
/// </summary>
internal sealed record ServerState
{
    public Dictionary<string, string> Online { get; init; } = [];
    public DateTime? NoPlayersSince { get; init; }
    public string? World { get; init; }
    public string? DiscordOnline { get; init; }
    public bool DiscordBackSoon { get; init; }
    public Dictionary<string, string>? StartedWith { get; init; }
    public bool AdvancedChanged { get; init; }
    public DateTime? NextBackup { get; init; }
    public int? BackupEvery { get; init; }
    public List<DateTime> CrashRestarts { get; init; } = [];
    public DateTime? CrashRestartAt { get; init; }

    /// <summary>The server has ended, and that was dealt with: only the restart after a crash is still to come.</summary>
    public bool EndDealtWith { get; init; }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public static ServerState Of(InstanceRun run) => new()
    {
        Online = new Dictionary<string, string>(run.Players.OnlinePlayers),
        NoPlayersSince = run.Players.NoPlayersSince,
        World = run.LoadedWorld,
        DiscordOnline = run.DiscordOnline,
        DiscordBackSoon = run.DiscordBackSoon,
        StartedWith = run.StartedWith == null ? null : new Dictionary<string, string>(run.StartedWith),
        AdvancedChanged = run.AdvancedChanged,
        NextBackup = run.NextBackup,
        BackupEvery = run.BackupEvery,
        CrashRestarts = [.. run.CrashRestarts.Times],
        CrashRestartAt = run.CrashRestartAt,
        EndDealtWith = run.Server.EndDealtWith,
    };

    public void Restore(InstanceRun run)
    {
        run.Players.Continue(Online, NoPlayersSince);
        run.LoadedWorld = World;
        run.DiscordOnline = DiscordOnline;
        run.DiscordBackSoon = DiscordBackSoon;
        run.StartedWith = StartedWith == null ? null : new Dictionary<string, string>(StartedWith, StringComparer.OrdinalIgnoreCase);
        run.AdvancedChanged = AdvancedChanged;
        run.NextBackup = NextBackup;
        run.BackupEvery = BackupEvery;
        run.CrashRestarts.Continue(CrashRestarts);
        run.CrashRestartAt = CrashRestartAt;
    }

    public string Encode() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null if there is none, or it can't be read.</summary>
    public static ServerState? Decode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try { return JsonSerializer.Deserialize<ServerState>(text, Json); }
        catch (JsonException) { return null; }
    }
}
