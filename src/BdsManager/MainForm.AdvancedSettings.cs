namespace BdsManager;

// "Advanced Server Configurations" on the Server page: the settings of server.properties that have no place of their own elsewhere,
// shown like the Game Rules page. The server reads them when it starts, so a change waits for a restart.
public sealed partial class MainForm
{
    private OreSection _advancedSection = null!;
    private ServerOptionList _advancedList = null!;
    private readonly Label _advancedNote = new() { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(3, 2, 3, 6) };
    private readonly Label _advancedCount = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(8, 4, 3, 2), Anchor = AnchorStyles.Top | AnchorStyles.Right };
    private readonly OreTextBox _advancedSearch = new() { Width = 180, PlaceholderText = T("Search settings"), AccessibleName = T("Search settings") };
    private readonly OreComboBox _advancedFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, AccessibleName = T("Settings to show") };
    private readonly OreButton _advancedRefresh = new() { Text = T("Refresh"), AutoSize = true };
    private readonly OreButton _advancedReset = new() { Text = T("Reset to Defaults…"), AutoSize = true, AccessibleDescription = T("Advanced Server Configurations") };
    private readonly OreCheckBox _advancedOnBox = new() { Text = T("Advanced Server Configurations on"), AutoSize = true, Switch = true, Margin = new Padding(3, 3, 3, 0) };
    private readonly Label _advancedAbout = new()
    {
        Text = T("Shows the settings of server.properties that have no place elsewhere, such as the idle timeout, threads, movement checks and script debugging. While it is off, they aren't loaded."),
        UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(3, 4, 3, 10),
    };
    private StackedPanel _advancedTop = null!;
    private TableLayoutPanel _advancedAboutRow = null!;
    private FlowLayoutPanel _advancedTools = null!;
    private readonly OreButton _advancedRestart = new() { Text = T("Restart Server"), AutoSize = true, Kind = ButtonKind.Primary, Visible = false };

    private readonly Dictionary<string, ServerOptionCard> _advancedCards = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ServerOption> _advancedKnown = [];
    private string? _advancedShownPath;                          // the file the note and the typed search are about
    private System.Windows.Forms.Timer? _advancedPrepare;
    private string? _advancedPreparedPath;                      // the file whose cards were made in advance
    private bool _advancedNoteWaits;                             // the note says that something waits for a restart
    private (string Path, string Folder, DateTime At)? _advancedBackup; // the copy made before the first of a series of changes

    private OreSection BuildAdvancedGroup()
    {
        _advancedKnown = ServerOptions.All();
        _advancedFilter.Items.AddRange([T("All settings"), T("Changed from the default"), T("Commented out"), T("Waiting for a restart"),
            T("Players"), T("Network"), T("Performance"), T("Movement and combat checks"), T("Logs and diagnostics"), T("Scripts and debugging"), T("Others")]); // then as OptionKind
        _advancedFilter.SelectedIndex = 0;

        var tools = _advancedTools = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        foreach (var c in new Control[] { _advancedSearch, _advancedFilter, _advancedRefresh, _advancedReset, _advancedRestart })
        {
            c.Anchor = AnchorStyles.Left;
            tools.Controls.Add(c);
        }
        SameHeight(tools);
        var about = _advancedAboutRow = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Dock = DockStyle.Fill };
        about.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        about.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        about.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _advancedNote.Anchor = AnchorStyles.Left | AnchorStyles.Right; // wraps beside "No settings found"
        about.Controls.Add(_advancedNote, 0, 0);
        about.Controls.Add(_advancedCount, 1, 0);
        _advancedTop = new StackedPanel(_advancedOnBox, _advancedAbout, about, tools);
        _advancedList = new ServerOptionList(_advancedTop);
        _advancedOnBox.Checked = _main.AdvancedOn;
        _advancedOnBox.CheckedChanged += (_, _) =>
        {
            if (_advancedOnBox.Checked == _main.AdvancedOn) return;
            _main.AdvancedOn = _advancedOnBox.Checked;
            SaveSettings();
            if (!_main.AdvancedOn) ForgetAdvancedCards(); // nothing is kept while it is off
            ApplyAdvancedOn();
            RefreshAdvanced();
            if (_main.AdvancedOn) AdvancedToTop(); // the cards are long: the section moves to the top of the page
            else FillPageWithAdvanced(); // it stays open with its switch, without the room the settings took, so the sections below show again
        };
        ApplyAdvancedOn();

        _advancedSearch.TextChanged += (_, _) => ShowAdvancedCards();
        _advancedSearch.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape || _advancedSearch.Text.Length == 0) return;
            e.SuppressKeyPress = true;
            _advancedSearch.Text = "";
        };
        _advancedFilter.SelectedIndexChanged += (_, _) => ShowAdvancedCards();
        _advancedRefresh.Click += (_, _) => { _advancedShownPath = null; RefreshAdvanced(); };
        _advancedReset.Click += (_, _) => ResetAdvanced();
        _advancedRestart.Click += async (_, _) => await ForAsync(Here, RestartServerAsync);

        _advancedSection = WithPicture(Group(T("Advanced Server Configurations"), _advancedList), OreIcons.Settings);
        _advancedSection.MakeCollapsible();
        _advancedSection.Collapsed = true; // always at first, and again when the page is left: it is long
        _advancedSection.CollapsedChanged += (_, _) =>
        {
            FillPageWithAdvanced();
            RefreshAdvanced();
            if (!_advancedSection.Collapsed) AdvancedToTop();
        };
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedTab != _serverTab)
            {
                _advancedSection.Collapsed = true;
                if (Here.AdvancedChanged) BeginInvoke(async () => await ForAsync(Here, AskAboutAdvancedAsync)); // once the other page is shown
            }
            RefreshAdvanced();
        };
        return _advancedSection;
    }

    /// <summary>The search, the buttons and the cards are there only while it is on.</summary>
    private void ApplyAdvancedOn()
    {
        var on = _main.AdvancedOn;
        _advancedTop.SetShown(_advancedAbout, !on);
        _advancedTop.SetShown(_advancedAboutRow, on);
        _advancedTop.SetShown(_advancedTools, on);
        FillPageWithAdvanced();
        FitAdvanced();
    }

    private void ForgetAdvancedCards()
    {
        _advancedList.DisposeCards();
        foreach (var card in _advancedCards.Values) card.Dispose(); // those never shown
        _advancedCards.Clear();
        _advancedPreparedPath = null;
        _advancedShownPath = null;
        _advancedNote.Text = "";
    }

    /// <summary>Makes the cards again, in the language chosen now.</summary>
    private void TranslateAdvanced()
    {
        ForgetAdvancedCards();
        _advancedKnown = ServerOptions.All();
        _advancedShownPath = null;
        RefreshAdvanced();
    }

    /// <summary>What the running server started with; null if it doesn't run, or wasn't started by BDS Manager.</summary>
    private IReadOnlyDictionary<string, string>? StartedWith => _server.IsRunning && !_runningOnce ? Here.StartedWith : null;

    private bool WaitsForRestart(ServerOption option, IReadOnlyDictionary<string, string> now) =>
        StartedWith is { } then && !ServerOption.Same(option.In(then), option.In(now));

    /// <summary>The title bar of the section, and what is in it if it is folded out.</summary>
    private void RefreshAdvanced()
    {
        if (_advancedSection == null || Elsewhere) return;
        if (!_main.AdvancedOn)
        {
            _advancedSection.SetSummary(T("Off"), Ore.Muted);
            return;
        }
        var now = KnownProperties();
        var waiting = _advancedKnown.Count(o => WaitsForRestart(o, now));
        var changed = _advancedKnown.Count(o => now.Count > 0 && o.IsChanged(now));
        if (waiting > 0) _advancedSection.SetSummary(T("Restart needed"), Ore.Orange);
        else _advancedSection.SetSummary(changed == 0 ? "" : changed == 1 ? T("1 changed from the default") : T($"{changed} changed from the default"), Ore.Muted);
        if (_advancedSection.Collapsed)
        {
            _advancedShownPath = null; // what was said about the last change is old when it is folded out again
            if (PropertiesPath != _advancedPreparedPath) PrepareAdvancedSoon();
            return;
        }
        if (_advancedNoteWaits && waiting == 0) _advancedShownPath = null; // the server was restarted
        if (PropertiesPath is not { } path || !File.Exists(path))
        {
            _advancedShownPath = null;
            AdvancedNote(ServerDirectory == null ? T("Create or open an instance first (on the Server page).")
                : T($"There is no {ServerProperties.FileName} in the server folder yet. Download and install the server first."));
        }
        else if (path != _advancedShownPath)
        {
            _advancedShownPath = path;
            AdvancedNote(T($"These are in {ServerProperties.FileName} and apply to all worlds of \"{HereName}\". The server reads them when it starts."));
        }
        ShowAdvancedCards();
    }

    /// <summary>
    /// Makes the cards while BDS Manager has nothing else to do, a few seconds after it started or the instance changed, so the section
    /// folds out at once.
    /// </summary>
    private void PrepareAdvancedSoon()
    {
        if (_advancedPrepare != null || !IsHandleCreated || !_main.AdvancedOn) return;
        _advancedPrepare = new System.Windows.Forms.Timer { Interval = 3000 };
        _advancedPrepare.Tick += (_, _) =>
        {
            _advancedPrepare.Dispose();
            _advancedPrepare = null;
            if (!_advancedSection.Collapsed || Elsewhere || !_main.AdvancedOn) return;
            _advancedPreparedPath = PropertiesPath;
            ShowAdvancedCards(prepare: true);
            _advancedList.Prepare();
        };
        _advancedPrepare.Start();
    }

    private void AdvancedNote(string text, bool problem = false)
    {
        _advancedNote.ForeColor = problem ? Ore.Orange : Ore.Muted;
        _advancedNoteWaits = false;
        if (_advancedNote.Text == text) return;
        _advancedNote.Text = text;
        FitAdvanced();
    }

    /// <summary>
    /// While it is folded out, the section is at least as high as the page. So it can always be at the top of the page,
    /// with the search in the same place, whether the search leaves forty settings or none.
    /// </summary>
    private void FillPageWithAdvanced()
    {
        if (_advancedSection == null || PageOf(_advancedSection) is not { } page) return;
        if (!_advancedPageWatched)
        {
            _advancedPageWatched = true;
            page.ClientSizeChanged += (_, _) => FillPageWithAdvanced();
        }
        var height = _advancedSection.Collapsed || !_main.AdvancedOn ? 0 : page.ClientSize.Height; // while it is off, only as high as the switch and its text: the sections below stay in sight
        if (_advancedList.MinHeight == height) return;
        _advancedList.MinHeight = height;
        FitAdvanced();
    }

    private bool _advancedPageWatched, _advancedToTopQueued;

    /// <summary>Moves the section to the top of the page, once the page has been laid out for what changed.</summary>
    private void AdvancedToTop()
    {
        if (_advancedToTopQueued || !IsHandleCreated) return;
        _advancedToTopQueued = true;
        BeginInvoke(() =>
        {
            _advancedToTopQueued = false;
            if (_advancedSection.Collapsed || Elsewhere) return;
            FillPageWithAdvanced();
            ShowAtTop(_advancedSection);
        });
    }

    private void FitAdvanced() => _advancedSection?.Parent?.PerformLayout(_advancedSection, nameof(Height));

    /// <summary>The known settings and any others this file has.</summary>
    private List<ServerOption> AdvancedOptions()
    {
        if (PropertiesPath is not { } path || !File.Exists(path)) return [];
        try { return [.. _advancedKnown, .. ServerOptions.Unknown(File.ReadAllText(path), _advancedKnown.Select(o => o.Id))]; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AdvancedNote(T($"Could not read {ServerProperties.FileName}") + ": " + ex.Message, problem: true);
            return [];
        }
    }

    /// <summary>Shows the cards the search and the drop-down leave, with their values.</summary>
    private void ShowAdvancedCards(bool prepare = false)
    {
        if (_advancedSection == null || _advancedSection.Collapsed && !prepare || !_main.AdvancedOn) return;
        var now = KnownProperties();
        var all = AdvancedOptions();
        var kind = _advancedFilter.SelectedIndex;
        var options = all.Where(o => kind switch
        {
            <= 0 => true,
            1 => o.IsChanged(now),
            2 => !o.IsSet(now),
            3 => WaitsForRestart(o, now),
            _ => o.Kind == (OptionKind)(kind - 4),
        });
        var found = GameRules.Search(options, _advancedSearch.Text, o => (o.Name, o.Id, o.Description)).Select(CardOf).ToList();
        foreach (var card in found) card.ShowValue(now, !Occupied, WaitsForRestart(card.Option, now)); // they only change server.properties, also while a world is backed up
        if (_advancedList.Show(found))
        {
            FitAdvanced();
            if (!prepare) AdvancedToTop(); // other results: it stays where it is, at the top
        }
        _advancedCount.Text = found.Count == 0 ? T("No settings found") : ""; // no count: the list says enough
        _advancedRefresh.Enabled = all.Count > 0;
        _advancedReset.Enabled = !Occupied && all.Any(o => o.IsChanged(now));
        _advancedRestart.Visible = all.Any(o => WaitsForRestart(o, now));
        _advancedRestart.Enabled = !_busy && !_startChecking && _server is { IsRunning: true, IsStopping: false };
    }

    private ServerOptionCard CardOf(ServerOption option)
    {
        if (_advancedCards.TryGetValue(option.Id, out var known))
        {
            if (known.Option == option || option.Kind != OptionKind.Other || (known.Option.Type, known.Option.Description, known.Option.Sample) == (option.Type, option.Description, option.Sample)) return known;
            known.Dispose(); // another instance, whose file describes it in another way
        }
        var card = new ServerOptionCard(option);
        card.Chosen += (o, value) => ChangeAdvanced([(o, value)]);
        return _advancedCards[option.Id] = card;
    }

    // ───────────────────────────── Leaving the page ─────────────────────────────

    private List<ServerOption> AdvancedWaiting()
    {
        var now = KnownProperties();
        return [.. AdvancedOptions().Where(o => WaitsForRestart(o, now))];
    }

    /// <summary>The page was left while changes wait for a restart: restart now, take them back, or leave it for later.</summary>
    private async Task AskAboutAdvancedAsync()
    {
        if (!Here.AdvancedChanged || !_main.AdvancedOn || _busy || _startChecking || Elsewhere) return;
        var waiting = AdvancedWaiting();
        Here.AdvancedChanged = false; // asked once, until something else is changed
        if (waiting.Count == 0 || StartedWith is not { } then) return;

        const int named = 12;
        var now = KnownProperties();
        var lines = waiting.Take(named).Select(o => $"{o.Name}: {AdvancedText(o, o.In(then))} → {AdvancedText(o, o.In(now))}").ToList();
        var more = waiting.Count - named;
        if (more > 0) lines.Add(T($"…and {more} more"));
        IReadOnlyList<string> online = [.. _players.OnlineNames];
        var names = PlayerLists.NameList(online, 8);
        var restart = new TaskDialogButton(T("Apply and Restart Server"));
        var discard = new TaskDialogButton(T("Discard Changes"));
        var later = new TaskDialogButton(T("Restart Later"));
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = T($"The server of \"{HereName}\" has to be restarted for these changes"),
            Text = string.Join("\n", lines) + "\n\n" + (online.Count > 0 ? T($"Restarting disconnects: {names}") + "\n\n" : "") +
                   T("Discard Changes puts the settings back to what the server is using now. Restart Later keeps them for the next time it starts."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { restart, discard, later },
            DefaultButton = restart,
            AllowCancel = true, // like Restart Later
        };
        var answer = Prompt.Show(this, page);
        if (answer == restart) await RestartServerAsync(online);
        else if (answer == discard)
        {
            // What was commented out, or not in the file, is the default again.
            ChangeAdvanced([.. waiting.Select(o => (o, o.IsSet(then) ? then[o.Id].Trim() : null))]);
            Here.AdvancedChanged = false;
        }
    }

    private static string AdvancedText(ServerOption option, string value) => value.Length == 0 ? T("not set") : option.Secret ? "•••" : value;

    // ───────────────────────────── Changing ─────────────────────────────

    /// <summary>Sets every setting that differs from the server's default back to it, whatever the search and the drop-down show.</summary>
    private void ResetAdvanced()
    {
        const int named = 12;
        var now = KnownProperties();
        var options = AdvancedOptions().Where(o => o.IsChanged(now)).ToList();
        if (options.Count == 0) return;
        var lines = options.Take(named).Select(o => $"{o.Name}: {AdvancedText(o, o.In(now))} → {AdvancedText(o, o.Default!)}").ToList();
        var more = options.Count - named;
        if (more > 0) lines.Add(T($"…and {more} more"));
        var list = string.Join("\n", lines);
        if (Ask(T($"Reset these advanced settings of \"{HereName}\" to the server's defaults?\n\n{list}\n\nOther settings stay as they are."), MessageBoxIcon.Warning) != DialogResult.Yes) return;
        ChangeAdvanced([.. options.Select(o => (o, (string?)null))]);
    }

    /// <summary>Writes settings to server.properties, after copying it. Null is the default: commented out if the server's own file has it like that.</summary>
    private void ChangeAdvanced(IReadOnlyList<(ServerOption Option, string? Value)> changes)
    {
        if (PropertiesPath is not { } path || !File.Exists(path) || Occupied)
        {
            RefreshAdvanced(); // shows it as it was
            return;
        }
        foreach (var (option, value) in changes)
        {
            if (value == null || option.Problem(value) is not { } problem) continue;
            AdvancedNote($"{option.Name}: {problem}", problem: true);
            ShowAdvancedCards();
            return;
        }
        try
        {
            var before = KnownProperties();
            var set = new Dictionary<string, string>();
            var off = new Dictionary<string, string>();
            foreach (var (option, value) in changes)
            {
                // Back to the default, or a text that was cleared.
                if (string.IsNullOrEmpty(value) && option.Sample is { } sample) off[option.Id] = sample;
                else set[option.Id] = value ?? option.Default ?? "";
            }
            // One copy for changes that follow each other, so there isn't one for every click.
            var recent = _advancedBackup is { } last && last.Path == path && DateTime.Now - last.At < TimeSpan.FromMinutes(10) && Directory.Exists(last.Folder);
            var folder = recent ? _advancedBackup!.Value.Folder : PropertiesBackupDirectory("advanced-settings");
            ServerProperties.Change(path, set, off, recent ? null : folder);
            if (!recent) _advancedBackup = (path, folder, DateTime.Now);
            string Logged(ServerOption o, string value) => value.Length == 0 ? "(not set)" : o.Secret ? "(hidden)" : value;
            var now = KnownProperties();
            Log($"Advanced settings changed: {string.Join(", ", changes.Select(c => $"{c.Option.Id}={Logged(c.Option, c.Option.In(now))} (was {Logged(c.Option, c.Option.In(before))})"))}. " +
                $"Previous {ServerProperties.FileName} backed up to {folder}");

            string text;
            if (changes.Count == 1)
            {
                var (option, name) = (changes[0].Option, changes[0].Option.Name);
                var value = AdvancedText(option, option.In(now));
                text = T($"{name} is now {value}.");
            }
            else
            {
                var count = changes.Count;
                text = changes.All(c => !c.Option.IsChanged(now)) ? T($"{count} settings are back to their defaults.") : T($"{count} settings were changed.");
            }
            if (changes.Any(c => WaitsForRestart(c.Option, now))) text += " " + T("It is saved, and applies once the server is restarted.");
            else if (_external != null) text += " " + T("It is saved, and applies the next time the server starts.");
            _advancedShownPath = path;
            AdvancedNote(text);
            _advancedNoteWaits = AdvancedWaiting().Count > 0;
            Here.AdvancedChanged = AdvancedWaiting().Count > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Changing advanced settings failed: {ex.Message}");
            AdvancedNote(T($"Could not update {ServerProperties.FileName}.\n\n{ex.Message}").Replace("\n\n", " "), problem: true);
        }
        RefreshAdvanced();
    }
}
