using System.Globalization;

namespace BdsManager;

// Web Management → Web UI User Accounts: the accounts that can sign in to the Web Management UI, in a list like the worlds list.
// Add, edit, new password and delete, with buttons and a right-click menu. Sign-ins and lockouts come from the web server
// (logons.json); while an account is locked out, the time left counts down here.
public sealed partial class MainForm
{
    private readonly WebUserStore _webUsers = new(WebUiHost.Folder);
    private readonly OreListView _webUserList = new() { MultiSelect = true, Dock = DockStyle.Fill, MinimumSize = new Size(0, WebUsersMinHeight), ShortenColumn = 2 }; // a long email address ends in "…"
    private const int WebUsersMinHeight = 96, WebUsersHeight = 190;
    private OreFrame? _webUserFrame;
    private readonly Label _webUserNote = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(3, 4, 3, 3), UseMnemonic = false };
    private readonly OreButton _addWebUserButton = new() { Text = T("Add User…"), AutoSize = true };
    private readonly OreButton _editWebUserButton = new() { Text = T("Edit User…"), AutoSize = true };
    private readonly OreButton _resetWebUserButton = new() { Text = T("Reset Password…"), AutoSize = true };
    private readonly OreButton _deleteWebUserButton = new() { Text = T("Delete User…"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly ContextMenuStrip _webUserMenu = new();
    private readonly System.Windows.Forms.Timer _webUserTimer = new() { Interval = 1000 };
    private DateTime _webUsersShown = DateTime.MinValue, _webLogonsShown = DateTime.MinValue;

    /// <summary>
    /// Makes the list of accounts as high as there is room for under the rest of the page, so the page needs no scroll bar.
    /// It has a scroll bar of its own when there are more accounts than fit.
    /// </summary>
    private void FitWebUsers(OrePage page)
    {
        var (stack, queued) = (page.Controls[0], false);
        void Fit()
        {
            if (queued || !IsHandleCreated || !page.Visible) return;
            queued = true;
            BeginInvoke(() =>
            {
                queued = false;
                if (IsDisposed || _webUserFrame is not { Visible: true } frame) return;
                var room = page.ClientSize.Height - page.Padding.Vertical - (stack.Height - frame.Height);
                var height = Math.Clamp(room, LogicalToDeviceUnits(WebUsersMinHeight), LogicalToDeviceUnits(WebUsersHeight));
                if (frame.Height != height) frame.Height = height;
            });
        }
        stack.SizeChanged += (_, _) => Fit();
        page.SizeChanged += (_, _) => Fit();
        page.VisibleChanged += (_, _) => Fit();
    }

    private OreSection BuildWebUsersGroup()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _webUserList.Columns.Add(T("Name"), 170);
        _webUserList.Columns.Add(T("Permission"), 110);
        _webUserList.Columns.Add(T("Email"), 170);
        _webUserList.Columns.Add(T("Account Created"), 170);
        _webUserList.Columns.Add(T("Last Logon"), 170);
        _webUserList.Columns.Add(T("Status"), 110);
        _webUserList.Columns.Add(T("Lockout Time Left"), 140);
        var frame = _webUserFrame = new OreFrame(_webUserList) { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(WebUsersHeight) };
        grid.Controls.Add(frame);
        grid.Controls.Add(_webUserNote);
        var buttons = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 0) };
        for (var c = 0; c < 4; c++) buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        foreach (var button in new[] { _addWebUserButton, _editWebUserButton, _resetWebUserButton, _deleteWebUserButton })
        {
            button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            buttons.Controls.Add(button);
        }
        grid.Controls.Add(buttons);

        var add = new ToolStripMenuItem(T("Add User…"), null, (_, _) => AddWebUser());
        var edit = new ToolStripMenuItem(T("Edit User…"), null, (_, _) => EditWebUser());
        var reset = new ToolStripMenuItem(T("Reset Password…"), null, (_, _) => ResetWebUserPasswords());
        var unlock = new ToolStripMenuItem(T("Remove Lockout"), null, (_, _) => UnlockWebUsers());
        var delete = new ToolStripMenuItem(T("Delete User…"), null, (_, _) => DeleteWebUsers());
        _webUserMenu.Items.AddRange([add, edit, new ToolStripSeparator(), unlock, reset, delete]);
        _webUserMenu.Opening += (_, _) =>
        {
            edit.Enabled = _webUserList.SelectedItems.Count == 1;
            reset.Enabled = delete.Enabled = _webUserList.SelectedItems.Count > 0;
            unlock.Enabled = LockedWebUsers().Count > 0; // only when a selected account is locked out
        };

        _addWebUserButton.Click += (_, _) => AddWebUser();
        _editWebUserButton.Click += (_, _) => EditWebUser();
        _resetWebUserButton.Click += (_, _) => ResetWebUserPasswords();
        _deleteWebUserButton.Click += (_, _) => DeleteWebUsers();
        _webUserList.SelectedIndexChanged += (_, _) => UpdateWebUserButtons();
        _webUserList.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            var hit = _webUserList.HitTest(e.Location).Item; // a right-click on an account selects it; on the empty area it clears the selection
            if (hit != null) { if (!hit.Selected) { _webUserList.SelectedItems.Clear(); hit.Selected = true; } }
            else _webUserList.SelectedItems.Clear();
            _webUserMenu.Show(_webUserList, e.Location);
        };
        _webUserList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) DeleteWebUsers();
            else if (e is { Control: true, KeyCode: Keys.A })
            {
                e.SuppressKeyPress = true;
                foreach (ListViewItem item in _webUserList.Items) item.Selected = true;
            }
            else if (e.KeyCode == Keys.Apps || (e.KeyCode == Keys.F10 && e.Shift))
            {
                e.Handled = e.SuppressKeyPress = true;
                var at = _webUserList.SelectedItems.Count > 0 ? _webUserList.SelectedItems[0].Bounds.Location + new Size(20, 10) : new Point(20, 20);
                _webUserMenu.Show(_webUserList, at);
            }
        };
        // Sign-ins and lockouts change in the web server: looked at every second while the page is open.
        _webUserTimer.Tick += (_, _) => { if (_tabs.SelectedTab == _webTab && Visible) ShowWebUsers(); };
        _webUserTimer.Start();
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab == _webTab) ShowWebUsers(force: true); };
        ShowWebUsers(force: true);
        return Foldable("web-users", Group(T("Web UI User Accounts"), grid), OreIcons.Permissions, openAtFirst: true);
    }

    private void UpdateWebUserButtons()
    {
        _editWebUserButton.Enabled = _webUserList.SelectedItems.Count == 1;
        _resetWebUserButton.Enabled = _deleteWebUserButton.Enabled = _webUserList.SelectedItems.Count > 0;
    }

    private static string WhenText(DateTime? utc) =>
        utc is { } at ? at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : T("Never");

    /// <summary>Fills the list again when the accounts or their sign-ins changed, and counts down lockouts.</summary>
    private void ShowWebUsers(bool force = false)
    {
        var (usersChanged, logonsChanged) = (_webUsers.UsersChanged, _webUsers.LogonsChanged);
        var counting = _webUserList.Items.Cast<ListViewItem>().Any(i => i.SubItems[6].Text.Length > 0);
        if (!force && !counting && usersChanged == _webUsersShown && logonsChanged == _webLogonsShown) return;
        (_webUsersShown, _webLogonsShown) = (usersChanged, logonsChanged);

        var users = _webUsers.Users();
        var logons = _webUsers.Logons();
        var now = DateTime.UtcNow;
        var selected = _webUserList.SelectedItems.Cast<ListViewItem>().Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fit = false; // widths follow the texts, but not every tick of the countdown
        _webUserList.BeginUpdate();
        try
        {
            // Rows that are there already are changed in place, so the list doesn't flicker every second.
            foreach (var gone in _webUserList.Items.Cast<ListViewItem>().Where(i => !users.Any(u => WebUserStore.SameName(u.Name, i.Name))).ToList())
                { _webUserList.Items.Remove(gone); fit = true; }
            foreach (var user in users)
            {
                var logon = logons.FirstOrDefault(l => WebUserStore.SameName(l.Name, user.Name)) ?? new WebLogon(user.Name);
                var left = WebLockout.Left(logon, user, now);
                string[] cells =
                [
                    user.Name,
                    user.Permission ?? "—", // permissions come later
                    user.Email ?? "—",
                    WhenText(user.CreatedUtc),
                    WhenText(logon.LastLogonUtc ?? user.EarlierLogonUtc),
                    left == null ? T("Valid") : T("Locked Out"),
                    left is { } l ? $"{(int)l.TotalMinutes}:{l.Seconds:00}" : "",
                ];
                var item = _webUserList.Items[user.Name];
                if (item == null)
                {
                    item = new ListViewItem(cells) { Name = user.Name, UseItemStyleForSubItems = false };
                    _webUserList.Items.Add(item);
                    fit = true;
                }
                else for (var c = 0; c < cells.Length; c++)
                    if (item.SubItems[c].Text != cells[c]) { item.SubItems[c].Text = cells[c]; fit |= c < cells.Length - 1; }
                item.SubItems[5].ForeColor = left == null ? Ore.Green : Ore.Orange;
                item.Selected = selected.Contains(user.Name);
            }
        }
        finally { _webUserList.EndUpdate(); }
        if (fit) _webUserList.FitColumns();
        _webUserNote.Text = users.Count == 0
            ? T("No accounts yet. Add one, or turn on the Web Management UI to set it up.")
            : T($"Accounts: {users.Count}. Right-click an account to edit it, remove a lockout, reset its password or delete it.");
        UpdateWebUserButtons();
    }

    private IReadOnlyList<string> SelectedWebUsers() =>
        [.. _webUserList.SelectedItems.Cast<ListViewItem>().Select(i => i.Name)];

    private void AddWebUser()
    {
        using var dialog = new WebUserDialog(_webUsers.Users(), [], _appIcon);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            _webUsers.Add(dialog.AccountName, dialog.Password, DateTime.UtcNow, email: dialog.Email);
            _appLog.Info("Web UI: an account was added.");
            Log($"Web Management UI: account \"{dialog.AccountName}\" added.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Prompt.Show(this, new TaskDialogPage { Caption = T("Add User Account"), Heading = T("The account could not be added."), Text = ex.Message, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } });
        }
        finally { UseWaitCursor = false; }
        ShowWebUsers(force: true);
    }

    /// <summary>The name and email address of the selected account, and its password in a window of its own, which is set as soon as that one is applied.</summary>
    private void EditWebUser()
    {
        if (SelectedWebUsers() is not [var name] || _webUsers.Find(name) is not { } user) return;
        using var dialog = new WebUserEditDialog(user, _webUsers.Users(), _appIcon, window => ChangeWebUserPasswords([user.Name], window));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (dialog.Email != user.Email)
            {
                _webUsers.SetEmail(user.Name, dialog.Email);
                _appLog.Info("Web UI: the email address of an account was changed.");
                Log($"Web Management UI: email address of \"{user.Name}\" changed.");
            }
            if (dialog.AccountName != user.Name)
            {
                _webUsers.Rename(user.Name, dialog.AccountName, DateTime.UtcNow);
                _appLog.Info("Web UI: an account was renamed.");
                Log($"Web Management UI: account \"{user.Name}\" renamed to \"{dialog.AccountName}\".");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or KeyNotFoundException)
        {
            Prompt.Show(this, new TaskDialogPage { Caption = T("Edit User Account"), Heading = T("The account could not be changed."), Text = ex.Message, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } });
        }
        ShowWebUsers(force: true);
        if (_webUserList.Items[dialog.AccountName] is { } renamed) renamed.Selected = true;
    }

    private IReadOnlyList<string> LockedWebUsers() =>
        [.. _webUserList.SelectedItems.Cast<ListViewItem>().Where(i => i.SubItems[6].Text.Length > 0).Select(i => i.Name)];

    /// <summary>Ends the lockout of the selected accounts at once, without a new password.</summary>
    private void UnlockWebUsers()
    {
        var names = LockedWebUsers();
        if (names.Count == 0) return;
        try
        {
            foreach (var name in names) _webUsers.Unlock(name, DateTime.UtcNow);
            _appLog.Info(names.Count == 1 ? "Web UI: the lockout of an account was removed." : $"Web UI: the lockout of {names.Count} accounts was removed.");
            Log(names.Count == 1 ? $"Web Management UI: lockout of \"{names[0]}\" removed." : $"Web Management UI: lockout of {names.Count} accounts removed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Prompt.Show(this, new TaskDialogPage { Caption = T("Remove Lockout"), Heading = T("The lockout could not be removed."), Text = ex.Message, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } });
        }
        ShowWebUsers(force: true);
    }

    private void ResetWebUserPasswords()
    {
        if (SelectedWebUsers() is { Count: > 0 } names) ChangeWebUserPasswords(names, this);
    }

    /// <summary>Asks for a new password, typed twice, and sets it. False if it was cancelled or didn't work.</summary>
    private bool ChangeWebUserPasswords(IReadOnlyList<string> names, Form owner)
    {
        using var dialog = new WebUserDialog(_webUsers.Users(), names, _appIcon);
        if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
        var changed = false;
        try
        {
            UseWaitCursor = true;
            foreach (var name in names) _webUsers.SetPassword(name, dialog.Password, DateTime.UtcNow);
            _appLog.Info(names.Count == 1 ? "Web UI: an account got a new password." : $"Web UI: {names.Count} accounts got a new password.");
            Log(names.Count == 1 ? $"Web Management UI: new password for \"{names[0]}\"." : $"Web Management UI: new password for {names.Count} accounts.");
            changed = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            Prompt.Show(owner, new TaskDialogPage { Caption = T("Reset Password"), Heading = T("The password could not be changed."), Text = ex.Message, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } });
        }
        finally { UseWaitCursor = false; }
        ShowWebUsers(force: true);
        return changed;
    }

    private void DeleteWebUsers()
    {
        var names = SelectedWebUsers();
        if (names.Count == 0) return;
        var all = names.Count >= _webUsers.Users().Count;
        var text = (names.Count == 1 ? T($"\"{names[0]}\" can no longer sign in, and devices signed in with it are signed out.")
                : T($"These {names.Count} accounts can no longer sign in, and devices signed in with them are signed out: {string.Join(", ", names)}"))
            + (all && _main.WebUiOn ? "\n\n" + T("No account is left then, so nobody can sign in to the Web Management UI until one is added.") : "");
        var page = new TaskDialogPage
        {
            Caption = T("Delete User Account"),
            Heading = names.Count == 1 ? T($"Delete the account \"{names[0]}\"?") : T($"Delete these {names.Count} accounts?"),
            Text = text,
            Icon = TaskDialogIcon.Warning,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No,
        };
        if (Prompt.Show(this, page) != TaskDialogButton.Yes) return;
        try
        {
            foreach (var name in names) _webUsers.Delete(name);
            _appLog.Info(names.Count == 1 ? "Web UI: an account was deleted." : $"Web UI: {names.Count} accounts were deleted.");
            Log(names.Count == 1 ? $"Web Management UI: account \"{names[0]}\" deleted." : $"Web Management UI: {names.Count} accounts deleted.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Prompt.Show(this, new TaskDialogPage { Caption = T("Delete User Account"), Heading = T("Not every account could be deleted."), Text = ex.Message, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } });
        }
        ShowWebUsers(force: true);
    }
}
