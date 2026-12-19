using System.Drawing;
using System.Windows.Forms;

namespace BdsManager.Tests;

public class CarryOverDialogTests
{
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(All).Prepend(c);

    private static CarryOverDialog Shown(int first = 0)
    {
        var dialog = new CarryOverDialog(
        [
            new CarryOverServer("Survival", Color.Aqua, "Bedrock level", ["Alex", "Steve"]),
            new CarryOverServer("Creative", Color.Orange, "Flat", []),
            new CarryOverServer("Events", Color.Lime, "Arena", ["Noor"]),
        ], first, SystemIcons.Application) { Opacity = 0 };
        dialog.Show();
        return dialog;
    }

    [Fact]
    public void The_running_servers_are_listed_and_the_one_selected_is_kept() => OreTests.OnUiThread(() =>
    {
        using var dialog = Shown(first: 1);
        var list = All(dialog).OfType<OreListView>().Single();
        Assert.Equal(["Survival", "Creative", "Events"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
        Assert.Equal("2", list.Items[0].SubItems[3].Text);
        Assert.Equal(1, dialog.Chosen);
        Assert.Contains(All(dialog).OfType<Label>(), l => l.Text == "Which instance would you like to load in Single-Instance Mode?");

        // Creative is kept: the two others are stopped, with three players online on them.
        var effect = All(dialog).OfType<Label>().First(l => l.Text.Contains("stays running"));
        Assert.Contains("\"Creative\"", effect.Text);
        Assert.Contains("The other 2 servers are stopped safely first.", effect.Text);
        Assert.Contains("Players online on the servers that are stopped: 3.", effect.Text);

        list.Items[0].Selected = true; // Survival is kept: only Noor is on a server that is stopped
        Assert.Equal(0, dialog.Chosen);
        Assert.Contains("Players online on the servers that are stopped: 1.", effect.Text);
    });

    [Fact]
    public void A_stopped_instance_can_be_loaded_and_every_running_server_is_then_stopped() => OreTests.OnUiThread(() =>
    {
        using var dialog = new CarryOverDialog(
        [
            new CarryOverServer("Survival", Color.Aqua, "Bedrock level", ["Alex", "Steve"]),
            new CarryOverServer("Creative", Color.Orange, "Flat", [], Running: false),
            new CarryOverServer("Events", Color.Lime, "Arena", [], Running: false),
        ], 0, SystemIcons.Application) { Opacity = 0 };
        dialog.Show();
        var list = All(dialog).OfType<OreListView>().Single();
        Assert.Equal(["Running", "Stopped", "Stopped"], list.Items.Cast<ListViewItem>().Select(i => i.SubItems[2].Text));
        Assert.Equal("—", list.Items[1].SubItems[3].Text);

        // The one that runs is selected: nothing is stopped.
        var effect = All(dialog).OfType<Label>().First(l => l.Text.Contains("after the switch"));
        Assert.Contains("\"Survival\" stays running", effect.Text);
        Assert.Contains("The other instances are kept", effect.Text);
        Assert.DoesNotContain("stopped safely", effect.Text);

        list.Items[1].Selected = true; // Creative is loaded: Survival is stopped, with its two players
        Assert.Contains("\"Creative\" is shown after the switch.", effect.Text);
        Assert.DoesNotContain("stays running", effect.Text);
        Assert.Contains("The other server is stopped safely first.", effect.Text);
        Assert.Contains("Players online on the servers that are stopped: 2.", effect.Text);
        Assert.Contains("Alex", effect.Text);
        Assert.Contains("Steve", effect.Text);
    });

    [Fact]
    public void Confirm_is_green_Cancel_is_red_and_Confirm_needs_a_server() => OreTests.OnUiThread(() =>
    {
        using var dialog = Shown();
        var confirm = All(dialog).OfType<OreButton>().First(b => b.Text == "Confirm");
        var cancel = All(dialog).OfType<OreButton>().First(b => b.Text == "Cancel");
        Assert.Equal((ButtonKind.Primary, ButtonKind.Destructive), (confirm.Kind, cancel.Kind));
        All(dialog).OfType<OreListView>().Single().SelectedItems.Clear();
        Assert.False(confirm.Enabled);
        Assert.Equal(-1, dialog.Chosen);
    });
}
