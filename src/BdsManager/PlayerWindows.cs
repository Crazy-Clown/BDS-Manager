namespace BdsManager;

/// <summary>What the allowlist and operators windows need from the main window.</summary>
public interface IPlayerListHost
{
    string? ServerDirectory { get; }

    /// <summary>Sends a reload command to the server if it's running; returns a sentence for the user saying what happened.</summary>
    string ReloadServerList(string command);

    void Log(string message);

    /// <summary>Players BDS Manager knows, XUID → gamertag (from the server's output and allowlist.json).</summary>
    IReadOnlyDictionary<string, string> KnownPlayers();

    /// <summary>allow-list in server.properties: true, false, or null if it can't be read.</summary>
    bool? AllowListEnabled();

    /// <summary>Sets allow-list in server.properties; returns false (after telling the user) if it couldn't.</summary>
    bool SetAllowListEnabled(bool enabled);

    /// <summary>Called after a list changed, so the main window can update its summary.</summary>
    void PlayerListsChanged();

    string BackupDirectory(string reason);
}

/// <summary>Shared look for the two player windows.</summary>
public abstract class PlayerListWindow : Form
{
    protected readonly IPlayerListHost Host;
    protected readonly Label Status = new()
    {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        Margin = new Padding(3, 6, 3, 0),
    };

    protected PlayerListWindow(IPlayerListHost host, string title, Icon icon)
    {
        Host = host;
        SuspendLayout(); // resumed by the derived class once its controls are added, so the window scales with the display
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = icon;
        Font = SystemFonts.MessageBoxFont;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        MinimizeBox = false;
        ClientSize = new Size(640, 520);
        MinimumSize = new Size(520, 420);
    }

    protected string? FilePath(string name) => Host.ServerDirectory is { } dir ? Path.Combine(dir, name) : null;

    protected static Label Note(string text) => new()
    {
        AutoSize = true,
        Text = text,
        ForeColor = SystemColors.GrayText,
        MaximumSize = new Size(560, 0),
        Margin = new Padding(3, 0, 3, 8),
    };

    protected static FlowLayoutPanel Line(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var c in controls)
        {
            if (c is Label or CheckBox) c.Anchor = AnchorStyles.Left;
            row.Controls.Add(c);
        }
        return row;
    }

    protected static ListView NewList(params (string Title, int Width)[] columns)
    {
        var list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            Dock = DockStyle.Fill,
        };
        foreach (var (title, width) in columns) list.Columns.Add(title, width);
        return list;
    }

    /// <summary>Sizes columns to fit their header and contents (column widths don't follow the display scaling).</summary>
    protected static void FitColumns(ListView list)
    {
        var padding = list.LogicalToDeviceUnits(16);
        foreach (ColumnHeader column in list.Columns)
        {
            // Measured rather than auto-sized to the header: that stretches the last column to the list's full width.
            var header = TextRenderer.MeasureText(column.Text, list.Font).Width;
            if (list.Items.Count > 0) list.AutoResizeColumn(column.Index, ColumnHeaderAutoResizeStyle.ColumnContent);
            else column.Width = 0;
            column.Width = Math.Max(column.Width, header) + padding;
        }
    }

    protected void ShowStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.ForeColor = error ? Color.Firebrick : SystemColors.ControlText;
    }

    protected static TableLayoutPanel NewLayout(int rows, int fillRow)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < rows; i++)
            grid.RowStyles.Add(i == fillRow ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        return grid;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }
    /// <summary>Re-reads the file when the window is shown again, as the server may have changed it.</summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Reload();
    }

    public abstract void Reload();
}

/// <summary>Adds and removes players in allowlist.json, and turns allow-list on or off in server.properties.</summary>
public sealed class AllowlistWindow : PlayerListWindow
{
    private readonly CheckBox _enabled = new() { Text = "Allowlist on: only players on this list can join", AutoSize = true };
    private readonly ListView _list = NewList(("Gamertag", 180), ("XUID", 150), ("Ignores player limit", 140));
    private readonly TextBox _name = new() { Width = 200, PlaceholderText = "Xbox gamertag" };
    private readonly CheckBox _ignoresLimit = new() { Text = "Ignores player limit", AutoSize = true };
    private readonly Button _add = new() { Text = "Add Player", AutoSize = true };
    private readonly Button _remove = new() { Text = "Remove Selected", AutoSize = true };
    private readonly Button _toggleLimit = new() { Text = "Player Limit On/Off", AutoSize = true };
    private bool _loading;

