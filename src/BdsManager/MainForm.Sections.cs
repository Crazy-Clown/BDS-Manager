namespace BdsManager;

// The sections of the Server and About pages that fold in and out. Most are folded in until the user opens them, and BDS Manager
// remembers which ones are open.
public sealed partial class MainForm
{
    private readonly List<(string Key, OreSection Section, bool OpenAtFirst)> _foldable = [];
    private OreSection? _updateSection;

    private OreSection Foldable(string key, OreSection section, string[] picture, bool openAtFirst = false)
    {
        section.Picture = picture;
        section.MakeCollapsible();
        section.CollapsedChanged += (_, _) =>
        {
            var changed = openAtFirst ? _settings.ClosedSections : _settings.OpenSections; // only what differs from the start is kept
            changed.RemoveAll(k => k == key);
            if (section.Collapsed == openAtFirst) changed.Add(key);
            SaveSettings();
            if (!section.Collapsed) BeginInvoke(() => ShowWhole(section));
        };
        _foldable.Add((key, section, openAtFirst));
        return section;
    }

    private static OreSection WithPicture(OreSection section, string[] picture)
    {
        section.Picture = picture;
        return section;
    }

    private void FoldSections()
    {
        foreach (var (key, section, openAtFirst) in _foldable)
            section.Collapsed = openAtFirst ? _settings.ClosedSections.Contains(key) : !_settings.OpenSections.Contains(key);
    }

    /// <summary>Scrolls just far enough to show a section that was folded out, with its title bar at the top if it is taller than the page.</summary>
    private static OrePage? PageOf(Control control)
    {
        Control? parent = control.Parent;
        while (parent is not null and not OrePage) parent = parent.Parent;
        return parent as OrePage;
    }

    /// <summary>Scrolls the page so that a section begins at the top of it. How far it got from there afterwards, in pixels: 0 if it is there.</summary>
    internal static int ShowAtTop(OreSection section)
    {
        if (section.IsDisposed || PageOf(section) is not { } page) return 0;
        int Off() => page.PointToClient(section.PointToScreen(Point.Empty)).Y - page.Padding.Top;
        if (Off() is var off && off != 0) page.AutoScrollPosition = new Point(0, -page.AutoScrollPosition.Y + off);
        return Off();
    }

    private static void ShowWhole(OreSection section)
    {
        Control? parent = section.Parent;
        while (parent is not null and not OrePage) parent = parent.Parent;
        if (parent is not OrePage page || section.IsDisposed) return;
        var top = page.PointToClient(section.PointToScreen(Point.Empty)).Y;
        var below = top + section.Height - page.ClientSize.Height;
        if (below > 0 && top > 0) page.AutoScrollPosition = new Point(0, -page.AutoScrollPosition.Y + Math.Min(below, top));
    }

    /// <summary>While the updater is folded in, its title bar says what it is doing, or that there is an update.</summary>
    private void ShowUpdateSummary()
    {
        if (_progressLabel.Text is { Length: > 0 } status && status != T("Idle")) _updateSection?.SetSummary(status, Ore.Text);
        else if (IsUpdateAvailable()) _updateSection?.SetSummary(T("Update Available"), Ore.Orange);
        else _updateSection?.SetSummary("", Ore.Muted);
    }
}
