using System.Reflection;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>The controls in the Ore UI look that do more than paint: the number box, the choice buttons, the messages.</summary>
public sealed class OreTests
{
    [Fact]
    public void Pixel_fonts_are_inside_the_program()
    {
        Assert.Equal("Pixelify Sans", Ore.Label.FontFamily.Name);
        Assert.Equal("Jersey 10", Ore.Hero.FontFamily.Name);
    }

    /// <summary>Windows can ask for a row without asking for its cells, and the text must still be there.</summary>
    [Fact]
    public void A_list_row_is_drawn_with_the_text_of_every_column() => OnUiThread(() =>
    {
        using var list = new OreListView { Width = 600, Height = 200 };
        list.Columns.Add("Name", 150);
        list.Columns.Add("XUID", 200);
        list.Columns.Add("Limit", 200);
        list.Items.Add(new ListViewItem(["Alex", "2535400000000001", "Yes"]));
        using var picture = new System.Drawing.Bitmap(550, 30);
        using var g = System.Drawing.Graphics.FromImage(picture);
        var row = new System.Drawing.Rectangle(0, 0, 550, 30);
        typeof(OreListView).GetMethod("OnDrawItem", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(list, [new DrawListViewItemEventArgs(g, list.Items[0], row, 0, ListViewItemStates.Default)]);
        g.Flush();
        bool TextBetween(int from, int to) => Enumerable.Range(from, to - from).Any(x => Enumerable.Range(0, 30).Any(y => picture.GetPixel(x, y).GetBrightness() > 0.6));
        Assert.True(TextBetween(0, 150));
        Assert.True(TextBetween(150, 350));
        Assert.True(TextBetween(350, 550));
    });

    [Theory]
    [InlineData("20", 20)]
    [InlineData("2", 4)]     // below the minimum
    [InlineData("500", 99)]  // above the maximum
    [InlineData("", 10)]     // nothing typed: the last number stays
    public void Number_box_takes_what_was_typed_within_its_limits(string typed, int expected) => OnUiThread(() =>
    {
        using var box = new OreNumberBox { Minimum = 4, Maximum = 99, Value = 10 };
        var changes = 0;
        box.ValueChanged += (_, _) => changes++;
        box.TypedText = typed;
        Assert.Equal(expected, box.Value);
        Assert.Equal(expected.ToString(), box.TypedText);
        Assert.Equal(expected == 10 ? 0 : 1, changes);
    });

    [Fact]
    public void Number_box_minimum_raises_the_number() => OnUiThread(() =>
    {
        using var box = new OreNumberBox { Minimum = 1, Maximum = 99, Value = 3 };
        box.Minimum = 5;
        Assert.Equal(5, box.Value);
    });

    [Fact]
    public void Choice_has_one_chosen_value() => OnUiThread(() =>
    {
        using var choice = new OreChoice("survival", "creative", "adventure");
        Assert.Equal("survival", choice.SelectedItem);
        choice.SelectedIndex = 2;
        Assert.Equal("adventure", choice.SelectedItem);
        Assert.Equal(1, choice.Controls.OfType<RadioButton>().Count(b => b.Checked));
    });

    [Fact]
    public void Message_returns_the_button_pressed_with_its_choices() => OnUiThread(() =>
    {
        var go = new TaskDialogButton("Back Up");
        var full = new TaskDialogRadioButton("Full");
        var page = new TaskDialogPage
        {
            Heading = "Back up?",
            Text = "Text",
            Buttons = { go, TaskDialogButton.Cancel },
            RadioButtons = { new TaskDialogRadioButton("Incremental") { Checked = true }, full },
            Verification = new TaskDialogVerificationCheckBox("Also") { Checked = true },
            AllowCancel = true,
        };
        using var message = new OreMessage(page);
        All(message).OfType<OreRadioButton>().Single(r => r.Text == "Full").Checked = true;
        All(message).OfType<OreCheckBox>().Single().Checked = false;
        Assert.Equal(TaskDialogButton.Cancel, message.Result); // until a button is pressed
        Press(All(message).OfType<OreButton>().Single(b => b.Text == "Back Up"));
        Assert.Equal(go, message.Result);
        Assert.True(full.Checked);
        Assert.False(page.RadioButtons[0].Checked);
        Assert.False(page.Verification!.Checked);
    });

    [Theory]
    [InlineData(null, "Delete it?\n\nIt can't be undone.\n\nReally.", "Delete it?", "It can't be undone.\n\nReally.")]
    [InlineData("Heading", "One\n\nTwo", "Heading", "One\n\nTwo")]
    [InlineData(null, "These are kept:\n\nWorlds", null, "These are kept:\n\nWorlds")] // a list starts here
    [InlineData(null, "One paragraph.", null, "One paragraph.")]
    [InlineData(null, "One\nTwo\n\nThree", null, "One\nTwo\n\nThree")]
    public void A_short_first_paragraph_becomes_the_heading(string? heading, string text, string? newHeading, string newText) =>
        Assert.Equal((newHeading, newText), OreMessage.SplitHeading(heading, text));

    [Fact]
    public void A_strip_on_top_moves_the_window_down() => OnUiThread(() =>
    {
        using var window = new Form { AutoScaleDimensions = new System.Drawing.SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new System.Drawing.Size(400, 200) };
        var (free, filling) = (new Panel { Top = 10 }, new Panel { Dock = DockStyle.Fill });
        window.Controls.AddRange([free, filling]);
        TitleStrip.OnTopOf(window, OreIcons.Worlds);
        Assert.Equal(200 + TitleStrip.StripHeight, window.ClientSize.Height);
        Assert.Equal((10 + TitleStrip.StripHeight, TitleStrip.StripHeight), (free.Top, filling.Top));
    });

    [Theory]
    [InlineData(false, "Destructive", "Secondary")] // No is the safe default: Yes is red
    [InlineData(true, "Primary", "Secondary")]
    public void Message_colours_the_button_that_cannot_be_undone(bool yesIsDefault, string yes, string no) => OnUiThread(() =>
    {
        using var message = new OreMessage(new TaskDialogPage
        {
            Text = "Delete?",
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = yesIsDefault ? TaskDialogButton.Yes : TaskDialogButton.No,
        });
        var buttons = All(message).OfType<OreButton>().ToDictionary(b => b.Text, b => b.Kind.ToString());
        Assert.Equal(yes, buttons["Yes"]);
        Assert.Equal(no, buttons["No"]);
        Assert.Equal(yesIsDefault ? "Yes" : "No", ((OreButton)message.AcceptButton!).Text);
    });

    [Fact]
    public void Icons_are_16_by_16()
    {
        foreach (var field in typeof(OreIcons).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(string[])))
        {
            var rows = (string[])field.GetValue(null)!;
            Assert.Equal(OreIcons.Size, rows.Length);
            Assert.All(rows, row => Assert.Equal(OreIcons.Size, row.Length));
        }
    }

    private static void Press(Button button) =>
        typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(button, [EventArgs.Empty]);

    private static IEnumerable<Control> All(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));

    internal static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() => // windows need a single-threaded apartment
        {
            try { test(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
