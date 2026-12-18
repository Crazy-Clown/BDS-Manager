namespace BdsManager;

// "Reset Server Configurations" on the Server page: says that updates keep them, and restores or resets them when asked. Also keeps each world's
// own gameplay settings (see WorldSettings).
public sealed partial class MainForm
{
    private readonly OreButton _resetSettingsButton = new() { Text = T("Reset to Defaults…"), AutoSize = true };
    private readonly OreButton _restoreSettingsButton = new() { Text = T("Restore Settings…"), AutoSize = true };

    /// <summary>Where the saved settings files of the server are kept: each instance has its own place, so they are never mixed.</summary>
    private string ServerDataDirectory => _settings.CurrentInstance is { } instance ? Store.FolderOf(instance) : AppSettings.AppDataDirectory;

    private string SettingsBackupsDirectory => Path.Combine(ServerDataDirectory, "backups");

    private OreSection BuildSettingsGroup()
    {
        var tick = new Panel { Size = new Size(22, 22), Margin = new Padding(3, 3, 2, 3) };
        tick.Paint += (_, e) => Ore.Glyph(e.Graphics, Ore.Tick, Ore.Green, tick.ClientRectangle, Math.Max(1, tick.Width / 10));
        Label Note(string text) => new() { Text = text, AutoSize = true, ForeColor = Ore.Muted, Margin = new Padding(3, 2, 3, 2),
            Anchor = AnchorStyles.Left | AnchorStyles.Right }; // wraps in a narrow window

        var grid = Grid(1);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.Controls.Add(Row(tick, new Label { Text = T("Kept when the server updates"), AutoSize = true, Font = Ore.Label, ForeColor = Ore.Green }));
        grid.Controls.Add(Note(T("Your worlds, server settings, players and permissions stay as they are. New server options are added.")));
        grid.Controls.Add(Note(T("Each world has its own game mode, difficulty, cheats and other gameplay settings. They come back when you load it.")));
        var buttons = Row(_restoreSettingsButton, _resetSettingsButton);
        buttons.Margin = new Padding(0, 8, 0, 0);
        grid.Controls.Add(buttons);

        _resetSettingsButton.Click += async (_, _) => await ResetSettingsAsync();
        _restoreSettingsButton.Click += async (_, _) => await RestoreSettingsAsync();
        return _resetSection = Group(T("Reset Server Configurations"), grid);
    }

    private void OpenSettingsBackups()
    {
        try
        {
            Directory.CreateDirectory(SettingsBackupsDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{SettingsBackupsDirectory}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Error(ex.Message); }
    }

    // ───────────────────────────── Restore Settings ─────────────────────────────

    private async Task RestoreSettingsAsync()
    {
        if (_busy || ServerDirectory is not { } dir) return;
        var names = ((IPlayerListHost)this).KnownPlayers();
        SettingsRestorePlan Plan(SettingsBackup b, IReadOnlySet<string>? only = null) => SettingsBackups.Plan(b, dir, names, only);
        SettingsBackup backup;
        IReadOnlySet<string> wanted;
        using (var dialog = InstanceMark.OnTopOf(new RestoreSettingsDialog(_appIcon, SettingsBackups.List(SettingsBackupsDirectory), b => Plan(b), OpenSettingsBackups), HereMark, OreIcons.Settings))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Selected is not { } chosen) return;
            backup = chosen;
            wanted = dialog.Wanted;
        }

        // The server can reload the allowlist and the permissions; for anything else it has to stop.
        var mustStop = Plan(backup, wanted).ServerMustStop && (_server.IsRunning || HasExternalServer());
        if (mustStop && Ask(T("The server is running and has to stop before these settings can be restored.\n\nStop it now and restore them?"), MessageBoxIcon.Warning) != DialogResult.Yes) return;

