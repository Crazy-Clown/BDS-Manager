namespace BdsManager;

/// <summary>A server that runs, for <see cref="CarryOverDialog"/>.</summary>
/// <param name="Players">The gamertags of the players who are online on it.</param>
internal sealed record CarryOverServer(string Name, Color Colour, string World, IReadOnlyList<string> Players);

/// <summary>
/// Asked before Multi-Instance Mode is left while servers run: Single-Instance Mode has one instance and one server, so
/// one of the running servers is carried over and stays running, and the others are stopped.
/// </summary>
internal sealed class CarryOverDialog : OreForm
{
    private readonly IReadOnlyList<CarryOverServer> _servers;
    private readonly OreListView _list;
    private readonly OreButton _confirm = new() { Text = T("Confirm"), AutoSize = true, Kind = ButtonKind.Primary, MinimumSize = new Size(180, 40) };
    private readonly Label _effect = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(620, 0), Margin = new Padding(6, 10, 6, 0) };

    /// <summary>Which of the servers stays running.</summary>
    public int Chosen => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;

    /// <param name="servers">The servers that run now.</param>
    /// <param name="first">The one that is selected at first.</param>
    public CarryOverDialog(IReadOnlyList<CarryOverServer> servers, int first, Icon icon)
    {
        _servers = servers;
        _list = new OreListView
        {
            MultiSelect = false, HideSelection = false, AccessibleName = T("Servers that are running"),
            ColourOf = item => _servers[item.Index].Colour, // its square before the name
        };
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("BDS Mode");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        foreach (var column in new[] { T("Instance"), T("World"), T("Players online") }) _list.Columns.Add(column);
        foreach (var server in servers) _list.Items.Add(new ListViewItem([server.Name, server.World, $"{server.Players.Count}"]));

        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, Kind = ButtonKind.Destructive, DialogResult = DialogResult.Cancel, MinimumSize = new Size(110, 40) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Anchor = AnchorStyles.None, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([_confirm, cancel]);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(new Label
        {
            Text = T("Single-Instance Mode can have only one instance and one server loaded and running."),
            AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(6, 0, 6, 8),
        });
        stack.Controls.Add(new Label
        {
            Text = T("Which server would you like to carry over to Single-Instance Mode?"),
            AutoSize = true, MaximumSize = new Size(620, 0), Font = Ore.Heading, UseMnemonic = false, Margin = new Padding(6, 0, 6, 8),
        });
        // As high as its servers, up to eight: more are scrolled to.
        stack.Controls.Add(new OreFrame(_list) { Dock = DockStyle.None, Size = new Size(620, 34 + 27 * Math.Clamp(servers.Count, 2, 8)), Margin = new Padding(6, 0, 6, 0) });
        stack.Controls.Add(_effect);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        (AcceptButton, CancelButton) = (_confirm, cancel);

        _confirm.Click += (_, _) => { if (Chosen >= 0) DialogResult = DialogResult.OK; };
        _list.SelectedIndexChanged += (_, _) => ShowEffect();
        _list.DoubleClick += (_, _) => _confirm.PerformClick();
        if (servers.Count > 0) _list.Items[Math.Clamp(first, 0, servers.Count - 1)].Selected = true;
        ShowEffect();
        ResumeLayout(performLayout: true);
        TitleStrip.OnTopOf(this, OreIcons.Instances);
    }

    /// <summary>Says what Confirm does with the server that is selected, and with the others.</summary>
    private void ShowEffect()
    {
        _confirm.Enabled = Chosen >= 0;
        if (Chosen < 0)
        {
            (_effect.Text, _effect.ForeColor) = (T("Select the server to keep."), Ore.Muted);
            return;
        }
        var name = _servers[Chosen].Name;
        var others = _servers.Count - 1;
        var online = _servers.Where((_, i) => i != Chosen).Sum(s => s.Players.Count);
        var text = T($"\"{name}\" stays running and is shown after the switch.");
        if (others > 0) text += " " + (others == 1 ? T("The other server is stopped safely first.") : T($"The other {others} servers are stopped safely first."));
        if (online > 0) text += "\n" + T($"Players online on the servers that are stopped: {online}. You are asked before they are disconnected.");
        (_effect.Text, _effect.ForeColor) = (text, online > 0 ? Ore.Orange : Ore.Muted);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _list.FitColumns();
        WindowPlacement.Center(this);
        ActiveControl = _list;
    }
}
