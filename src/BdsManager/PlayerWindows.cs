namespace BdsManager;

/// <summary>What the allowlist window and the players list need from the main window.</summary>
public interface IPlayerListHost
{
    string? ServerDirectory { get; }

    /// <summary>Sends a reload command to the server if it's running; returns a sentence for the user saying what happened.</summary>
    string ReloadServerList(string command);

    void Log(string message);

    /// <summary>Players BDS Manager knows, XUID → gamertag (from the server's output and allowlist.json).</summary>
    IReadOnlyDictionary<string, string> KnownPlayers();

    /// <summary>Permissions chosen for players who haven't joined yet, gamertag → level. They are saved once the player joins.</summary>
    IReadOnlyDictionary<string, string> WaitingPermissions();

    /// <summary>Sets the permission waiting for these gamertags, or forgets it for null.</summary>
    void ChangeWaitingPermissions(IReadOnlyDictionary<string, string?> changes);

    /// <summary>
    /// XUIDs of those who joined the loaded world, when each world has its own lists: of the known players only they are
    /// listed, with those on the lists. Null to list everyone known.
    /// </summary>
    IReadOnlySet<string>? JoinedThisWorld();

    /// <summary>allow-list in server.properties: true, false, or null if it can't be read.</summary>
    bool? AllowListEnabled();

    /// <summary>Sets allow-list in server.properties; returns false (after telling the user) if it couldn't.</summary>
    bool SetAllowListEnabled(bool enabled);

    /// <summary>Called after a list changed, so the main window can update its summary.</summary>
    void PlayerListsChanged();

    string BackupDirectory(string reason);

    /// <summary>Players online now on the server BDS Manager runs, XUID → gamertag.</summary>
    IReadOnlyDictionary<string, string> OnlinePlayers();

    /// <summary>False if the server runs outside BDS Manager, which can't see who is on it then.</summary>
    bool OnlineKnown { get; }

    /// <summary>True while BDS Manager runs the server, so a kick command can be sent to it.</summary>
    bool CanKick { get; }

    /// <summary>Kicks a player with a reason they see (may be empty). Returns null when sent, or what went wrong.</summary>
    string? Kick(string player, string reason);
}

/// <summary>Shared look for the player windows (and helpers the players list uses).</summary>
public abstract class PlayerListWindow : OreForm
{
    protected readonly IPlayerListHost Host;
    protected readonly Label Status = new()
    {
        AutoSize = true,
        MaximumSize = new Size(690, 0),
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
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        MinimizeBox = false;
        ClientSize = new Size(760, 600);
        MinimumSize = new Size(720, 480);
    }

    protected string? FilePath(string name) => Host.ServerDirectory is { } dir ? Path.Combine(dir, name) : null;

    protected static Label Note(string text) => new()
    {
        AutoSize = true,
        Text = text,
        ForeColor = Ore.Muted,
        MaximumSize = new Size(690, 0),
        Margin = new Padding(3, 0, 3, 8),
    };

    internal static FlowLayoutPanel Line(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var c in controls)
        {
            c.Anchor = AnchorStyles.Left; // centred on the line
            row.Controls.Add(c);
        }
        return row;
    }

    internal static OreListView NewList(params (string Title, int Width)[] columns)
    {
        var list = new OreListView
        {
            MultiSelect = true, // Ctrl+click and Shift+click select several players
            Dock = DockStyle.Fill,
        };
        foreach (var (title, width) in columns) list.Columns.Add(title, width);
        list.KeyDown += (_, e) =>
        {
            if (e is not { Control: true, KeyCode: Keys.A }) return;
            e.SuppressKeyPress = true;
            foreach (ListViewItem item in list.Items) item.Selected = true;
        };
        return list;
    }

    protected void ShowStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.ForeColor = error ? Ore.Red : Ore.Text;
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

