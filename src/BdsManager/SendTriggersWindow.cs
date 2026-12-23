namespace BdsManager;

/// <summary>"Send Triggers": a switch for each thing an email can be sent about. Each counts as soon as it is switched.</summary>
internal sealed class SendTriggersWindow : OreForm
{
    public SendTriggersWindow(Func<DiscordEvent, bool> wanted, Action<DiscordEvent, bool> change, Icon icon)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Send Triggers");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        // Two columns, filled from top to bottom.
        var events = DiscordSettings.PrivateEvents;
        var rows = (events.Count + 1) / 2;
        var choices = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        for (var i = 0; i < events.Count; i++)
        {
            var what = events[i];
            var box = new OreCheckBox { Text = MainForm.DiscordEventName(what), AutoSize = true, Switch = true, Checked = wanted(what), Margin = new Padding(6, 6, 30, 6) };
            box.CheckedChanged += (_, _) => change(what, box.Checked);
            choices.Controls.Add(box, i / rows, i % rows);
        }

        var close = new OreButton { Text = T("Close"), AutoSize = true, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right, Margin = new Padding(3, 14, 3, 0), MinimumSize = new Size(110, 0) };
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(new Label { Text = T("Send an email when this happens, for every instance:"), AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 0, 3, 8) });
        stack.Controls.Add(choices);
        stack.Controls.Add(close);
        Controls.Add(stack);
        CancelButton = close;
        TitleStrip.OnTopOf(this, OreIcons.Email);
        ResumeLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
