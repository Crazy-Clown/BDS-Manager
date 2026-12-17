using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Xunit;

namespace BdsManager.Tests;

public class SectionTests
{
    private static OreSection Section(out Panel inside)
    {
        inside = new Panel { Size = new Size(300, 200), MinimumSize = new Size(300, 200), AutoSize = true, Dock = DockStyle.Fill };
        var section = new OreSection { Text = "Title", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        section.Controls.Add(inside);
        return section;
    }

    [Fact]
    public void A_section_folds_in_to_its_title_bar_and_out_to_the_size_it_had()
    {
        using var plain = Section(out _);
        using var section = Section(out var inside);
        section.MakeCollapsible();
        var open = section.GetPreferredSize(new Size(500, 0));
        Assert.Equal(plain.GetPreferredSize(new Size(500, 0)).Height, open.Height);

        section.Collapsed = true;
        Assert.InRange(section.GetPreferredSize(new Size(500, 0)).Height, 20, 60);
        section.Collapsed = false;
        Assert.Equal(open, section.GetPreferredSize(new Size(500, 0)));
        Assert.False(inside.IsDisposed);
    }

    [Fact]
    public void Folding_from_code_is_not_reported_as_the_users_choice()
    {
        using var section = Section(out _);
        section.MakeCollapsible();
        var times = 0;
        section.CollapsedChanged += (_, _) => times++;
        section.Collapsed = true;
        Assert.Equal(0, times);
    }

    [Fact]
    public void Open_sections_are_remembered_for_all_instances()
    {
        Assert.Empty(new AppSettings().OpenSections);
        var json = JsonSerializer.Serialize(new AppSettings { OpenSections = ["discord"] });
        Assert.Equal(["discord"], JsonSerializer.Deserialize<AppSettings>(json)!.OpenSections);
        Assert.True(typeof(AppSettings).GetProperty(nameof(AppSettings.OpenSections))!.IsDefined(typeof(AppWideAttribute), false));
    }
}
