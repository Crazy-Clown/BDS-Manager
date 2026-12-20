using System.Text.Json;
using BdsManager;

namespace BdsManager.Tests;

public sealed class DurationSettingTests
{
    private static readonly DurationSetting Fallback = new(24, DurationUnit.Hours);

    [Theory]
    [InlineData(90, DurationUnit.Minutes, 90, "90 minutes")]
    [InlineData(1, DurationUnit.Minutes, 1, "1 minute")]
    [InlineData(1, DurationUnit.Hours, 60, "1 hour")]
    [InlineData(24, DurationUnit.Hours, 1440, "24 hours")]
    [InlineData(1, DurationUnit.Days, 1440, "1 day")]
    [InlineData(7, DurationUnit.Days, 10080, "7 days")]
    public void Converts_and_describes(int value, DurationUnit unit, int minutes, string text)
    {
        var setting = new DurationSetting(value, unit);
        Assert.Equal(TimeSpan.FromMinutes(minutes), setting.Span);
        Assert.Equal(text, setting.ToString());
    }

    [Theory]
    [InlineData(1, DurationUnit.Minutes, 5)]
    [InlineData(-3, DurationUnit.Hours, 1)]
    [InlineData(5000, DurationUnit.Days, 999)]
    [InlineData(30, DurationUnit.Minutes, 30)]
    public void Brings_numbers_into_range(int value, DurationUnit unit, int expected) =>
        Assert.Equal(new DurationSetting(expected, unit), DurationSetting.Normalize(new(value, unit), Fallback, minMinutes: 5));

    [Fact]
    public void Missing_or_unknown_settings_use_the_fallback()
    {
        Assert.Equal(Fallback, DurationSetting.Normalize(null, Fallback, 5));
        Assert.Equal(Fallback, DurationSetting.Normalize(new(3, (DurationUnit)42), Fallback, 5));
    }

    [Fact]
    public void Settings_from_earlier_versions_keep_24_hours_and_90_minutes()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"CheckForUpdatesOnStartup":true,"AutoInstallUpdates":true}""")!;
        Assert.Equal(new DurationSetting(24, DurationUnit.Hours), settings.UpdateCheckInterval);
        Assert.Equal(new DurationSetting(90, DurationUnit.Minutes), settings.AutoInstallQuietTime);
        Assert.True(settings.CheckAtStartup); // they checked at every start, and still do
    }

    [Fact]
    public void Check_on_startup_can_be_turned_off_and_survives_saving()
    {
        var saved = JsonSerializer.Serialize(new AppSettings { CheckForUpdatesOnStartup = true, CheckAtStartup = false });
        var loaded = JsonSerializer.Deserialize<AppSettings>(saved)!;
        Assert.True(loaded.CheckForUpdatesOnStartup);
        Assert.False(loaded.CheckAtStartup);
    }

    [Fact]
    public void The_chosen_number_and_unit_survive_saving()
    {
        var saved = JsonSerializer.Serialize(new AppSettings
        {
            UpdateCheckInterval = new(2, DurationUnit.Days),
            AutoInstallQuietTime = new(3, DurationUnit.Hours),
        });
        var loaded = JsonSerializer.Deserialize<AppSettings>(saved)!;
        Assert.Equal(new DurationSetting(2, DurationUnit.Days), loaded.UpdateCheckInterval);
        Assert.Equal(new DurationSetting(3, DurationUnit.Hours), loaded.AutoInstallQuietTime);
    }

    [Fact]
    public void A_null_in_the_settings_file_is_tolerated()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"UpdateCheckInterval":null,"AutoInstallQuietTime":null}""")!;
        Assert.Equal(AppSettings.DefaultUpdateCheckInterval, settings.UpdateCheckInterval);
        Assert.Equal(AppSettings.DefaultAutoInstallQuietTime, settings.AutoInstallQuietTime);
    }
}
