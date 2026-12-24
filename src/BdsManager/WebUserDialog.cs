namespace BdsManager;

/// <summary>
/// A new account of the Web Management UI (name and password), or a new password for accounts that exist.
/// A new password has at least WebPasswords.MinLength characters and is typed the same twice.
/// </summary>
internal sealed class WebUserDialog : OreForm
{
    private readonly OreTextBox _name = new() { Width = 260, MaxLength = WebUserStore.MaxNameLength, AccessibleName = T("Account name") };
    private readonly OreTextBox _email = new() { Width = 260, MaxLength = 254, AccessibleName = T("Email") };
    private readonly OreTextBox _password = new() { Width = 260, UseSystemPasswordChar = true, AccessibleName = T("Password") };
    private readonly OreTextBox _again = new() { Width = 260, UseSystemPasswordChar = true, AccessibleName = T("Password again") };
    private readonly Label _problem = new() { AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, ForeColor = Ore.Orange, Margin = new Padding(6, 8, 3, 0) };
    private readonly OreButton _ok = new() { AutoSize = true, Kind = ButtonKind.Primary };
    private readonly IReadOnlyList<WebUser> _existing;
    private readonly bool _adding;

    /// <summary>The name typed, when adding.</summary>
    public string AccountName => _name.Text.Trim();

    /// <summary>The email address typed, when adding; null for none.</summary>
    public string? Email => _email.Text.Trim() is { Length: > 0 } typed ? typed : null;

    /// <summary>The password typed.</summary>
    public string Password => _password.Text;

    /// <param name="resetFor">The accounts that get a new password; empty to add an account.</param>
    public WebUserDialog(IReadOnlyList<WebUser> existing, IReadOnlyList<string> resetFor, Icon icon)
    {
        _existing = existing;
        _adding = resetFor.Count == 0;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = _adding ? T("Add User Account") : T("Reset Password");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        var about = _adding
            ? T("The account signs in to the Web Management UI with this name and password.")
            : resetFor.Count == 1
                ? T($"A new password for \"{resetFor[0]}\". Devices signed in with the old one are signed out, and a lockout ends.")
                : T($"One new password for these {resetFor.Count} accounts: {string.Join(", ", resetFor)}. Devices signed in with the old one are signed out, and lockouts end.");
        stack.Controls.Add(new Label { Text = about, AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(4, 0, 3, 10) });

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Field(string label, Control box)
        {
            grid.Controls.Add(new Label { Text = label, Font = Ore.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 3, 10, 3) });
            grid.Controls.Add(box);
        }
        if (_adding)
        {
            _email.PlaceholderText = T("Optional");
            Field(T("Name:"), _name);
            Field(T("Email:"), _email);
            var note = new Label { Text = EmailNote, AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 2, 3, 10) };
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
        }
        _password.PlaceholderText = PasswordRule;
        Field(T("Password:"), _password);
        Field(T("Password again:"), _again);
        stack.Controls.Add(grid);
        stack.Controls.Add(_problem);

        _ok.Text = _adding ? T("Add Account") : T("Apply");
        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 14, 0, 0), WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, _ok]);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = _ok;
        CancelButton = cancel;

        _ok.Click += (_, _) => { if (Check()) DialogResult = DialogResult.OK; };
        foreach (var box in new[] { _name, _email, _password, _again }) box.TextChanged += (_, _) => _problem.Text = "";
        _email.Leave += (_, _) => { if (EmailProblem(Email) is { } problem) _problem.Text = problem; };
        ActiveControl = _adding ? _name : _password;
        ResumeLayout();
    }

    /// <summary>Whether what is typed can be used; if not, says why.</summary>
    private bool Check()
    {
        var problem = (_adding ? NameProblem(AccountName, _existing) : null)
            ?? (_adding ? EmailProblem(Email) : null)
            ?? (Password.Length == 0 ? T("Type a password.") : PasswordProblem(Password, _again.Text));
        _problem.Text = problem ?? "";
        return problem == null;
    }

    /// <summary>What the email address of an account is for, under its box here, in Edit User and in the first setup.</summary>
    internal static string EmailNote => T("Optional. For server email notifications, when they are configured.");

    /// <summary>What is wrong with an email address, for the user, or null. None at all is fine.</summary>
    internal static string? EmailProblem(string? email) =>
        email == null || SmtpSettings.IsAddress(email) ? null : T("That isn't a valid email address. It looks like name@example.com.");

    /// <summary>What is wrong with a new password, for the user, or null.</summary>
    internal static string? PasswordProblem(string password, string again) =>
        password.Length < WebPasswords.MinLength ? T($"A password needs at least {WebPasswords.MinLength} characters.")
        : password != again ? T("The two passwords are not the same.") : null;

    /// <summary>The rule for a new password, shown in its empty box here and in the first setup.</summary>
    internal static string PasswordRule => T($"At least {WebPasswords.MinLength} characters");

    /// <summary>What is wrong with the name of an account, for the user, or null.</summary>
    internal static string? NameProblem(string name, IReadOnlyList<WebUser> existing) => WebUserStore.NameProblem(name, existing) switch
    {
        null => null,
        "empty" => T("Type a name."),
        "taken" => T($"There is an account named \"{name}\" already."),
        "too long" => T($"A name can be at most {WebUserStore.MaxNameLength} characters long."),
        _ => T("The name has characters that can't be used."),
    };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
