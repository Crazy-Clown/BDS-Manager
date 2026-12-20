namespace BdsManager;

/// <summary>A plan for backing up worlds, with a name. It is made once and used for as many instances as the user likes.</summary>
public sealed class BackupStrategy
{
    public const int MinMinutes = 5, MaxMinutes = 30 * 1440, MaxKeep = 999; // every 5 minutes to every 30 days

    public string Name { get; set; } = "";

    /// <summary>Back up the world every <see cref="Minutes"/> while its server runs.</summary>
    public bool Automatic { get; set; }

    public int Minutes { get; set => field = Math.Clamp(value, MinMinutes, MaxMinutes); } = 60;

    /// <summary>The unit <see cref="Minutes"/> was entered in, minutes, hours or days, so it is shown the same way again. None for a strategy from before there were units.</summary>
    public DurationUnit? Unit { get; set => field = value is { } unit && !Enum.IsDefined(unit) ? null : value; }

    /// <summary>How many backups of each world are kept: the newest ones.</summary>
    public int Keep { get; set => field = Math.Clamp(value, 1, MaxKeep); } = 24;

    /// <summary>After the first backup, only the files that changed; otherwise the whole world every time.</summary>
    public bool Incremental { get; set; } = true;

    /// <summary>No backups: the worlds of the instances that use it are never backed up, not even by hand. Their backups are kept.</summary>
    public bool Off { get; set; }

    public bool SameAs(BackupStrategy other) =>
        (Off, Automatic, Minutes, Unit, Keep, Incremental) == (other.Off, other.Automatic, other.Minutes, other.Unit, other.Keep, other.Incremental);

    /// <summary>What it does, in a few words.</summary>
    public string Summary()
    {
        if (Off) return T("No backups are made");
        var (every, keep) = (BackupInterval.Of(this).ToString(), Keep);
        return (Automatic ? T($"Every {every}") : T("Only by hand")) + "  ·  " + T($"keeps the newest {keep}") + "  ·  " + (Incremental ? T("Incremental") : T("Full"));
    }
}

/// <summary>How often a strategy backs up, as a number and a unit.</summary>
public static class BackupInterval
{
    public static int Factor(DurationUnit unit) => unit switch { DurationUnit.Days => 1440, DurationUnit.Hours => 60, _ => 1 };

    public static int Minimum(DurationUnit unit) => unit == DurationUnit.Minutes ? BackupStrategy.MinMinutes : 1;

    public static int Maximum(DurationUnit unit) => BackupStrategy.MaxMinutes / Factor(unit);

    /// <summary>The interval in the unit it was entered in, or for a strategy from before there were units the largest unit it fits evenly; in minutes if it doesn't fit.</summary>
    public static DurationSetting Of(BackupStrategy strategy)
    {
        var unit = strategy.Unit ?? (strategy.Minutes % 1440 == 0 ? DurationUnit.Days : strategy.Minutes % 60 == 0 ? DurationUnit.Hours : DurationUnit.Minutes);
        return strategy.Minutes % Factor(unit) == 0 ? new(strategy.Minutes / Factor(unit), unit) : new(strategy.Minutes, DurationUnit.Minutes);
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
        (strategy.Name, strategy.Off, strategy.Automatic, strategy.Minutes, strategy.Unit, strategy.Keep, strategy.Incremental) = (to.Name, to.Off, to.Automatic, to.Minutes, to.Unit, to.Keep, to.Incremental);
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

    /// <summary>
    /// What a new BDS Manager begins with: a default that makes no backups, so nothing is backed up until the user chooses to,
    /// and one that backs up every 15 minutes, ready to be chosen.
    /// </summary>
    public static List<BackupStrategy> ForNew()
    {
        var automatic = First();
        automatic.Name = T("Normal");
        return [DefaultNone(), automatic];
    }

    /// <summary>The strategy a new instance begins with: no backups until the user chooses a strategy that makes them.</summary>
    public static BackupStrategy DefaultNone() => new() { Name = T("Default (No backup)"), Off = true, Automatic = false };

    /// <summary>
    /// For a BDS Manager from before: makes "Default (No backup)" the default strategy, as it is in a new one. The instances
    /// that followed the default until now get that strategy as their own, so they go on being backed up exactly as before.
    /// True if the list changed. It is done once (AppSettings.DefaultNoneMadeDefault).
    /// </summary>
    public static bool MakeDefaultNoneTheDefault(List<BackupStrategy> all, IEnumerable<Instance> instances)
    {
        if (all.Count == 0) return false;
        if (ForNewInstance(all) is var at && at == 0 && all[0].Off && SaysDefault(all[0].Name)) return false; // it is already
        var before = all[0];
        if (at == 0) all.Add(DefaultNone()); // the user deleted it
        var none = all[at == 0 ? ^1 : at];
        foreach (var instance in instances.Where(i => i.Strategy == null || Named(all, i.Strategy) == null)) instance.Strategy = before.Name;
        MakeDefault(all, none);
        return true;
    }

    /// <summary>Where in the list the strategy is that a new instance begins with: "Default (No backup)", or the default if that one has gone.</summary>
    public static int ForNewInstance(IReadOnlyList<BackupStrategy> all)
    {
        for (var i = 0; i < all.Count; i++)
            if (all[i].Off && all[i].Name.Equals(T("Default (No backup)"), StringComparison.CurrentCultureIgnoreCase)) return i;
        return 0;
    }

    /// <summary>True for "Default (No backup)", which comes with BDS Manager and can't be changed.</summary>
    public static bool IsBuiltIn(BackupStrategy strategy) => strategy.Off && strategy.Name.Equals(T("Default (No backup)"), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>True for a default strategy whose name says that it is the default already, so "default" isn't written beside it again.</summary>
    public static bool SaysDefault(string name) => name == T("Default") || name == T("Default (No backup)");

    /// <summary>A strategy that backs up by itself, as a start for one of the user's own. The first backup of a world is always a full one.</summary>
    public static BackupStrategy First() => new() { Name = T("Default"), Automatic = true, Minutes = 15, Keep = 24, Incremental = true };
}
