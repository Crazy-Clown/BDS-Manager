namespace BdsManager;

// Setting up a new server: when the chosen server folder has no Bedrock Dedicated Server in it (first launch, a new
// folder, or a folder deleted while BDS Manager was closed), download the latest version, install it, run it once
// quietly so it creates its own files, then offer to create a world.
public sealed partial class MainForm
{
    /// <summary>How long the quiet first run may take to report "Server started" (the first start creates a world).</summary>
    private static readonly TimeSpan FirstRunTimeout = TimeSpan.FromMinutes(3);

    private enum SetupChoice { Cancel, SetUp, Other }

    /// <summary>True when there is no server folder chosen, or it has no bedrock_server.exe.</summary>
    private bool ServerNeedsSetup =>
        ServerDirectory is not { } dir || !File.Exists(Path.Combine(dir, ServerInstaller.ServerExe));

    /// <summary>Asks whether to download and set up the server in <paramref name="folder"/>. Nothing is done here.</summary>
    private SetupChoice AskToSetUp(string folder, string heading, string intro, string? other)
    {
        var worlds = Path.Combine(folder, "worlds");
        var keeps = Directory.Exists(worlds) || ProtectedFiles.All.Any(f => File.Exists(Path.Combine(folder, f)))
            ? T("\n\nWorlds and settings files already in the folder are kept.")
            : "";
        // Worlds in the folder decide which version it gets; otherwise the user does.
        var wasPreview = PreviewServers.Contains(_settings.PreviewServers, folder);
        var release = new TaskDialogRadioButton(T("Official release (recommended)")) { Checked = !wasPreview };
        var preview = new TaskDialogRadioButton(T("Preview (beta): only for players with Minecraft Preview")) { Checked = wasPreview };
        var ask = LevelDat.ListWorlds(worlds).Count == 0;
        if (ask) keeps += T("\n\nWhich version do you want?");
        else if (wasPreview) keeps += T("\n\nThis folder is for a Preview server, so the Preview version is installed.");
        var setUp = new TaskDialogButton(T("Download and Set Up"));
        var otherButton = other == null ? null : new TaskDialogButton(other);
        var page = new TaskDialogPage
        {
            Heading = heading,
            Text = intro +
                   T("\n\n" +
                             "Download the latest Bedrock Dedicated Server from minecraft.net and set it up here?\n\n" +
                             "BDS Manager installs it, then starts it once in the background so it creates its settings and " +
                             "permission files, and stops it again as soon as it has started. It also sets the Windows Firewall rules for this " +
                             "folder's bedrock_server.exe (Windows asks for permission), so players can connect.") +
                   keeps,
            Icon = TaskDialogIcon.Information,
            Buttons = { setUp },
            DefaultButton = setUp,
            AllowCancel = true,
        };
        if (otherButton != null) page.Buttons.Add(otherButton);
        page.Buttons.Add(TaskDialogButton.Cancel);
        if (ask)
        {
            page.RadioButtons.Add(release);
            page.RadioButtons.Add(preview);
        }
        var choice = Prompt.Show(this, page);
        if (choice == setUp && ask) SetPreviewServer(folder, preview.Checked);
        return choice == setUp ? SetupChoice.SetUp : otherButton != null && choice == otherButton ? SetupChoice.Other : SetupChoice.Cancel;
    }

