using System.Globalization;

namespace BdsManager;

// Worlds page: importing worlds, and keeping the list up to date by itself.
public sealed partial class MainForm
{
    // ───────────────────────────── Always up to date ─────────────────────────────

    private readonly System.Windows.Forms.Timer _worldsTimer = new() { Interval = 2000 };
    private string _worldsSeen = "", _backupsSeen = "";

    /// <summary>
    /// While the Worlds page is shown, looks every two seconds whether a world or backup was added, removed or changed,
    /// and fills the list again only then. Looking (rather than being told by Windows) also works on network drives,
    /// and never keeps the folder in use.
    /// </summary>
    private void KeepWorldsFresh(OrePage page)
    {
        _worldsTimer.Tick += (_, _) =>
        {
            if (Visible && WindowState != FormWindowState.Minimized && _tabs.SelectedTab == page) RefreshChangedWorlds();
        };
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedTab != page) return;
            OfferLocalWorlds(); // Minecraft may have been installed or removed meanwhile
            RefreshChangedWorlds();
        };
        OfferLocalWorlds();
        _worldsTimer.Start();
        Disposed += (_, _) => _worldsTimer.Dispose();
    }

    /// <summary>Shows Import Local World only on a PC that has Minecraft.</summary>
    private void OfferLocalWorlds() =>
        _importLocalButton.Visible = _menuImportLocal.Visible = _menuImportLocalHere.Visible = LocalWorlds.IsMinecraftInstalled();

    private void RefreshChangedWorlds()
    {
        // Not while something is being done with the worlds, or while the user is choosing from a menu.
        if (_busy || _worldMenu.Visible || _worldListMenu.Visible || MouseButtons != MouseButtons.None) return;
        if (BackupsStamp() != _backupsSeen) RefreshBackupList(); // also refreshes the world list
        if (WorldsStamp() != _worldsSeen) RefreshWorld();
    }

    /// <summary>Changes when a world is added, removed, created or saved, or when another world is the active one.</summary>
    private string WorldsStamp()
    {
        try
        {
            if (WorldsDirectory is not { } worlds || PropertiesPath is not { } properties) return "";
            var folders = Directory.Exists(worlds) ? Directory.GetDirectories(worlds).Where(d => !Path.GetFileName(d).StartsWith('.')) : [];
            return string.Join('|', folders.Select(d =>
                $"{d}*{File.GetLastWriteTimeUtc(Path.Combine(d, "level.dat")).Ticks}*{Directory.GetCreationTimeUtc(d).Ticks}*{Directory.Exists(Path.Combine(d, "db"))}")
                .Prepend($"{properties}*{File.GetLastWriteTimeUtc(properties).Ticks}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _worldsSeen; // try again next time
        }
    }

    /// <summary>Changes when a backup is added or removed.</summary>
    private string BackupsStamp()
    {
        try
        {
            if (BackupRoot is not { } root || !Directory.Exists(root)) return "";
            return string.Join('|', Directory.GetDirectories(root).Where(d => !Path.GetFileName(d).StartsWith('.')).Prepend(root)
                .Select(d => $"{d}*{Directory.GetLastWriteTimeUtc(d).Ticks}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _backupsSeen;
        }
    }

    // ───────────────────────────── Import World ─────────────────────────────

    private string? _importWorldFrom; // the folder a world was last imported from

    private async Task ImportWorldAsync()
    {
        if (_busy || ServerDirectory is null) return;
        string file;
        using (var dialog = new OpenFileDialog
        {
            Title = T("Choose a world to import"),
            Filter = T("Minecraft worlds (*.mcworld;*.zip)|*.mcworld;*.zip|All files (*.*)|*.*"),
            CheckFileExists = true,
            InitialDirectory = _importWorldFrom ?? "",
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            file = dialog.FileName;
        }
        _importWorldFrom = Path.GetDirectoryName(file);
        await ImportWorldAsync(file, Path.GetFileName(file), local: false);
    }

    /// <summary>Lists the worlds Minecraft has on this PC and imports the one chosen.</summary>
    private async Task ImportLocalWorldAsync()
    {
        if (_busy || ServerDirectory is null) return;
        IReadOnlyList<LocalWorld> found = [];
        SetBusy(true);
        UseWaitCursor = true;
        try { found = await Task.Run(() => LocalWorlds.List(MinecraftFolders())); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Couldn't look for Minecraft worlds on this PC."); }
        finally
        {
            UseWaitCursor = false;
            SetBusy(false);
        }
        var others = OtherUsersWorlds.HasOtherUsers();
        if (found.Count == 0 && !others)
        {
            Info(T("No Minecraft worlds were found on this PC for the Windows user who is signed in.\n\nIf the world is on another PC, export it there in Minecraft and use Import World… with the .mcworld file."));
            return;
        }
        OtherUsersWorlds? helper = null;
        try
        {
            using var dialog = new LocalWorldsDialog(found, _appIcon, !others ? null : async () =>
            {
                helper = await OtherUsersWorlds.StartAsync();
                return helper?.Worlds;
            });
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Chosen is not { } world) return;
            if (world.Owner == null) await ImportWorldAsync(world.Folder, world.Name, local: true);
            else if (helper != null) await ImportFromOtherUserAsync(helper, world);
        }
        finally
        {
            if (helper != null) await helper.DisposeAsync();
        }
    }

    /// <summary>The helper copies the world to a temporary folder first; from there it is imported like any other.</summary>
    private async Task ImportFromOtherUserAsync(OtherUsersWorlds helper, LocalWorld world)
    {
        if (_busy) return;
        var copy = Path.Combine(Path.GetTempPath(), $"bds-manager-world-{Guid.NewGuid():N}");
        Exception? failure = null;
        var cancelled = false;
        using var cancel = new CancellationTokenSource();
        SetBusy(true);
        var window = ShowAddonProgress(T($"Copying \"{world.Name}\""), T("Reading the world…"), T("This can take a few minutes for a large world."), cancel.Cancel);
        try
        {
            Directory.CreateDirectory(copy);
            await helper.CopyAsync(world, copy, window, cancel.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failure = ex; }
        finally
        {
            await helper.DisposeAsync(); // its work is done, so it doesn't keep its rights any longer
            window.Finish();
            window.Dispose();
            SetBusy(false);
        }
        try
        {
            if (failure != null)
            {
                Log($"Copying the world \"{world.Name}\" of another Windows user failed: {failure.Message}");
                Error(T($"\"{world.Name}\" could not be imported.\n\n{failure.Message}"));
            }
            else if (!cancelled) await ImportWorldAsync(copy, world.Name, local: true);
        }
        finally
        {
            try { await Task.Run(() => Directory.Delete(copy, recursive: true)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("The temporary copy of the world couldn't be removed. Windows' Disk Cleanup removes it."); }
        }
    }

    private static IReadOnlyList<(string Folder, bool Preview)> MinecraftFolders() =>
        LocalWorlds.DataFolders(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <param name="file">The file, or the world's folder if it is one on this PC.</param>
    /// <param name="fileName">What it is called in messages and the log. The folder itself isn't named: it holds the user's name.</param>
    private async Task ImportWorldAsync(string file, string fileName, bool local)
    {
        if (_busy || ServerDirectory is not { } dir || WorldsDirectory is not { } worlds) return;
        // What the file is, is decided by what's in it, not by its extension.
        WorldArchive? found = null;
        Exception? failure = null;
        SetBusy(true);
        UseWaitCursor = true;
        try { found = await Task.Run(() => WorldImport.Inspect(file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { failure = ex; }
        finally
        {
            UseWaitCursor = false;
            SetBusy(false);
        }
        if (found is not { } world)
        {
            Log($"{fileName} can't be imported as a world: {failure?.Message}");
            Prompt.Message(this, $"{fileName}\n\n{failure?.Message}", TaskDialogIcon.Error, local ? T("This world can't be imported") : T("This file can't be imported as a world"));
            return;
        }

        if (AskWorldImport(world, fileName, worlds, local) is not { } name) return;

        SetBusy(true);
        var from = local ? "Minecraft on this PC" : fileName;
        Log($"Importing the world \"{name}\" from {from}…");
        var cancelled = false;
        var folder = "";
        using var cancel = new CancellationTokenSource();
        var window = ShowAddonProgress(T($"Importing \"{name}\""), T("Reading the world…"),
            T("This can take a few minutes for a large world. Cancel stops it and removes what was copied so far."), cancel.Cancel);
        try
        {
            folder = await Task.Run(() => WorldImport.Import(file, world, name, dir, worlds, DiscardFolder, window, cancel.Token));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            failure = ex;
        }
        finally
        {
            window.Finish();
            window.Dispose();
            if (folder.Length > 0) NoteImportedWorld(folder, world);
            SetBusy(false);
        }
        if (cancelled)
        {
            Log($"Importing \"{name}\" cancelled. What was copied so far is removed.");
            Info(T($"The import of \"{name}\" was cancelled. What was copied so far is removed, so nothing has changed."));
            return;
        }
        if (failure != null)
        {
            Log($"Importing \"{name}\" failed: {failure.Message}");
            Error(T($"\"{name}\" could not be imported.\n\n{failure.Message}"));
            return;
        }

        Log($"Imported the world \"{name}\" from {from} into {folder}" +
            (world.Packs.Count > 0 ? $", with {world.Packs.Count} pack(s): {string.Join(", ", world.Packs.Select(p => p.Name))}." : "."));
        RefreshWorldList(select: name);

        var missing = WorldImport.MissingPacks(folder, dir);
        if (missing > 0) Log($"\"{name}\" uses {missing} pack(s) that aren't in the file or on the server.");
        var load = new TaskDialogButton(T("Load World"));
        var later = new TaskDialogButton(T("Not Now"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"\"{name}\" is imported"),
            Text = (world.Packs.Count > 0 ? T($"Its packs ({world.Packs.Count}) are in place, in the world and on the server.") + "\n\n" : "") +
                   (missing > 0 ? T($"It also uses {missing} pack(s) that weren't found. Once the world is loaded, import them on the Add-ons page.") + "\n\n" : "") +
                   T("Load it now, so the server uses it? You can also do this later with Load World."),
            Icon = missing > 0 ? TaskDialogIcon.Warning : TaskDialogIcon.ShieldSuccessGreenBar,
            Buttons = { load, later },
            DefaultButton = load,
            AllowCancel = true,
        });
        if (answer == load) await LoadWorldAsync(name); // from here on the same as for a new world: players, settings, starting
        else _worldListNote.Text = T($"\"{name}\" is in the list. Load it when you want to play it; until then nothing changes for the server.");
    }

    /// <summary>Shows what is imported and asks for the world's name. Null if cancelled.</summary>
    private string? AskWorldImport(WorldArchive world, string fileName, string worlds, bool local)
    {
        bool Taken(string name) => Directory.Exists(Path.Combine(worlds, name)) || File.Exists(Path.Combine(worlds, name)) ||
                                   NewWorlds.Find(_settings.NewWorlds, Path.Combine(worlds, name)) != null;
        var lines = new List<string> 
        {
            local ? T($"From Minecraft on this PC ({BackupProgressForm.FormatBytes(world.Size)})") : T($"File: {fileName} ({BackupProgressForm.FormatBytes(world.Size)} unpacked)"),
        };
        if (world.LastPlayed is { } played) lines.Add(T($"Last played: {played:g}"));
        if (world.Seed is { } seed) lines.Add(T($"Seed: {seed.ToString(CultureInfo.InvariantCulture)}"));
        lines.AddRange(world.Settings.Select(kv => WorldSettings.Describe(kv.Key, kv.Value)));
        const int most = 8;
        var packs = world.Packs.Select(p => $"• {p.KindText}: \"{p.Name}\" {p.VersionText}").ToList();
        if (packs.Count > most) packs = [.. packs.Take(most - 1), T($"and {packs.Count - most + 1} more")];
        if (packs.Count > 0) lines.AddRange(packs.Prepend(T("Packs that come with it:")));

        var input = new PromptInput(T("World name:"), 100) { Text = WorldImport.FreeName(world.Name, Taken) };
        var import = new TaskDialogButton(T("Import World"));
        while (true)
        {
            var answer = Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Import \"{world.Name}\"?"),
                Text = string.Join("\n", lines) + "\n\n" +
                       (local
                           ? T("Player data isn't carried over: everyone starts without their items, XP and ender chest. To keep items, cancel, open the world in Minecraft, " +
                               "put them in a normal chest, then save and quit the world and import it. You can then collect them from that chest on the server.")
                           : T("Player data isn't carried over: everyone starts without their items, XP and ender chest. To keep items, open the world offline first, " +
                         "put them in a normal chest and export the world again. You can then collect them from that chest on the server.")),
                Icon = TaskDialogIcon.Information,
                Buttons = { import, TaskDialogButton.Cancel },
                DefaultButton = import,
                AllowCancel = true,
            }, input);
            if (answer != import) return null;
            input.Text = input.Text.Trim();
            var problem = WorldNames.Validate(input.Text) ?? (Taken(input.Text) ? T($"There is already a world named \"{input.Text}\".") : null);
            if (problem == null) return input.Text;
            Error(problem);
        }
    }

    /// <summary>Marks the world as imported, and gives it the settings it had. Anything noted about an earlier world with this name goes.</summary>
    private void NoteImportedWorld(string folder, WorldArchive world)
    {
        ImportedWorlds.Add(_settings.ImportedWorlds, folder, DateTime.Now);
        WorldPlayers.Remove(_settings.WorldPlayers, folder);
        WorldPlayers.Remove(_settings.WorldJoined, folder);
        WorldSettings.Remember(_settings.WorldSettings, folder, world.Settings);
        SaveSettings();
    }

    // ───────────────────────────── Export World ─────────────────────────────

    private async Task ExportWorldAsync()
    {
        if (_busy || SelectedWorld is not { Exists: true } selected || ServerDirectory is not { } dir || WorldsDirectory is not { } worlds) return;
        var world = selected.Name;
        // Only a world the server doesn't have open: its files change while it does, and half-written ones would damage the copy.
        bool IsOpen() => world.Equals(RunningWorldName(), StringComparison.OrdinalIgnoreCase) || (selected.Active && !_server.IsRunning && HasExternalServer());
        var open = IsOpen();

        var export = new TaskDialogButton(T("Choose Where to Save It…"));
        if (Prompt.Show(this, new TaskDialogPage
            {
                Heading = T($"Export \"{world}\"?"),
                Text = T("This makes a .mcworld file with the world and its packs. Copy it to another PC and double-click it: Minecraft imports it, and you can play it offline.") + "\n\n" +
                       T("Player data isn't carried over: in the offline world everyone starts without their items, XP and ender chest. To keep items, put them in a normal chest in the world before you export it.") + "\n\n" +
                       T("The world on the server stays as it is.") +
                       (open ? "\n\n" + T("The server has this world open. It is stopped safely first, so every file in the export is complete.") : ""),
                Icon = open ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
                Buttons = { export, TaskDialogButton.Cancel },
                DefaultButton = export,
                AllowCancel = true,
            }) != export) return;

        string target;
        using (var dialog = new SaveFileDialog
        {
            Title = T("Export World"),
            Filter = T("Minecraft world (*.mcworld)|*.mcworld"),
            DefaultExt = WorldExport.Extension,
            AddExtension = true,
            FileName = world + WorldExport.Extension,
            InitialDirectory = _exportWorldTo ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            target = dialog.FileName;
        }
        _exportWorldTo = Path.GetDirectoryName(target);
        var stopped = false;
        if (IsOpen()) // looked at again: the server may have been started from the tray meanwhile
        {
            SetBusy(true);
            try
            {
                if (!await EnsureServerStoppedAsync(dir, T($"Exporting \"{world}\"")))
                {
                    Log($"Export cancelled: the server still has \"{world}\" open.");
                    return;
                }
                stopped = true;
            }
            finally { SetBusy(false); }
        }
        await ExportWorldAsync(world, dir, worlds, target, stopped);
    }

    private string? _exportWorldTo; // the folder a world was last exported to

    /// <param name="stopped">The server was stopped for this: offer to start it again.</param>
    private async Task ExportWorldAsync(string world, string dir, string worlds, string target, bool stopped)
    {
        if (_busy) return;
        Exception? failure = null;
        var cancelled = false;
        using var cancel = new CancellationTokenSource();
        SetBusy(true);
        Log($"Exporting \"{world}\"…");
        var window = ShowAddonProgress(T($"Exporting \"{world}\""), T("Reading the world…"),
            T("This can take a few minutes for a large world."), cancel.Cancel);
        try
        {
            await Task.Run(() => WorldExport.Write(worlds, world, dir, target, window, cancel.Token));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            failure = ex;
        }
        finally
        {
            window.Finish();
            window.Dispose();
            SetBusy(false);
        }
        if (cancelled)
        {
            Log($"Exporting \"{world}\" cancelled. Nothing was saved.");
            return;
        }
        if (failure != null)
        {
            Log($"Exporting \"{world}\" failed: {failure.Message}");
            Error(T($"\"{world}\" could not be exported.\n\n{failure.Message}"));
            return;
        }

        Log($"Exported \"{world}\" to {target} ({BackupProgressForm.FormatBytes(new FileInfo(target).Length)}).");
        var open = new TaskDialogButton(T("Open Folder"));
        var start = new TaskDialogButton(T("Start Server"));
        var page = new TaskDialogPage
        {
            Heading = T($"\"{world}\" is exported"),
            Text = $"{target}\n\n" + T("Copy this file to the other PC and double-click it there. Minecraft opens and adds the world to its list.") +
                   (stopped ? "\n\n" + T("The server was stopped for this and isn't running now.") : ""),
            Icon = TaskDialogIcon.ShieldSuccessGreenBar,
            AllowCancel = true,
        };
        if (stopped) page.Buttons.Add(start);
        page.Buttons.Add(open);
        page.Buttons.Add(TaskDialogButton.Close);
        page.DefaultButton = stopped ? start : open; // with Close as the default, the others would be red
        var answer = Prompt.Show(this, page);
        if (answer == start) StartServer();
        else if (answer == open)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
    }
}
