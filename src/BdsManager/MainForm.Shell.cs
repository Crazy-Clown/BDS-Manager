namespace BdsManager;

// The window's frame: the header with the page's name, and the sidebar with the server's state, the big Start / Stop
// button and the list of pages.
public sealed partial class MainForm
{
    private const int SidebarWidth = 250;

    private readonly OreHeader _header = new();
    private readonly OreScene _scene = new() { Dock = DockStyle.Fill, Margin = new Padding(14, 14, 14, 2) };
    private readonly List<OreNavButton> _navigation = [];
    private readonly InstanceBar _instanceBar = new() { Visible = false };

    /// <summary>The pages about one instance, with the bar that says which one.</summary>
    private static readonly string[][] InstancePages = [OreIcons.Console, OreIcons.Worlds, OreIcons.GameRules, OreIcons.Permissions, OreIcons.Addons, OreIcons.Logs];

    private static OreButton HeroButton(string text, string accessibleName, ButtonKind kind) => new()
    {
        Text = text,
        AccessibleName = accessibleName,
        Kind = kind,
        Hero = true,
        Font = Ore.HeroLong,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
    };

    /// <summary>A globe, which can be found in any language. Its tip says which one is in use.</summary>
    private readonly OreButton _languageButton = new() { Picture = OreIcons.PublicAccess, Size = new Size(36, 36) };
    private readonly ToolTip _languageTip = Ore.NewToolTip();

    private void BuildShell()
    {
        ShowLanguage();
        _languageButton.Click += (_, _) => ChooseLanguage();
        // The Language question is made ahead of time a few seconds after start-up, when BDS Manager has settled.
        var soon = new System.Windows.Forms.Timer { Interval = 3000 };
        soon.Tick += (_, _) => { soon.Dispose(); HeldAtStartup("making the Language window ahead", PrepareLanguageSoon); };
        Shown += (_, _) => soon.Start();
        Disposed += (_, _) => { soon.Dispose(); _languageReady?.Window.Dispose(); };

        Controls.Add(_tabs);
        Controls.Add(_instanceBar); // above the pages
        Controls.Add(BuildSidebar());
        Controls.Add(_header);
        _instanceBar.Chosen += i => BeginInvoke(async () => await ForAsync(null, () => ShowInstanceAsync(i))); // once the list has closed

        // BDS Mode is at the left of the header, and after it the backups that are running.
        _header.Controls.Add(_modeButton);
        ShowMode();
        _header.Layout += (_, _) => _modeButton.Location = new Point(_header.Width - _languageButton.Width - _modeButton.Width - LogicalToDeviceUnits(24), (_header.Height - LogicalToDeviceUnits(6) - _modeButton.Height) / 2);
        // The themes are to the left of BDS Mode.
        BuildThemeBox();
        _header.Controls.Add(_themeBox);
        _header.Layout += (_, _) => _themeBox.Location = new Point(_modeButton.Left - _themeBox.Width - LogicalToDeviceUnits(10), (_header.Height - LogicalToDeviceUnits(6) - _themeBox.Height) / 2);
        _header.Controls.Add(_themeLabel);
        _header.Layout += (_, _) => _themeLabel.Location = new Point(_themeBox.Left - _themeLabel.Width - LogicalToDeviceUnits(6), (_header.Height - LogicalToDeviceUnits(6) - _themeLabel.Height) / 2);
        _header.Controls.Add(_backupNotice);
        _header.Layout += (_, _) => _backupNotice.Location = new Point(
            LogicalToDeviceUnits(14) + (_appUpdateNotice.Visible ? _appUpdateNotice.Width + LogicalToDeviceUnits(10) : 0), // after the notice about a new BDS Manager
            (_header.Height - LogicalToDeviceUnits(6) - _backupNotice.Height) / 2);
        // An import in the background is in the same place, or after the backups while those run too.
        _header.Controls.Add(_importNotice);
        _header.Layout += (_, _) => _importNotice.Location = new Point(
            _backupNotice.Visible ? _backupNotice.Right + LogicalToDeviceUnits(10) : _backupNotice.Left,
            (_header.Height - LogicalToDeviceUnits(6) - _importNotice.Height) / 2);
        // Worlds being deleted in the background: after those.
        _header.Controls.Add(_deleteNotice);
        _header.Layout += (_, _) => _deleteNotice.Location = new Point(
            _importNotice.Visible ? _importNotice.Right + LogicalToDeviceUnits(10) : _backupNotice.Visible ? _backupNotice.Right + LogicalToDeviceUnits(10) : _backupNotice.Left,
            (_header.Height - LogicalToDeviceUnits(6) - _deleteNotice.Height) / 2);

        // The language is at the right of the header. The notice about a new BDS Manager is in the top left corner, clear of the page's title.
        _header.Controls.Add(_languageButton);
        _header.Layout += (_, _) => _languageButton.Location = new Point(
            _header.Width - _languageButton.Width - LogicalToDeviceUnits(14),
            (_header.Height - LogicalToDeviceUnits(6) - _languageButton.Height) / 2);
        _header.Controls.Add(_appUpdateNotice);
        _header.Layout += (_, _) => _appUpdateNotice.Location = new Point(
            LogicalToDeviceUnits(14),
            (_header.Height - LogicalToDeviceUnits(6) - _appUpdateNotice.Height) / 2);

        _tabs.SelectedIndexChanged += (_, _) =>
        {
            ShowPage();
            // Another instance was chosen since the last visit: its settings are unfolded.
            if (_tabs.SelectedTab != _networkTab || _networkFor is not { } opened) return;
            _networkFor = null;
            if (AllInstances.Contains(opened)) ShowNetworkOf(opened);
        };
        _tabs.MayLeave = page => (_playersPanel?.ConfirmLeave() ?? true) && (page != _networkTab || LeaveNetworkSettings());
        _tabs.LeaveRefused += (_, _) => BeginInvoke(() =>
        {
            ShowPage(); // the sidebar has moved on already
            _navigation.Find(b => b.Checked)?.Focus();
        });
        ShowPage();
    }

