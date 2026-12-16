namespace BdsManager;

/// <summary>Asks which settings files to put back to the server's defaults. Nothing is ticked at first.</summary>
public sealed class ResetSettingsDialog : OreForm
{
    private readonly List<(string File, OreCheckBox Box)> _boxes = [];

    /// <summary>The files ticked.</summary>
    public IReadOnlyList<string> Files => [.. _boxes.Where(b => b.Box.Checked).Select(b => b.File)];

    /// <summary>The same, by the names shown.</summary>
    public IReadOnlyList<string> Names => [.. _boxes.Where(b => b.Box.Checked).Select(b => b.Box.Text)];

    public ResetSettingsDialog(Icon icon)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Reset to Defaults");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        void Add(string file, string effect)
        {
            var name = ProtectedFiles.NameOf(file);
            var box = new OreCheckBox { Text = name, AutoSize = true, Margin = new Padding(3, 6, 3, 0), AccessibleDescription = $"{effect} ({file})" };
            _boxes.Add((file, box));
            grid.Controls.Add(box);
            grid.Controls.Add(Note($"{effect}\n{file}", new Padding(33, 0, 3, 6)));
        }
        Add("server.properties",
            T("Back to the standard settings. The loaded world, the ports and the public address stay as they are."));
        Add("permissions.json", T("Every operator and other player permission is removed."));
        Add("allowlist.json", T("Empties the list. While the allowlist is on, nobody can join until you add players again."));
        Add("packetlimitconfig.json", T("Back to the standard limits."));
        Add("profanity_filter.wlist", T("Back to the standard list."));

        var group = new OreSection { Text = T("What do you want to reset?"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        group.Controls.Add(grid);

        var reset = new OreButton { Text = T("Reset"), AutoSize = true, Kind = ButtonKind.Destructive, Enabled = false, DialogResult = DialogResult.OK };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        foreach (var (_, box) in _boxes) box.CheckedChanged += (_, _) => reset.Enabled = Files.Count > 0;
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty,
        };
        buttons.Controls.AddRange([cancel, reset]);

        var all = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        all.Controls.Add(group);
        all.Controls.Add(Note(T("This happens straight away. If the server is running, it has to stop first. " +
                                "Your current settings are saved, and you can bring them back with Restore Settings…"), new Padding(6, 4, 3, 10)));
        all.Controls.Add(buttons);
        Controls.Add(all);
        CancelButton = cancel;
        ActiveControl = _boxes[0].Box;
        ResumeLayout(performLayout: true);
    }

    private static Label Note(string text, Padding margin) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Ore.Muted, Margin = margin };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }
}
