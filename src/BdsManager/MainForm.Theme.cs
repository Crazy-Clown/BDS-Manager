namespace BdsManager;

public sealed partial class MainForm
{
    /// <summary>The themes by name, in the header to the left of the BDS Mode button.</summary>
    private readonly OreComboBox _themeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = Padding.Empty };
    private readonly ToolTip _themeTip = Ore.NewToolTip();
    private readonly Label _themeLabel = new() { AutoSize = true, UseMnemonic = false, Font = Ore.Label, Margin = Padding.Empty };

    private void BuildThemeBox()
    {
        foreach (var theme in OreThemes.All) _themeBox.Items.Add(theme.Name);
        _themeBox.SelectedIndex = Math.Max(0, OreThemes.All.ToList().IndexOf(Ore.Theme));
        _themeBox.SelectedIndexChanged += (_, _) =>
        {
            if (_themeBox.SelectedIndex >= 0) SwitchTheme(OreThemes.All[_themeBox.SelectedIndex]);
        };
        ShowThemeTip();
    }

    private void ShowThemeTip()
    {
        _themeBox.AccessibleName = T("Theme");
        _themeLabel.Text = T("Theme");
        _themeLabel.ForeColor = Ore.HeaderInk; // on the header, as the page's name
        _themeLabel.BackColor = Ore.Header;
        _themeTip.SetToolTip(_themeBox, T("Theme: how BDS Manager looks"));
    }

    /// <summary>Changes the look straight away, in every window that is open, and keeps it for the next start.</summary>
    private void SwitchTheme(OreTheme to)
    {
        var from = Ore.Theme;
        if (to == from) return;
        _main.Theme = _main.ConsoleTheme = to.Id;
        SaveSettings(); // at once, so it is kept even if the app doesn't close properly
        Ore.Use(to);
        var windows = Application.OpenForms.Cast<Form>().ToList();
        foreach (var hidden in new Form?[] { _warningsForm, _discordWindow })
            if (hidden is { IsDisposed: false } && !windows.Contains(hidden)) windows.Add(hidden);
        // Nothing is drawn while the colours and fonts change: every window is drawn once at the end, complete.
        const int setRedraw = 0x000B;
        var shown = windows.Where(w => w is { IsHandleCreated: true, Visible: true }).ToList();
        foreach (var window in shown) _ = SendMessage(window.Handle, setRedraw, 0, 0);
        try
        {
        foreach (var window in windows) Ore.Recolour(window, from, to);
        // The cards of rules and settings that are filtered out, or not shown yet, are in no window.
        foreach (var card in _ruleCards.Values.Cast<Control>().Concat(_advancedCards.Values))
            if (card.FindForm() == null) Ore.Recolour(card, from, to);
        ApplyConsoleColours(); // the console keeps its own black or white
        SetDarkConsole(to.Dark); // which a light theme starts white and a dark one black; its switch still changes it
        ShowThemeTip();
        _header.PerformLayout();

        // What the pages colour themselves is coloured again.
        For(null, () =>
        {
            ShowConsole();
            ShowLogLines();
            RefreshAll();
            RefreshExeStatus();
            ShowAdapters();
            RefreshPlayers();
            RefreshAddons();
            RefreshAppUpdate();
            RefreshLogsPage();
            RefreshAbout(evenIfHidden: true);
        });
        }
        finally
        {
            const uint invalidate = 0x1, erase = 0x4, allChildren = 0x80, updateNow = 0x100, frame = 0x400;
            foreach (var window in shown.Where(w => !w.IsDisposed))
            {
                _ = SendMessage(window.Handle, setRedraw, 1, 0);
                RedrawWindow(window.Handle, 0, 0, invalidate | erase | allChildren | updateNow | frame);
            }
        }
        Log($"Theme: {to.Name}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RedrawWindow(nint window, nint area, nint region, uint flags);
}