/// <summary>
/// Adds and removes players in allowlist.json, and turns allow-list on or off in server.properties. Changes are only
/// marked in the list; Apply Changes saves them and closes the window.
/// </summary>
public sealed class AllowlistWindow : PlayerListWindow
{
    private readonly OreCheckBox _enabled = new() { Text = T("Allowlist on: only players on this list can join"), AutoSize = true, Switch = true };
    private readonly OreListView _list = NewList((T("Gamertag"), 180), ("XUID", 150), (T("Ignores player limit"), 140), (T("Change"), 110));
    private readonly OreTextBox _name = new() { Width = 200, PlaceholderText = T("Xbox gamertag") };
    private readonly OreCheckBox _ignoresLimit = new() { Text = T("Ignores player limit"), AutoSize = true };
    private readonly OreButton _add = new() { Text = T("Add Player"), AutoSize = true };
    private readonly OreButton _apply = new() { Text = T("Apply Changes"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _remove = new() { Text = T("Remove Selected"), AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _toggleLimit = new() { Text = T("Player Limit On/Off"), AutoSize = true };
    private bool _loading;

    public AllowlistWindow(IPlayerListHost host, Icon icon) : base(host, T("Allowlist"), icon)
    {
        var grid = NewLayout(rows: 6, fillRow: 2);
        grid.Controls.Add(Note(
            T("Players on this list can join while the allowlist is on. Enter Xbox gamertags; the server fills in each " +
              "player's XUID (Xbox user ID) the first time they join. \"Ignores player limit\" lets that player join even " +
              "when the server is full (max-players).")));
        var enabledNote = Note(T("allow-list in server.properties. Takes effect when the server restarts."));
        enabledNote.Margin = new Padding(60, 0, 3, 8);
        var enabledBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        enabledBox.Controls.Add(_enabled);
        enabledBox.Controls.Add(enabledNote);
        grid.Controls.Add(enabledBox);
        grid.Controls.Add(new OreFrame(_list));

        var addLabel = new Label { Text = T("Add player:"), AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 3, 6, 3) };
        grid.Controls.Add(Line(addLabel, _name, _ignoresLimit, _add));
        grid.Controls.Add(Line(_toggleLimit, _remove, _apply));
        grid.Controls.Add(Status);
        Controls.Add(grid);
        AcceptButton = _add;

        _add.Click += (_, _) => AddPlayer();
        _apply.Click += (_, _) => { if (Save()) Close(); };
        _remove.Click += (_, _) => RemoveSelected();
        _toggleLimit.Click += (_, _) => ToggleLimit();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _enabled.CheckedChanged += (_, _) => ChangeEnabled();
        _name.TextChanged += (_, _) => UpdateButtons();
        ResumeLayout(performLayout: true);
    }

    // Nothing is written until Apply Changes: what was added, changed or removed (null) waits here, by gamertag.
    private readonly Dictionary<string, AllowlistEntry?> _pending = new(StringComparer.OrdinalIgnoreCase);
    private bool? _pendingEnabled;
    private string? _pendingFolder; // the server folder they are for
    private List<AllowlistEntry> _saved = [];

    public bool HasChanges => _pending.Count > 0 || _pendingEnabled != null;

    /// <summary>The list as it is once the changes are applied.</summary>
    private List<AllowlistEntry> Edited
    {
        get
        {
            List<AllowlistEntry> list = [.. _saved];
            PlayerLists.ChangeAllowlist(list, _pending);
            return list;
        }
    }

    public override void Reload()
    {
        _loading = true;
        _list.BeginUpdate();
        try
        {
            if (_pendingFolder != Host.ServerDirectory)
            {
                _pending.Clear(); // they were for another server
                _pendingEnabled = null;
                _pendingFolder = Host.ServerDirectory;
            }
            var enabled = Host.AllowListEnabled();
            if (_pendingEnabled == enabled) _pendingEnabled = null;
            _enabled.Enabled = enabled != null;
            _enabled.Checked = (_pendingEnabled ?? enabled) == true;

            var keep = SelectedNames;
            _list.Items.Clear();
            _saved = FilePath(PlayerLists.AllowlistFile) is { } path ? PlayerLists.ReadAllowlist(path) : [];
            var added = _pending.Values.OfType<AllowlistEntry>().Where(e => Saved(e.Name) == null);
            foreach (var e in _saved.Concat(added).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var changed = _pending.TryGetValue(e.Name, out var now);
                var isNew = changed && Saved(e.Name) == null;
                var limit = YesNo(e.IgnoresPlayerLimit);
                if (changed && now != null && now.IgnoresPlayerLimit != e.IgnoresPlayerLimit) limit += " → " + YesNo(now.IgnoresPlayerLimit);
                var item = new ListViewItem([e.Name, e.Xuid ?? T("(set when they first join)"), limit,
                    !changed ? "" : isNew ? T("Will be added") : now == null ? T("Will be removed") : T("Changed")]) { Tag = e };
                if (changed) item.ForeColor = Ore.Orange;
                _list.Items.Add(item);
                if (keep.Contains(e.Name)) item.Selected = true;
            }
            _list.FitColumns();
            if (HasChanges)
            {
                ShowStatus(T($"{_pending.Count + (_pendingEnabled != null ? 1 : 0)} change(s) not saved yet. Click Apply Changes to save."));
                Status.ForeColor = Ore.Orange;
            }
            else
                ShowStatus(_list.Items.Count == 0
                    ? T("The allowlist is empty.") + (enabled == true ? T(" While it's on, nobody can join.") : "")
                    : T($"{_list.Items.Count} player(s) on the allowlist.") + T(" Ctrl+click or Shift+click to select several."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"Couldn't read {PlayerLists.AllowlistFile}: {ex.Message}"), error: true);
        }
        finally
        {
            _list.EndUpdate();
            _loading = false;
            UpdateButtons();
        }
    }

    private static string YesNo(bool value) => value ? T("Yes") : T("No");

    private AllowlistEntry? Saved(string name) => _saved.Find(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private List<string> SelectedNames => [.. _list.SelectedItems.Cast<ListViewItem>().Select(i => ((AllowlistEntry)i.Tag!).Name)];

    private bool WillBeRemoved(string name) => _pending.TryGetValue(name, out var now) && now == null;

    private void UpdateButtons()
    {
        var ready = Host.ServerDirectory != null;
        var names = SelectedNames;
        _add.Enabled = ready && _name.Text.Trim().Length > 0;
        _remove.Enabled = ready && names.Count > 0;
        _remove.Text = names.Count > 0 && names.All(WillBeRemoved) ? T("Keep Selected") : T("Remove Selected");
        _toggleLimit.Enabled = ready && names.Any(n => !WillBeRemoved(n));
        _apply.Enabled = ready && (HasChanges || _add.Enabled);
    }

    /// <summary>Marks what a player's line should become; a change back to what is saved is no change.</summary>
    private void Mark(string name, AllowlistEntry? entry)
    {
        if (Saved(name) is { } saved ? entry != null && entry.IgnoresPlayerLimit == saved.IgnoresPlayerLimit : entry == null) _pending.Remove(name);
        else _pending[name] = entry;
    }

    private bool AddPlayer()
    {
        var name = _name.Text.Trim();
        _name.Focus();
        if (PlayerLists.ValidateGamertag(name, Edited) is { } problem)
        {
            ShowStatus(problem, error: true);
            return false;
        }
        // If BDS Manager has seen this player join, fill in their XUID straight away.
        var xuid = Host.KnownPlayers().FirstOrDefault(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
        Mark(name, new AllowlistEntry(name, xuid, _ignoresLimit.Checked));
        _name.Clear();
        _ignoresLimit.Checked = false;
        Reload();
        return true;
    }

    /// <summary>Marks the selected players to be removed, or keeps them after all if they were marked already.</summary>
    private void RemoveSelected()
    {
        var names = SelectedNames;
        if (names.Count == 0) return;
        if (names.All(WillBeRemoved)) foreach (var name in names) _pending.Remove(name);
        else foreach (var name in names) Mark(name, null);
        Reload();
    }

    private void ToggleLimit()
    {
        var edited = Edited;
        var names = SelectedNames;
        if (PlayerLists.ToggleIgnoresLimit(edited, names) == null) return;
        foreach (var entry in edited.Where(e => names.Contains(e.Name, StringComparer.OrdinalIgnoreCase))) Mark(entry.Name, entry);
        Reload();
    }

    private void ChangeEnabled()
    {
        if (_loading) return;
        _pendingEnabled = _enabled.Checked;
        Reload();
    }

    /// <summary>Saves everything in one go, with one backup, and asks a running server to reload the list. False if that didn't work.</summary>
    private bool Save()
    {
        if (_name.Text.Trim().Length > 0 && !AddPlayer()) return false; // typed, but Add Player wasn't clicked
        if (FilePath(PlayerLists.AllowlistFile) is not { } path) return false;
        try
        {
            if (_pending.Count > 0)
            {
                string Names(Func<KeyValuePair<string, AllowlistEntry?>, bool> which) => PlayerLists.NameList([.. _pending.Where(which).Select(p => p.Key)]);
                var (added, removed) = (Names(p => p.Value != null && Saved(p.Key) == null), Names(p => p.Value == null));
                var (free, counted) = (Names(p => p.Value is { IgnoresPlayerLimit: true } && Saved(p.Key) != null), Names(p => p.Value is { IgnoresPlayerLimit: false } && Saved(p.Key) != null));
                var entries = PlayerLists.ReadAllowlist(path); // fresh: the server may have filled in XUIDs meanwhile
                if (PlayerLists.ChangeAllowlist(entries, _pending))
                {
                    PlayerLists.WriteAllowlist(path, entries, Host.BackupDirectory("allowlist"));
                    var reload = Host.ReloadServerList("allowlist reload");
                    Host.Log(string.Join(" ", new[]
                    {
                        added.Length > 0 ? T($"Added {added} to the allowlist.") : "",
                        removed.Length > 0 ? T($"Removed {removed} from the allowlist.") : "",
                        free.Length > 0 ? T($"These players can now join even when the server is full: {free}.") : "",
                        counted.Length > 0 ? T($"These players now count towards the player limit: {counted}.") : "",
                        reload,
                    }.Where(t => t.Length > 0)));
                }
                _pending.Clear();
            }
            if (_pendingEnabled is { } on)
            {
                if (!Host.SetAllowListEnabled(on)) // has told the user why
                {
                    Reload();
                    return false;
                }
                _pendingEnabled = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"Couldn't update {PlayerLists.AllowlistFile}: {ex.Message}"), error: true);
            return false;
        }
        finally
        {
            Host.PlayerListsChanged();
        }
    }

    /// <summary>Asks what to do with changes that aren't applied yet. False: keep the window open, with the changes still marked.</summary>
    public bool ConfirmLeave()
    {
        if (!HasChanges) return true;
        var lines = _pending.Select(p => $"{p.Key}:  " + (p.Value == null ? T("Will be removed") : Saved(p.Key) == null ? T("Will be added")
            : T("Ignores player limit") + $" → {YesNo(p.Value.IgnoresPlayerLimit)}")).ToList();
        if (_pendingEnabled is { } on) lines.Insert(0, T("Allow list") + $" → {YesNo(on)}");
        switch (Prompt.ApplyChanges(this, T("Apply your allowlist changes?"), lines))
        {
            case true: return Save();
            case null: return false;
        }
        _pending.Clear();
        _pendingEnabled = null;
        _name.Clear();
        Reload();
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !ConfirmLeave()) e.Cancel = true;
        base.OnFormClosing(e);
    }
}