    /// <summary>At start-up with no usable server: welcome a new user, or explain that the server folder has gone.</summary>
    private async Task OfferSetupAtStartupAsync()
    {
        ShowMainWindow();
        await AskAboutMovedAsync();
        if (!ServerNeedsSetup)
        {
            await OfferFirewallForInstanceAsync();
            await CheckOpenedInstanceAsync();
            return;
        }
        if (ServerDirectory is not { } dir)
        {
            var create = new TaskDialogButton(T("New Instance…"));
            var open = new TaskDialogButton(T("Open Instance…")) { Tag = ButtonKind.Caution }; // as on the Server page
            var page = new TaskDialogPage
            {
                Heading = AllInstances.Count == 0 ? T("Welcome to BDS Manager") : T("No instance is open"),
                Text = T("Each Bedrock Dedicated Server you run with BDS Manager is an instance, with its own name, worlds, settings, permissions and backups.") + "\n\n" +
                       T("New Instance downloads a server from minecraft.net, the official release or the Preview version, and sets it up for you.") + "\n\n" +
                       T("Open Instance opens a server you already have on this PC."),
                Icon = TaskDialogIcon.Information,
                Buttons = { create, open, new TaskDialogButton(T("Later")) },
                DefaultButton = create,
                AllowCancel = true,
            };
            var answer = Prompt.Show(this, page);
            if (answer == create) await NewInstanceAsync();
            else if (answer == open) await OpenInstanceAsync();
            return;
        }

        // A folder on a drive that isn't there (an unplugged USB drive, say) must not be recreated somewhere else.
        var root = Path.GetPathRoot(dir);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Log($"The server folder {dir} is on a drive that isn't available.");
            Info(T($"The server folder is on a drive that isn't available right now:\n{dir}\n\n" +
                   $"Connect the drive and restart BDS Manager, or choose another instance or add one in Manage Instances."));
            return;
        }

