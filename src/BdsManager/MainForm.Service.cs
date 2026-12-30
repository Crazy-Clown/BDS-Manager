using System.Diagnostics;

namespace BdsManager;

// "Run as a Windows service": the service runs the servers, and this BDS Manager looks after them for as long as it is there.
// It takes over servers that run already, and leaves them running when it closes. See ServiceLink for the connection.
public sealed partial class MainForm
{
    private readonly ServiceLink? _service = ServiceLink.Current;
    private readonly OreCheckBox _serviceBox = KeepRunningSwitch(T("Run as a Windows service"));
    private readonly Label _serviceNote = new() { AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(23, 3, 8, 3) };
    private readonly OreButton _serviceRestartButton = new() { Text = T("Restart Service"), AutoSize = true };
    private readonly OreButton _serviceAllowButton = new() { Text = T("Allow Folders…"), AutoSize = true, Visible = false };
    private readonly OreButton _serviceRepairButton = new() { Text = T("Repair Service…"), AutoSize = true };
    private readonly Dictionary<InstanceRun, (long, string)> _serviceNoted = [];
    private System.Windows.Forms.Timer? _serviceTimer;
    private string _serviceBye = ServiceMessage.ByeClosing;
    private bool _serviceSwitching;  // the switch or a restart is being done
    private bool _serviceStopping;   // the service said so
    private bool _givingUpServers;
    private bool _serviceNewer;      // the service's files are newer than the one that runs

    /// <summary>The servers go on running when BDS Manager closes.</summary>
    private bool RunsAsService => _service != null;

    private Control[] ServiceRows()
    {
        _serviceBox.Checked = RunsAsService;
        _serviceBox.CheckedChanged += async (_, _) => await SwitchServiceAsync(_serviceBox.Checked);
        _serviceRestartButton.Click += async (_, _) => await RestartServiceAsync();
        _serviceAllowButton.Click += async (_, _) => await AllowServiceFoldersAsync();
        _serviceRepairButton.Click += async (_, _) => await RepairServiceAsync(atStart: false);
        ShowService();
        return [Row(_serviceBox, _serviceRestartButton, _serviceRepairButton, _serviceAllowButton), Row(_serviceNote)];
    }

    private void ShowService()
    {
        _serviceRestartButton.Visible = RunsAsService;
        _serviceRepairButton.Visible = RunsAsService || ServiceSetup.NeedsRepair();
        _serviceNote.Text = !RunsAsService ? T("The servers then run from the moment Windows starts, also when BDS Manager is closed and nobody is signed in.")
            : _serviceNewer ? T("The service is running. A new version of it is used after Restart Service, or the next time Windows starts.")
            : T("The service is running. The servers go on running when BDS Manager is closed and when nobody is signed in.");
        _serviceNote.ForeColor = _serviceNewer ? Ore.Orange : Ore.Muted;
    }

    /// <summary>What the icon in the notification area says when the mouse is on it.</summary>
    private void ShowTrayText()
    {
        var text = IsUpdateAvailable() ? T($"BDS Manager: update {_latest!.DisplayText} available") : ServerIsPreview ? "BDS Manager (Preview)" : "BDS Manager";
        if (RunsAsService) text += "\n" + T($"The service is running. Servers running: {RunningRuns.Count}");
        if (text.Length > 127) text = text[..127]; // more isn't possible
        if (_tray.Text != text) _tray.Text = text;
    }

    private void ShowServiceBox()
    {
        var showing = _serviceSwitching;
        _serviceSwitching = true;
        _serviceBox.Checked = RunsAsService;
        _serviceSwitching = showing;
    }

    // ───────────────────────────── Taking over ─────────────────────────────

