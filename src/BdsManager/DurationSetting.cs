using System.Text.Json.Serialization;

namespace BdsManager;

/// <summary>The units offered in the Bedrock Server Updater section's drop-downs. Saved as numbers: don't reorder.</summary>
public enum DurationUnit
{
    Minutes,
    Hours,
    Days,
}

/// <summary>
/// A length of time as chosen in the window: a number and a unit, kept apart so "24 hours" doesn't come back as "1 day".
/// </summary>
public sealed record DurationSetting(int Value, DurationUnit Unit)
{
    public const int MaxValue = 999;

    [JsonIgnore]
    public TimeSpan Span => Unit switch
    {
        DurationUnit.Days => TimeSpan.FromDays(Value),
        DurationUnit.Hours => TimeSpan.FromHours(Value),
        _ => TimeSpan.FromMinutes(Value),
    };

    /// <summary>The lowest number allowed with a unit, for a setting that can't be shorter than <paramref name="minMinutes"/> (under an hour).</summary>
    public static int MinimumFor(DurationUnit unit, int minMinutes) => unit == DurationUnit.Minutes ? minMinutes : 1;

    /// <summary>A usable setting whatever settings.json holds: <paramref name="fallback"/> if it's missing or has an unknown unit, otherwise the number brought into range.</summary>
    public static DurationSetting Normalize(DurationSetting? setting, DurationSetting fallback, int minMinutes) =>
        setting is null || !Enum.IsDefined(setting.Unit)
            ? fallback
            : setting with { Value = Math.Clamp(setting.Value, MinimumFor(setting.Unit, minMinutes), MaxValue) };

    /// <summary>"90 minutes", "1 hour", "7 days".</summary>
    public override string ToString()
    {
        return Unit switch
        {
            DurationUnit.Days => Value == 1 ? T("1 day") : T($"{Value} days"),
            DurationUnit.Hours => Value == 1 ? T("1 hour") : T($"{Value} hours"),
            _ => Value == 1 ? T("1 minute") : T($"{Value} minutes"),
        };
    }

    /// <summary>A unit as shown in the drop-down.</summary>
    public static string UnitName(DurationUnit unit) => unit switch
    {
        DurationUnit.Days => T("days"),
        DurationUnit.Hours => T("hours"),
        _ => T("minutes"),
    };
}
