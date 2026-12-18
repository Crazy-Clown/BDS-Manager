namespace BdsManager;

/// <summary>The Windows Firewall rules of an instance that can be removed with it.</summary>
/// <param name="Names">Their names. Empty with <paramref name="Programs"/>: the rules couldn't be read, so there may be some.</param>
/// <param name="Programs">The programs they are for, by which they are found again.</param>
internal sealed record FirewallRemoval(IReadOnlyList<string> Names, IReadOnlyList<string> Programs);

/// <summary>What there is of an instance to delete.</summary>
/// <param name="Online">The players on its server now.</param>
/// <param name="Missing">Its bedrock_server.exe is gone, so it can only be taken off the list.</param>
/// <param name="Deletable">Its files can be deleted: the folder is only a server folder.</param>
/// <param name="Staying">What is in the folder, but isn't deleted with the server.</param>
/// <param name="Size">The size of the server folder, if it is known.</param>
/// <param name="Backups">The folder with its backups, or null if there are none.</param>
/// <param name="BackedUp">The worlds in that folder.</param>
/// <param name="LogArchive">The folder its log lines go to if they are archived.</param>
/// <param name="Only">It is the only instance, so the log files are only about it.</param>
/// <param name="Colour">The colour of the instance.</param>
/// <param name="Rules">Looks up its firewall rules, in the background.</param>
internal sealed record DeleteInstanceFacts(string Name, string Folder, bool Open, bool Running, IReadOnlyList<string> Online, bool Missing, bool Deletable,
    IReadOnlyList<string> Worlds, IReadOnlyList<string> Staying, long? Size, bool RecycleBin,
    string? Backups, IReadOnlyList<string> BackedUp, bool BackupsRecycleBin, string LogArchive, bool Only, Color Colour, Func<Task<FirewallRemoval>> Rules)
{
    /// <summary>World backups are off: the backups of the instance are kept, and can't be deleted here.</summary>
    public bool BackupsOff { get; init; }

    /// <summary>BDS Manager doesn't use the Windows Firewall: its rules are neither shown nor removed.</summary>
    public bool FirewallOff { get; init; }

    /// <summary>The instance that is opened afterwards, if this one is open: the newest of the others.</summary>
    public string? Next { get; init; }
}

/// <summary>What happens to the lines of the instance in the log files, which all instances share.</summary>
internal enum LogsPlan { Keep, Archive, Delete }

/// <summary>What is chosen to be deleted. Without files, the instance is only taken off the list.</summary>
/// <param name="Firewall">The rules to remove, or null to leave them.</param>
internal sealed record DeletePlan(bool Files, FirewallRemoval? Firewall, bool Backups, LogsPlan Logs)
{
    /// <summary>What is deleted is deleted for good, not moved to the Recycle Bin.</summary>
    public bool SkipBin { get; init; }
}

/// <summary>The steps of deleting, in their order.</summary>
internal enum DeleteStage { Server, Files, Firewall, Backups, Logs, List }

/// <summary>
/// Deletes an instance in one window. First it lists every step with what it deletes and what stays, and Edit unfolds the
/// choice. After Delete Instance the same window shows how far it is, and at the end what came of each step.
/// </summary>
internal sealed class DeleteInstanceWindow : OreForm
{
    private const int TextWidth = 620;
    private const string Dot = "  ·  ";

    /// <summary>Which instance is open after deleting the open one, to add to what is said about its server.</summary>
    private string Afterwards() => !_facts.Open ? "" : " " + (_facts.Next is { } next ? T($"Afterwards, \"{next}\" is opened.") : T("Afterwards, no instance is open."));