    public AllowlistWindow(IPlayerListHost host, Icon icon) : base(host, "Allowlist", icon)
    {
        var grid = NewLayout(rows: 6, fillRow: 2);
        grid.Controls.Add(Note(
            "Players on this list can join while the allowlist is on. Enter Xbox gamertags; the server fills in each " +
            "player's XUID (Xbox user ID) the first time they join. \"Ignores player limit\" lets that player join even " +
            "when the server is full (max-players)."));
        var enabledNote = Note("allow-list in server.properties. Takes effect when the server restarts.");
        enabledNote.Margin = new Padding(22, 0, 3, 8);
        var enabledBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        enabledBox.Controls.Add(_enabled);
        enabledBox.Controls.Add(enabledNote);
        grid.Controls.Add(enabledBox);
        grid.Controls.Add(_list);

        var addLabel = new Label { Text = "Add player:", AutoSize = true, Margin = new Padding(3, 7, 6, 3) };
        _name.Margin = new Padding(3, 4, 3, 3);
        grid.Controls.Add(Line(addLabel, _name, _ignoresLimit, _add));
        grid.Controls.Add(Line(_remove, _toggleLimit));
        grid.Controls.Add(Status);
        Controls.Add(grid);
        AcceptButton = _add;

        _add.Click += (_, _) => AddPlayer();
        _remove.Click += (_, _) => RemoveSelected();
        _toggleLimit.Click += (_, _) => ToggleLimit();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _enabled.CheckedChanged += (_, _) => ChangeEnabled();
        _name.TextChanged += (_, _) => UpdateButtons();
        ResumeLayout(performLayout: true);
    }

