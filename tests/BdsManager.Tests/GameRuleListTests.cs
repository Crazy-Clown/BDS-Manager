using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

public sealed class GameRuleListTests
{
    /// <summary>Clicks every switch with the mouse, at several window sizes and scroll positions. The page must stay quick and in place.</summary>
    [Theory]
    [InlineData(1180, 600)]
    [InlineData(800, 400)]
    [InlineData(1180, 4400)] // about as tall as all the cards: the scroll bar is just needed, or just not
    public void Switching_rules_never_blocks_the_window(int width, int height)
    {
        var slowest = TimeSpan.Zero;
        var changed = 0;
        var widest = 0;
        var cardCount = 0;
        OreTests.OnUiThread(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height) };
            var list = new GameRuleList();
            form.Controls.Add(list);
            var cards = GameRules.All().Select(r => new GameRuleCard(r)).ToList();
            foreach (var card in cards)
            {
                card.ShowValue(card.Rule.Default, canChange: true, waiting: false);
                card.Chosen += (_, value) =>
                {
                    changed++;
                    card.ShowValue(card.Rule.Default, true, waiting: true);
                    form.BeginInvoke(() => card.ShowValue(value, true, waiting: false)); // the server's answer
                };
            }
            list.Show(cards);
            form.Show();
            Application.DoEvents();
            for (var by = -60; by <= 60; by += 7)
            {
                form.ClientSize = new Size(width, height + by);
                Application.DoEvents();
            }
            foreach (var box in cards.SelectMany(c => c.Controls.OfType<OreCheckBox>()))
            {
                var clock = Stopwatch.StartNew();
                box.Focus();
                PostMessage(box.Handle, 0x201, 1, 20 | 14 << 16);
                PostMessage(box.Handle, 0x202, 0, 20 | 14 << 16);
                Application.DoEvents();
                Application.DoEvents();
                if (clock.Elapsed > slowest) slowest = clock.Elapsed;
            }
            widest = cards.Max(c => c.Right);
            cardCount = cards.Count(c => c.Controls.OfType<OreCheckBox>().Any());
            // A card that leaves the list while it is being switched (the filter "Changed from the default").
            list.Show([.. cards.Skip(5)]);
            list.Show([cards[0]]);
            list.Show([]);
            list.Show(cards);
            Application.DoEvents();
            Assert.False(list.HorizontalScroll.Visible);
        });
        Assert.Equal(cardCount, changed);
        Assert.True(widest <= width, $"{widest}");
        Assert.True(slowest < TimeSpan.FromMilliseconds(500), $"{slowest}");
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}
