using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

public sealed class ThemeTests
{
    [Fact]
    public void The_first_theme_is_Bedrock_and_an_unknown_name_falls_back_to_it()
    {
        Assert.Equal("bedrock", OreThemes.All[0].Id);
        Assert.Same(OreThemes.All[0], OreThemes.Find(null));
        Assert.Same(OreThemes.All[0], OreThemes.Find("no-such-theme"));
        Assert.Same(OreThemes.Java, OreThemes.Find("JAVA"));
        Assert.Equal(OreThemes.All.Count, OreThemes.All.Select(t => t.Id).Distinct().Count());
        Assert.Equal(OreThemes.All.Count, OreThemes.All.Select(t => t.Name).Distinct().Count());
    }

    /// <summary>A control is recoloured by the colour it has, so two roles must not share a colour within a theme.</summary>
    [Fact]
    public void The_colours_of_controls_all_differ_within_a_theme() => Assert.All(OreThemes.All, theme =>
    {
        var colours = theme.ControlColours.Select(c => c.ToArgb()).ToList();
        Assert.Equal(colours.Count, colours.Distinct().Count());
        Assert.Equal(OreThemes.Bedrock.ControlColours.Count, colours.Count);
    });

    [Fact]
    public void Controls_take_the_colours_of_the_new_theme() => OreTests.OnUiThread(() =>
    {
        var (bedrock, java) = (OreThemes.Bedrock, OreThemes.Java);
        using var panel = new Panel { BackColor = bedrock.Panel, ForeColor = bedrock.Text };
        var label = new Label { ForeColor = bedrock.Muted, BackColor = System.Drawing.Color.Fuchsia };
        panel.Controls.Add(label);
        Ore.Recolour(panel, bedrock, java);
        Assert.Equal(java.Panel.ToArgb(), panel.BackColor.ToArgb());
        Assert.Equal(java.Muted.ToArgb(), label.ForeColor.ToArgb());
        Assert.Equal(System.Drawing.Color.Fuchsia.ToArgb(), label.BackColor.ToArgb()); // not one of the theme's: kept
        Ore.Recolour(panel, java, bedrock);
        Assert.Equal(bedrock.Panel.ToArgb(), panel.BackColor.ToArgb());
    });

    [Fact]
    public void A_control_without_colours_of_its_own_follows_what_it_is_in() => OreTests.OnUiThread(() =>
    {
        // White is the light theme's lightest panel and Bedrock's text: text that became white must not be taken for that panel.
        var (light, bedrock) = (OreThemes.BedrockLight, OreThemes.Bedrock);
        using var panel = new Panel { BackColor = light.Panel, ForeColor = light.Text };
        var label = new Label();
        panel.Controls.Add(label);
        Ore.Recolour(panel, light, bedrock);
        Assert.Equal(bedrock.Text.ToArgb(), label.ForeColor.ToArgb());
        Assert.Equal(bedrock.Panel.ToArgb(), label.BackColor.ToArgb());
    });
}