    /// <summary>With the first messages of the window, before anything looks at the servers: takes over the ones that run in the service.</summary>
    private void TakeOverServers()
    {
        if (_service is not { } service) return;
        service.LeaveAsked += why => RunOnUi(() => _ = LeaveServersAsync(why));
        service.Stopping += why => RunOnUi(() => ServiceStopping(why));
        service.Lost += () => RunOnUi(ServiceLost);
        foreach (var server in service.Servers)
        {
            if (EveryInstance.FirstOrDefault(i => ServiceNames.Key(i.Folder) == ServiceNames.Key(server.Folder)) is { } instance)
                For(RunOf(instance), () => TakeOver(server));
            else if (server.ExitCode != null) service.Forget(server.Folder);
            else
            {
                Log($"The service runs a server that isn't on the list of instances any more, so it is stopped: {server.Folder}");
                service.Send(server.Folder, "stop");
            }
        }
        _serviceTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _serviceTimer.Tick += (_, _) => NoteServers();
        _serviceTimer.Start();
        if (!service.Connected) ServiceLost(); // meanwhile
        _ = RenewServiceFilesAsync();
        CheckServiceFolders();
    }

    private void TakeOver(ServiceServer server)
    {
        var run = Here;
        var state = ServerState.Decode(server.State);
        ResetServerProblems();
        if (_history == null) OpenHistory();
        state?.Restore(run);
        if (state != null) _history?.Continue(state.Online.Keys, DateTime.UtcNow);
        if (server.ExitCode == null) Log($"The server runs in the service (process {server.ProcessId}, since {server.StartedAt:g}).");
        // What another BDS Manager has dealt with only goes to the console: not again to the logs, Discord and emails.
        run.Server.Adopt(server, state?.EndDealtWith == true, line => run.AddToConsole(line));
        if (state == null && server.ExitCode == null) ApplyBackupSchedule();
        if (!Elsewhere) ShowConsole();
        ReloadPlayersPanel();
        RefreshServerState();
        RefreshWorld();
    }

    /// <summary>The servers with Auto start are started by the first BDS Manager after the service has started; the others find them running.</summary>
    private void StartWithService()
    {
        if (_main.StartAfterUpdate.Count > 0) StartAfterLaunch();
        else if (_service!.First)
        {
            var wereRunning = _main.RunningNow.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var all = AllInstances.Where(i => Instances.HasServer(i.Folder) && !RunOf(i).Server.IsRunning
                && For(RunOf(i), () => _settings.StartOnLaunch || (_settings.RestartAfterCrash && wereRunning.Contains(i.Name)))).ToList();
            Log(all.Count == 0 ? "The service has started. No server was started: none has Auto start on, and none was running when the service last ended."
                : $"The service has started: starting {all.Count} server(s) ({string.Join(", ", all.Select(i => i.Name))}).");
            _appLog.Info(all.Count == 0 ? "Auto start with the service: no server to start" : $"Auto start with the service: starting {all.Count} server(s)");
            foreach (var each in all) For(RunOf(each), () => StartServer(interactive: false));
        }
        _service!.Ready();
    }

    /// <summary>Every second: tells the service what the next BDS Manager has to know, if anything changed.</summary>
    private void NoteServers()
    {
        if (_service is not { } service) return;
        if (!_exiting) ShowTrayText();
        foreach (var run in _runs.Values)
        {
            if (run.Server.HostedFolder is not { } folder) { _serviceNoted.Remove(run); continue; }
            if (run.Server is { IsRunning: false, EndDealtWith: true } && run.CrashRestartAt == null)
            {
                run.Server.ForgetHosted();
                continue;
            }
            var now = (run.Server.Handled, ServerState.Of(run).Encode());
            if (_serviceNoted.TryGetValue(run, out var before) && before == now) continue;
            _serviceNoted[run] = now;
            service.Note(folder, now.Item1, now.Item2);
        }
    }

    // ───────────────────────────── Leaving ─────────────────────────────

