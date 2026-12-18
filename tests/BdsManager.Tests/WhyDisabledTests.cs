using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

public sealed class WhyDisabledTests
{
    /// <summary>A greyed-out button gets no mouse events, so its parent shows the tip that says why.</summary>
    [Fact]
    public void A_greyed_out_button_says_why_when_the_mouse_is_over_it()
    {
        var shown = new List<bool>();
        OreTests.OnUiThread(() =>
        {
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(400, 200) };
            var panel = new Panel { Dock = DockStyle.Fill };
            var button = new OreButton { Text = "Backup now", Location = new Point(50, 50), Size = new Size(120, 40), WhyDisabled = "Why" };
            panel.Controls.Add(button);
            form.Controls.Add(panel);
            form.Show();
            button.Enabled = false;
            Application.DoEvents();
            // After the button's own handler: the mouse isn't really there, so Windows says it left at once
            var field = typeof(OreButton).GetField("_whyShown", BindingFlags.NonPublic | BindingFlags.Instance)!;
            panel.MouseMove += (_, _) => shown.Add((bool)field.GetValue(button)!);
            void Move(int x, int y) { PostMessage(panel.Handle, 0x200, 0, x | y << 16); Application.DoEvents(); }

            Move(100, 70); // over it
            Move(10, 10); // beside it
            button.Enabled = true;
            Move(100, 70); // enabled: no tip
            button.Enabled = false;
            button.WhyDisabled = null;
            Move(100, 70); // nothing to say
        });
        Assert.Equal([true, false, false, false], shown);
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}