    private void ShowPage()
    {
        _header.Text = _tabs.SelectedTab?.Text ?? "";
        _header.Picture = _tabs.SelectedTab?.Icon;
        _instanceBar.Visible = !SingleMode && _tabs.SelectedTab is { } shown && InstancePages.Contains(shown.Icon) && AllInstances.Count > 0;
        for (var i = 0; i < _navigation.Count; i++) _navigation[i].Checked = _tabs.Pages[i] == _tabs.SelectedTab;
    }

    // ───────────────────────────── Language ─────────────────────────────

    private void ShowLanguage()
    {
        _languageButton.AccessibleName = T($"Language: {Lang.CurrentName}");
        _languageTip.SetToolTip(_languageButton, _languageButton.AccessibleName);
    }

    /// <summary>The Language question, made ahead of time so that it opens at once; what it was made for, to see whether it still fits.</summary>
    private sealed record LanguageQuestion(OreMessage Window, TaskDialogButton Use, TaskDialogButton Folder, List<TaskDialogRadioButton> Buttons,
        IReadOnlyList<Lang.Choice> Choices, string Key, OreTheme Theme, int Dpi);

    private LanguageQuestion? _languageReady;
    private bool _languageComing;

    /// <summary>What the question shows depends on these: the languages there are, the one chosen, the language of the texts.</summary>
    private string LanguageKey(IReadOnlyList<Lang.Choice> choices) =>
        $"{Lang.Current}|{_settings.Language}|{string.Join(",", choices.Select(c => c.File + "=" + c.Name))}";

    private LanguageQuestion MakeLanguageQuestion()
    {
        var choices = Lang.Choices();
        var automatic = string.IsNullOrWhiteSpace(_settings.Language);
        var buttons = choices.Select(c => new TaskDialogRadioButton(c.Name)
        {
            Checked = !automatic && c.File.Equals(Lang.Current, StringComparison.OrdinalIgnoreCase),
        }).Prepend(new TaskDialogRadioButton(T($"Same as Windows ({Lang.ForWindows(choices).Name})")) { Checked = automatic }).ToList();
        if (!buttons.Any(b => b.Checked)) buttons[0].Checked = true;
        var use = new TaskDialogButton(T("Use This Language"));
        var folder = new TaskDialogButton(T("Open Languages Folder"));
        var page = new TaskDialogPage
        {
            Heading = T("Language"),
            Text = T("Each language is a .json file in the languages folder. You can change the texts in it, or add a file for another language.\n\n" +
                     "The console, the log files and the names of server settings stay in English."),
            Buttons = { use, folder, TaskDialogButton.Cancel },
            DefaultButton = use,
            AllowCancel = true,
        };
        foreach (var button in buttons) page.RadioButtons.Add(button);
        return new LanguageQuestion(Prompt.Prepare(page), use, folder, buttons, choices, LanguageKey(choices), Ore.Theme, DeviceDpi);
    }

