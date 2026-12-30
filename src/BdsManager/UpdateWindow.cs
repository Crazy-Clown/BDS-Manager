namespace BdsManager;

/// <summary>
/// Shown by the new version while it takes the place of the old one, if that takes more than a moment: without it nothing
/// at all is on the screen then, as if BDS Manager had stopped working.
/// </summary>
internal sealed class UpdateWindow : OreForm
{
    private static readonly TimeSpan Moment = TimeSpan.FromSeconds(1.5);

    private UpdateWindow(string title, string text)
    {
        SuspendLayout();
        Font = Ore.Body;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        if (Environment.ProcessPath is { } exe) Icon = Icon.ExtractAssociatedIcon(exe);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(28, 22, 28, 22) };
        stack.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.None, Font = Ore.Heading, UseMnemonic = false, Margin = new Padding(6, 0, 6, 6) });
        stack.Controls.Add(new WaveDots { Anchor = AnchorStyles.None, Margin = new Padding(6, 4, 6, 4), AccessibleName = title });
        stack.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true, MaximumSize = new Size(560, 0), Anchor = AnchorStyles.None, ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(6, 6, 6, 0),
        });
        Controls.Add(stack);
        ResumeLayout(performLayout: true);
    }

    private bool _done;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_done && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; // it closes when the work is done
        base.OnFormClosing(e);
    }

    /// <summary>
    /// Does the work on another thread and returns when it is done. If it takes long, the window is on the screen until the
    /// work calls the action it is given: BDS Manager opens then.
    /// </summary>
    public static void While(Action<Action> work) =>
        While(work, T("Updating BDS Manager"), T("The previous version is closing. The new one opens by itself in a moment."));

    /// <summary>The same for other work before the window of BDS Manager is there.</summary>
    public static void While(Action<Action> work, string title, string text)
    {
        using var opens = new ManualResetEventSlim();
        var doing = Task.Run(() =>
        {
            try { work(opens.Set); }
            finally { opens.Set(); }
        });
        if (StoppingWindow.Opening == null && !opens.Wait(Moment) && !ServiceLink.Headless) // that one says so already
        {
            using var window = new UpdateWindow(title, text);
            using var timer = new System.Windows.Forms.Timer { Interval = 100 };
            timer.Tick += (_, _) =>
            {
                if (!opens.IsSet) return;
                timer.Stop();
                window._done = true;
                window.Close();
            };
            timer.Start();
            Application.Run(window);
        }
        doing.GetAwaiter().GetResult();
    }
}