        var gone = !Directory.Exists(dir);
        Log(gone ? $"The server folder {dir} no longer exists." : $"There is no {ServerInstaller.ServerExe} in {dir}.");
        switch (AskToSetUp(dir,
                    heading: gone ? T("The server folder no longer exists") : T("Bedrock Dedicated Server isn't installed"),
                    intro: gone
                        ? T($"This server folder was deleted or moved while BDS Manager was closed:\n{dir}")
                        : T($"There is no {ServerInstaller.ServerExe} in the server folder:\n{dir}"),
                    other: T("Open Another Instance…")))
        {
            case SetupChoice.SetUp:
                await SetUpServerAsync();
                break;
            case SetupChoice.Other:
                await OpenInstanceAsync();
                break;
        }
    }

    /// <summary>
    /// Downloads and installs the latest server into the server folder, runs it once quietly so it creates its files,
    /// then tells the user it's ready, with a button to create a new world.
    /// </summary>
    private async Task SetUpServerAsync()
    {
        ServerRelease? installed = null;
        var started = false;
        await RunUpdateOperationAsync(async () =>
        {
            var dir = ServerDirectory!;
            Directory.CreateDirectory(dir);
            var isNew = !File.Exists(Path.Combine(dir, ServerProperties.FileName));
            Log($"Setting up Bedrock Dedicated Server in {dir}…");

            SetStatus(T("Checking minecraft.net for the latest version…"), marquee: true);
            var release = await LookUpReleaseAsync(ServerIsPreview, SharedAnswer);
            _latest = release;
            RefreshVersions();

            var zipPath = await DownloadReleaseAsync(release);
            // Nothing is overwritten: settings files already in the folder are kept, missing ones come from the package.
            await InstallPackageAsync(release, zipPath, dir);
            installed = release;
            if (isNew && Here.Instance is { } made) await SetUpNetworkAsync(made);
            else SetMissingPorts();
            RefreshAll();

            // The firewall rules follow the new bedrock_server.exe. Set before its first run, so Windows doesn't ask about it.
            await SetFirewallForNewServerAsync();

            started = await RunServerOnceAsync(T("Creating the server's files"));
        });
        if (installed == null) return;

        RefreshAll();
        SetStatus(T($"Bedrock Dedicated Server {installed.DisplayText} is set up."), percent: 100);
        await ShowSetupCompleteAsync(installed, started);
    }

    /// <summary>The "installed and ready" message, with buttons to create a new world or start the server.</summary>
    private async Task ShowSetupCompleteAsync(ServerRelease release, bool started)
    {
        var dir = ServerDirectory!;
        string? level = null;
        if (PropertiesPath is { } path && File.Exists(path))
        {
            try { ServerProperties.Read(path).TryGetValue(ServerProperties.LevelName, out level); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        var createWorld = new TaskDialogButton(T("Create New World…"));
        var start = new TaskDialogButton(T("Start Server"));
        var page = new TaskDialogPage
        {
            Heading = T($"Bedrock Dedicated Server {release.DisplayText} is installed and ready"),
            Text = T($"The server is set up in:\n{dir}\n\n") +
                   (started
                       ? T("It was started once in the background to create its settings and permission files, then stopped.") +
                         (string.IsNullOrEmpty(level) ? "" : T($" It also created the default world \"{level}\"."))
                       : T("It couldn't be started in the background, so it will create its remaining files the first time it starts. " +
                           "The Console page has the details.")) +
                   T("\n\nCreate a new world with your own settings now? You can also do this later with New World… on the Worlds page."),
            Icon = TaskDialogIcon.ShieldSuccessGreenBar,
            Buttons = { createWorld, start, TaskDialogButton.Close },
            DefaultButton = createWorld,
            AllowCancel = true,
        };
        var choice = Prompt.Show(this, page);
        if (choice == createWorld)
        {
            if (_worldsTab != null) _tabs.SelectedTab = _worldsTab;
            await CreateNewWorldAsync(afterSetUp: true);
        }
        else if (choice == start)
        {
            StartServer();
        }
    }

    /// <summary>
    /// After a new world is set in server.properties from the set-up message: starts the server quietly once so it
    /// creates the world, then asks whether to start the server.
    /// </summary>
    private async Task CreateWorldQuietlyAsync(string name)
    {
        SetBusy(true);
        bool started;
        try
        {
            started = await RunServerOnceAsync(T($"Creating the world \"{name}\""));
        }
        finally
        {
            SetBusy(false);
        }
        RefreshAll();

        var created = ServerDirectory is { } dir && Directory.Exists(Path.Combine(dir, "worlds", name));
        if (Ask((created
                    ? T($"The world \"{name}\" has been created with your settings.")
                    : T($"\"{name}\" is set in {ServerProperties.FileName}; the server creates the world the first time it starts.")) +
                T("\n\nStart the server now?")) == DialogResult.Yes)
            StartServer();
        else if (!started)
            Log($"The server could not be started in the background; \"{name}\" will be created when you start it.");
    }

    /// <summary>
    /// Starts the server without any prompts, waits until it reports "Server started", then stops it straight away.
    /// Used to let a new server, or a new world, create its files. True if it started successfully.
    /// </summary>
    private async Task<bool> RunServerOnceAsync(string purpose)
    {
        if (ServerDirectory is not { } dir || !File.Exists(Path.Combine(dir, ServerInstaller.ServerExe))) return false;
        if (_server.IsRunning || HasExternalServer())
        {
            Log($"{purpose}: skipped, because the server is already running.");
            return false;
        }

        if (!await NetworkReadyForFirstRunAsync(Path.Combine(dir, ServerInstaller.ServerExe)))
        {
            LogNetwork($"{purpose}: skipped, because the server could be reached on the wrong network. It only uses {ChosenAdapterName}.");
            return false;
        }

        var startedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLine(string line)
        {
            if (line.Contains("Server started", StringComparison.OrdinalIgnoreCase)) startedSignal.TrySetResult(true);
        }
        void OnExit(int code) => startedSignal.TrySetResult(false);

        _server.OutputReceived += OnLine;
        _server.Exited += OnExit;
        _runningOnce = true;
        try
        {
            SetStatus(T($"{purpose}: starting the server in the background…"), marquee: true);
            try
            {
                ResetServerProblems();
                _server.Start(dir);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log($"{purpose}: the server could not be started: {ex.Message}");
                return false;
            }
            Log($"{purpose}: server started in the background (process {_server.ProcessId}); it will be stopped once it is up.");
            RefreshServerState();

            var finished = await Task.WhenAny(startedSignal.Task, Task.Delay(FirstRunTimeout));
            var ok = finished == startedSignal.Task && startedSignal.Task.Result;
            Log(ok
                ? $"{purpose}: the server started successfully. Stopping it…"
                : $"{purpose}: the server did not report a successful start within {FirstRunTimeout.TotalMinutes:N0} minutes.");

            SetStatus(T($"{purpose}: stopping the server…"), marquee: true);
            if (_server.IsRunning && !await _server.StopAsync(StopTimeout))
            {
                _server.Kill();
                Log($"{purpose}: the server did not stop in time and was closed.");
            }
            if (ok) Log($"{purpose}: done.");
            return ok;
        }
        finally
        {
            _server.OutputReceived -= OnLine;
            _server.Exited -= OnExit;
            _runningOnce = false;
            RefreshServerState();
        }
    }
}
