namespace BdsManager;

// BDS Mode: Single-Instance Mode is for one Bedrock server, without the lists of instances and the advanced network settings,
// and with a plain Start / Stop button. Multi-Instance Mode shows everything. Both are the same program: the mode only decides
// what is shown, so switching is quick. Instances that Single-Instance Mode hides stay as they are, on the list and on the disk.
public sealed partial class MainForm
{
    private readonly OreButton _modeButton = new() { Text = T("BDS Mode"), Kind = ButtonKind.Caution, AutoSize = true };
    private readonly ToolTip _modeTip = Ore.NewToolTip();
    private OreSection? _instanceManagerSection;

    private bool SingleMode => _main.Mode == BdsMode.Single;

    /// <summary>Shows what the mode in use shows, and hides the rest.</summary>
    private void ShowMode()
    {
        var name = SingleMode ? T("Single-Instance Mode") : T("Multi-Instance Mode");
        _modeButton.AccessibleName = T("BDS Mode") + ": " + name;
        _modeTip.SetToolTip(_modeButton, name + "\n" + T("Click to switch between Single-Instance Mode and Multi-Instance Mode."));
        if (_instanceManagerSection is { } manager) manager.Visible = !SingleMode;
        if (_adaptersSection is { } adapters) adapters.Visible = !SingleMode;
    }

    /// <summary>
    /// The window with the two modes: at the first start, before anything else is asked, and behind the BDS Mode button. Before
    /// the mode changes, every server is stopped, with the same questions as when BDS Manager exits.
    /// </summary>
    private async Task ChooseModeAsync(bool atStart)
    {
        var now = _main.Mode;
        // Someone who has instances already sees the mode that fits them highlighted.
        var first = now ?? (EveryInstance.Count > 1 ? BdsMode.Multi : EveryInstance.Count == 1 ? BdsMode.Single : (BdsMode?)null);
        var all = EveryInstance.ToList();
        using var dialog = new ModeDialog(first, switching: !atStart, [.. all.Select(i => (i.Name, InstanceColours.Of(i)))], _main.CurrentInstance is { } open ? all.IndexOf(open) : 0, _appIcon);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Chosen is not { } chosen) return;
        // The instance Single-Instance Mode is to show, if another one than the open one was chosen.
        var picked = chosen == BdsMode.Single && dialog.Instance >= 0 && all[dialog.Instance] != _main.CurrentInstance ? all[dialog.Instance] : null;
        if (chosen == now && picked == null) return;
        if (!atStart || chosen == BdsMode.Single && EveryInstance.Count > 1)
        {
            if (AnyBusy)
            {
                Info(T("Please wait for the current download, install or backup to finish first."));
                return;
            }
            if (RunningRuns.Count > 0 && !await StopAllAsync(T("Switching the BDS mode"))) return;
        }
        if (picked != null)
        {
            _main.Mode = BdsMode.Multi; // every instance can be opened in that mode
            await ShowInstanceAsync(picked);
        }
        _main.Mode = chosen;
        SaveSettings();
        Log(chosen == BdsMode.Single ? "BDS Mode: Single-Instance Mode." : "BDS Mode: Multi-Instance Mode.");
        // Single-Instance Mode needs an instance to show, if there is one.
        if (SingleMode && _main.CurrentInstance == null && EveryInstance.Find(i => Instances.HasServer(i.Folder)) is { } other) await ShowInstanceAsync(other);
        ApplyMode();
    }

    /// <summary>After the mode changed: every page shows what belongs to it.</summary>
    private void ApplyMode()
    {
        ShowMode();
        _networkShown = []; // the sections of the instances are put together again
        ShowInstanceList();
        ShowPage();
        RefreshAll();
    }
}
