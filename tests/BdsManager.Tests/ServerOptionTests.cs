using System.Drawing;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

[Collection("Language")]
public sealed class ServerOptionTests
{
    public ServerOptionTests() => Lang.Use(Lang.English);

    private static readonly IReadOnlyList<ServerOption> All = ServerOptions.All();
    private static ServerOption Option(string id) => All.Single(o => o.Id == id);
    private static Dictionary<string, string> Set(params (string Key, string Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

    private const string Sample =
        "server-name=Dedicated Server\n# Used as the server name\n\nmax-threads=8\n# Maximum number of threads\n\n# server-ip=\n# The address to listen on.\n\n" +
        "#script-watchdog-hang-threshold=10000\n# In milliseconds\n\nbrand-new-switch=true\n# What it does,\n# on two lines.\n\n#brand-new-limit=5\n# A commented-out one.\n";

    [Fact]
    public void Ids_are_unique_and_none_has_a_place_elsewhere()
    {
        Assert.Equal(All.Count, All.Select(o => o.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(All, o => ServerOptions.Elsewhere.Contains(o.Id));
        Assert.DoesNotContain(All, o => o.Kind == OptionKind.Other);
    }

    [Fact]
    public void Every_default_and_every_commented_out_value_is_one_the_server_takes()
    {
        foreach (var option in All)
        {
            if (option.Default is { Length: > 0 } normal) Assert.True(option.Problem(normal) == null, $"{option.Id}={normal}");
            if (option.Sample is { Length: > 0 } sample) Assert.True(option.Problem(sample) == null, $"{option.Id}={sample}");
        }
    }

    [Fact]
    public void Settings_BDS_Manager_does_not_know_are_listed_with_the_comment_of_the_file()
    {
        var unknown = ServerOptions.Unknown(Sample, All.Select(o => o.Id));
        Assert.Equal(["brand-new-switch", "brand-new-limit"], unknown.Select(o => o.Id));
        Assert.Equal("What it does, on two lines.", unknown[0].Description);
        Assert.Equal(OptionType.Switch, unknown[0].Type);
        Assert.Null(unknown[0].Sample);
        Assert.Equal("5", unknown[1].Sample);
        Assert.All(unknown, o => Assert.Equal(OptionKind.Other, o.Kind));
    }

    [Theory]
    [InlineData("max-threads", "8", true)]
    [InlineData("max-threads", "-1", false)]
    [InlineData("max-threads", "", false)]
    [InlineData("max-threads", "99999", false)]
    [InlineData("persistent-ticking-area-max-count", "unlimited", true)]
    [InlineData("server-build-radius-ratio", "0.5", true)]
    [InlineData("server-build-radius-ratio", "1.5", false)]
    [InlineData("server-build-radius-ratio", "0,5", false)]
    [InlineData("server-build-radius-ratio", "Disabled", true)]
    [InlineData("chat-restriction", "Dropped", true)]
    [InlineData("chat-restriction", "Loud", false)]
    [InlineData("online-mode", "yes", false)]
    [InlineData("server-ip", "", true)]
    [InlineData("server-ip", "10.0.0.1", true)]
    [InlineData("server-ip", "somewhere", false)]
    [InlineData("script-debugger-auto-attach-connect-address", "localhost:19144", true)]
    [InlineData("script-debugger-auto-attach-connect-address", "localhost", false)]
    [InlineData("script-debugger-passcode", "a\nonline-mode=false", false)]
    public void Only_values_the_server_takes_are_accepted(string id, string value, bool fine) => Assert.Equal(fine, Option(id).Problem(value) == null);

    [Fact]
    public void A_setting_that_is_not_set_has_the_default()
    {
        var threads = Option("max-threads");
        Assert.Equal("8", threads.In(Set()));
        Assert.False(threads.IsChanged(Set()));
        Assert.True(threads.IsChanged(Set(("max-threads", "4"))));
        Assert.False(Option("server-authoritative-entity-attack-range-tolerance").IsChanged(Set(("server-authoritative-entity-attack-range-tolerance", "0.50"))));
        Assert.False(Option("online-mode").IsChanged(Set(("online-mode", "TRUE"))));
    }

    [Fact]
    public void Changing_a_commented_out_setting_and_back_leaves_the_file_as_it_was()
    {
        foreach (var content in new[] { Sample, Sample.Replace("\n", "\r\n") })
        {
            var changed = ServerProperties.Apply(content, Set(("script-watchdog-hang-threshold", "500")));
            Assert.Equal("500", ServerProperties.Parse(changed)["script-watchdog-hang-threshold"]);
            Assert.Equal(content, ServerProperties.CommentOut(changed, Set(("script-watchdog-hang-threshold", "10000"))));
        }
    }

    [Fact]
    public void The_file_is_copied_before_a_change()
    {
        var folder = Directory.CreateTempSubdirectory("bds-options");
        try
        {
            var path = Path.Combine(folder.FullName, ServerProperties.FileName);
            File.WriteAllText(path, Sample);
            var copy = Path.Combine(folder.FullName, "copy");
            ServerProperties.Change(path, Set(("max-threads", "4")), Set(), copy);
            Assert.Equal(Sample, File.ReadAllText(Path.Combine(copy, ServerProperties.FileName)));
            Assert.Equal(Sample.Replace("max-threads=8", "max-threads=4"), File.ReadAllText(path));
            ServerProperties.Change(path, Set(), Set(("max-threads", "8")), null);
            Assert.Contains("#max-threads=8\n", File.ReadAllText(path));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(1300)]
    [InlineData(700)]
    [InlineData(420)]
    public void Cards_fit_the_width_and_do_not_overlap(int width)
    {
        OreTests.OnUiThread(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, 900) };
            var list = new ServerOptionList(new Panel { Height = 40 });
            form.Controls.Add(list);
            var cards = All.Select(o => new ServerOptionCard(o)).ToList();
            foreach (var card in cards) card.ShowValue(Set(("max-threads", "4"), ("chat-restriction", "Disabled")), canChange: true, restart: false);
            Assert.True(list.Show(cards));
            Assert.False(list.Show(cards));
            form.Show();
            Application.DoEvents();
            for (var i = 0; i < cards.Count; i++)
            {
                Assert.True(cards[i].Right <= width, cards[i].Option.Id);
                if (i > 0) Assert.False(cards[i].Bounds.IntersectsWith(cards[i - 1].Bounds), cards[i].Option.Id);
                foreach (Control c in cards[i].Controls)
                    Assert.True(!c.Visible || cards[i].ClientRectangle.Contains(c.Bounds), $"{cards[i].Option.Id}: {c.GetType().Name} {c.Bounds} in {cards[i].ClientRectangle}");
            }
            list.Show([.. cards.Take(2)]);
            Assert.Equal(2, list.Controls.OfType<ServerOptionCard>().Count(c => c.Visible));
        });
    }

    [Fact]
    public void There_is_no_empty_line_under_the_buttons_at_any_width()
    {
        OreTests.OnUiThread(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(900, 900) };
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
            foreach (var width in new[] { 180, 190, 90, 150, 130 }) buttons.Controls.Add(new Panel { Size = new Size(width, 34) });
            var list = new ServerOptionList(new StackedPanel(new Panel { MinimumSize = new Size(0, 20) }, buttons));
            form.Controls.Add(list);
            var card = new ServerOptionCard(Option("max-threads"));
            card.ShowValue(Set(), canChange: true, restart: false);
            list.Show([card]);
            form.Show();
            for (var width = 900; width >= 300; width -= 5)
            {
                // The last button comes and goes, as Restart Server does.
                foreach (var shown in new[] { true, false })
                {
                    buttons.Controls[4].Visible = shown;
                    form.ClientSize = new Size(width, 900);
                    list.PerformLayout();
                    var bottom = buttons.Controls.Cast<Control>().Where(c => c.Visible).Max(c => c.Bottom + c.Margin.Bottom);
                    Assert.Equal(bottom, buttons.Height);
                    Assert.InRange(card.Top - buttons.Parent!.Bottom, 1, 20);
                }
            }
        });
    }

