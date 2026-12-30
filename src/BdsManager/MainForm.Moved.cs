namespace BdsManager;

// BDS Manager was copied to another folder, such as by moving it to another drive, and the old one is still there.
public sealed partial class MainForm
{
    /// <summary>At start-up, before the servers: offers to use the servers that came along instead of the ones in the old folder.</summary>
    private async Task OfferServersHereAsync()
    {
        if (await Task.Run(() => AppMove.Find([.. EveryInstance], ServiceSetup.AppFolder, _main.UsesServersOf)) is not { } found) return;
        var (old, servers) = found;
        var (here, kept) = (ServiceSetup.AppFolder, Path.Combine(AppSettings.AppDataDirectory, "replaced-servers"));
        Log($"BDS Manager was copied from {old}, and still uses the servers there: {string.Join(", ", servers.Select(s => s.Instance.Name))}.");
        if (ServiceLink.Headless) return; // asked when BDS Manager is opened
        ShowMainWindow();

        var lines = servers.Select(s =>
        {
            var (name, before, now) = (s.Instance.Name, s.Before.ToLocalTime().ToString("g"), s.Now.ToLocalTime().ToString("g"));
            return s.OldIsNewer ? T($"• {name}: the old folder is newer ({before}, here {now}), so it is copied here first.") : T($"• {name}: the files here are up to date.");
        });
        var use = new TaskDialogButton(T("Use the Servers Here"));
        var keep = new TaskDialogButton(T("Keep Using the Old Folder"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T("Was BDS Manager moved here?"),
            Text = T($"BDS Manager is in {here} now, but it still uses the servers in the old folder:\n{old}") + "\n\n" + string.Join("\n", lines) + "\n\n" +
                   T("Servers that are running are stopped safely first. Nothing in the old folder is deleted."),
            Icon = TaskDialogIcon.Information,
            Buttons = { use, keep },
            DefaultButton = use,
            AllowCancel = true,
        }, general: true);
        if (answer == keep)
        {
            _main.UsesServersOf = [.. _main.UsesServersOf, old];
            SaveSettings();
        }
        if (answer != use) return;

        // Its service first: it may be running these servers, and would start them again with Windows.
        if (ServiceSetup.Others().FirstOrDefault(o => Instances.Same(o.AppFolder, old)) is { } service && AskToRemoveService(service, remove: true) is var remove)
        {
            if (remove == null) return;
            if (remove == true)
            {
                SetBusy(true, "Removing the service of the old folder");
                string? problem;
                var title = T("Removing the service of the old folder");
                using (var window = new StoppingWindow(this, _appIcon, title, title, T("Removing it stops its servers safely. The files in that folder stay.")))
                {
                    window.Open();
                    problem = await ServiceSetup.RemoveOtherAsync(service.Name);
                }
                SetBusy(false);
                if (problem == "") { Log("The service of the old folder was not removed: Windows was not given permission."); return; }
                if (problem != null)
                {
                    Log($"The service of the old folder could not be removed: {problem}");
                    Error(T($"The service of the old folder could not be removed.\n\n{problem}"));
                    return;
                }
                Log($"Removed the service of the old folder ({service.Name}, {service.AppFolder}).");
            }
        }

        var start = new List<InstanceRun>();
        var done = 0;
        foreach (var server in servers)
        {
            var run = RunOf(server.Instance);
            var ran = run.Server.IsRunning;
            if (!await ForAsync(run, () => UseServerHereAsync(server, kept))) { if (ran && !run.Server.IsRunning) start.Add(run); break; }
            done++;
            if (ran) start.Add(RunOf(server.Instance));
        }
        if (_exiting || IsDisposed) return;
        foreach (var run in start.Where(r => !r.Server.IsRunning)) For(run, () => StartServer(interactive: false));
        if (done == servers.Count)
            Info(T($"BDS Manager uses the servers here now. The old folder isn't used any more:\n{old}\n\nYou can delete it yourself once you have checked that your worlds are here.") +
                (Directory.Exists(kept) ? "\n\n" + T($"What was replaced here is kept in:\n{kept}") : ""));
    }

    private async Task<bool> UseServerHereAsync(CopiedServer server, string aside)
    {
        var (instance, from) = (server.Instance, server.Instance.Folder);
        var name = instance.Name;
        if (_busy) return false;
        if (_server.IsRunning && !await StopServerAsync(T("Using the servers here"))) return false;
        if (!await StopExternalServersAsync(from, forInstall: false)) return false;
        server = server with { Before = await Task.Run(() => AppMove.LastChange(from)) }; // stopping it saved its world
        if (server.OldIsNewer)
        {
            using var cancel = new CancellationTokenSource();
            using var window = new BackupProgressForm(T($"Copying \"{name}\""), T("Preparing the copy…"), T("The old folder stays as it is."), _appIcon, cancel.Cancel, instance: (name, InstanceColours.Of(instance)));
            string? problem = null;
            SetBusy(true, "Copy the server from the old folder");
            window.ShowOver(this);
            try
            {
                var kept = await Task.Run(() => AppMove.BringOver(server, aside, window, cancel.Token));
                Log($"Copied the server of \"{name}\" from {from} to {server.Here}. The one that was there is in {kept}.");
            }
            catch (OperationCanceledException) { problem = ""; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }
            window.Finish();
            SetBusy(false);
            if (problem != null)
            {
                Log(problem == "" ? $"Copying \"{name}\" was cancelled. It is still used in {from}." : $"Copying \"{name}\" failed: {problem}. It is still used in {from}.");
                if (problem != "") Error(T($"\"{name}\" could not be copied, and is still used in the old folder.\n\n{problem}"));
                return false;
            }
        }
        await RelocateInstanceAsync(instance, server.Here);
        return Instances.Same(instance.Folder, server.Here);
    }

    /// <summary>Asks about the service of another folder.</summary>
    /// <param name="remove">Removing it is what is suggested.</param>
    /// <returns>Null: neither, and what was begun is not gone on with.</returns>
    private bool? AskToRemoveService(OtherService service, bool remove)
    {
        var folder = service.AppFolder;
        var yes = new TaskDialogButton(T("Remove the Old Service")) { ShowShieldIcon = !FirewallRules.IsAdministrator() };
        var no = new TaskDialogButton(T("Keep It"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T("Remove the service of the other folder?"),
            Text = T($"There is also a BDS Manager service for this folder:\n{folder}") + "\n\n" +
                   T("If BDS Manager was moved from there, that service isn't needed any more. Both start with Windows, and could use the same worlds at the same time.") + "\n\n" +
                   T("Removing it stops its servers safely. The files in that folder stay."),
            Icon = TaskDialogIcon.Information,
            Buttons = { yes, no },
            DefaultButton = remove ? yes : no,
            AllowCancel = true,
        }, general: true);
        return answer == yes ? true : answer == no ? false : null;
    }

    /// <summary>For turning the service on and repairing it: the services of other folders the user wants removed with it. Null if cancelled.</summary>
    private List<string>? AskAboutOtherServices()
    {
        List<string> remove = [];
        foreach (var service in ServiceSetup.Others())
        {
            if (AskToRemoveService(service, remove: false) is not { } gone) return null;
            if (gone) remove.Add(service.Name);
        }
        return remove;
    }
}
