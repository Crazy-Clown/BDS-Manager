namespace BdsManager;

/// <summary>A plan for backing up worlds, with a name. It is made once and used for as many instances as the user likes.</summary>
public sealed class BackupStrategy
{
    public const int MinMinutes = 5, MaxMinutes = 1440, MaxKeep = 999;

    public string Name { get; set; } = "";

    /// <summary>Back up the world every <see cref="Minutes"/> while its server runs.</summary>
    public bool Automatic { get; set; }

    public int Minutes { get; set => field = Math.Clamp(value, MinMinutes, MaxMinutes); } = 60;

    /// <summary>How many backups of each world are kept: the newest ones.</summary>
    public int Keep { get; set => field = Math.Clamp(value, 1, MaxKeep); } = 24;

    /// <summary>After the first backup, only the files that changed; otherwise the whole world every time.</summary>
    public bool Incremental { get; set; } = true;

    /// <summary>No backups: the worlds of the instances that use it are never backed up, not even by hand. Their backups are kept.</summary>
    public bool Off { get; set; }

    public bool SameAs(BackupStrategy other) =>
        (Off, Automatic, Minutes, Keep, Incremental) == (other.Off, other.Automatic, other.Minutes, other.Keep, other.Incremental);

    /// <summary>What it does, in a few words.</summary>
    public string Summary()
    {
        if (Off) return T("No backups are made");
        var (minutes, keep) = (Minutes, Keep);
        return (Automatic ? T($"Every {minutes} minutes") : T("Only by hand")) + "  ·  " + T($"keeps the newest {keep}") + "  ·  " + (Incremental ? T("Incremental") : T("Full"));
    }
}

/// <summary>The list of strategies. The first is the default: every instance without one of its own uses it.</summary>
public static class BackupStrategies
{
    public const int MaxNameLength = 40;

    /// <summary>The strategy of an instance. One that was removed falls back to the default.</summary>
    public static BackupStrategy Of(IReadOnlyList<BackupStrategy> all, Instance instance) =>
        instance.Strategy is { } name && Named(all, name) is { } own ? own : all[0];

    public static BackupStrategy? Named(IEnumerable<BackupStrategy> all, string name) =>
        all.FirstOrDefault(s => s.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Why a strategy can't be called this, or null if it can.</summary>
    public static string? NameProblem(IEnumerable<BackupStrategy> all, string name, BackupStrategy? renaming = null) =>
        name.Length == 0 ? T("Enter a name for the strategy.")
        : Named(all, name) is { } other && other != renaming ? T($"There is already a strategy called \"{name}\". Enter another name.") : null;

    /// <summary>Changes a strategy. The instances that use it keep it, also under a new name.</summary>
    public static void Change(BackupStrategy strategy, BackupStrategy to, IEnumerable<Instance> instances)
    {
        foreach (var instance in instances.Where(i => strategy.Name.Equals(i.Strategy, StringComparison.CurrentCultureIgnoreCase))) instance.Strategy = to.Name;
        (strategy.Name, strategy.Off, strategy.Automatic, strategy.Minutes, strategy.Keep, strategy.Incremental) = (to.Name, to.Off, to.Automatic, to.Minutes, to.Keep, to.Incremental);
    }

    /// <summary>Takes a strategy away, unless it is the only one. The instances that use it get the default.</summary>
    public static bool Remove(List<BackupStrategy> all, BackupStrategy strategy, IEnumerable<Instance> instances)
    {
        if (all.Count < 2 || !all.Remove(strategy)) return false;
        foreach (var instance in instances.Where(i => strategy.Name.Equals(i.Strategy, StringComparison.CurrentCultureIgnoreCase))) instance.Strategy = null;
        return true;
    }

    public static void MakeDefault(List<BackupStrategy> all, BackupStrategy strategy)
    {
        if (!all.Remove(strategy)) return;
        all.Insert(0, strategy);
    }

    /// <summary>What a new BDS Manager begins with. The first backup of a world is always a full one.</summary>
    public static BackupStrategy First() => new() { Name = T("Default"), Automatic = true, Minutes = 15, Keep = 24, Incremental = true };

    /// <summary>The strategy for instances that are never backed up.</summary>
    public static BackupStrategy None() => new() { Name = T("No Backups"), Off = true, Automatic = false };

    /// <summary>
    /// Adds a No Backups strategy to the end of the list, unless there is one already. True if it was added.
    /// It is done once (AppSettings.NoBackupsOffered), so one the user deleted doesn't come back.
    /// </summary>
    public static bool OfferNone(List<BackupStrategy> all)
    {
        if (all.Any(s => s.Off)) return false;
        var none = None();
        for (var n = 2; Named(all, none.Name) != null; n++) none.Name = T("No Backups") + $" {n}";
        all.Add(none);
        return true;
    }

    /// <summary>The choices an instance had on the Backups page before there were strategies.</summary>
    public static BackupStrategy From(AppSettings settings, string name) =>
        new() { Name = name, Automatic = settings.AutoBackupEnabled, Minutes = settings.AutoBackupMinutes, Keep = settings.BackupsToKeep, Incremental = settings.IncrementalBackups };
}
