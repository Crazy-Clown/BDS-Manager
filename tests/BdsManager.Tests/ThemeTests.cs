using System.Drawing;
using System.Text.Json;
using BdsManager;

namespace BdsManager.Tests;

public sealed class ThemeTests
{
    [Fact]
    public void Status_colours_convert_to_dark_and_back()
    {
        foreach (var light in new[] { Color.DarkGreen, Color.ForestGreen, Color.DarkOrange, Color.Firebrick, Color.DarkRed, Color.RoyalBlue })
        {
            var dark = Theme.Convert(light, dark: true);
            Assert.True(dark.GetBrightness() > light.GetBrightness() || dark == Color.Orange, $"{dark} on a dark background");
            Assert.Equal(dark, Theme.Convert(dark, dark: true));
            Assert.Equal(light, Theme.Convert(dark, dark: false));
        }
    }

    [Fact]
    public void Other_colours_are_left_alone() =>
        Assert.Equal(SystemColors.GrayText, Theme.Convert(SystemColors.GrayText, dark: true));

    [Fact]
    public void Dark_mode_is_off_until_chosen() =>
        Assert.False(JsonSerializer.Deserialize<AppSettings>("{}")!.DarkMode);
}