    /// <summary>Another BDS Manager is to look after the servers, or the service has stopped: this one finishes what it does and closes.</summary>
    private async Task LeaveServersAsync(string why)
    {
        if (_exiting) return;
        if (_givingUpServers)
        {
            if (!_serviceSwitching) return;
            _service?.Bye(ServiceMessage.ByeClosing);
            _service?.Dispose(); // it is being turned off, and waits until this one has hung up
            return;
        }
        _givingUpServers = true;
        if (why != ServiceMessage.LeaveTakeover)
        {
            CloseWithService(startAgain: why == ServiceMessage.LeaveStopped, ServiceStart.StoppedArgument);
            return;
        }
        Log(ServiceLink.Headless ? "BDS Manager is being opened, so it takes over from the one in the background." : "BDS Manager is being opened in another Windows session, so it closes here.");
        _leaving = true; // no backup or restart is begun any more
        var told = DateTime.MinValue;
        while (WorkGoesOn())
        {
            if (AnyBusy && DateTime.Now - told > TimeSpan.FromSeconds(10))
            {
                _service!.Busy(_activeBackups.Any(b => b.Result == null) ? "backup" : "work");
                told = DateTime.Now;
            }
            await Task.Delay(200);
            if (_exiting || IsDisposed) return;
        }
        await SendLastDiscordAsync();
        CloseLeaving();
    }

    private bool WorkGoesOn() => AnyBusy || _appUpdateInstalling || _runs.Values.Any(r => r.StartChecking || r.Restarting || r.RunningOnce);

    private void CloseLeaving()
    {
        _exiting = true;
        Close();
    }

    /// <summary>The service stops, and the servers with it. Those that run now are started again the next time it starts.</summary>
    private void ServiceStopping(string why)
    {
        _serviceStopping = true;
        _runningNoted = false;
        _appLog.Info(why == ServiceMessage.LeaveShutdown ? "Windows is shutting down: the service stops the servers" : "The service is stopping, and stops the servers");
        Log("The service is stopping: the servers are stopped safely.");
    }

    private void ServiceLost()
    {
        if (_exiting || _givingUpServers || IsDisposed) return;
        _givingUpServers = true;
        _runningNoted = false; // the servers ended with it: they are started again when it is back
        _appLog.Error("The connection to the service was lost.");
        CloseWithService(startAgain: true, ServiceStart.WaitArgument);
    }

    /// <summary>Closes with the service. With a window or an icon it is opened again, and looks whether the service comes back.</summary>
    private void CloseWithService(bool startAgain, string argument)
    {
        if (startAgain && !ServiceLink.Headless && !_serviceSwitching)
        {
            List<string> arguments = [argument];
            if (!Visible) arguments.Add("--minimized");
            ServiceStart.StartAgain(arguments);
        }
        CloseLeaving();
    }

    /// <summary>The window closes for good while the servers go on in the service.</summary>
    private void SayGoodbyeToService()
    {
        if (_service is not { } service) return;
        _serviceTimer?.Dispose();
        foreach (var run in _runs.Values) run.History?.StillOnline(DateTime.UtcNow); // their visits go on with the next one
        NoteServers();
        service.Bye(_serviceBye);
    }

    // ───────────────────────────── The switch ─────────────────────────────

    private async Task SwitchServiceAsync(bool on)
    {
        if (_serviceSwitching || on == RunsAsService) return;
        _serviceSwitching = true;
        try
        {
            if (on) await TurnServiceOnAsync();
            else await TurnServiceOffAsync();
        }
        finally
        {
            _serviceSwitching = false;
            if (!IsDisposed) ShowServiceBox();
        }
    }

    /// <summary>Why the service can't be turned on for this copy of BDS Manager; null if it can.</summary>
    private static string? WhyNoService() =>
        !AppSettings.DataBesideExe ? T("BDS Manager is in a folder it can't write to, so its data is kept in your own Windows profile, where a service can't use it. Move BDS-Manager.exe to a folder of its own first, such as C:\\BDS.")
        : ServiceSetup.OnNetwork(AppContext.BaseDirectory) ? T("BDS Manager runs from a folder on the network. A service can only run from a drive of this PC.")
        : !ServiceSetup.HasFiles ? T("This build of BDS Manager doesn't contain the service.")
        : null;

