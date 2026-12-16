namespace BdsManager;

// Importing a world of Minecraft Preview: it needs the Preview version of the server, which is set up in a folder of its
// own. BDS Manager then uses that folder, and the world is imported there.
public sealed partial class MainForm
{
    private enum PreviewChoice { Cancel, ImportHere, OtherServer }

    private bool ServerIsPreview => PreviewServers.Contains(_settings.PreviewServers, ServerDirectory);

    /// <summary>The installed version as shown everywhere: a Preview version always says so. Null if it isn't known.</summary>
    private string? InstalledText => _settings.InstalledVersion is { Length: > 0 } version && ServerIsPreview ? $"{version} (Preview)" : _settings.InstalledVersion;

    /// <summary>A server BDS Manager didn't set up that is newer than the latest full release: most likely a Preview version.</summary>
    private bool LooksLikePreview =>
        !ServerIsPreview && _latest is { Preview: false } latest && Version.TryParse(_settings.InstalledVersion, out var installed) && installed > latest.Version;

    /// <summary>Remembers whether the server in a folder is a Preview server: that decides its updates and where its backups are.</summary>
    private void SetPreviewServer(string folder, bool preview)
    {
        _settings.PreviewServers = PreviewServers.With(_settings.PreviewServers, folder, preview);
        SaveSettings();
    }

    /// <summary>Asks whether a server newer than the latest full release is a Preview server. It isn't assumed: a release can also be withdrawn.</summary>
    private bool ConfirmLooksLikePreview()
    {
        if (ServerDirectory is not { } dir ||
            !Prompt.YesNo(this, T($"It has version {_settings.InstalledVersion}, which is newer than the latest official release, {_latest?.VersionText}.") + "\n\n" +
                                T("If it is a Preview server, BDS Manager updates it with Preview versions and keeps its backups apart from those of the official release."),
                TaskDialogIcon.Information, T("Is this a Preview server?"))) return false;
        SetPreviewServer(dir, true);
        UseServerFolder(dir); // its own updates and backups
        return true;
    }

    /// <summary>A Preview server set up earlier, if it is still there.</summary>
    private string? ExistingPreviewServer =>
        _settings.PreviewServers.LastOrDefault(f => File.Exists(Path.Combine(f, ServerInstaller.ServerExe)));

    /// <summary>Says that a world of Minecraft Preview needs the Preview version of the server, and offers to set it up.</summary>
    private PreviewChoice AskPreviewWorld(WorldArchive world)
    {
        var existing = ExistingPreviewServer;
        var setUp = new TaskDialogButton(existing != null ? T("Use My Preview Server") : T("Set Up Preview Server…"));
        var import = new TaskDialogButton(T("Import Anyway"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"\"{world.Name}\" is a Minecraft Preview world"),
            Text = (world.OpenedWith is { } opened ? T($"It was last opened with Minecraft Preview {opened.Version}.") + " " : "") +
                   T("Worlds from Minecraft Preview (beta) don't work with the full release of Minecraft or its server.") + "\n\n" +
                   (existing != null
                       ? T($"You already have a Preview server in this folder:\n{existing}") + "\n\n" +
                         T("BDS Manager can switch to it and import the world there. Your current server is stopped first if it's running, and stays as it is.")
                       : T("To load this world, you need the Preview version of the Bedrock Dedicated Server. BDS Manager can download it from minecraft.net, " +
                           "set it up in a new folder and import the world there. Your current server stays as it is.")) + "\n\n" +
                   T("Players need Minecraft Preview to join that server."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { setUp, import, TaskDialogButton.Cancel },
            DefaultButton = setUp,
            AllowCancel = true,
        });
        return answer == setUp ? PreviewChoice.OtherServer : answer == import ? PreviewChoice.ImportHere : PreviewChoice.Cancel;
    }

