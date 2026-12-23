namespace BdsManager;

/// <summary>Asks where the test email of the SMTP Setup window goes.</summary>
internal sealed class TestEmailDialog : OreForm
{
    private readonly OreTextBox _to = new() { Width = 360, MaxLength = 4000, AccessibleName = T("To") };
    private readonly Label _problem = new() { AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(6, 8, 3, 0) };

    /// <summary>The addresses typed.</summary>
    public IReadOnlyList<string> Recipients => EmailSender.ReadRecipients(_to.Text).Good;

    /// <param name="to">The addresses it starts with.</param>
    public TestEmailDialog(IReadOnlyList<string> to, Icon icon)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Send Test Email");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _to.Text = string.Join(", ", to);

        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(new Label { Text = T("To:"), Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 10, 3) });
        row.Controls.Add(_to);

        var send = new OreButton { Text = T("Send"), AutoSize = true, Kind = ButtonKind.Primary, MinimumSize = new Size(100, 0) };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(100, 0) };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([cancel, send]);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(row);
        stack.Controls.Add(_problem);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = send;
        CancelButton = cancel;

        send.Click += (_, _) => { if (Check()) DialogResult = DialogResult.OK; };
        _to.TextChanged += (_, _) => _problem.Text = "";
        ActiveControl = _to;
        ResumeLayout();
    }

    /// <summary>Whether there is an address and nothing that isn't one; if not, says so.</summary>
    private bool Check()
    {
        var (good, bad) = EmailSender.ReadRecipients(_to.Text);
        _problem.Text = bad.Count > 0 ? T($"Not an email address: {string.Join(", ", bad)}")
            : good.Count == 0 ? T("Type an email address such as name@example.com.") : "";
        return _problem.Text.Length == 0;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
