namespace BdsManager;

/// <summary>
/// Edits an account of the Web Management UI: its name and email address, and its password in a window of its own. The permission is only
/// shown: every account may do everything so far.
/// </summary>
internal sealed class WebUserEditDialog : OreForm
{
    private readonly OreTextBox _name = new() { Width = 260, MaxLength = WebUserStore.MaxNameLength, AccessibleName = T("Account name") };
    private readonly OreTextBox _email = new() { Width = 260, MaxLength = 254, AccessibleName = T("Email") };
    private readonly OreComboBox _permission = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Enabled = false, AccessibleName = T("Permission") };
    private readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, Margin = new Padding(6, 8, 3, 0) };
    private readonly IReadOnlyList<WebUser> _others;

    /// <summary>The name typed.</summary>
    public string AccountName => _name.Text.Trim();

    /// <summary>The email address typed; null for none.</summary>
    public string? Email => _email.Text.Trim() is { Length: > 0 } typed ? typed : null;

    /// <param name="changePassword">Asks for a new password over the window given, and sets it. True if it was changed.</param>
    public WebUserEditDialog(WebUser user, IReadOnlyList<WebUser> existing, Icon icon, Func<Form, bool> changePassword)
    {
        _others = [.. existing.Where(u => !WebUserStore.SameName(u.Name, user.Name))];
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Edit User Account");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _name.Text = user.Name;
        _email.Text = user.Email ?? "";
        _email.PlaceholderText = T("Optional");
        _permission.Items.Add(T("Full access"));
        _permission.SelectedIndex = 0;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Field(string label, Control box, string about)
        {
            grid.Controls.Add(new Label { Text = label, Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 10, 3) });
            grid.Controls.Add(box);
            if (about.Length == 0) return;
            var note = new Label { Text = about, AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 2, 3, 10) };
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
        }
        var password = new OreButton { Text = T("Change Password…"), AutoSize = true };
        Field(T("Name:"), _name, T("With a new name, devices signed in with this account are signed out."));
        Field(T("Email:"), _email, WebUserDialog.EmailNote);
        Field(T("Permission:"), _permission, T("Permissions can't be chosen yet: every account can do everything."));
        Field(T("Password:"), password, "");

        var apply = new OreButton { Text = T("Apply"), AutoSize = true, Kind = ButtonKind.Primary, MinimumSize = new Size(100, 0) };
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(100, 0) };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([apply, cancel]);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(grid);
        stack.Controls.Add(_result);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = apply;
        CancelButton = cancel;

        apply.Click += (_, _) => { if (Check()) DialogResult = DialogResult.OK; };
        password.Click += (_, _) => { if (changePassword(this)) Say(T("The password was changed."), Ore.Green); };
        foreach (var box in new[] { _name, _email }) box.TextChanged += (_, _) => _result.Text = "";
        _email.Leave += (_, _) => { if (WebUserDialog.EmailProblem(Email) is { } problem) Say(problem, Ore.Orange); };
        ActiveControl = _name;
        ResumeLayout();
    }

    private void Say(string text, Color colour)
    {
        _result.ForeColor = colour;
        _result.Text = text;
    }

    /// <summary>Whether the name and email address can be used; if not, says why.</summary>
    private bool Check()
    {
        var problem = WebUserDialog.NameProblem(AccountName, _others) ?? WebUserDialog.EmailProblem(Email);
        Say(problem ?? "", Ore.Orange);
        return problem == null;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
