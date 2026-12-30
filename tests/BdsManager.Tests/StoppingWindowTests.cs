using System.Drawing;
using System.Windows.Forms;

namespace BdsManager.Tests;

public class StoppingWindowTests
{
    [Fact]
    public void The_dots_bounce_one_after_the_other_and_rest_between_waves()
    {
        Assert.Equal(0, WaveDots.Lift(0, 0), 3);
        Assert.Equal(1, WaveDots.Lift(0, 0.3), 3);            // the top of the first dot's bounce
        Assert.True(WaveDots.Lift(1, 0.3) < WaveDots.Lift(0, 0.3)); // the next one is still on its way up
        Assert.Equal(1, WaveDots.Lift(4, 0.3 + 4 * 0.13), 3);  // the last one gets there later
        Assert.All(Enumerable.Range(0, WaveDots.Count), dot => Assert.Equal(0, WaveDots.Lift(dot, 1.4), 3)); // all at rest
        Assert.Equal(WaveDots.Lift(2, 0.5), WaveDots.Lift(2, 0.5 + 1.5), 3); // and again
        Assert.All(Enumerable.Range(0, 300), n => Assert.InRange(WaveDots.Lift(n % 5, n / 20.0), 0, 1));
    }

    [Fact]
    public void It_switches_the_window_behind_off_and_cannot_be_closed_until_it_is_done() => OreTests.OnUiThread(() =>
    {
        using var main = new Form { Opacity = 0, ShowInTaskbar = false };
        main.Show();
        using var window = new StoppingWindow(main, 3, SystemIcons.Application) { Opacity = 0 };
        window.Open();
        Assert.True(window.Shown);
        Assert.False(IsWindowEnabled(main.Handle));
        Assert.Equal("Stopping Servers", WindowText(window.PopupHandle));

        PostMessage(window.PopupHandle, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE, as Alt+F4
        Thread.Sleep(300);
        Assert.True(window.Shown);

        window.Done();
        Assert.True(IsWindowEnabled(main.Handle));
        Assert.True(SpinWait.SpinUntil(() => !window.Shown, TimeSpan.FromSeconds(5)));
    });

    [Fact]
    public void The_dots_keep_moving_while_the_main_window_is_busy() => OreTests.OnUiThread(() =>
    {
        using var main = new Form { Opacity = 0, ShowInTaskbar = false };
        main.Show();
        using var window = new StoppingWindow(main, 3, SystemIcons.Application) { Opacity = 0 };
        window.Open();
        var before = window.DotsPainted;
        Thread.Sleep(800); // the main window's thread does nothing else meanwhile, as when many servers stop at once
        Assert.True(window.DotsPainted - before >= 5, $"drawn {window.DotsPainted - before} times");
        window.Done();
    });

    [Fact]
    public void With_steps_it_shows_which_one_goes_on() => OreTests.OnUiThread(() =>
    {
        using var main = new Form { Opacity = 0, ShowInTaskbar = false };
        main.Show();
        using var window = new StoppingWindow(main, SystemIcons.Application, "Repairing", "This takes a while.", 4) { Opacity = 0 };
        window.Open();
        Assert.True(window.Shown);
        window.Step(2, "Set the rules");
        Assert.True(SpinWait.SpinUntil(() => window.BarText == "Step 3 of 4: Set the rules", TimeSpan.FromSeconds(5)), window.BarText);
        window.Done();
        Assert.True(IsWindowEnabled(main.Handle));
    });

    [Fact]
    public void A_copy_can_lock_the_window_behind_until_it_is_done() => OreTests.OnUiThread(() =>
    {
        using var main = new Form { Opacity = 0, ShowInTaskbar = false };
        main.Show();
        using var window = new BackupProgressForm("Copying", "Copying", "", SystemIcons.Application, () => { }) { Opacity = 0 };
        window.ShowOver(main);
        Assert.False(IsWindowEnabled(main.Handle));
        Assert.True(IsWindowEnabled(window.Handle)); // Cancel can be pressed
        window.Finish();
        Assert.True(IsWindowEnabled(main.Handle));
    });

    [Fact]
    public void A_place_that_cannot_be_read_shows_nothing()
    {
        foreach (var place in new[] { null, "", "1,2", "a,b,3", "1,2,0", "1,2,99" })
        {
            StoppingWindow.ShowOpening(place, "Opening", "", "Open");
            Assert.Null(StoppingWindow.Opening);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int most);

    private static string WindowText(IntPtr window)
    {
        var text = new System.Text.StringBuilder(256);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }
}

public class WaveDotsThemeTests
{
    [Fact]
    public void The_dots_stand_out_in_every_theme_on_a_button_and_in_the_pop_up() => OreTests.OnUiThread(() =>
    {
        var before = Ore.Theme;
        try
        {
            Assert.True(OreThemes.All.Count >= 6);
            foreach (var theme in OreThemes.All)
            {
                Ore.Use(theme);
                foreach (var (where, background, wanted) in new[] { ("a button", Ore.GreySkin.Face, Ore.GreySkin.Ink), ("the pop-up", Ore.Panel, Ore.Text) })
                {
                    var (resting, up) = WaveDots.ColoursOn(background, wanted);
                    Assert.True(WaveDots.Contrast(resting, background) >= 3, $"{theme.Id}: a dot at rest on {where}");
                    Assert.True(WaveDots.Contrast(up, background) >= 4.5, $"{theme.Id}: a dot at the top on {where}");
                }
            }
        }
        finally { Ore.Use(before); }
    });
}