    [Fact]
    public void Hidden_parts_take_no_room_also_while_the_section_is_folded_in()
    {
        OreTests.OnUiThread(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, ClientSize = new Size(500, 600) };
            var text = new Label { Text = string.Join(" ", Enumerable.Repeat("A long explanation that has to wrap.", 12)), UseMnemonic = false };
            var tools = new Label { Text = "Buttons", MinimumSize = new Size(0, 40), MaximumSize = new Size(0, 40) };
            var stack = new StackedPanel(text, tools);
            form.Controls.Add(stack);
            form.Show();
            var both = stack.GetPreferredSize(new Size(400, 0)).Height;
            Assert.True(text.GetPreferredSize(new Size(400, 0)).Height > 2 * text.Font.Height, "the text wraps");
            stack.SetShown(tools, false);
            Assert.Equal(both - 40, stack.GetPreferredSize(new Size(400, 0)).Height);
            stack.Visible = false; // folded in: Visible is false for all of them
            Assert.Equal(both - 40, stack.GetPreferredSize(new Size(400, 0)).Height);
            stack.SetShown(tools, true);
            Assert.Equal(both, stack.GetPreferredSize(new Size(400, 0)).Height);
        });
    }

    [Fact]
    public void A_card_reports_only_what_the_user_chose()
    {
        OreTests.OnUiThread(() =>
        {
            var chosen = new List<(string, string?)>();
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, ClientSize = new Size(900, 300) };
            var card = new ServerOptionCard(Option("online-mode")) { Dock = DockStyle.Fill };
            card.Chosen += (o, value) => chosen.Add((o.Id, value));
            form.Controls.Add(card);
            form.Show();
            card.ShowValue(Set(("online-mode", "false")), canChange: true, restart: false);
            Assert.Empty(chosen);
            card.Controls.OfType<OreButton>().Single().PerformClick(); // Use Default
            card.Controls.OfType<OreCheckBox>().Single().Checked = true;
            Assert.Equal([("online-mode", null), ("online-mode", "true")], chosen);
        });
    }
}

public sealed class InstanceCardColumnTests
{
    [Fact]
    public void Columns_get_what_their_text_needs_and_share_the_rest()
    {
        var widths = InstanceCard.ColumnWidths([(200, 48), (100, 20), (50, 11), (90, 21)], 640);
        Assert.InRange(widths.Sum(), 636, 640);
        Assert.True(widths[2] >= 50 && widths[3] >= 90 && widths[0] >= 200);
    }

    [Fact]
    public void Short_columns_keep_their_width_when_there_is_no_room_for_all()
    {
        var widths = InstanceCard.ColumnWidths([(400, 48), (300, 20), (50, 11), (90, 21)], 500);
        Assert.Equal(50, widths[2]);
        Assert.Equal(90, widths[3]);
        Assert.Equal(180, widths[0]);
        Assert.Equal(180, widths[1]);
    }
}
