namespace BdsManager;

// Import… and Export… under the players list: permissions and the allowlist to and from a file.
internal sealed partial class PlayersPanel
{
    private readonly OreButton _import = new() { Text = T("Import…"), AutoSize = true };
    private readonly OreButton _export = new() { Text = T("Export…"), AutoSize = true };
    private readonly FlowLayoutPanel _transferButtons = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 2, 0, 2), Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
    private string? _transferFolder;

    /// <summary>Players BDS Manager only knows from an imported file, until the changes are applied: XUID → gamertag, and whether the file says their permission.</summary>
    private readonly Dictionary<string, (string Name, bool Permission)> _imported = [];

    private string? _importedFor; // the world that the imported changes are for

    /// <summary>True while imported changes aren't applied yet. They are for the loaded world only.</summary>
    public bool ImportWaiting => _importedFor != null && HasChanges;

    private void ForgetImport()
    {
        _imported.Clear();
        _importedFor = null;
    }

    /// <summary>A line of buttons at the left, with Import… and Export… in the corner at the right.</summary>
    private TableLayoutPanel BottomLine(FlowLayoutPanel left)
    {
        var line = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle());
        _transferButtons.Controls.Add(_import);
        _transferButtons.Controls.Add(_export);
        line.Controls.Add(left, 0, 0);
        line.Controls.Add(_transferButtons, 1, 0);
        _import.Click += (_, _) => ImportPlayers();
        _export.Click += (_, _) => ExportPlayers();
        _tips.SetToolTip(_import, T("Reads player permissions and the allowlist from a file that Export… saved, or from a server's permissions.json or allowlist.json. Apply Changes saves them."));
        _tips.SetToolTip(_export, T("Saves the player permissions and the allowlist to a file, for another server or world, or to keep."));
        return line;
    }

    /// <summary>Everyone known, with those an import named: they are known for good once its changes are applied.</summary>
    private Dictionary<string, string> KnownWithImported()
    {
        var known = new Dictionary<string, string>(_host.KnownPlayers());
        foreach (var (xuid, player) in _imported)
            if (_pending.ContainsKey(xuid) || _pendingAllow.ContainsKey(xuid)) known.TryAdd(xuid, player.Name);
        return known;
    }

    // ───────────────────────────── Export ─────────────────────────────

    private bool HasPlayersToExport => _saved.Count + _savedAllow.Count > 0;

    private void ExportPlayers()
    {
        if (_host.ServerDirectory is not { } server) return;
        Reload(); // what the files say now
        var players = Rows.Where(r => _saved.ContainsKey(r.Id) || _savedAllow.ContainsKey(r.Id)).Select(r =>
        {
            var allowed = _savedAllow.GetValueOrDefault(r.Id);
            return new TransferredPlayer(r.NameKnown ? r.Name : null, r.Xuid, _saved.GetValueOrDefault(r.Id) ?? PlayerTransfer.Default,
                r.NameKnown ? allowed != Allowed.No : null, allowed == Allowed.Always);
        }).ToList();
        if (players.Count == 0)
        {
            ShowStatus(T("There are no player permissions to export yet."));
            return;
        }
        string target;
        using (var dialog = new SaveFileDialog
        {
            Title = T("Export Player Permissions"),
            Filter = T("Player permissions (*.json)|*.json"),
            DefaultExt = ".json",
            AddExtension = true,
            FileName = $"BDS players {DateTime.Now:yyyy-MM-dd}.json",
            InitialDirectory = _transferFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        })
        {
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            target = dialog.FileName;
        }
        if (PlayerTransfer.IsServerFile(target, server))
        {
            ShowStatus(T($"The server uses {Path.GetFileName(target)} itself. Choose another name or folder for the export."), error: true);
            return;
        }
        try { PlayerLists.WriteContent(target, PlayerTransfer.Content(players), null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus(T($"The players couldn't be exported: {ex.Message}"), error: true);
            return;
        }
        _transferFolder = Path.GetDirectoryName(target);
        var text = T($"Exported {players.Count} player(s) to {target}.");
        _host.Log(text);
        ShowStatus(text + (HasChanges ? " " + T("Changes that aren't applied yet are not in it.") : ""));
    }

    // ───────────────────────────── Import ─────────────────────────────

    /// <summary>Asks for the file to import, as a click on Import… does.</summary>
    internal void StartImport() => ImportPlayers();

    private void ImportPlayers()
    {
        if (_host.ServerDirectory == null) return;
        if (_host.LoadedWorld is not { } world)
        {
            var worlds = new TaskDialogButton(T("Go to Worlds"));
            if (Prompt.Show(FindForm(), new TaskDialogPage
                {
                    Heading = T("Load a world first"),
                    Text = T("Player permissions are imported for the loaded world, and no world is loaded. Load or create one on the Worlds page, then import again."),
                    Icon = TaskDialogIcon.Warning,
                    Buttons = { worlds, TaskDialogButton.Cancel },
                    DefaultButton = worlds,
                    AllowCancel = true,
                }) == worlds) _host.ShowWorlds();
            return;
        }
        string[] files;
        using (var dialog = new OpenFileDialog
        {
            Title = T("Import Player Permissions"),
            Filter = T("Player permissions (*.json)|*.json"),
            Multiselect = true, // permissions.json and allowlist.json together
            InitialDirectory = _transferFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        })
        {
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            files = dialog.FileNames;
        }
        _transferFolder = Path.GetDirectoryName(files[0]);

        var read = new List<TransferredPlayer>();
        var skipped = 0;
        try
        {
            foreach (var file in files)
            {
                var (found, unused) = PlayerTransfer.Read(file);
                read.AddRange(found);
                skipped += unused;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowStatus(T($"The players couldn't be imported: {ex.Message}"), error: true);
            return;
        }
        var source = string.Join(", ", files.Select(Path.GetFileName));
        if (read.Count == 0)
        {
            ShowStatus(T($"There are no player permissions in {source}."), error: true);
            return;
        }

        Reload(); // compared with what the files say now
        var players = PlayerTransfer.Combine(read, KnownWithImported());
        if (AskImport(players, world, source, skipped) is not { } answer) return;

        _importedFor = world;
        foreach (var player in players)
        {
            var id = IdOf(player);
            if (player is { Xuid: { } xuid, Name: { } name }) _imported[xuid] = (name, player.Permission != null || answer.ResetToDefault);
            _deleting.Remove(id);
            if (answer.ResetToDefault) SetPending(id, null);
            else if (player.Permission is { } level) SetPending(id, LevelIn(level));
            if (player.Allowlisted != null) SetPendingAllow(id, AllowIn(player));
        }
        if (answer.Overwrite)
        {
            // Only what the files are about: with permissions.json alone, the allowlist stays.
            var (permissions, allowlist) = (players.Any(p => p.Permission != null), players.Any(p => p.Allowlisted != null));
            var withLevel = players.Where(p => p.Permission != null).Select(IdOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var withAllow = players.Where(p => p.Allowlisted != null).Select(IdOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var id in _saved.Keys.Concat(_pending.Keys).Concat(_savedAllow.Keys).Concat(_pendingAllow.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (_deleting.Contains(id)) continue;
                if (permissions && !withLevel.Contains(id)) SetPending(id, null);
                if (allowlist && !withAllow.Contains(id)) SetPendingAllow(id, Allowed.No);
            }
        }
        // A name for those listed by their XUID alone.
        var named = players.Where(p => p is { Xuid: not null, Name: not null } && Rows.Any(r => r.Xuid == p.Xuid && !r.NameKnown)).ToDictionary(p => p.Xuid!, p => p.Name!);
        if (named.Count > 0) _host.KeepPlayers(named);

        Reload();
        _host.Log($"Read {players.Count} player(s) from {source}. {Changed.Count} change(s) waiting for Apply Changes.");
        if (!HasChanges)
        {
            ForgetImport();
            ShowStatus(T($"Nothing to change: \"{world}\" already has the permissions and allowlist of {source}."));
            return;
        }
        ShowStatus(T($"{players.Count} player(s) read from {source}. The changes are shown in orange ({Changed.Count}): click Apply Changes to save them."));
        _status.ForeColor = Ore.Orange;
    }

    private static string IdOf(TransferredPlayer player) => player.Xuid ?? Waiting(player.Name!);

    private static string? LevelIn(string permission) => permission == PlayerTransfer.Default ? null : permission;

    private static Allowed AllowIn(TransferredPlayer player) =>
        player.Allowlisted != true ? Allowed.No : player.IgnoresPlayerLimit ? Allowed.Always : Allowed.Yes;

    private void SetPendingAllow(string id, Allowed allowed)
    {
        if (_savedAllow.GetValueOrDefault(id) == allowed) _pendingAllow.Remove(id); // back to what it was
        else _pendingAllow[id] = allowed;
    }

    private sealed record ImportAnswer(bool Overwrite, bool ResetToDefault);

    /// <summary>
    /// The players of a file are merged in without a question: for a new instance, where nothing is saved yet and the
    /// changes are still to be applied in the list.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool ImportWithoutAsking { get; init; }

    /// <summary>
    /// Says how the file differs from the loaded world and asks what to do: merge, overwrite, or just import when it makes no
    /// difference. Null if cancelled.
    /// </summary>
    private ImportAnswer? AskImport(List<TransferredPlayer> players, string world, string source, int skipped)
    {
        if (ImportWithoutAsking) return new ImportAnswer(Overwrite: false, ResetToDefault: false);
        var byDefault = DefaultPermission();
        var here = Rows.Where(r => LevelOf(r.Id) != null || AllowOf(r.Id) != Allowed.No).ToList();
        // Someone waited for under their gamertag here may come with an XUID in the file.
        PlayerRow? RowOf(TransferredPlayer p) => here.FirstOrDefault(r => r.Xuid != null && r.Xuid == p.Xuid || r.Xuid == null && r.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase));

        var added = new List<string>();
        var different = new List<string>();
        var same = 0;
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var player in players)
        {
            var label = player.Name ?? T($"XUID {player.Xuid}");
            if (RowOf(player) is not { } row)
            {
                added.Add(label);
                continue;
            }
            matched.Add(row.Id);
            var what = new List<string>();
            if (player.Permission is { } level && LevelIn(level) != LevelOf(row.Id)) what.Add(Change(LevelOf(row.Id), LevelIn(level), byDefault));
            if (player.Allowlisted != null && AllowIn(player) != AllowOf(row.Id)) what.Add($"{T("Allowlist")}: {AllowName(AllowOf(row.Id))} → {AllowName(AllowIn(player))}");
            if (what.Count > 0) different.Add($"{label}:  {string.Join(",  ", what)}");
            else same++;
        }
        var onlyHere = here.Where(r => !matched.Contains(r.Id)).Select(r => r.Label).ToList();

        var lines = new List<string>();
        if (added.Count > 0) lines.Add(T($"New here ({added.Count}): {PlayerLists.NameList(added)}"));
        if (different.Count > 0)
        {
            const int most = 6;
            var shown = different.Count <= most ? different : [.. different.Take(most - 1), T($"and {different.Count - most + 1} more")];
            lines.Add(T($"Different here and in the file ({different.Count}):") + "\n" + string.Join("\n", shown.Select(l => "    " + l)));
        }
        if (same > 0) lines.Add(T($"The same in both: {same}"));
        if (onlyHere.Count > 0) lines.Add(T($"Only here, not in the file ({onlyHere.Count}): {PlayerLists.NameList(onlyHere)}"));
        if (skipped > 0) lines.Add(T($"Entries in the file that can't be used: {skipped}"));

        lines = [string.Join("\n", lines)];
        var differs = different.Count + onlyHere.Count > 0;
        if (differs)
            lines.Add(T("Merge adds the players from the file and uses the file's permissions where they differ. Players who are only here keep theirs.") + "\n\n" +
                      T("Overwrite makes the permissions and allowlist the same as in the file. Players who aren't in it get the default permission and are taken off the allowlist."));
        if (!_host.PlayersPerWorld)
            lines.Add(T("Your worlds share one allowlist and set of permissions now. Applying the import gives each world its own, and the other worlds keep the ones they have."));
        lines.Add(T("The changes are shown in the list first. Nothing is saved until you click Apply Changes."));

        var merge = new TaskDialogButton(differs ? T("Merge") : T("Import"));
        var overwrite = new TaskDialogButton(T("Overwrite"));
        var reset = new TaskDialogVerificationCheckBox(T($"Reset the imported permissions to the server default ({Capitalize(byDefault)})"));
        var page = new TaskDialogPage
        {
            Heading = differs ? T("The file differs from this world. Merge or overwrite?") : T("Import these player permissions?"),
            Text = T($"From {source}, only for the world \"{world}\".") + "\n\n" + string.Join("\n\n", lines),
            Icon = differs ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
            Verification = reset,
            DefaultButton = merge,
            AllowCancel = true,
        };
        page.Buttons.Add(merge);
        if (differs) page.Buttons.Add(overwrite);
        page.Buttons.Add(TaskDialogButton.Cancel);
        var answer = Prompt.Show(FindForm(), page);
        return answer == merge || answer == overwrite ? new ImportAnswer(answer == overwrite, reset.Checked) : null;
    }
}
