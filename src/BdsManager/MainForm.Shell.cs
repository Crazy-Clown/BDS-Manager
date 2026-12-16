namespace BdsManager;

// The window's frame: the header with the page's name, and the sidebar with the server's state, the big Start / Stop
// button and the list of pages.
public sealed partial class MainForm
{
    private const int SidebarWidth = 250;

    private readonly OreHeader _header = new();
    private readonly OreScene _scene = new() { Dock = DockStyle.Fill, Margin = new Padding(14, 14, 14, 2) };
    private readonly List<OreNavButton> _navigation = [];

    private static OreButton HeroButton(string text, string accessibleName, ButtonKind kind) => new()
    {
        Text = text,
        AccessibleName = accessibleName,
        Kind = kind,
        Hero = true,
        Font = Ore.Hero,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
    };

    /// <summary>Shows the language in use under its own name, so it can be found in any language.</summary>
    private readonly OreButton _languageButton = new() { Picture = OreIcons.Language, Dock = DockStyle.Fill, Margin = new Padding(14, 4, 14, 4) };

    private void BuildShell()
    {
        ShowLanguage();
        _languageButton.Click += (_, _) => ChooseLanguage();

        Controls.Add(_tabs);
        Controls.Add(BuildSidebar());
        Controls.Add(_header);

        // The notice about a new BDS Manager sits at the right of the header.
        _header.Controls.Add(_appUpdateNotice);
        _header.Layout += (_, _) => _appUpdateNotice.Location = new Point(
            _header.Width - _appUpdateNotice.Width - LogicalToDeviceUnits(14),
            (_header.Height - LogicalToDeviceUnits(6) - _appUpdateNotice.Height) / 2);

        _tabs.SelectedIndexChanged += (_, _) => ShowPage();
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
        for (var i = 0; i < _navigation.Count; i++) _navigation[i].Checked = _tabs.Pages[i] == _tabs.SelectedTab;
    }

    // ───────────────────────────── Language ─────────────────────────────

    private void ShowLanguage()
    {
        _languageButton.Text = Lang.CurrentName;
        _languageButton.AccessibleName = T($"Language: {Lang.CurrentName}");
    }

    private void ChooseLanguage()
    {
        while (true)
        {
            var choices = Lang.Choices();
            var automatic = string.IsNullOrWhiteSpace(_settings.Language);
            var buttons = choices.Select(c => new TaskDialogRadioButton(c.Name)
            {
                Checked = !automatic && c.File.Equals(Lang.Current, StringComparison.OrdinalIgnoreCase),
            }).Prepend(new TaskDialogRadioButton(T($"Same as Windows ({Lang.ForWindows().Name})")) { Checked = automatic }).ToList();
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
            var answer = Prompt.Show(this, page);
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

        LangForms.Switch(to, this, [_tray.ContextMenuStrip!, _worldMenu, _worldListMenu]);
        ShowDiscord();
        if (_warningsForm != null) LangForms.Switch(to, _warningsForm);
        ShowLanguage();
        ShowPage();

        // What the pages put together themselves is put together again.
        RefreshAll();
        RefreshExeStatus();
        RefreshPlayers();
        RefreshAddons();
        RefreshAppUpdate();
        TranslateGameRules();
        RefreshLogsPage();
        RefreshAbout(evenIfHidden: true);
        _ = RefreshAboutSlowAsync(forcePublicIp: false, evenIfHidden: true);
        Log($"Language: {Lang.CurrentName} ({Lang.Current}.json)");
    }

    private Control BuildSidebar()
    {
        var hero = new Panel { Dock = DockStyle.Fill, Margin = new Padding(14, 2, 14, 12) };
        hero.Controls.AddRange([_startButton, _stopButton]);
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
        var sidebar = new TableLayoutPanel { Dock = DockStyle.Left, Width = SidebarWidth, ColumnCount = 1, RowCount = 7, BackColor = Ore.Page };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var picture = new RowStyle(SizeType.Absolute, PictureHeight);
        sidebar.RowStyles.Add(picture);
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); // the state, up to two lines
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 66)); // Start or Stop
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // pages
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // spare room
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); // language
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 58)); // Stop Server and Quit
        sidebar.Controls.Add(_scene, 0, 0);
        sidebar.Controls.Add(state, 0, 1);
        sidebar.Controls.Add(hero, 0, 2);
        sidebar.Controls.Add(pages, 0, 3);
        sidebar.Controls.Add(_languageButton, 0, 5);
        sidebar.Controls.Add(_stopAndQuitButton, 0, 6);

        // In a short window the picture makes way for the pages, whose buttons get lower too.
        var shown = true; // _scene.Visible is false for as long as the window itself isn't shown
        sidebar.SizeChanged += (_, _) =>
        {
            var show = sidebar.Height >= LogicalToDeviceUnits(774);
            // The rows have 232 units beside the pages: they share what is left.
            var row = show ? LogicalToDeviceUnits(42) : Math.Clamp((sidebar.Height - LogicalToDeviceUnits(234)) / _navigation.Count, LogicalToDeviceUnits(30), LogicalToDeviceUnits(38));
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

    /// <summary>Start while the server is stopped, Stop while it is running.</summary>
    private void ShowHeroButton(bool running)
    {
        var (shown, hidden) = running ? (_stopButton, _startButton) : (_startButton, _stopButton);
        var focused = hidden.Focused;
        shown.Visible = true;
        hidden.Visible = false;
        if (focused && shown.Enabled) shown.Focus();
    }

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
