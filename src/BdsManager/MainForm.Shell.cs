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

    private void BuildShell()
    {
        Controls.Add(_tabs);
        Controls.Add(BuildSidebar());
        Controls.Add(_header);

        // The notice about a new BDS Manager sits at the right of the header.
        _header.Controls.Add(_appUpdateNotice);
        _header.Layout += (_, _) => _appUpdateNotice.Location = new Point(
            _header.Width - _appUpdateNotice.Width - LogicalToDeviceUnits(14),
            (_header.Height - LogicalToDeviceUnits(6) - _appUpdateNotice.Height) / 2);

        void ShowPage()
        {
            _header.Text = _tabs.SelectedTab?.Text ?? "";
            for (var i = 0; i < _navigation.Count; i++) _navigation[i].Checked = _tabs.Pages[i] == _tabs.SelectedTab;
        }
        _tabs.SelectedIndexChanged += (_, _) => ShowPage();
        ShowPage();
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
            AccessibleName = "Pages",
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
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); // the state, up to two lines
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 66)); // Start or Stop
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // pages
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // spare room
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 58)); // Stop Server and Quit
        sidebar.Controls.Add(_scene, 0, 0);
        sidebar.Controls.Add(state, 0, 1);
        sidebar.Controls.Add(hero, 0, 2);
        sidebar.Controls.Add(pages, 0, 3);
        sidebar.Controls.Add(_stopAndQuitButton, 0, 5);

        // In a short window the picture makes way for the pages.
        sidebar.SizeChanged += (_, _) =>
        {
            var show = sidebar.Height >= LogicalToDeviceUnits(660);
            if (_scene.Visible == show) return;
            _scene.Visible = show;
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
