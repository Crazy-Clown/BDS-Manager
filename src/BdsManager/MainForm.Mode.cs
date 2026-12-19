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
    /// The window with the two modes: at the first start, before anything else is asked, and behind the BDS Mode button.
    /// Multi-Instance Mode shows every instance, so on the way there nothing is stopped. Single-Instance Mode has one
    /// server: if servers run, the one that is chosen is carried over, keeps running and is the instance shown, and the
    /// others are stopped, with the same question about players online as when BDS Manager exits.
    /// </summary>
    private async Task ChooseModeAsync(bool atStart)
    {
        var now = _main.Mode;
        // At a start without any instance Single-Instance Mode is highlighted, whatever was chosen before. Otherwise the mode in use,
        // and for someone who has instances but no mode yet, the one that fits them.
        var first = atStart && AllInstances.Count == 0 ? BdsMode.Single : now ?? (EveryInstance.Count > 1 ? BdsMode.Multi : BdsMode.Single);
        using var dialog = new ModeDialog(first, switching: !atStart, _appIcon, askBeforeClosing: atStart && AllInstances.Count == 0 && RunningRuns.Count == 0); // nothing created, found or running
        var answer = dialog.ShowDialog(this);
        if (dialog.ExitWanted)
        {
            Log("The BDS Mode window was closed without a choice: BDS Manager exits.");
            await ExitAsync();
            return;
        }
        if (answer != DialogResult.OK || dialog.Chosen is not { } chosen || chosen == now) return;
        // The instance Single-Instance Mode is to show, if it isn't the open one.
        Instance? picked = null;
        if (chosen == BdsMode.Single && RunningRuns is { Count: > 0 } running)
        {
            if (AnyBusy)
            {
                Info(T("Please wait for the current download, install or backup to finish first."));
                return;
            }
            // One of the servers that run is carried over, and stays running; the others are stopped. With a single
            // server running there is nothing to choose: it is the one.
            if ((running.Count == 1 ? running[0] : AskWhichToCarryOver(running, _main.CurrentInstance)) is not { } kept) return;
            if (!await StopRunsAsync([.. RunningRuns.Where(r => r != kept)], T("Switching the BDS mode"))) return;
            picked = kept.Instance != _main.CurrentInstance ? kept.Instance : null;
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

    /// <summary>Asks which of the running servers stays running in Single-Instance Mode. Null if that was cancelled.</summary>
    /// <param name="wanted">The instance that is selected at first, if its server runs.</param>
    private InstanceRun? AskWhichToCarryOver(IReadOnlyList<InstanceRun> running, Instance? wanted)
    {
        var servers = running.Select(run => For(run, () => new CarryOverServer(run.Instance!.Name, InstanceColours.Of(run.Instance),
            _loadedWorld is { Length: > 0 } loaded ? loaded : KnownProperties().GetValueOrDefault(ServerProperties.LevelName, "—"), run.Players.OnlineNames))).ToList();
        var first = Math.Max(0, running.ToList().FindIndex(r => r.Instance == wanted));
        using var dialog = new CarryOverDialog(servers, first, _appIcon);
        return dialog.ShowDialog(this) == DialogResult.OK && dialog.Chosen >= 0 ? running[dialog.Chosen] : null;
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