    private async Task TurnServiceOnAsync()
    {
        if (WhyNoService() is { } why) { Prompt.Message(this, why, TaskDialogIcon.Warning, T("The service can't be turned on")); return; }
        if (AnyBusy) { Info(T("Please wait for the current download, install or backup to finish first.")); return; }
        var folders = ServiceSwitch.FoldersOf(_main);
        var away = folders.Where(ServiceSetup.OnNetwork).ToList();
        var turnOn = new TaskDialogButton(T("Turn On"));
        var page = new TaskDialogPage
        {
            Heading = T("Run BDS Manager as a Windows service?"),
            Text = T("The servers run from the moment Windows starts, also when nobody is signed in. Backups, updates, restarts, Discord, emails and the Web Management UI go on as well. BDS Manager's window and its icon are then only for looking and controlling: closing them doesn't stop anything.") + "\n\n" +
                   T("Windows asks for permission once. The service gets a Windows account of its own, which can use BDS Manager's folders and not much else.") +
                   (FolderLock.CanLock(ServiceSetup.AppFolder) ? "\n\n" + LockText : "") +
                   (RunningRuns.Count > 0 ? "\n\n" + T("The servers that are running are stopped safely and started again.") : "") +
                   (away.Count > 0 ? "\n\n" + T($"This folder is on the network, where the service can't get to: {string.Join(", ", away)}. Choose a folder on this PC for it, or turn the service on and choose one afterwards.") : ""),
            Icon = away.Count > 0 ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
            Buttons = { turnOn, TaskDialogButton.Cancel },
            DefaultButton = turnOn,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, general: true) != turnOn) return;
        if (AskAboutOtherServices() is not { } others) return;
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
        await StopForSwitchAsync(T("Turning the service on"), async () =>
        {
            await PrepareServiceAsync();
            var problem = await ServiceSetup.TurnOnAsync([.. folders.Except(away)], remove: others, step: ShowSwitchStep);
            if (problem == null) return null;
            EncryptSecretsAgain(forService: false);
            return problem;
        }, T("The service could not be turned on."), "The service is on: BDS Manager starts again and connects to it.", ServiceSwitch.StepsOn(RunningRuns.Count > 0, FirewallRules.IsAdministrator(), RunsAsService, firewall: false));
    }

    private static string LockText => LockTextOf(ServiceSetup.AppFolder);
    private static string LockTextOf(string folder) => T($"Other users of this PC can then only read what is in this folder, not change it: {folder}");

    /// <summary>What this user can do for the service: its files, a folder that is closed to others, and the secrets in the settings.</summary>
    private async Task PrepareServiceAsync()
    {
        await Task.Run(() =>
        {
            WebUiHost.ProtectFolder(ServiceSetup.Folder, [.. ServiceSetup.OwnUsers().Append(ServiceNames.Sid(ServiceSetup.Name)).Distinct()]);
            ServiceSetup.UnpackFiles();
        });
        EncryptSecretsAgain(forService: true);
        if (_main.Language.Length == 0) _main.Language = Lang.Current; // the account of the service has no language of its own
        SaveSettings();
    }

    /// <summary>
    /// Sets the service up again for the folder BDS Manager is in now, with its access to the folders and the firewall rules.
    /// After a move this is asked before any server starts.
    /// </summary>
    private async Task RepairServiceAsync(bool atStart)
    {
        if (_serviceSwitching) return;
        if (WhyNoService() is { } why) { Prompt.Message(this, why, TaskDialogIcon.Warning, T("The service can't be repaired")); return; }
        if (!atStart && AnyBusy) { Info(T("Please wait for the current download, install or backup to finish first.")); return; }
        var repair = new TaskDialogButton(T("Repair the Service")) { ShowShieldIcon = !FirewallRules.IsAdministrator() };
        var off = new TaskDialogButton(T("Turn the Service Off")) { Tag = ButtonKind.Caution };
        var notNow = new TaskDialogButton(T("Not Now"));
        var folder = ServiceSetup.AppFolder;
        var page = new TaskDialogPage
        {
            Heading = T("Repair the BDS Manager service?"),
            Text = (RunsAsService ? "" : T("BDS Manager is set to run as a Windows service, but there is no service for this folder. That happens when BDS Manager was moved. Until it is repaired, the servers only run while BDS Manager is open.") + "\n\n") +
                   T($"This sets up the service again for the folder {folder}, with its access to the folders and the Windows Firewall rules of the servers and the web pages. Your settings, worlds and backups stay as they are.") +
                   (FolderLock.CanLock(ServiceSetup.AppFolder) ? "\n\n" + LockText : "") +
                   (RunningRuns.Count > 0 ? "\n\n" + T("The servers that are running are stopped safely and started again.") : "") +
                   (FirewallRules.IsAdministrator() ? "" : "\n\n" + T("Windows asks for permission once.")),
            Icon = RunsAsService ? TaskDialogIcon.Information : TaskDialogIcon.Warning,
            Buttons = { repair },
            DefaultButton = repair,
            AllowCancel = true,
        };
        if (!RunsAsService) page.Buttons.Add(off);
        page.Buttons.Add(notNow);
        var choice = Prompt.Show(this, page, general: true);
        if (choice != repair && choice != off) return;
        List<string>? others = [];
        if (choice == repair && (others = AskAboutOtherServices()) == null) return;
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
        _serviceSwitching = true;
        try
        {
            if (choice == off)
            {
                await StopForSwitchAsync(T("Turning the service off"), async () =>
                {
                    var problem = await ServiceSetup.TurnOffAsync(ServiceSwitch.FoldersOf(_main), ShowSwitchStep);
                    if (problem == null) EncryptSecretsAgain(forService: false);
                    return problem;
                }, T("The service could not be turned off."), "The service is off: BDS Manager starts again and runs the servers itself.", ServiceSwitch.StepsOff(RunningRuns.Count > 0, FirewallRules.IsAdministrator(), RunsAsService));
                return;
            }
            var firewall = await FirewallToRepairAsync();
            await StopForSwitchAsync(T("Repairing the service"), async () =>
            {
                await PrepareServiceAsync();
                if (RunsAsService) _givingUpServers = true; // the service is stopped for it, which is no surprise
                var problem = await ServiceSetup.TurnOnAsync([.. ServiceSwitch.FoldersOf(_main).Where(f => !ServiceSetup.OnNetwork(f))], firewall.Rules, others, ShowSwitchStep);
                if (problem != null) { _givingUpServers = false; return problem; }
                if (ServiceSetup.FirewallProblem is { } rules)
                {
                    EndSwitchWindow(); // not over the message
                    Log($"The service is repaired, but the Windows Firewall rules could not be set: {rules}");
                    Error(T($"The service is repaired, but the Windows Firewall rules could not be set. You can set them on the Network Settings page.\n\n{rules}"));
                }
                else foreach (var done in firewall.Done) done();
                return null;
            }, T("The service could not be repaired."), "The service is repaired: BDS Manager starts again and connects to it.",
                ServiceSwitch.StepsOn(RunningRuns.Count > 0, FirewallRules.IsAdministrator(), RunsAsService, firewall.Rules.Any), atStart ? ServersOfTheService() : null);
        }
        finally
        {
            _serviceSwitching = false;
            if (!IsDisposed && !_exiting) { ShowServiceBox(); ShowService(); }
        }
    }

    /// <summary>What the service would start now: BDS Manager forgets which servers ran when it closes without one.</summary>
    private List<string> ServersOfTheService() => [.. AllInstances.Where(i => Instances.HasServer(i.Folder)
        && For(RunOf(i), () => _settings.StartOnLaunch || (_settings.RestartAfterCrash && _main.RunningNow.Contains(i.Name, StringComparer.OrdinalIgnoreCase)))).Select(i => i.Name)];

    /// <summary>The firewall rules BDS Manager made before, for where the programs are now; and what to note once they are made.</summary>
    private async Task<(ServiceFirewall Rules, List<Action> Done)> FirewallToRepairAsync()
    {
        var rules = new ServiceFirewall();
        List<Action> done = [];
        if (!await UsesFirewallAsync()) return (rules, done);
        foreach (var run in AllInstances.Where(i => Instances.HasServer(i.Folder)).Select(RunOf))
            For(run, () =>
            {
                if (_settings.Firewall is not { } set || ServerExePath is not { } program) return; // none were made for it
                var (tcp, udp) = (ServerPortInFile(), UdpPortRange.TryParse(set.Udp ?? "", out var range, out _) ? range : (UdpPortRange?)null);
                var entry = FirewallEntryHere(program, tcp, udp);
                if (AdapterHere != null && entry.Adapter == null) return; // its adapter isn't there now: every adapter would be wrong
                rules.Servers.Add(entry);
                if (!Instances.Same(set.Program, program) && !File.Exists(set.Program)) rules.Gone.Add(set.Program);
                done.Add(() => For(run, () => RememberFirewall(program, tcp, udp)));
            });
        if (_main.WebUiOn) (rules.WebProgram, rules.WebPort) = (WebUiHost.ExePath, _main.WebUiPort);
        return (rules, done);
    }

    /// <summary>At start-up, before the servers: true if BDS Manager closes to start again with the repaired service.</summary>
    private async Task<bool> OfferServiceRepairAsync()
    {
        if (RunsAsService || ServiceLink.Headless || !ServiceSetup.NeedsRepair()) return false;
        Log("BDS Manager is set to run as a Windows service, but there is no service for this folder.");
        ShowMainWindow();
        await AskAboutMovedAsync(); // the instances first: the service and the firewall rules need their folders
        await RepairServiceAsync(atStart: true);
        return _exiting || IsDisposed;
    }

    private async Task TurnServiceOffAsync()
    {
        if (AnyBusy) { Info(T("Please wait for the current download, install or backup to finish first.")); return; }
        var turnOff = new TaskDialogButton(T("Turn Off"));
        var page = new TaskDialogPage
        {
            Heading = T("Stop running as a Windows service?"),
            Text = T("BDS Manager runs the servers itself again, as long as it is open. They stop when it closes and when you sign out of Windows.") + "\n\n" +
                   (RunningRuns.Count > 0 ? T("The servers that are running are stopped safely and started again.") + "\n\n" : "") + T("Windows asks for permission once."),
            Icon = TaskDialogIcon.Information,
            Buttons = { turnOff, TaskDialogButton.Cancel },
            DefaultButton = turnOff,
            AllowCancel = true,
        };
        if (Prompt.Show(this, page, general: true) != turnOff) return;
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
        await StopForSwitchAsync(T("Turning the service off"), async () =>
        {
            EncryptSecretsAgain(forService: false);
            _givingUpServers = true; // the service stops now, which is no surprise
            var problem = await ServiceSetup.TurnOffAsync(ServiceSwitch.FoldersOf(_main), ShowSwitchStep);
            if (problem == null) return null;
            _givingUpServers = false;
            EncryptSecretsAgain(forService: true);
            return problem;
        }, T("The service could not be turned off."), "The service is off: BDS Manager starts again and runs the servers itself.", ServiceSwitch.StepsOff(RunningRuns.Count > 0, FirewallRules.IsAdministrator(), RunsAsService));
    }

    private IReadOnlyList<ServiceStep> _switchSteps = [];

    /// <summary>The window that shows how far it is, over the one of BDS Manager if that is on the screen.</summary>
    private void OpenSwitchWindow(string title, IReadOnlyList<ServiceStep> steps)
    {
        _switchSteps = steps;
        if (_stoppingWindow != null || !Visible || WindowState == FormWindowState.Minimized || IsDisposed) return;
        _stoppingWindow = new StoppingWindow(this, _appIcon, title, T("This can take a minute. BDS Manager closes and opens again by itself."), steps.Count);
        _stoppingWindow.Open();
    }

    private void ShowSwitchStep(ServiceStep step)
    {
        for (var i = 0; i < _switchSteps.Count; i++) if (_switchSteps[i] == step) _stoppingWindow?.Step(i, ServiceSwitch.TextOf(step));
    }

    private void EndSwitchWindow()
    {
        _stoppingWindow?.Done();
        _stoppingWindow = null;
    }

    private void EncryptSecretsAgain(bool forService)
    {
        ServiceSwitch.EncryptAgain(_main, forService);
        foreach (var run in _runs.Values) run.Settings = null; // read again
    }

    /// <summary>Stops the servers, makes the change, and starts BDS Manager again, which starts the servers that ran.</summary>
    /// <param name="change">What went wrong, "" if permission was refused, or null.</param>
    /// <param name="steps">What is done, for the window that shows how far it is.</param>
    /// <param name="start">Servers to start afterwards, although they don't run now.</param>
    private async Task StopForSwitchAsync(string action, Func<Task<string?>> change, string failed, string done, IReadOnlyList<ServiceStep> steps, List<string>? start = null)
    {
        var running = RunningRuns;
        var here = Here;
        string? problem;
        if (running.Count > 0)
        {
            _main.StartAfterUpdate = [.. running.Select(r => r.Instance!.Name)]; // before they stop: also right if this is cut off
            SaveSettings();
            if (!await StopAllAsync(action, begins: () => { OpenSwitchWindow(action, steps); ShowSwitchStep(ServiceStep.Servers); }))
            {
                _main.StartAfterUpdate = [];
                SaveSettings();
                return;
            }
        }
        OpenSwitchWindow(action, steps); // unless the servers were stopped in it
        For(here, () => SetBusy(true, action));
        try { problem = await change(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException) { problem = ex.Message; }
        For(here, () => SetBusy(false));
        if (problem != null) EndSwitchWindow();
        if (problem == null)
        {
            ShowSwitchStep(ServiceStep.Open);
            Log(done);
            if (start is { Count: > 0 })
            {
                _main.StartAfterUpdate = [.. _main.StartAfterUpdate.Union(start, StringComparer.OrdinalIgnoreCase)];
                SaveSettings();
            }
            await SendLastDiscordAsync();
            _serviceBye = ServiceMessage.ByeUpdating;
            List<string> arguments = [];
            if (running.Count > 0) arguments.Add(AppUpdate.StartServerArgument);
            if (!Visible) arguments.Add("--minimized");
            else if (_stoppingWindow != null) arguments.AddRange([ServiceStart.OpeningArgument, StoppingWindow.Place(this, steps.Count)]);
            ServiceStart.StartAgain(arguments);
            CloseLeaving();
            return;
        }
        _main.StartAfterUpdate = [];
        SaveSettings();
        if (_service is { Connected: false }) // it stopped, but could not be taken away
        {
            _givingUpServers = false;
            ServiceLost();
            return;
        }
        foreach (var run in running.Where(r => !r.Server.IsRunning)) For(run, () => StartServer(interactive: false));
        if (problem == "") Log($"{failed} Windows was not given permission.");
        else
        {
            Log($"{failed} {problem}");
            Error(failed + "\n\n" + problem);
        }
    }

    // ───────────────────────────── Looking after the service ─────────────────────────────

    /// <summary>Stops the servers safely and starts the service again, with the servers that ran.</summary>
    private async Task RestartServiceAsync()
    {
        if (!RunsAsService || _serviceSwitching) return;
        if (AnyBusy) { Info(T("Please wait for the current download, install or backup to finish first.")); return; }
        if (RunningRuns.Count > 0 && RunningRuns.All(r => r.Players.OnlineCount == 0) // with players online, stopping asks anyway
            && !Prompt.YesNo(this, T("The servers that are running are stopped safely and started again."), TaskDialogIcon.Information, T("Restart the service?"))) return;
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return;
        var running = RunningRuns;
        _serviceSwitching = true;
        try
        {
            _main.StartAfterUpdate = [.. running.Select(r => r.Instance!.Name)];
            SaveSettings();
            if (!await StopAllAsync(T("Restarting the service")))
            {
                _main.StartAfterUpdate = [];
                SaveSettings();
                return;
            }
            Log("Restarting the service.");
            await SendLastDiscordAsync();
            _serviceBye = ServiceMessage.ByeUpdating;
            List<string> arguments = [ServiceStart.RestartArgument];
            if (!Visible) arguments.Add("--minimized");
            ServiceStart.StartAgain(arguments);
            CloseLeaving();
        }
        finally { _serviceSwitching = false; }
    }

    /// <summary>After an update of BDS Manager: puts the files of the service of this version in place, for the next time it starts.</summary>
    private async Task RenewServiceFilesAsync()
    {
        if (await Task.Run(ServiceStart.Unpack) > 0) Log("A new version of the service is ready. It is used the next time the service starts.");
        if (IsDisposed || _exiting) return;
        var there = await Task.Run(ServiceFileVersion);
        _serviceNewer = there != null && _service!.ServiceVersion.Length > 0 && there != _service.ServiceVersion;
        ShowService();
    }

    private static string? ServiceFileVersion()
    {
        try { return FileVersionInfo.GetVersionInfo(ServiceSetup.ExePath) is { FileMajorPart: var a, FileMinorPart: var b, FileBuildPart: var c } ? $"{a}.{b}.{c}" : null; }
        catch (FileNotFoundException) { return null; }
    }

    /// <summary>A folder that was chosen while the service is on, such as for backups, may not be one its account can use.</summary>
    private void CheckServiceFolders()
    {
        if (!RunsAsService || ServiceSetup.Installed() is not { } service) return;
        var folders = ServiceSwitch.FoldersOf(_main);
        _ = Task.Run(() =>
        {
            var account = ServiceNames.Sid(service.Name);
            var not = ServiceSetup.NotAllowed(folders, account);
            if (not.Count > 0 && !ServiceLink.Headless)
            {
                try // the owner of a folder may allow it without being asked
                {
                    ServiceSetup.LetUse(not.Where(f => !ServiceSetup.OnNetwork(f)), account);
                    not = ServiceSetup.NotAllowed(folders, account);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            }
            RunOnUi(() =>
            {
                if (not.Count > 0 && !_serviceAllowButton.Visible) Log($"The service can't change this folder, so what is kept there only works while BDS Manager is open: {string.Join(", ", not)}");
                _serviceAllowButton.Visible = not.Count > 0 && !not.All(ServiceSetup.OnNetwork);
            });
        });
    }

    private async Task AllowServiceFoldersAsync()
    {
        var folders = ServiceSwitch.FoldersOf(_main).Where(f => !ServiceSetup.OnNetwork(f)).ToList();
        var not = await Task.Run(() => ServiceSetup.NotAllowed(folders, ServiceNames.Sid(ServiceSetup.Name)));
        var problem = not.Count == 0 ? null : await ServiceSetup.AllowAsync(not);
        if (problem is { Length: > 0 }) Error(T($"The service could not be allowed to use the folder.\n\n{problem}"));
        CheckServiceFolders();
    }
}