    /// <summary>Makes the next Language question when BDS Manager is next idle, so the globe opens it at once.</summary>
    private void PrepareLanguageSoon()
    {
        if (_languageComing || _languageReady != null) return;
        _languageComing = true;
        void Idle(object? sender, EventArgs e)
        {
            Application.Idle -= Idle;
            _languageComing = false;
            if (IsDisposed || Disposing || _languageReady != null) return;
            _languageReady = MakeLanguageQuestion();
        }
        Application.Idle += Idle;
    }

    private void ChooseLanguage()
    {
        while (true)
        {
            // The one made ahead of time, unless the languages, the theme or the size of the text have changed since.
            var question = _languageReady;
            _languageReady = null;
            if (question == null || question.Key != LanguageKey(Lang.Choices()) || !ReferenceEquals(question.Theme, Ore.Theme) || question.Dpi != DeviceDpi)
            {
                question?.Window.Dispose();
                question = MakeLanguageQuestion();
            }
            var (use, folder, buttons, choices) = (question.Use, question.Folder, question.Buttons, question.Choices);
            TaskDialogButton answer;
            try { answer = Prompt.ShowPrepared(this, question.Window); }
            finally { question.Window.Dispose(); }
            PrepareLanguageSoon(); // the next one
            if (answer == folder)
            {
                try
                {
                    Directory.CreateDirectory(Lang.Folder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{Lang.Folder}\""))?.Dispose();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Error(ex.Message); }
                continue; // a file added there is listed when the question comes back
            }
            if (answer == use && buttons.FindIndex(b => b.Checked) is >= 0 and var chosen) SwitchLanguage(chosen == 0 ? "" : choices[chosen - 1].File);
            return;
        }
    }

    /// <summary>
    /// Changes the language straight away, in every window that is open; empty for the language of Windows. The same
    /// language again re-reads its file.
    /// </summary>
    private void SwitchLanguage(string file)
    {
        var to = new Lang.Switcher();
        if (Lang.Use(file) is { } problem) Log(problem);
        _settings.Language = file.Length == 0 ? "" : Lang.Current;
        SaveSettings();

        // Nothing is drawn while the texts and fonts change: every window is drawn once at the end, complete.
        var windows = Application.OpenForms.Cast<Form>().ToList();
        foreach (var hidden in new Form?[] { _warningsForm, _discordWindow })
            if (hidden is { IsDisposed: false } && !windows.Contains(hidden)) windows.Add(hidden);
        const int setRedraw = 0x000B;
        var shown = windows.Where(w => w is { IsHandleCreated: true, Visible: true }).ToList();
        foreach (var window in shown) _ = SendMessage(window.Handle, setRedraw, 0, 0);
        // And nothing is laid out: each control once at the end, what is inside before what it is in. Laid out after
        // every text that changes, a big window takes a second or two.
        var held = new List<Control>();
        void Hold(Control control)
        {
            foreach (Control child in control.Controls) Hold(child);
            control.SuspendLayout();
            held.Add(control);
        }
        foreach (var window in windows) Hold(window);
        try
        {
        // A language with fonts of its own: every window gets them.
        var fonts = Ore.FontsInUse;
        if (Ore.UseLanguage(Lang.CurrentCulture))
        {
            _boldListFont = null;
            foreach (var window in windows) Ore.Refont(window, fonts);
            foreach (var card in _ruleCards.Values.Cast<Control>().Concat(_advancedCards.Values))
                if (card.FindForm() == null) Ore.Refont(card, fonts);
            foreach (var menu in new Control?[] { _tray.ContextMenuStrip, _worldMenu, _worldListMenu, _adapterMenu })
                if (menu != null) Ore.Refont(menu, fonts);
            _header.PerformLayout();
        }

        LangForms.Switch(to, this, [_tray.ContextMenuStrip!, _worldMenu, _worldListMenu, _adapterMenu]);
        ShowDiscord();
        if (_warningsForm != null) LangForms.Switch(to, _warningsForm);
        if (_discordWindow != null) LangForms.Switch(to, _discordWindow);
        ShowLanguage();
        ShowPage();

        // What the pages put together themselves is put together again.
        RefreshAll();
        RefreshExeStatus();
        ShowAdapters();
        RefreshPlayers();
        RefreshAddons();
        RefreshAppUpdate();
        TranslateGameRules();
        ShowCommandKind();
        ShowThemeTip();
        TranslateAdvanced();
        RefreshLogsPage();
        RefreshAbout(evenIfHidden: true);
        }
        finally
        {
            foreach (var control in held)
                if (!control.IsDisposed) control.ResumeLayout(performLayout: true);
            const uint invalidate = 0x1, erase = 0x4, allChildren = 0x80, updateNow = 0x100, frame = 0x400;
            foreach (var window in shown.Where(w => !w.IsDisposed))
            {
                _ = SendMessage(window.Handle, setRedraw, 1, 0);
                RedrawWindow(window.Handle, 0, 0, invalidate | erase | allChildren | updateNow | frame);
            }
        }
        _ = RefreshAboutSlowAsync(forcePublicIp: false, evenIfHidden: true);
        Log($"Language: {Lang.CurrentName} ({Lang.Current}.json)");
    }

    private Control BuildSidebar()
    {
        var hero = new Panel { Dock = DockStyle.Fill, Margin = new Padding(14, 2, 14, 12) };
        hero.Controls.Add(_actionsButton);
        var state = BuildServerState();
        state.Margin = new Padding(12, 6, 12, 4);

        var pages = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty,
            AccessibleName = T("Pages"),
        };
        pages.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var page in _tabs.Pages)
        {
            var button = new OreNavButton(page);
            button.CheckedChanged += (_, _) => { if (button.Checked) _tabs.SelectedTab = page; };
            _navigation.Add(button);
            pages.Controls.Add(button);
        }

        _stopAndQuitButton.Margin = new Padding(14, 4, 14, 14);
        var sidebar = new TableLayoutPanel { Dock = DockStyle.Left, Width = SidebarWidth, ColumnCount = 1, RowCount = 6, BackColor = Ore.Page };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var picture = new RowStyle(SizeType.Absolute, PictureHeight);
        sidebar.RowStyles.Add(picture);
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 70)); // the instance, its world and its state
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 66)); // Server Actions
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // pages
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // spare room
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 58)); // Stop Servers and Quit
        sidebar.Controls.Add(_scene, 0, 0);
        sidebar.Controls.Add(state, 0, 1);
        sidebar.Controls.Add(hero, 0, 2);
        sidebar.Controls.Add(pages, 0, 3);
        sidebar.Controls.Add(_stopAndQuitButton, 0, 5);

        // In a short window the picture makes way for the pages, whose buttons get lower too.
        var shown = true; // _scene.Visible is false for as long as the window itself isn't shown
        sidebar.SizeChanged += (_, _) =>
        {
            var show = sidebar.Height >= LogicalToDeviceUnits(764);
            // The pages share what the other rows leave: 194 units and the picture.
            var left = (sidebar.Height - LogicalToDeviceUnits(196 + (show ? PictureHeight : 8))) / _navigation.Count;
            var row = Math.Clamp(left, LogicalToDeviceUnits(30), LogicalToDeviceUnits(show ? 42 : 38));
            foreach (var button in _navigation) button.Height = row;
            if (shown == show) return;
            _scene.Visible = shown = show;
            picture.Height = show ? LogicalToDeviceUnits(PictureHeight) : LogicalToDeviceUnits(8);
        };

        var edge = new Panel { Dock = DockStyle.Left, Width = 2, BackColor = Ore.Outline };
        var both = new Panel { Dock = DockStyle.Left, Width = SidebarWidth + 2 };
        both.Controls.Add(edge);
        both.Controls.Add(sidebar);
        return both;
    }

    private const int PictureHeight = 126;

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab go to the next and previous page.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.Shift | Keys.Tab))
        {
            _tabs.Step(keyData.HasFlag(Keys.Shift) ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
