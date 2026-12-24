namespace BdsManager;

/// <summary>Chooses what the console of an instance shows when a world loads, with a preview.</summary>
internal sealed class ConsoleBannerDialog : OreForm
{
    private readonly OreComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, AccessibleName = T("When a world loads, show") };
    private readonly OreTextBox _custom = new()
    {
        Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, Size = new Size(600, 130), MaxLength = ConsoleBanner.MaxLength,
        Font = new Font("Consolas", 10f), AccessibleName = T("Your banner"),
    };
    private readonly OreCheckBox _coloured = new() { Text = T("In the colour of the instance"), AutoSize = true, Switch = true };
    private readonly OreButton _insert = new() { Text = T("Insert…"), AutoSize = true };
    private readonly ContextMenuStrip _insertMenu = new();
    private readonly ConsoleBox _preview = new() { Dock = DockStyle.Fill };
    private readonly Label _problem = new() { AutoSize = true, MaximumSize = new Size(600, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(6, 4, 3, 0) };
    private readonly TableLayoutPanel _customRow = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
    private readonly BannerFacts _facts;
    private readonly char _colour;

    /// <summary>The kinds in the order of the list.</summary>
    private static readonly ConsoleBannerKind[] Kinds = [ConsoleBannerKind.Original, ConsoleBannerKind.World, ConsoleBannerKind.Cat, ConsoleBannerKind.Custom, ConsoleBannerKind.Hidden];

    public ConsoleBannerKind Kind => Kinds[Math.Max(0, _kind.SelectedIndex)];
    public string? Custom => _custom.Text.Trim().Length == 0 ? null : _custom.Text.TrimEnd();
    public bool Coloured => _coloured.Checked;

    /// <param name="colour">The code of Minecraft's colour nearest to that of the instance.</param>
    public ConsoleBannerDialog(ConsoleBannerKind kind, string? custom, bool coloured, BannerFacts facts, char colour, bool dark, Icon icon)
    {
        (_facts, _colour) = (facts, colour);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Console Banner");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        // In the order of Kinds.
        _kind.Items.AddRange([T("The server's own banner"), T("A banner with the world's name"), T("A cat with the world's name"), T("Your own banner"), T("No banner")]);
        _kind.SelectedIndex = Array.IndexOf(Kinds, kind);
        _custom.Text = (custom ?? "=== {world} ===\n{instance}  ·  {mode}  ·  {difficulty}").Replace("\r", "").Replace("\n", "\r\n");
        _coloured.Checked = coloured;
        _preview.BackColor = dark ? Color.Black : Color.White;
        _preview.ForeColor = dark ? Color.White : Color.Black;
        _preview.TabStop = false;

        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(new Label { Text = T("When a world loads, show:"), Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 10, 3) });
        row.Controls.Add(_kind);
        _customRow.Controls.Add(new OreFrame(_custom) { Dock = DockStyle.None, Size = new Size(620, 134), Margin = new Padding(6, 8, 6, 0) });
        _customRow.Controls.Add(_insert);

        foreach (var field in ConsoleBanner.Fields) _insertMenu.Items.Add(new ToolStripMenuItem(field, null, (_, _) => Insert(field)));
        _insertMenu.Items.Add(new ToolStripSeparator());
        foreach (var (code, _) in ConsoleInput.Colours) _insertMenu.Items.Add(new ToolStripMenuItem($"{ConsoleInput.Sign}{code}  {MainForm.CommandColourName(code)}", null, (_, _) => Insert($"{ConsoleInput.Sign}{code}")));
        _insert.Click += (_, _) => _insertMenu.Show(_insert, new Point(0, _insert.Height));
        Disposed += (_, _) => _insertMenu.Dispose();

        var apply = new OreButton { Text = T("Apply"), AutoSize = true, Kind = ButtonKind.Primary, MinimumSize = new Size(100, 0) };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(100, 0) };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([apply, cancel]);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(row);
        stack.Controls.Add(_customRow);
        stack.Controls.Add(_coloured);
        stack.Controls.Add(new Label { Text = T("Preview:"), Font = Ore.Label, AutoSize = true, Margin = new Padding(6, 10, 3, 3) });
        stack.Controls.Add(new OreFrame(_preview) { Dock = DockStyle.None, Size = new Size(620, 150), Margin = new Padding(6, 0, 6, 0) });
        stack.Controls.Add(new Label
        {
            Text = T("Only the console of BDS Manager and the Web Management UI change, from the next start of the server. The server, the players and the log files keep the original."),
            AutoSize = true, MaximumSize = new Size(620, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 8, 3, 0),
        });
        stack.Controls.Add(_problem);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        CancelButton = cancel;

        apply.Click += (_, _) => { if (Check()) DialogResult = DialogResult.OK; };
        _kind.SelectedIndexChanged += (_, _) => ShowKind();
        _custom.TextChanged += (_, _) => ShowPreview();
        _coloured.CheckedChanged += (_, _) => ShowPreview();
        ActiveControl = _kind;
        ShowKind();
        ResumeLayout();
    }

    private void Insert(string text)
    {
        _custom.SelectedText = text;
        _custom.Focus();
    }

    private bool Check()
    {
        _problem.Text = Kind != ConsoleBannerKind.Custom ? ""
            : Custom == null ? T("Type a banner, or choose another one.")
            : Custom.Split('\n').Length > ConsoleBanner.MaxLines ? T($"A banner can have at most {ConsoleBanner.MaxLines} lines.") : "";
        return _problem.Text.Length == 0;
    }

    private void ShowKind()
    {
        _customRow.Visible = Kind == ConsoleBannerKind.Custom;
        _coloured.Visible = Kind is not (ConsoleBannerKind.Original or ConsoleBannerKind.Hidden);
        ShowPreview();
    }

    private void ShowPreview()
    {
        _problem.Text = "";
        var original = new[] { new string('#', 53), "#" + new string(' ', 51) + "#", "#               LOADING VANILLA WORLD               #", "#" + new string(' ', 51) + "#", new string('#', 53) };
        var lines = Kind == ConsoleBannerKind.Original ? original : ConsoleBanner.Lines(Kind, Custom, _facts, Coloured ? _colour : null);
        _preview.ShowAll(string.Join("\n", lines), toEnd: false);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ShowPreview(); // its colours again: the box has its handle now
        WindowPlacement.Center(this);
    }
}
