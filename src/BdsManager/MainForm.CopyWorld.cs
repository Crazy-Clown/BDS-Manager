namespace BdsManager;

/// <summary>Copy World: the New World window, filled in from the selected world, which copies it under a new name.</summary>
public sealed partial class MainForm
{
    /// <summary>Opens Copy World for the selected world. If the server has it open, it says first that the server is stopped for the copy.</summary>
    private void CopySelectedWorld()
    {
        if (Occupied || _startChecking || SelectedWorld is not { Exists: true } source) return;
        if (ServerDirectory is not { } dir || PropertiesPath is not { } propertiesPath || !File.Exists(propertiesPath)) return;
        if (!ConfirmPlayerChanges()) return;

        Dictionary<string, string> current;
        try { current = ServerProperties.Read(propertiesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(T($"Could not read {ServerProperties.FileName}.\n\n{ex.Message}"));
            return;
        }
        var worldsDir = Path.Combine(dir, "worlds");
        var folder = Path.Combine(worldsDir, source.Name);
        var run = Here;
        var colour = run.Instance is { } instance ? InstanceColours.Of(instance) : Ore.Green;

        // Open on the server: a clean copy needs the world closed, so the server is stopped first.
        var inUse = source.Name.Equals(RunningWorldName(), StringComparison.OrdinalIgnoreCase) || source.Active && HasExternalServer();
        if (inUse)
        {
            var go = new TaskDialogButton(T("Continue"));
            var online = _players.OnlineNames.Count;
            var page = new TaskDialogPage
            {
                Caption = T("Copy World"),
                Heading = T($"\"{source.Name}\" is running"),
                Text = T("For a clean copy that works, the world has to be closed and the server shut down first. The server is stopped when you click Copy World in the next window. It stays stopped after the copy: start it again yourself when the copy is done.") +
                       (online > 0 ? "\n\n" + (online == 1 ? T("1 player is online and will be disconnected.") : T($"{online} players are online and will be disconnected.")) : ""),
                Icon = TaskDialogIcon.Warning,
                Buttons = { go, TaskDialogButton.Cancel },
                DefaultButton = go,
                AllowCancel = true,
            };
            if (Prompt.Show(this, page, about: (HereName, colour), bold: source.Name) != go) return;
        }

        // The settings of the world copied: those in use if it is the active world, else those noted for it, else its level.dat's.
        var values = new Dictionary<string, string>(current);
        IReadOnlyDictionary<string, string>? own = source.Active ? null : WorldSettings.Recall(_settings.WorldSettings, folder);
        if (own == null && !source.Active)
        {
            try
            {
                using var stream = File.OpenRead(Path.Combine(folder, "level.dat"));
                own = WorldImport.Gameplay(LevelDat.ReadValues(stream));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException)
            {
                Log($"The settings of \"{source.Name}\" could not be read from level.dat: {ex.Message}");
            }
        }
        if (own != null)
            foreach (var (key, value) in WorldSettings.Pick(own)) values[key] = value;
        var seed = LevelDat.TryReadSeed(folder)?.ToString() ?? (source.Active ? current.GetValueOrDefault(ServerProperties.LevelSeed, "") : "");

        List<string> taken = [.. NewWorlds.Names(_settings.NewWorlds, worldsDir)];
        if (current.TryGetValue(ServerProperties.LevelName, out var activeName) && !string.IsNullOrEmpty(activeName)) taken.Add(activeName);
        IReadOnlyList<string> listed = [];
        var permitted = 0;
        try
        {
            listed = [.. PlayerLists.ReadAllowlist(Path.Combine(dir, PlayerLists.AllowlistFile)).Select(p => p.Name)];
            permitted = PlayerLists.ReadPermissions(Path.Combine(dir, PlayerLists.PermissionsFile)).Count +
                        WaitingPermissions.Get(_settings.WaitingPermissions, dir).Values.Count(l => l != WaitingPermissions.ListedOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"The allowlist or permissions could not be read: {ex.Message}");
        }

        var facts = new NewWorldFacts(HereName, colour, worldsDir, taken, values, false, _server.IsRunning || HasExternalServer(), _settings.PlayersPerWorld, listed, permitted, null)
        {
            Copy = new WorldCopySource(source.Name, folder, seed, inUse),
        };
        NewWorldWindow window = null!;
        using (window = TitleStrip.OnTopOf(new NewWorldWindow(facts, _appIcon) { Run = plan => ForAsync(run, () => CopyWorldAsync(plan, window, facts)) }, OreIcons.Worlds))
        {
            window.ShowDialog(this);
        }
    }

    /// <summary>Does what was chosen in the Copy World window, which shows each step and what came of it.</summary>
    private async Task CopyWorldAsync(NewWorldPlan plan, NewWorldWindow window, NewWorldFacts facts)
    {
        var source = facts.Copy!;
        if (Here is { Backup: { } backup } waiting)
        {
            window.Begin(source.InUse ? NewWorldStage.Stop : NewWorldStage.List, T($"Waiting for the backup of \"{backup.World}\" to finish…"));
            while (waiting.Backup != null)
            {
                await Task.Delay(250);
                if (_exiting || IsDisposed || window.IsDisposed) return;
            }
        }
        if (_busy || _startChecking || ServerDirectory is not { } dir)
        {
            window.ShowChoices();
            Info(T("Please wait for the current task to finish."));
            return;
        }
        var name = plan.Name;
        var stopped = false; // for the copy
        SetBusy(true, "Copy world");
        try
        {
            if (source.InUse && (_server.IsRunning || HasExternalServer()))
            {
                window.Begin(NewWorldStage.Stop, T("Stopping the server…"));
                if (!await EnsureServerStoppedAsync(dir, T($"Copying \"{source.Name}\""), [.. _players.OnlineNames]))
                {
                    Log($"Copying \"{source.Name}\" cancelled: the server is still running.");
                    window.ShowChoices();
                    return;
                }
                stopped = true;
                window.End(NewWorldStage.Stop, T("The server is stopped"));
            }
            else if (source.InUse) window.End(NewWorldStage.Stop, T("The server is stopped"));

            window.Begin(NewWorldStage.List, T($"Copying \"{source.Name}\"…"));
            Log($"Copying the world \"{source.Name}\" to \"{name}\"…");
            var progress = new Progress<BackupProgress>(p => { if (window.Working) window.Status(T($"Copying \"{source.Name}\""), p.Percent); });
            var folder = await Task.Run(() => WorldCopies.Copy(source.Folder, name, progress));
            WorldSettings.Remember(_settings.WorldSettings, folder, plan.Settings);
            WorldPlayers.Remove(_settings.WorldPlayers, folder); // of an earlier world with this name
            WorldPlayers.Remove(_settings.WorldJoined, folder);
            ImportedWorlds.Remove(_settings.ImportedWorlds, folder);
            SaveSettings();
            Log($"Copied \"{source.Name}\" to \"{name}\".");
            window.End(NewWorldStage.List, T($"\"{name}\" is a copy of \"{source.Name}\""));

            AddPlayersOfNewWorld(plan, window, dir, folder);
            RefreshWorldList(select: name);

            if (plan.Use == NewWorldUse.ListOnly)
            {
                window.Begin(NewWorldStage.Load);
                window.End(NewWorldStage.Load);
                // A server stopped for the copy stays stopped: start it again when you want, with either world.
                window.Succeed(T($"\"{name}\" is in the list"), stopped ? T("The server was stopped for the copy and stays stopped. Start it again yourself on the Server page. To play the copy, load it on the Worlds page first.")
                    : T("Load it on the Worlds page when you want to play it."));
                return;
            }

            var notLoaded = T($"\"{name}\" is in the list, but not loaded");
            if (_server.IsRunning || HasExternalServer())
            {
                window.Begin(NewWorldStage.Stop, T("Prepping the server…"));
                if (!await EnsureServerStoppedAsync(dir, T($"Switching to \"{name}\""), [.. _players.OnlineNames]))
                {
                    Log("World switch cancelled: the server is still running.");
                    window.Fail(notLoaded, T("The server is still running. You can load the world on the Worlds page later."));
                    return;
                }
                window.End(NewWorldStage.Stop);
            }

            window.Begin(NewWorldStage.Load, T("Loading the world…"));
            string? problem = null;
            if (!await LoadWorldAsync(name, quiet: true, failed: p => problem = p))
            {
                window.Fail(notLoaded, problem ?? T("You can load the world on the Worlds page later."));
                return;
            }
            window.End(NewWorldStage.Load, T("Its settings are in use"));

            window.Begin(NewWorldStage.Start, T("Starting the server…"));
            if (await StartAndWaitAsync())
            {
                window.End(NewWorldStage.Start, T("The server is running"));
                window.Succeed(T($"\"{name}\" is ready to play"), T("The server is running with the copy."));
            }
            else window.Fail(T($"\"{name}\" is loaded, but the server did not start"), T("The Console page says why."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            Log($"Copying the world \"{source.Name}\" to \"{name}\" failed: {ex.Message}");
            window.Fail(T($"\"{name}\" could not be made"), ex.Message);
        }
        finally
        {
            SetBusy(false);
            RefreshAll();
            SetStatus(T("Idle"));
        }
    }
}