        SetBusy(true, "Restore settings");
        var stopped = false;
        string? problem = null;
        var reloaded = "";
        try
        {
            if (mustStop)
            {
                if (!await EnsureServerStoppedAsync(dir, T("Restoring settings")))
                {
                    Log("Restoring settings cancelled: the server is still running. Nothing was changed.");
                    return;
                }
                stopped = true;
            }
            var plan = Plan(backup, wanted);
            RememberWorldSettings();
            var saved = PropertiesBackupDirectory("restore-settings");
            await Task.Run(() => SettingsReset.Replace(plan.Contents, dir, ServerDataDirectory, saved, asShipped: false));
            RememberWorldSettings();
            Log($"Restored {string.Join(", ", plan.Contents.Keys)} from {backup.Folder}: " +
                string.Join(", ", plan.Changes.Select(c => $"{c.What}: {c.Now} → {c.After}")) + $". Previous files backed up to {saved}");
            if (!stopped)
            {
                if (plan.Contents.ContainsKey(PlayerLists.AllowlistFile)) reloaded = ((IPlayerListHost)this).ReloadServerList("allowlist reload");
                if (plan.Contents.ContainsKey(PlayerLists.PermissionsFile)) reloaded = ((IPlayerListHost)this).ReloadServerList("permission reload");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = ex.Message;
            Log($"Restoring settings failed: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
            RefreshAll();
            RefreshPlayers();
        }

        var result = problem == null ? T("Your settings have been restored.") : T($"The settings could not be restored. Your files are as they were.\n\n{problem}");
        if (stopped)
        {
            if (Ask(result + T("\n\nStart the server again now?"), problem == null ? MessageBoxIcon.Question : MessageBoxIcon.Warning) == DialogResult.Yes)
                StartServer();
        }
        else if (problem == null) Info(reloaded.Length > 0 ? $"{result} {reloaded}" : result);
        else Error(result);
    }

    // ───────────────────────────── Reset to Defaults ─────────────────────────────

    private async Task ResetSettingsAsync()
    {
        if (_busy) return;
        if (ServerDirectory is not { } dir || !File.Exists(Path.Combine(dir, ServerInstaller.ServerExe)))
        {
            Info(T("There is no Bedrock Dedicated Server in the server folder yet. Download and install the server first."));
            return;
        }
        IReadOnlyList<string> files, names;
        using (var dialog = InstanceMark.OnTopOf(new ResetSettingsDialog(_appIcon), HereMark, OreIcons.Settings))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Files.Count == 0) return;
            files = dialog.Files;
            names = dialog.Names;
        }

        SetBusy(true, "Reset settings");
        var stopped = false;
        string? problem = null;
        try
        {
            // The defaults come from the package of the installed version, which may have to be downloaded again.
            var zipPath = await GetInstalledPackageAsync();
            if (_server.IsRunning || HasExternalServer())
            {
                if (!await EnsureServerStoppedAsync(dir, T("Resetting settings to their defaults")))
                {
                    Log("Reset cancelled: the server is still running. Nothing was changed.");
                    return;
                }
                stopped = true;
            }
            var backup = PropertiesBackupDirectory("reset-settings");
            await Task.Run(() => SettingsReset.Reset(zipPath, dir, files, ServerDataDirectory, backup));
            RememberWorldSettings();
            if (files.Contains(PlayerLists.PermissionsFile) && WaitingPermissions.Clear(_settings.WaitingPermissions, dir)) SaveSettings();
            Log($"Reset to the server's defaults: {string.Join(", ", files)}. Previous files backed up to {backup}");
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            Log($"Resetting settings failed: {ex.Message}");
        }
        finally
        {
            SetStatus(T("Idle"));
            SetBusy(false);
            RefreshAll(); // the allowlist, permissions and ports shown come from these files
            RefreshPlayers();
        }

        var result = problem == null
            ? T($"These are back to their defaults:\n\n{string.Join("\n", names.Select(n => "    " + n))}")
            : T($"The settings could not be reset. Your files are as they were.\n\n{problem}");
        if (stopped)
        {
            if (Ask(result + T("\n\nStart the server again now?"), problem == null ? MessageBoxIcon.Question : MessageBoxIcon.Warning) == DialogResult.Yes)
                StartServer();
        }
        else if (problem == null) Info(result);
        else Error(result);
    }

    /// <summary>The package of the installed server version: a kept download, or downloaded again.</summary>
    private async Task<string> GetInstalledPackageAsync()
    {
        var release = _settings.InstalledVersion is { Length: > 0 } version
            ? UpdateChecker.FromVersion(version, ServerIsPreview)
            : null;
        release ??= await LookUpReleaseAsync(ServerIsPreview, SharedAnswer);
        var kept = Path.Combine(AppSettings.DownloadsDirectory, release.FileName);
        return File.Exists(kept) && Downloader.IsServerPackage(kept) ? kept : await DownloadReleaseAsync(release);
    }

    // ───────────────────────────── Each world's own settings ─────────────────────────────

    /// <summary>Notes the active world's gameplay settings, as they are in server.properties now.</summary>
    private void RememberWorldSettings()
    {
        if (WorldsDirectory is not { } worlds || PropertiesPath is not { } path || !File.Exists(path)) return;
        try
        {
            var properties = ServerProperties.Read(path);
            if (!properties.TryGetValue(ServerProperties.LevelName, out var name) || WorldNames.Validate(name) != null) return;
            if (WorldSettings.Remember(_settings.WorldSettings, Path.Combine(worlds, name), properties)) SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"Couldn't note the world's settings: {ex.Message}");
        }
    }
}
