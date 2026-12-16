namespace BdsManager;

// The Game Rules page: the rules of the loaded world, changed with the server's "gamerule" command while it runs.
public sealed partial class MainForm
{
    private OrePage? _rulesTab;
    private readonly Label _rulesWorld = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 4, 3, 2) };
    private readonly Label _rulesNote = new() { AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(3, 2, 3, 6) };
    private readonly Label _rulesCount = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(8, 4, 3, 2), Anchor = AnchorStyles.Top | AnchorStyles.Right };
    private readonly OreTextBox _rulesSearch = new() { Width = 215, PlaceholderText = T("Search game rules"), AccessibleName = T("Search game rules") };
    private readonly OreComboBox _rulesFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, AccessibleName = T("Rules to show") };
    private readonly OreButton _rulesRefresh = new() { Text = T("Refresh"), AutoSize = true };
    private readonly OreButton _rulesReset = new() { Text = T("Reset to Defaults…"), AutoSize = true };
    private readonly GameRuleList _ruleList = new();
    private readonly System.Windows.Forms.Timer _rulesTimer = new() { Interval = 500 };

    private readonly Dictionary<string, GameRuleCard> _ruleCards = [];
    private Dictionary<string, long> _ruleValues = [];               // as far as known; a rule that isn't here doesn't exist in this version of the server
    private readonly Dictionary<string, (long Wanted, DateTime Sent)> _ruleChanges = []; // sent to the server, not answered yet
    private readonly Queue<DateTime> _rulesQuestions = [];           // sent by this page itself: their answers stay out of the console
    private bool _rulesChecking;                                     // the list was asked for because a change wasn't confirmed
    private int? _rulesAskedProcess;                                 // the run of the server whose rules have been asked for
    private DateTime? _rulesAskedAt;                                 // waiting for the rules
    private bool _rulesAskedSingly, _rulesReported;
    private int _rulesResetting;                                     // how many rules are being reset together
    private bool _rulesResetFailed;

    private static readonly TimeSpan RuleAnswerTime = TimeSpan.FromSeconds(5);
    private bool CanChangeRules => _server is { IsRunning: true, HasStarted: true, IsStopping: false };

    private OrePage BuildGameRulesTab()
    {
        var page = _rulesTab = new OrePage(T("Game Rules"), OreIcons.GameRules);
        _rulesFilter.Items.AddRange([T("All rules"), T("Changed from the default"), T("Players"), T("Mobs"), T("World"), T("Display and chat"), T("Commands")]); // then as RuleKind
        _rulesFilter.SelectedIndex = 0;

        var tools = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        foreach (var c in new Control[] { _rulesSearch, _rulesFilter, _rulesRefresh, _rulesReset })
        {
            c.Anchor = AnchorStyles.Left; // centred on the line
            tools.Controls.Add(c);
        }
        var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 3 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var i = 0; i < 3; i++) top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.Controls.Add(_rulesWorld, 0, 0);
        top.Controls.Add(_rulesCount, 1, 0);
        top.Controls.Add(_rulesNote, 0, 1);
        top.Controls.Add(tools, 0, 2);
        top.SetColumnSpan(_rulesNote, 2);
        top.SetColumnSpan(tools, 2);
        top.SizeChanged += (_, _) =>
        {
            var width = new Size(Math.Max(200, top.ClientSize.Width - 8), 0); // long lines wrap
            if (_rulesNote.MaximumSize == width) return;
            _rulesNote.MaximumSize = width;
            _rulesWorld.MaximumSize = new Size(width.Width - LogicalToDeviceUnits(150), 0); // beside the number of rules
        };

        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        stack.Controls.Add(Group(T("Loaded world"), top), 0, 0);
        stack.Controls.Add(_ruleList, 0, 1);
        page.Controls.Add(stack);

        foreach (var rule in GameRules.All()) AddRuleCard(rule);
        _rulesSearch.TextChanged += (_, _) => ShowRuleCards();
        _rulesSearch.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape || _rulesSearch.Text.Length == 0) return;
            e.SuppressKeyPress = true;
            _rulesSearch.Text = "";
        };
        _rulesFilter.SelectedIndexChanged += (_, _) => ShowRuleCards();
        _rulesRefresh.Click += (_, _) => RefreshGameRules(ask: true);
        _rulesReset.Click += (_, _) => ResetGameRules();
        _rulesTimer.Tick += (_, _) => CheckRuleAnswers();
        _tabs.SelectedIndexChanged += (_, _) => RefreshGameRules(ask: true);
        return page;
    }

    /// <summary>Makes the cards again, in the language chosen now.</summary>
    private void TranslateGameRules()
    {
        _ruleList.DisposeCards();
        foreach (var card in _ruleCards.Values) card.Dispose(); // those never shown
        _ruleCards.Clear();
        foreach (var rule in GameRules.All()) AddRuleCard(rule);
        RefreshGameRules(ask: true);
    }

    private GameRuleCard AddRuleCard(GameRule rule)
    {
        var card = new GameRuleCard(rule);
        card.Chosen += ChangeRule;
        return _ruleCards[rule.Id] = card;
    }

    /// <summary>Shows the loaded world's rules, if the page is open: asked from the server while it runs, otherwise read from the world.</summary>
    /// <param name="ask">Ask again, although the server has been asked since it started.</param>
    private void RefreshGameRules(bool ask = false)
    {
        if (_rulesTab == null) return;
        if (!CanChangeRules)
        {
            _ruleChanges.Clear();
            _rulesResetting = 0;
            (_rulesAskedProcess, _rulesAskedAt, _rulesReported, _rulesChecking) = (null, null, false, false);
            _rulesTimer.Stop();
        }
        if (_tabs.SelectedTab != _rulesTab) return;
        var name = ActiveWorldName();
        if (!_rulesReported) _ruleValues = ActiveWorldFolder() is { } world ? GameRules.FromWorld(world) : [];
        _rulesWorld.ForeColor = CanChangeRules ? Ore.Green : Ore.Text;
        if (CanChangeRules)
        {
            var running = RunningWorldName() ?? name ?? "";
            _rulesWorld.Text = T($"Running now: \"{running}\"");
            if (ask || _rulesAskedProcess != _server.ProcessId) AskRules();
        }
        else
        {
            _rulesWorld.Text = ServerDirectory == null ? T("Create or open an instance first (on the Server page).") :
                name == null ? T($"There is no active world: set one on the Worlds page.") : T($"Loads at the next start: \"{name}\"");
            RuleNote(_server.IsRunning ? T("The server is starting or stopping…") :
                _ruleValues.Count > 0 ? T("These are the rules saved in the world. Start the server to change them.") : T("Start the server to see and change the rules."));
        }
        ShowRuleCards();
    }

    private void AskRules()
    {
        _rulesAskedProcess = _server.ProcessId;
        _rulesAskedSingly = false;
        _rulesAskedAt = DateTime.UtcNow;
        RuleNote(T("Changes apply to the world at once, for everyone on it."));
        _rulesQuestions.Clear();
        AskServer("gamerule");
        _rulesTimer.Start();
    }

    /// <summary>Asks for the values of all rules, or of one, without showing it in the console.</summary>
    private bool AskServer(string question)
    {
        _rulesQuestions.Enqueue(DateTime.UtcNow);
        return _server.SendCommand(question);
    }

    private void RuleNote(string text, bool problem = false)
    {
        if (problem) _rulesResetFailed = true;
        _rulesNote.ForeColor = problem ? Ore.Orange : Ore.Muted;
        if (_rulesNote.Text != text) _rulesNote.Text = text;
    }

    /// <summary>Shows the cards the search and the drop-down leave, with their values.</summary>
    private void ShowRuleCards()
    {
        var kind = _rulesFilter.SelectedIndex;
        var usable = UsableRules().ToList();
        var changed = GameRules.Changed(usable, _ruleValues).ToHashSet();
        var rules = usable.Where(r => kind switch { <= 0 => true, 1 => changed.Contains(r), _ => r.Kind == (RuleKind)(kind - 2) });
        var found = GameRules.Search(rules, _rulesSearch.Text).Select(r => _ruleCards[r.Id]).ToList();
        foreach (var card in found)
            card.ShowValue(_ruleValues.TryGetValue(card.Rule.Id, out var value) ? value : null, CanChangeRules, _ruleChanges.ContainsKey(card.Rule.Id));
        _ruleList.Show(found);
        var count = found.Count;
        _rulesCount.Text = count == 0 ? T("No rules found") : count == 1 ? T("1 rule") : T($"{count} rules");
        _rulesRefresh.Enabled = CanChangeRules;
        _rulesReset.Enabled = CanChangeRules && _rulesReported && changed.Count > 0 && _ruleChanges.Count == 0;
    }

    /// <summary>The rules there are in this world, as far as known.</summary>
    private IEnumerable<GameRule> UsableRules() => _ruleCards.Values.Select(c => c.Rule)
        .Where(r => _ruleValues.Count > 0 ? _ruleValues.ContainsKey(r.Id) : r.Kind != RuleKind.Other && !GameRules.IsNew(r.Id))
        .Where(r => r.Id != GameRules.LocatorBar || !_ruleValues.ContainsKey(GameRules.PlayerWaypoints)); // listed, but can't be set any more

    // ───────────────────────────── Changing ─────────────────────────────

    /// <summary>Sets every rule that differs from Minecraft's default back to it, whatever the search and the drop-down show.</summary>
    private void ResetGameRules()
    {
        const int named = 12;
        var rules = GameRules.Changed(UsableRules(), _ruleValues).ToList();
        if (rules.Count == 0 || !CanChangeRules) return;
        var lines = rules.Take(named).Select(r => $"{r.Name}: {r.Text(_ruleValues[r.Id])} → {r.Text(r.Default!.Value)}").ToList();
        var more = rules.Count - named;
        if (more > 0) lines.Add(T($"…and {more} more"));
        var list = string.Join("\n", lines);
        var world = RunningWorldName() ?? ActiveWorldName() ?? "";
        if (Ask(T($"Reset these game rules of \"{world}\" to Minecraft's defaults?\n\n{list}\n\nThis applies at once, for everyone on the world."), MessageBoxIcon.Warning) != DialogResult.Yes) return;

        // Something may have changed while the question was open.
        rules = GameRules.Changed(UsableRules(), _ruleValues).ToList();
        if (rules.Count == 0 || !CanChangeRules) return;
        (_rulesResetting, _rulesResetFailed) = (rules.Count, false);
        foreach (var rule in rules) SendRule(rule, rule.Default!.Value);
        ShowRuleCards();
    }

    private void ChangeRule(GameRule rule, long value)
    {
        if (_ruleChanges.Count == 0) _rulesResetting = 0;
        SendRule(rule, value);
        ShowRuleCards();
    }

    private void SendRule(GameRule rule, long value)
    {
        var command = rule.Command(value);
        if (!CanChangeRules || !_server.SendCommand(command))
        {
            RefreshGameRules();
            return;
        }
        Log($"> {command}");
        _ruleChanges[rule.Id] = (value, DateTime.UtcNow);
        _rulesTimer.Start();
    }

    /// <summary>Takes what a line of the console says about game rules, also after a command typed on the Console page.</summary>
    /// <returns>
    /// Refused: the server refused a change made on this page, which says so, so it needs no warning.
    /// Quiet: the answer to a question of this page, which nobody has to see in the console.
    /// </returns>
    private (bool Refused, bool Quiet) NoteGameRules(string line)
    {
        if (_rulesTab == null) return default;
        var refused = false;
        var quiet = false;
        var reply = GameRules.Parse(line, out var values, out var rule);
        if (reply == RuleReply.None) return default;
        if (_rulesQuestions.Count > 0)
        {
            // The list, or one rule while they are asked for one by one. A change or a refusal of one is always shown.
            if (DateTime.UtcNow - _rulesQuestions.Peek() > RuleAnswerTime) _rulesQuestions.Clear();
            else if (reply == RuleReply.Values ? values.Count > 1 || _rulesAskedSingly : _rulesAskedSingly && _ruleChanges.Count == 0 && reply != RuleReply.Updated)
            {
                quiet = true;
                _rulesQuestions.Dequeue();
            }
        }
        if (!_rulesReported && values.Count > 1) _ruleValues = []; // the whole list: it has every rule there is
        foreach (var (id, value) in values)
        {
            if (!_ruleCards.ContainsKey(id)) AddRuleCard(GameRules.Unknown(id, isNumber: !GameRules.IsSwitch(line, id)));
            _rulesReported = true;
            _ruleValues[id] = value;
        }
        switch (reply)
        {
            case RuleReply.Values:
                _rulesAskedAt = null;
                foreach (var (id, value) in values)
                {
                    if (!_ruleChanges.TryGetValue(id, out var change)) continue;
                    if (change.Wanted == value) NoteChanged(id, value);
                    else if (_rulesChecking) NoteUnconfirmed(id);
                }
                _rulesChecking = false;
                break;
            case RuleReply.Updated:
                _ruleChanges.Remove(rule!);
                if (values.TryGetValue(rule!, out var now)) NoteChanged(rule!, now);
                break;
            // A value the server doesn't take, without the rule's name: it answers in order, so it is about the first one waiting.
            case RuleReply.Refused when rule == null && _ruleChanges.Count > 0:
                NoteRefused(_ruleChanges.MinBy(c => c.Value.Sent).Key);
                break;
            case RuleReply.NoSuchRule when !_ruleChanges.ContainsKey(rule!):
                _ruleValues.Remove(rule!); // not in this version of the server
                break;
            case RuleReply.Refused or RuleReply.NoSuchRule when rule != null && _ruleChanges.ContainsKey(rule):
                NoteRefused(rule);
                break;
            // Any command can get this answer: it only matters here if this page has asked for something.
            case RuleReply.CheatsOff when rule != null || _rulesAskedAt != null || _ruleChanges.Count > 0:
                _rulesAskedAt = null;
                refused = true;
                if (rule != null) _ruleChanges.Remove(rule);
                else _ruleChanges.Clear();
                RuleNote(T("The server refused, because cheats are off in this world. Turn on Cheats with Edit World on the Worlds page, then restart the server."), problem: true);
                break;
        }
        if (_tabs.SelectedTab == _rulesTab) ShowRuleCards();
        return (refused, quiet);

        void NoteRefused(string id)
        {
            refused = true;
            _ruleChanges.Remove(id);
            var name = _ruleCards[id].Rule.Name;
            var reason = GameRules.Message(line);
            RuleNote(T($"The server didn't change {name}: {reason}"), problem: true);
        }
    }

    private void NoteChanged(string id, long value)
    {
        _ruleChanges.Remove(id);
        if (_rulesResetting > 0)
        {
            // One message for all of them, unless there was a problem with one: that stays.
            if (_ruleChanges.Count > 0) return;
            var count = _rulesResetting;
            _rulesResetting = 0;
            if (!_rulesResetFailed) RuleNote(count == 1 ? T("1 game rule is back to its default.") : T($"{count} game rules are back to their defaults."));
            return;
        }
        var name = _ruleCards[id].Rule.Name;
        var text = _ruleCards[id].Rule.Text(value);
        RuleNote(T($"{name} is now {text}."));
    }

    private void NoteUnconfirmed(string id)
    {
        _ruleChanges.Remove(id);
        var name = _ruleCards[id].Rule.Name;
        RuleNote(T($"The server didn't confirm the change to {name}. The Console page may show why."), problem: true);
    }

    /// <summary>Gives up on answers that don't come.</summary>
    private void CheckRuleAnswers()
    {
        var now = DateTime.UtcNow;
        if (_rulesAskedAt is { } asked && now - asked > RuleAnswerTime)
        {
            _rulesAskedAt = null;
            if (!_rulesAskedSingly)
            {
                // No list: ask for the rules one by one, in case this version of the server doesn't list them.
                _rulesAskedSingly = true;
                _rulesAskedAt = now;
                foreach (var id in _ruleCards.Values.Where(c => c.Rule.Kind != RuleKind.Other).Select(c => c.Rule.Id).ToList()) AskServer("gamerule " + id);
            }
            else RuleNote(T("The server didn't say what its rules are, so these are the ones saved in the world. The Console page may show why."), problem: true);
        }
        // While the rule "sendcommandfeedback" is off, the server changes rules without a word, but still lists them.
        if (!_rulesChecking && _ruleChanges.Values.Any(c => now - c.Sent > TimeSpan.FromSeconds(1))) _rulesChecking = AskServer("gamerule");
        var late = _ruleChanges.Where(c => now - c.Value.Sent > RuleAnswerTime).Select(c => c.Key).ToList();
        foreach (var id in late) NoteUnconfirmed(id);
        if (_ruleChanges.Count == 0) _rulesChecking = false;
        if (late.Count > 0) ShowRuleCards();
        if (_rulesAskedAt == null && _ruleChanges.Count == 0) _rulesTimer.Stop();
    }
}
