using System.Drawing;
using System.Windows.Forms;

namespace BdsManager.Tests;

public class InstanceSortTests
{
    private static InstanceInfo Info(Instance instance) =>
        new(instance, instance.Name, Color.Aqua, "", "World", new InstancePorts(19132, null, null, null, false), "Offline", Color.Gray,
            Running: false, CanStart: true, CanStop: false, Process: null, Players: null, IsOpen: false, Version: "1.0");

    private static (Form Window, InstanceCards Cards, List<Instance> All, List<(string Name, int Place)> Moves) Shown(params string[] names)
    {
        var all = names.Select(n => new Instance { Name = n, Folder = @"C:\none\" + n }).ToList();
        var cards = new InstanceCards { Dock = DockStyle.None, AutoSize = false, Size = new Size(900, 400) };
        var moves = new List<(string, int)>();
        cards.MoveRequested += (instance, place) => moves.Add((instance.Name, place));
        var window = new Form { Opacity = 0, ClientSize = new Size(900, 400), StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
        window.Controls.Add(cards);
        window.Show();
        cards.Show([.. all.Select(Info)]);
        cards.PerformLayout();
        return (window, cards, all, moves);
    }

    [Fact]
    public void The_first_card_can_only_go_down_and_the_last_only_up() => OreTests.OnUiThread(() =>
    {
        var (window, cards, _, moves) = Shown("One", "Two", "Three");
        using (window)
        {
            Assert.Equal([(false, true), (true, true), (true, false)], cards.Cards.Select(c => (c.Sort.CanUp, c.Sort.CanDown)));
            Assert.All(cards.Cards, c => Assert.True(c.Sort.Visible));

            cards.Cards[0].Sort.Press(-1); // dimmed: nothing happens
            cards.Cards[2].Sort.Press(1);
            Assert.Empty(moves);
            cards.Cards[0].Sort.Press(1);
            cards.Cards[2].Sort.Press(-1);
            Assert.Equal([("One", 1), ("Three", 1)], moves);
        }
    });

    [Fact]
    public void A_new_order_moves_the_cards_on_screen() => OreTests.OnUiThread(() =>
    {
        var (window, cards, all, _) = Shown("One", "Two", "Three");
        using (window)
        {
            cards.Show([Info(all[1]), Info(all[2]), Info(all[0])]);
            var byPlace = cards.Cards.OrderBy(c => c.Top).Select(c => c.Instance.Name);
            Assert.Equal(["Two", "Three", "One"], byPlace);
            Assert.Equal(3, cards.Cards.Select(c => c.Top).Distinct().Count());
            Assert.Equal([(false, true), (true, true), (true, false)], cards.Cards.Select(c => (c.Sort.CanUp, c.Sort.CanDown)));
        }
    });

    [Fact]
    public void A_single_card_has_no_arrows() => OreTests.OnUiThread(() =>
    {
        var (window, cards, _, _) = Shown("Only");
        using (window) Assert.False(cards.Cards[0].Sort.Visible);
    });

    [Fact]
    public void A_card_that_is_dragged_shows_the_line_and_goes_where_it_is_dropped() => OreTests.OnUiThread(() =>
    {
        var (window, cards, _, moves) = Shown("One", "Two", "Three");
        using (window)
        {
            var first = cards.Cards[0];
            var start = first.PointToScreen(new Point(300, 60));
            cards.HoldNow(first, start);
            cards.DragTo(first, start); // not moved yet: a click, no line
            Assert.False(cards.LineNow.Shown);

            // Onto the lower half of the last card: after it.
            var last = cards.Cards[2];
            cards.DragTo(first, last.PointToScreen(new Point(300, last.Height - 10)));
            Assert.Equal((true, 3), cards.LineNow);
            // Just below itself is where it is already.
            cards.DragTo(first, first.PointToScreen(new Point(300, first.Height - 5)));
            Assert.False(cards.LineNow.Shown);
            // Onto the lower half of the second card: between the second and the third.
            cards.DragTo(first, cards.Cards[1].PointToScreen(new Point(300, cards.Cards[1].Height - 10)));
            Assert.Equal((true, 2), cards.LineNow);

            cards.DropNow(first);
            Assert.False(cards.LineNow.Shown); // the line goes when it is let go
            Assert.Equal([("One", 1)], moves); // after "Two"
        }
    });

    [Fact]
    public void A_card_that_isnt_held_long_enough_isnt_dragged() => OreTests.OnUiThread(() =>
    {
        Assert.Equal(20, InstanceCards.HoldMilliseconds);
        var (window, cards, _, moves) = Shown("One", "Two");
        using (window)
        {
            // Never held: moving the mouse does nothing.
            cards.DragTo(cards.Cards[0], cards.Cards[1].PointToScreen(new Point(300, 90)));
            cards.DropNow(cards.Cards[0]);
            Assert.False(cards.LineNow.Shown);
            Assert.Empty(moves);
        }
    });
}

public class StartingButtonTests
{
    [Fact]
    public void While_it_starts_the_Start_button_stays_grey_with_dots_and_a_tip() => OreTests.OnUiThread(() =>
    {
        var instance = new Instance { Name = "One", Folder = @"C:\none\One" };
        InstanceInfo Info(bool running, bool starting) =>
            new(instance, "One", System.Drawing.Color.Aqua, "", "World", new InstancePorts(19132, null, null, null, false), "Offline", System.Drawing.Color.Gray,
                Running: running, CanStart: !running, CanStop: running, Process: null, Players: null, IsOpen: false, Version: "1.0", Starting: starting);
        var cards = new InstanceCards { Dock = System.Windows.Forms.DockStyle.None, AutoSize = false, Size = new System.Drawing.Size(900, 200) };
        using var window = new System.Windows.Forms.Form { Opacity = 0, ClientSize = new System.Drawing.Size(900, 200) };
        window.Controls.Add(cards);
        window.Show();

        cards.Show([Info(running: false, starting: false)]);
        var card = cards.Cards[0];
        var size = card.Start.Size;
        Assert.True(card.Start.Visible && !card.Start.Busy && !card.Stop.Visible);

        cards.Show([Info(running: true, starting: true)]); // clicked: on its way
        Assert.True(card.Start.Visible && card.Start.Busy && card.Start.Enabled && !card.Stop.Visible);
        Assert.Equal(size, card.Start.Size); // the same button, the same size
        Assert.Equal("Starting…", card.Start.BusyTipNow);
        var clicks = 0;
        cards.StartClicked += _ => clicks++;
        card.Start.PerformClick(); // does nothing meanwhile
        Assert.Equal(0, clicks);

        cards.Show([Info(running: true, starting: false)]); // up
        Assert.True(!card.Start.Visible && !card.Start.Busy && card.Stop.Visible);
        Assert.Equal("", card.Start.BusyTipNow);
    });
}
