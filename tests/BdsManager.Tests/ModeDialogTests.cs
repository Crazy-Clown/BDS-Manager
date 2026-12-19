using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace BdsManager.Tests;

public class ModeDialogTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static T Field<T>(object of, string name) => (T)of.GetType().GetField(name, Hidden)!.GetValue(of)!;

    private static void Raise(Control control, string method) =>
        typeof(Control).GetMethod(method, Hidden)!.Invoke(control, [EventArgs.Empty]);

    [Fact]
    public void The_box_is_about_the_tile_pointed_at_and_otherwise_the_one_chosen() => OreTests.OnUiThread(() =>
    {
        using var window = new ModeDialog(BdsMode.Multi, switching: true, SystemIcons.Application) { Opacity = 0 };
        window.Show();
        var (single, multi) = (Field<Control>(window, "_single"), Field<Control>(window, "_multi"));
        var (about, points) = (Field<Control>(window, "_about"), Field<Control>(window, "_points"));
        string[] one = ["Run and manage a single Bedrock server", "Manage multiple worlds", "Add-on support"];
        string[] many = ["Run and manage multiple Bedrock Servers", "Manage multiple worlds per instance", "Add-on support"];
        void Shows(string title, string[] lines)
        {
            Assert.Equal(title, about.Text);
            Assert.Equal(lines, points.Text.Split('\n').Select(l => l.TrimStart('•', ' ')));
        }

        Shows("Multi-Instance Mode", many); // as it opens: the mode in use
        Raise(single, "OnGotFocus");       // the keyboard focus on the other tile changes nothing
        Shows("Multi-Instance Mode", many);

        Raise(single, "OnClick");
        Shows("Single-Instance Mode", one);
        Raise(multi, "OnClick"); // chosen with nothing "left" in between: the box still follows
        Shows("Multi-Instance Mode", many);

        Raise(single, "OnMouseEnter"); // pointing at the other tile shows that one
        Shows("Single-Instance Mode", one);
        Raise(multi, "OnMouseEnter");  // straight onto the other tile: its "entered" comes first…
        Raise(single, "OnMouseLeave"); // …and the late "left" of the first changes nothing
        Shows("Multi-Instance Mode", many);
        Raise(single, "OnMouseEnter");
        Raise(single, "OnMouseLeave"); // off the tiles: back to the chosen mode
        Shows("Multi-Instance Mode", many);
    });
}