    /// <summary>
    /// Switches to the Preview server, after setting it up if there is none yet. It is downloaded before anything
    /// is stopped or changed, and if installing it fails, BDS Manager goes back to the server it had. True if it is ready.
    /// </summary>
    private async Task<bool> UsePreviewServerAsync(string worldName)
    {
        if (_busy || ServerDirectory is not { } old) return false;
        var folder = ExistingPreviewServer;
        var exists = folder != null;
        folder ??= AskPreviewFolder(old, worldName);
        if (folder == null) return false;
        if (!ConfirmPlayerChanges() || !await ConfirmNetworkChangesAsync()) return false;

        bool ready = false, switched = false, wasRunning = false;
        await RunUpdateOperationAsync(async () =>
        {
            ServerRelease? release = null;
            var zipPath = "";
            if (!exists)
            {
                SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
                release = await UpdateChecker.GetLatestAsync(Http, preview: true);
                zipPath = await DownloadReleaseAsync(release);
                Directory.CreateDirectory(folder); // fails here if it can't be written to, before the server is stopped
            }

            wasRunning = _server.IsRunning;
            if (!await EnsureServerStoppedAsync(old, T("Switching to the Preview server")))
            {
                Log("Switching to the Preview server cancelled: the server is still running.");
                SetStatus(T("Idle"));
                if (!exists && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                return;
            }
            SetPreviewServer(folder, true);
            switched = true;
            UseServerFolder(folder);
            if (release != null)
            {
                Log($"Setting up the Preview version of Bedrock Dedicated Server in {folder}…");
                _latest = release;
                await InstallPackageAsync(release, zipPath, folder);
            }
            ready = true;
            RefreshAll();
            if (release == null) return;
            await SetFirewallForNewServerAsync();
            await RunServerOnceAsync(T("Creating the server's files"));
            SetStatus(T($"Bedrock Dedicated Server {release.DisplayText} is set up."), percent: 100);
        });
        if (ready)
        {
            RefreshAll();
            return true;
        }
        if (switched)
        {
            if (!exists) SetPreviewServer(folder, false);
            UseServerFolder(old);
            Info(T($"The Preview server could not be set up. BDS Manager uses your server in this folder again:\n{old}"));
        }
        if (wasRunning && !_server.IsRunning) StartServer(interactive: false);
        return false;
    }

    /// <summary>Asks where the new Preview server goes: in a folder next to the current one, unless another name or place is chosen. Null if cancelled.</summary>
    private string? AskPreviewFolder(string current, string worldName)
    {
        var folder = PreviewServers.Suggest(current) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), PreviewServers.FolderName);
        var place = Path.GetDirectoryName(folder)!;
        var name = new PromptInput(T("Folder name:"), 100) { Text = Path.GetFileName(folder) };
        while (true)
        {
            var setUp = new TaskDialogButton(T("Download and Set Up"));
            var other = new TaskDialogButton(T("Browse…"));
            var answer = Prompt.Show(this, new TaskDialogPage
            {
                Heading = T("Set up a Preview server"),
                Text = T($"The Preview version of the Bedrock Dedicated Server is installed in a new folder, with the name below, in:\n{place}") + "\n\n" +
                       T($"BDS Manager then switches to the new server and shows the import of \"{worldName}\" again.") + "\n\n" +
                       T($"Your current server and its worlds aren't changed:\n{current}") + "\n" +
                       T("BDS Manager runs one server at a time, so the current one is stopped first if it's running. To go back to it, choose its folder with Browse… on the Server page.") + "\n\n" +
                       T("During the set-up, Windows asks whether Windows PowerShell may make changes. That is BDS Manager setting the Windows Firewall rules, so players can connect to the new server."),
                Icon = TaskDialogIcon.Information,
                Buttons = { setUp, other, TaskDialogButton.Cancel },
                DefaultButton = setUp,
                AllowCancel = true,
            }, name);
            if (answer == setUp)
            {
                name.Text = name.Text.Trim();
                try
                {
                    if (PreviewServers.Problem(place, name.Text, current) is not { } problem) return Path.Combine(place, name.Text);
                    Error(problem);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(ex.Message); }
                continue;
            }
            if (answer != other) return null;

            using var dialog = new FolderBrowserDialog
            {
                Description = T("Choose an empty folder for the Preview server, or where to create its folder"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = place,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) continue;
            try
            {
                // An empty folder, such as one just made in the dialog, is taken to be the server's own.
                var chosen = dialog.SelectedPath;
                if (Path.GetDirectoryName(chosen) is { } parent && !Directory.EnumerateFileSystemEntries(chosen).Any())
                    (place, name.Text) = (parent, Path.GetFileName(chosen));
                else place = chosen;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(ex.Message); }
        }
    }
}