    public override void Reload()
    {
        _loading = true;
        try
        {
            var enabled = Host.AllowListEnabled();
            _enabled.Enabled = enabled != null;
            _enabled.Checked = enabled == true;

            var keep = SelectedName;
            _list.BeginUpdate();
            _list.Items.Clear();
            if (FilePath(PlayerLists.AllowlistFile) is { } path)
            {
                foreach (var e in PlayerLists.ReadAllowlist(path).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var item = new ListViewItem([e.Name, e.Xuid ?? "(set when they first join)", e.IgnoresPlayerLimit ? "Yes" : "No"]) { Tag = e };
                    _list.Items.Add(item);
                    if (e.Name == keep) item.Selected = true;
                }
            }
            FitColumns(_list);
            _list.EndUpdate();
            ShowStatus(_list.Items.Count == 0
                ? "The allowlist is empty." + (enabled == true ? " While it's on, nobody can join." : "")
                : $"{_list.Items.Count} player(s) on the allowlist.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _list.EndUpdate();
            ShowStatus($"Couldn't read {PlayerLists.AllowlistFile}: {ex.Message}", error: true);
        }
        finally
        {
            _loading = false;
            UpdateButtons();
        }
    }

    private string? SelectedName => _list.SelectedItems.Count > 0 ? (_list.SelectedItems[0].Tag as AllowlistEntry)?.Name : null;

    private void UpdateButtons()
    {
        var ready = Host.ServerDirectory != null;
        _add.Enabled = ready && _name.Text.Trim().Length > 0;
        _remove.Enabled = _toggleLimit.Enabled = ready && SelectedName != null;
    }

    /// <summary>Reads the file fresh, applies the change, writes it, and asks a running server to reload it.</summary>
    private void Change(Func<List<AllowlistEntry>, string?> change)
    {
        if (FilePath(PlayerLists.AllowlistFile) is not { } path) return;
        try
        {
            var entries = PlayerLists.ReadAllowlist(path);
            if (change(entries) is not { } done) return;
            PlayerLists.WriteAllowlist(path, entries, Host.BackupDirectory("allowlist"));
            var reload = Host.ReloadServerList("allowlist reload");
            Host.Log($"{done} {reload}");
            Reload();
            ShowStatus($"{done} {reload}");
            Host.PlayerListsChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus($"Couldn't update {PlayerLists.AllowlistFile}: {ex.Message}", error: true);
        }
    }

    private void AddPlayer()
    {
        var name = _name.Text.Trim();
        Change(entries =>
        {
            if (PlayerLists.ValidateGamertag(name, entries) is { } problem)
            {
                ShowStatus(problem, error: true);
                return null;
            }
            // If BDS Manager has seen this player join, fill in their XUID straight away.
            var xuid = Host.KnownPlayers().FirstOrDefault(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
            entries.Add(new AllowlistEntry(name, xuid, _ignoresLimit.Checked));
            _name.Clear();
            _ignoresLimit.Checked = false;
            return $"Added {name} to the allowlist.";
        });
        _name.Focus();
    }

    private void RemoveSelected()
    {
        if (SelectedName is not { } name) return;
        if (!Prompt.YesNo(this, $"Remove {name} from the allowlist?", caption: "Allowlist", yesIsDefault: false))
            return;
        Change(entries => entries.RemoveAll(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) > 0
            ? $"Removed {name} from the allowlist."
            : null);
    }

    private void ToggleLimit()
    {
        if (SelectedName is not { } name) return;
        Change(entries =>
        {
            var i = entries.FindIndex(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return null;
            entries[i] = entries[i] with { IgnoresPlayerLimit = !entries[i].IgnoresPlayerLimit };
            return entries[i].IgnoresPlayerLimit
                ? $"{name} can now join even when the server is full."
                : $"{name} now counts towards the player limit.";
        });
    }

    private void ChangeEnabled()
    {
        if (_loading) return;
        if (!Host.SetAllowListEnabled(_enabled.Checked))
        {
            Reload();
            return;
        }
        ShowStatus(_enabled.Checked
            ? "Allowlist turned on. Restart the server for it to take effect."
            : "Allowlist turned off: anyone can join after the server restarts.");
        Host.PlayerListsChanged();
    }
}

/// <summary>Sets players' permission levels (visitor, member, operator) in permissions.json.</summary>
public sealed class OperatorsWindow : PlayerListWindow
{
    private readonly ListView _list = NewList(("Player", 180), ("XUID", 160), ("Permission", 110));
    private readonly ComboBox _player = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 250 };
    private readonly ComboBox _level = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly Button _set = new() { Text = "Add / Change", AutoSize = true };
    private readonly Button _remove = new() { Text = "Remove Selected", AutoSize = true };

    public OperatorsWindow(IPlayerListHost host, Icon icon) : base(host, "Server Operators", icon)
    {
        var grid = NewLayout(rows: 6, fillRow: 2);
        grid.Controls.Add(Note(
            "Sets what each player may do, saved in permissions.json. Players are identified by their XUID (Xbox user ID); " +
            "names are shown for players BDS Manager knows: those on the allowlist with an XUID, and anyone who has joined " +
            "while BDS Manager ran the server."));
        grid.Controls.Add(Note(
            "Operator: can use commands such as /gamemode, /give and /kick.   Member: a normal player who can build and " +
            "play.   Visitor: can look around but can't build or interact.   Players not listed get default-player-permission-level " +
            "from server.properties."));
        grid.Controls.Add(_list);

        foreach (var level in PlayerLists.PermissionLevels) _level.Items.Add(Capitalize(level));
        _level.SelectedItem = Capitalize(PlayerLists.Operator);
        var playerLabel = new Label { Text = "Player:", AutoSize = true, Margin = new Padding(3, 7, 6, 3) };
        var levelLabel = new Label { Text = "Permission:", AutoSize = true, Margin = new Padding(12, 7, 6, 3) };
        _player.Margin = _level.Margin = new Padding(3, 4, 3, 3);
        grid.Controls.Add(Line(playerLabel, _player, levelLabel, _level, _set));
        grid.Controls.Add(Line(_remove, Note("Pick a known player, or type an XUID.")));
        grid.Controls.Add(Status);
        Controls.Add(grid);
        AcceptButton = _set;
        ClientSize = new Size(680, 560);

        _set.Click += (_, _) => SetPermission();
        _remove.Click += (_, _) => RemoveSelected();
        _list.SelectedIndexChanged += (_, _) => FillFromSelection();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _player.TextChanged += (_, _) => UpdateButtons();
        ResumeLayout(performLayout: true);
    }

    private static string Capitalize(string level) => char.ToUpperInvariant(level[0]) + level[1..];

    private sealed record KnownPlayer(string Xuid, string Name)
    {
        public override string ToString() => $"{Name}  ({Xuid})";
    }

    public override void Reload()
    {
        var known = Host.KnownPlayers();
        var typed = _player.Text;
        _player.BeginUpdate();
        _player.Items.Clear();
        foreach (var (xuid, name) in known.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase))
            _player.Items.Add(new KnownPlayer(xuid, name));
        _player.EndUpdate();
        _player.Text = typed;

        try
        {
            var keep = SelectedXuid;
            _list.BeginUpdate();
            _list.Items.Clear();
            if (FilePath(PlayerLists.PermissionsFile) is { } path)
            {
                var entries = PlayerLists.ReadPermissions(path)
                    .OrderBy(e => Array.IndexOf(["operator", "member", "visitor"], e.Permission))
                    .ThenBy(e => known.GetValueOrDefault(e.Xuid) ?? "￿", StringComparer.CurrentCultureIgnoreCase);
                foreach (var e in entries)
                {
                    var item = new ListViewItem([known.GetValueOrDefault(e.Xuid) ?? "(unknown player)", e.Xuid, Capitalize(e.Permission)]) { Tag = e };
                    _list.Items.Add(item);
                    if (e.Xuid == keep) item.Selected = true;
                }
            }
            FitColumns(_list);
            _list.EndUpdate();
            var operators = _list.Items.Cast<ListViewItem>().Count(i => ((PermissionEntry)i.Tag!).Permission == PlayerLists.Operator);
            ShowStatus(_list.Items.Count == 0 ? "No players have a permission level set yet." : $"{operators} operator(s), {_list.Items.Count} player(s) listed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _list.EndUpdate();
            ShowStatus($"Couldn't read {PlayerLists.PermissionsFile}: {ex.Message}", error: true);
        }
        UpdateButtons();
    }

    private string? SelectedXuid => _list.SelectedItems.Count > 0 ? (_list.SelectedItems[0].Tag as PermissionEntry)?.Xuid : null;

    private void UpdateButtons()
    {
        var ready = Host.ServerDirectory != null;
        _set.Enabled = ready && _player.Text.Trim().Length > 0;
        _remove.Enabled = ready && SelectedXuid != null;
    }

    private void FillFromSelection()
    {
        if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is PermissionEntry e)
        {
            var known = _player.Items.Cast<KnownPlayer>().FirstOrDefault(p => p.Xuid == e.Xuid);
            if (known != null) _player.SelectedItem = known;
            else _player.Text = e.Xuid;
            _level.SelectedItem = Capitalize(e.Permission);
        }
        UpdateButtons();
    }

    /// <summary>Works out the XUID from the player box: a known player, a typed XUID, or a known gamertag.</summary>
    private (string Xuid, string Label)? ResolvePlayer()
    {
        if (_player.SelectedItem is KnownPlayer chosen && _player.Text == chosen.ToString()) return (chosen.Xuid, chosen.Name);
        var text = _player.Text.Trim();
        if (PlayerLists.IsXuid(text))
            return (text, Host.KnownPlayers().GetValueOrDefault(text) ?? $"XUID {text}");
        var byName = Host.KnownPlayers().FirstOrDefault(p => p.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (byName.Key != null) return (byName.Key, byName.Value);
        ShowStatus($"BDS Manager doesn't know {text}'s XUID yet. Ask them to join once while BDS Manager runs the server " +
                   "(or add them to the allowlist and let them join), or type their XUID.", error: true);
        return null;
    }

    private void Change(Func<List<PermissionEntry>, string?> change)
    {
        if (FilePath(PlayerLists.PermissionsFile) is not { } path) return;
        try
        {
            var entries = PlayerLists.ReadPermissions(path);
            if (change(entries) is not { } done) return;
            PlayerLists.WritePermissions(path, entries, Host.BackupDirectory("permissions"));
            var reload = Host.ReloadServerList("permission reload");
            Host.Log($"{done} {reload}");
            Reload();
            ShowStatus($"{done} {reload}");
            Host.PlayerListsChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus($"Couldn't update {PlayerLists.PermissionsFile}: {ex.Message}", error: true);
        }
    }

    private void SetPermission()
    {
        if (ResolvePlayer() is not { } player) return;
        var level = ((string)_level.SelectedItem!).ToLowerInvariant();
        Change(entries =>
        {
            var i = entries.FindIndex(e => e.Xuid == player.Xuid);
            if (i >= 0 && entries[i].Permission == level)
            {
                ShowStatus($"{player.Label} is already {Article(level)} {level}.");
                return null;
            }
            if (i >= 0) entries[i] = entries[i] with { Permission = level };
            else entries.Add(new PermissionEntry(player.Xuid, level));
            return $"{player.Label} is now {Article(level)} {level}.";
        });
    }

    private static string Article(string level) => level == PlayerLists.Operator ? "an" : "a";

    private void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not PermissionEntry entry) return;
        var label = _list.SelectedItems[0].Text is "(unknown player)" ? $"XUID {entry.Xuid}" : _list.SelectedItems[0].Text;
        if (!Prompt.YesNo(this, $"Remove {label} from permissions.json?\n\nThey'll get the default permission level from server.properties.",
                caption: "Server Operators", yesIsDefault: false))
            return;
        Change(entries => entries.RemoveAll(e => e.Xuid == entry.Xuid) > 0 ? $"Removed {label} from permissions.json." : null);
    }
}
