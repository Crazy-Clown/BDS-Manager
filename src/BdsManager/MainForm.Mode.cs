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

    /// <summary>"Stop Server and Quit" with one instance (or in Single-Instance Mode), "Stop Servers and Quit" with more.</summary>
    private string QuitText => RunsAsService ? T("Close (the Service Keeps Running)") : AllInstances.Count > 1 ? T("Stop Servers and Quit") : T("Stop Server and Quit");

    private void ShowQuitText()
    {
        if (_stopAndQuitButton.Text != QuitText) _stopAndQuitButton.Text = QuitText;
    }

    /// <summary>Shows what the mode in use shows, and hides the rest.</summary>
    private void ShowMode()
    {
        var name = SingleMode ? T("Single-Instance Mode") : T("Multi-Instance Mode");
        _modeButton.AccessibleName = T("BDS Mode") + ": " + name;
        _modeTip.SetToolTip(_modeButton, name + "\n" + T("Click to switch between Single-Instance Mode and Multi-Instance Mode."));
        ShowQuitText();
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
        using var dialog = new ModeDialog(first, switching: !atStart, _appIcon, askBeforeClosing: atStart && AllInstances.Count == 0 && RunningRuns.Count == 0) { OpensInstantly = true }; // askBeforeClosing: nothing created, found or running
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
        if (chosen == BdsMode.Single)
        {
            var running = RunningRuns;
            if (running.Count > 0 && AnyOccupied) // a backup goes on by itself
            {
                Info(T("Please wait for the current download, install or backup to finish first."));
                return;
            }
            // Every instance that can be loaded: the ones with a server, and any whose server runs.
            var choices = AllInstances.Where(i => Instances.HasServer(i.Folder) || running.Any(r => r.Instance == i)).ToList();
            var target = _main.CurrentInstance;
            if (choices.Count > 1)
            {
                // Which instance Single-Instance Mode loads is asked. A server that runs on it stays running; the
                // other servers that run are stopped, and the pop-up says so, with the players who are online on them.
                if (AskWhichToLoad(choices, running) is not { } asked) return;
                target = asked;
            }
            else if (choices.Count == 1) target = choices[0];
            var toStop = running.Where(r => r.Instance != target).ToList();
            Log($"Switching to Single-Instance Mode: \"{target?.Name}\" is loaded ({(running.Any(r => r.Instance == target) ? "its server runs and stays running" : "its server does not run")}). "
                + (toStop.Count > 0 ? $"Stopped first: {string.Join(", ", toStop.Select(r => r.Instance!.Name))}." : "No server is stopped."));
            // A server whose world is being backed up can't be stopped in the middle of that.
            if (toStop.FirstOrDefault(r => r.Backup != null) is { Instance: { } backedUp })
            {
                Info(T($"A world of \"{backedUp.Name}\" is being backed up, so its server can't be stopped now. Wait for the backup to finish, or carry that instance over."));
                return;
            }
            // A stopped instance is loaded while servers run: stopping those is asked about. With players online the
            // question that names them asks (below); without any, this one does.
            if (toStop.Count > 0 && !running.Any(r => r.Instance == target) && !toStop.Any(r => r.Players.OnlineNames.Any()) && !ConfirmStoppingForSingle(target, toStop))
            {
                Log("Switching the BDS mode was cancelled: the running servers are left as they are.");
                return;
            }
            // Asks before players are disconnected, with their names.
            if (!await StopRunsAsync(toStop, T("Switching the BDS mode"))) return;
            picked = target != _main.CurrentInstance ? target : null;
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

    /// <summary>Asks which instance Single-Instance Mode loads. Null if that was cancelled.</summary>
    /// <param name="running">The servers that run: they are shown as running, with their players.</param>
    private Instance? AskWhichToLoad(IReadOnlyList<Instance> choices, IReadOnlyList<InstanceRun> running)
    {
        var servers = choices.Select(i => For(RunOf(i), () =>
        {
            var runs = running.Any(r => r.Instance == i);
            return new CarryOverServer(i.Name, InstanceColours.Of(i),
                runs && _loadedWorld is { Length: > 0 } loaded ? loaded : KnownProperties().GetValueOrDefault(ServerProperties.LevelName, "—"),
                runs ? Here.Players.OnlineNames : [], runs);
        })).ToList();
        // The open instance at first if its server runs, or else the first one that runs, or else the open one.
        var open = choices.ToList().IndexOf(_main.CurrentInstance!);
        var first = open >= 0 && servers[open].Running ? open : servers.FindIndex(s => s.Running) is >= 0 and var runs1 ? runs1 : Math.Max(0, open);
        using var dialog = new CarryOverDialog(servers, first, _appIcon);
        return dialog.ShowDialog(this) == DialogResult.OK && dialog.Chosen >= 0 ? choices[dialog.Chosen] : null;
    }

    /// <summary>Asks whether the servers that Single-Instance Mode can't keep may be stopped. No players are online on them.</summary>
    private bool ConfirmStoppingForSingle(Instance? target, IReadOnlyList<InstanceRun> toStop)
    {
        var loaded = target?.Name ?? "";
        var count = toStop.Count;
        var name = toStop[0].Instance!.Name;
        var go = new TaskDialogButton(T("Stop and Switch")) { Tag = ButtonKind.Caution };
        var page = new TaskDialogPage
        {
            Caption = "BDS Manager",
            Heading = count == 1 ? T($"The server of \"{name}\" will be stopped") : T($"{count} servers will be stopped"),
            Text = T($"\"{loaded}\" is loaded in Single-Instance Mode, and only its server can run there.") + "\n\n"
                + (count == 1 ? T($"The server of \"{name}\" is running. It is stopped safely first. No players are online on it.")
                    : T("These servers are running. They are stopped safely first. No players are online on them:") + "\n" + string.Join("\n", toStop.Select(r => "    " + r.Instance!.Name))),
            Icon = TaskDialogIcon.Warning,
            Buttons = { go, TaskDialogButton.Cancel },
        };
        return Prompt.Show(this, page, general: true) == go;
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