    private readonly DeleteInstanceFacts _facts;
    private readonly Label _heading = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Font = Ore.Title, Margin = new Padding(2, 0, 2, 6) };
    private readonly Label _intro = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Margin = new Padding(2, 0, 2, 10) };
    private readonly LiveScrollPanel _scroller = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _choices = Stack(), _progress = Stack();
    private readonly OreCheckBox _files = new() { Text = T("Delete the server's files and worlds"), AutoSize = true, Switch = true };
    private readonly OreCheckBox _firewall = new() { Text = T("Remove its Windows Firewall rules"), AutoSize = true, Switch = true };
    private readonly OreCheckBox _backups = new() { Text = T("Delete its backups too"), AutoSize = true, Switch = true };
    private readonly OreRadioButton _archiveLogs = new() { Text = T("Move them to the archive"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly OreRadioButton _keepLogs = new() { Text = T("Leave them in the log files"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly OreRadioButton _deleteLogs = new() { Text = T("Delete them"), AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private readonly Label _ruleNames = Note("");
    private readonly Dictionary<DeleteStage, SetupStep> _steps, _stages;
    private readonly SetupProgress _bar = new() { Dock = DockStyle.Fill, Margin = new Padding(2, 6, 2, 10) };
    private readonly DeleteStatus _status;
    private readonly OreCheckBox _skipBin = new() { Text = T("Delete for good, without the Recycle Bin"), AutoSize = true, Checked = true, Margin = new Padding(4, 2, 4, 4) };
    private readonly OreCheckBox _sure = new() { Text = T("Confirm Deletion"), AutoSize = true, Margin = new Padding(4, 2, 4, 10) };
    private readonly TableLayoutPanel _page = Stack();
    private readonly OreButton _delete = new() { AutoSize = true, Kind = ButtonKind.Destructive };
    private readonly OreButton _back = new() { Text = T("Back to the Choices"), AutoSize = true, Visible = false };
    private readonly OreButton _cancel = new() { Text = T("Cancel"), AutoSize = true };
    private readonly List<string> _noted = [];
    private FirewallRemoval? _rules;
    private bool _ownFirewall, _ownLogs, _following, _succeeded;

    /// <summary>Does what was chosen and tells this window how it goes; it ends with <see cref="Succeed"/>, <see cref="Fail"/> or <see cref="ShowChoices"/>.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<DeletePlan, Task>? Run { private get; init; }

    /// <summary>Tells the user that everything is done, with a heading and what else there is to know; this window closes after it.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<string, string>? Done { private get; init; }

    /// <summary>It is being deleted, so the window can't be closed.</summary>
    public bool Working { get; private set; }

    public DeleteInstanceWindow(DeleteInstanceFacts facts, Icon icon)
    {
        _facts = facts;
        _status = new DeleteStatus(facts.Name, facts.Colour, T("Pending")) { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 10) };
        var canDelete = facts is { Missing: false, Deletable: true };
        _steps = Steps(files: canDelete, firewall: true, backups: facts.Backups != null, logs: true);
        _stages = Steps(false, false, false, false);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Delete Instance");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(760, 690);
        MinimumSize = new Size(700, 420);

        _files.Checked = canDelete;
        BuildFiles();
        _steps[DeleteStage.Firewall].Body.Controls.AddRange([_firewall, _ruleNames]);
        if (!FirewallRules.IsAdministrator())
            _steps[DeleteStage.Firewall].Body.Controls.Add(Note(T("Windows asks whether Windows PowerShell may make changes. That is BDS Manager removing the rules: choose Yes.")));
        _backups.Enabled = !facts.BackupsOff; // the backups are kept while world backups are off
        if (facts.Backups is { } backups)
            _steps[DeleteStage.Backups].Body.Controls.AddRange([_backups, Note(backups), Note(T("Worlds with backups:") + " " + PlayerLists.NameList(facts.BackedUp, 20)),
                Note(T("If you keep them, another instance can take them with Import… on the Backups page."))]);
        _steps[DeleteStage.Logs].Body.Controls.AddRange([_archiveLogs, Note(facts.LogArchive), Note(T("With a folder for each world. The archive is kept until you delete it yourself.")),
            _keepLogs, Note(T("They are deleted with the rest of the log files, after the time set on the Logs page.")), _deleteLogs,
            Note(facts.Only ? T("It is the only instance, so this is about everything in the log files.") : T("The log files are shared by all instances. Only the lines of this one are moved or deleted."))]);
        foreach (var step in _steps.Values)
        {
            if (facts.BackupsOff && step == _steps[DeleteStage.Backups]) continue; // no Backups step while world backups are off: they are kept
            if (facts.FirewallOff && step == _steps[DeleteStage.Firewall]) continue; // nor a Windows Firewall step while BDS Manager doesn't use it
            step.Toggled += Toggle;
            _choices.Controls.Add(step);
        }
        _progress.Controls.Add(_bar);
        _progress.Controls.AddRange([.. _stages.Values.Where(s => (!facts.BackupsOff || s != _stages[DeleteStage.Backups]) && (!facts.FirewallOff || s != _stages[DeleteStage.Firewall]))]);

        _page.Dock = DockStyle.Top;
        _page.Padding = new Padding(16, 14, 16, 4);
        _page.Controls.AddRange([_heading, _intro, _choices, _progress]);
        _scroller.Controls.Add(_page);

        _cancel.Anchor = AnchorStyles.Right;
        var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        left.Controls.AddRange([_delete, _back]);
        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 8, 12, 10) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(_skipBin, 0, 1);
        footer.Controls.Add(_sure, 0, 2);
        footer.Controls.Add(left, 0, 3);
        footer.Controls.Add(_cancel, 1, 3);
        footer.SetColumnSpan(_status, 2);
        footer.SetColumnSpan(_skipBin, 2);
        footer.SetColumnSpan(_sure, 2);
        Controls.Add(_scroller);
        Controls.Add(footer);

        _files.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _backups.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _skipBin.CheckedChanged += (_, _) => { _sure.Checked = false; Check(); };
        _firewall.CheckedChanged += (_, _) => { _ownFirewall |= !_following; Check(); };
        foreach (var option in new[] { _archiveLogs, _keepLogs, _deleteLogs })
            option.CheckedChanged += (_, _) =>
            {
                if (_following || !option.Checked) return;
                (_ownLogs, _sure.Checked) = (true, false);
                Check();
            };
        _sure.CheckedChanged += (_, _) => Check();
        _delete.Click += async (_, _) => await AcceptAsync();
        _back.Click += (_, _) => ShowChoices();
        _cancel.Click += (_, _) => Close();
        ShowChoices();
        ResumeLayout(performLayout: true);
    }

    private static Dictionary<DeleteStage, SetupStep> Steps(bool files, bool firewall, bool backups, bool logs) => new()
    {
        [DeleteStage.Server] = new(T("Stop the server"), OreIcons.Server, choices: false),
        [DeleteStage.Files] = new(T("Server files and worlds"), OreIcons.Worlds, files),
        [DeleteStage.Firewall] = new(T("Windows Firewall"), OreIcons.Permissions, firewall),
        [DeleteStage.Backups] = new(T("Backups"), OreIcons.Backups, backups),
        [DeleteStage.Logs] = new(T("Logs"), OreIcons.Logs, logs),
        [DeleteStage.List] = new(T("List and settings"), OreIcons.Instances, choices: false),
    };

    private static TableLayoutPanel Stack()
    {
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return stack;
    }

    private static Label Note(string text) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(3, 4, 3, 4) };

    private void BuildFiles()
    {
        var body = _steps[DeleteStage.Files].Body.Controls;
        body.Add(_files);
        body.Add(Note(_facts.Folder));
        body.Add(Note(_facts.Worlds.Count > 0 ? T("Worlds:") + " " + PlayerLists.NameList(_facts.Worlds, 20) : T("There are no worlds in it.")));
        if (_facts.Staying.Count > 0)
        {
            var staying = PlayerLists.NameList(_facts.Staying, 20);
            body.Add(Note(T($"These stay in the folder: {staying}")));
        }
        body.Add(Note(T("Turned off, the instance is only taken off the list. If you open it again later, its settings are still there.")));
    }

    // ───────────────────────────── The choices ─────────────────────────────

    /// <summary>All that is chosen now.</summary>
    public DeletePlan Plan() => new(_files.Checked, _firewall.Checked && _rules is { Programs.Count: > 0 } ? _rules : null, _backups.Checked,
        _archiveLogs.Checked ? LogsPlan.Archive : _deleteLogs.Checked ? LogsPlan.Delete : LogsPlan.Keep) { SkipBin = _skipBin.Checked };

    /// <summary>The server's files, and its backups, go to the Recycle Bin: there is one, and it isn't passed by.</summary>
    private bool FilesBin => _facts.RecycleBin && !_skipBin.Checked;
    private bool BackupsBin => _facts.BackupsRecycleBin && !_skipBin.Checked;

    /// <summary>The list of steps, with everything as it was chosen.</summary>
    public void ShowChoices()
    {
        Working = false;
        var name = _facts.Name;
        _heading.Text = T($"Delete \"{name}\"?");
        _heading.ForeColor = Ore.Text;
        _intro.Text = T("This is what happens, step by step. Nothing is changed before you click the red button.");
        (_choices.Visible, _progress.Visible) = (true, false);
        (_delete.Visible, _back.Visible) = (true, false);
        _sure.Checked = false;
        (_cancel.Text, _cancel.Enabled) = (T("Cancel"), true);
        _status.Visible = true;
        Check();
        FitHeight();
    }

    /// <summary>Shows on each step what it does, or that it leaves things as they are.</summary>
    private void Check()
    {
        if (_following) return;
        _following = true;
        // Rules of a server that stays may be needed again; those of a deleted one are only left over.
        if (!_ownFirewall) _firewall.Checked = _files.Checked || _facts.Missing;
        if (!_ownLogs) (_files.Checked ? _deleteLogs : _keepLogs).Checked = true; // gone with the server, unless something else is chosen
        _following = false;

        var online = PlayerLists.NameList(_facts.Online, 3);
        if (!_facts.Running) Tell(DeleteStage.Server, SetupState.Skipped, _facts.Open ? _facts.Next is { } next ? T($"It isn't running. Afterwards, \"{next}\" is opened.") : T("It isn't running. Afterwards, no instance is open.") : T("It isn't running."));
        else if (_facts.Online.Count > 0) Tell(DeleteStage.Server, SetupState.Warning, T($"It is stopped safely first. This disconnects: {online}") + (_facts.Open ? "." : "") + Afterwards());
        else Tell(DeleteStage.Server, SetupState.Ready, T("It is running, and is stopped safely first.") + Afterwards());

        if (_facts.Missing) Tell(DeleteStage.Files, SetupState.Skipped, T("bedrock_server.exe is missing from its folder, so no files are deleted."));
        else if (!_facts.Deletable) Tell(DeleteStage.Files, SetupState.Skipped, T("Kept: the folder isn't only a server folder. Delete them in File Explorer."));
        else if (!_files.Checked) Tell(DeleteStage.Files, SetupState.Skipped, T("Kept") + Dot + _facts.Folder);
        else Tell(DeleteStage.Files, SetupState.Ready, Where(FilesBin) + (_facts.Size is { } size ? Dot + SystemSummary.FormatBytes(size) : "") + Dot + _facts.Folder);

        var count = _rules?.Names.Count ?? 0;
        if (_rules == null) Tell(DeleteStage.Firewall, SetupState.Waiting, T("Looking for its rules…"));
        else if (_rules.Programs.Count == 0) Tell(DeleteStage.Firewall, SetupState.Skipped, T("It has no rules."));
        else if (!_firewall.Checked) Tell(DeleteStage.Firewall, SetupState.Skipped, T("Its rules are kept."));
        else Tell(DeleteStage.Firewall, SetupState.Ready, count == 0 ? T("Its rules couldn't be read. Any that are there are removed.") : count == 1 ? T("1 rule is removed") : T($"{count} rules are removed"));
        var firewall = _steps[DeleteStage.Firewall];
        firewall.Edit.Enabled = _firewall.Enabled = _rules is { Programs.Count: > 0 };
        _ruleNames.Text = string.Join("\n", _rules?.Names ?? []);
        _ruleNames.Visible = count > 0;

        var worlds = PlayerLists.NameList(_facts.BackedUp, 3);
        if (_facts.Backups == null) Tell(DeleteStage.Backups, SetupState.Skipped, T("It has no backups."));
        else if (_facts.BackupsOff) Tell(DeleteStage.Backups, SetupState.Skipped, T("World backups are off: no backup is made, and the existing ones are kept"));
        else if (_backups.Checked) Tell(DeleteStage.Backups, SetupState.Ready, Where(BackupsBin) + Dot + worlds);
        else Tell(DeleteStage.Backups, SetupState.Skipped, T("Kept") + Dot + worlds);

        if (_archiveLogs.Checked) Tell(DeleteStage.Logs, SetupState.Ready, T("Moved to the archive") + Dot + _facts.LogArchive);
        else if (_deleteLogs.Checked) Tell(DeleteStage.Logs, SetupState.Ready, T("Its lines are deleted from the log files"));
        else Tell(DeleteStage.Logs, SetupState.Skipped, T("Its lines stay in the log files"));

        Tell(DeleteStage.List, SetupState.Ready, _files.Checked ? T("It is taken off the list, and its settings and player history are deleted.")
            : T("It is taken off the list. Its settings are kept."));

        ShowStatus();
        var deletes = _files.Checked || _backups.Checked || _deleteLogs.Checked;
        var confirm = deletes || _facts.Online.Count > 0;
        // The choice to pass the Recycle Bin by, where something would go to it.
        _skipBin.Visible = _files.Checked && _facts.RecycleBin || _backups.Checked && _facts is { Backups: not null, BackupsOff: false, BackupsRecycleBin: true };
        _sure.Visible = confirm;
        _sure.Text = deletes ? T("Confirm Deletion") : T("Confirm Removal");
        _delete.Text = _files.Checked ? T("Delete Instance") : T("Remove from List");
        _delete.Enabled = _rules != null && (!confirm || _sure.Checked);
    }

    private void Tell(DeleteStage stage, SetupState state, string summary) => _steps[stage].Show(state, summary);

    private static string Where(bool recycleBin) => recycleBin ? T("Moved to the Recycle Bin") : T("Deleted for good");

    /// <summary>Sums up what becomes of the instance and what belongs to it.</summary>
    private void ShowStatus()
    {
        var rows = new List<(string Name, string Text, Color Colour)>();
        void Row(string name, string text, bool lost) => rows.Add((name, text, lost ? Ore.Orange : Ore.Text));

        var forGood = T("deleted for good");
        string Gone(bool recycleBin) => recycleBin ? T("moved to the Recycle Bin") : forGood;
        Row(T("Server:"), _files.Checked ? Gone(FilesBin) : _facts.Missing ? T("only taken off the list") : T("only taken off the list, its files are kept"), _files.Checked);
        if (_facts.Worlds.Count > 0) Row(T("Worlds:"), PlayerLists.NameList(_facts.Worlds, 8) + Dot + (_files.Checked ? Gone(FilesBin) : T("kept")), _files.Checked);
        if (_facts.Online.Count > 0) Row(T("Players:"), PlayerLists.NameList(_facts.Online, 8) + Dot + T("disconnected"), true);
        if (_facts.Backups != null) Row(T("Backups:"), _backups.Checked ? Gone(BackupsBin) : T("kept"), _backups.Checked);
        Row(T("Logs:"), _deleteLogs.Checked ? forGood : _archiveLogs.Checked ? T("moved to the archive") : T("kept"), _deleteLogs.Checked);
        _status.Show(rows);
    }

    private void Toggle(SetupStep step)
    {
        if (!step.Edit.Enabled) return; // there is nothing to choose
        var open = !step.Open;
        SuspendLayout();
        foreach (var other in _steps.Values) other.Open = other == step && open;
        ResumeLayout(performLayout: true);
        if (!open) return;
        step.Body.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
        _scroller.AutoScrollPosition = Point.Empty; // what follows is from the top
        _scroller.AutoScrollPosition = new Point(0, _scroller.PointToClient(step.PointToScreen(Point.Empty)).Y - LogicalToDeviceUnits(8));
    }

    /// <summary>Finds its firewall rules without keeping the window waiting.</summary>
    private async void LookUpRules()
    {
        FirewallRemoval rules;
        try { rules = await _facts.Rules(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { rules = new([], []); }
        if (IsDisposed) return;
        _rules = rules;
        Check();
    }

    private async Task AcceptAsync()
    {
        if (Working || !_delete.Enabled || Run == null) return;
        var plan = Plan();
        ShowProgress();
        _succeeded = false;
        await Run(plan);
        if (Working) Fail(T("The instance was not deleted."), canGoBack: true);
        if (!_succeeded || IsDisposed) return;
        // All done: one message says so, and takes this window with it.
        var name = _facts.Name;
        // Deleted: a short note, with anything that stayed behind. Only taken off the list: what the window says.
        if (plan.Files) Done?.Invoke(T("Instance Deleted"), string.Join("\n\n", _noted.Prepend(T($"Instance {name} has been successfully deleted."))));
        else Done?.Invoke(_heading.Text, _intro.Text);
        Close();
    }

    // ───────────────────────────── Deleting ─────────────────────────────

    private void ShowProgress()
    {
        Working = true;
        _noted.Clear();
        var name = _facts.Name;
        _heading.Text = _files.Checked ? T($"Deleting \"{name}\"") : T($"Taking \"{name}\" off the list");
        _intro.Text = T("This can take a moment if the server has large worlds.");
        foreach (var stage in _stages.Values) stage.Show(SetupState.Waiting, "");
        (_choices.Visible, _progress.Visible) = (false, true);
        _status.Visible = _skipBin.Visible = _sure.Visible = _delete.Visible = _back.Visible = false;
        _bar.Start(_stages.Count);
        (_cancel.Text, _cancel.Enabled) = (T("Close"), false);
        _scroller.AutoScrollPosition = Point.Empty;
        FitHeight();
    }

    /// <summary>Makes the window as high as what it shows, so there is no empty space; what doesn't fit on the screen can be scrolled to.</summary>
    private void FitHeight()
    {
        if (!IsHandleCreated) return;
        PerformLayout();
        var area = Screen.FromControl(this).WorkingArea;
        Height = Math.Min(Height + _page.Height - _scroller.ClientSize.Height, area.Height);
        if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
    }

    public void Begin(DeleteStage stage, string text)
    {
        _stages[stage].Show(SetupState.Working, text);
        _bar.Begin((int)stage, _stages[stage].Title);
    }

    public void End(DeleteStage stage, string text, SetupState state = SetupState.Done)
    {
        _stages[stage].Show(state, text);
        _bar.End((int)stage);
    }

    /// <summary>Something that stayed, which the user should know at the end; the rest is deleted all the same.</summary>
    public void Warn(DeleteStage stage, string text, string note)
    {
        End(stage, text, SetupState.Warning);
        _noted.Add(note);
    }

    public void Succeed(string text)
    {
        var name = _facts.Name;
        _heading.Text = _files.Checked ? T($"\"{name}\" is deleted") : T($"\"{name}\" is off the list");
        _heading.ForeColor = Ore.Green;
        _bar.Finish(succeeded: true);
        _succeeded = true;
        Finish(text);
    }

    /// <param name="canGoBack">It is still in the list, so it can be tried again.</param>
    public void Fail(string text, bool canGoBack)
    {
        foreach (var step in _stages.Values)
        {
            if (step.State == SetupState.Working) step.Show(SetupState.Failed, T("Failed"));
            else if (step.State == SetupState.Waiting) step.Show(SetupState.Skipped, "");
        }
        var name = _facts.Name;
        _heading.Text = T($"\"{name}\" could not be deleted completely");
        _heading.ForeColor = Ore.Red;
        _bar.Finish(succeeded: false);
        _back.Visible = canGoBack;
        Finish(text);
    }

    private void Finish(string text)
    {
        Working = false;
        _intro.Text = string.Join("\n\n", _noted.Prepend(text).Where(t => t.Length > 0));
        _cancel.Enabled = true;
        FitHeight();
        _cancel.Focus();
    }

    /// <summary>Escape closes the window. Enter is no shortcut for deleting.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
        Close();
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (Working && e.CloseReason is CloseReason.UserClosing or CloseReason.None) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitHeight();
        WindowPlacement.Center(this);
        ActiveControl = _cancel;
        if (!_facts.FirewallOff) LookUpRules();
        else
        {
            _rules = new([], []); // nothing to remove
            Check();
        }
    }
}
