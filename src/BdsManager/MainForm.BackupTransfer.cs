using System.Diagnostics;

namespace BdsManager;

// Importing backups made by BDS Manager on another PC, and exporting the ones here.
public sealed partial class MainForm
{
    private readonly OreButton _importBackupsButton = new() { Text = T("Import…"), AutoSize = true, AccessibleDescription = T("Import Backups") };
    private readonly OreButton _exportBackupsButton = new() { Text = T("Export…"), AutoSize = true, AccessibleDescription = T("Export Backups") };

    /// <summary>
    /// Imports backups for an instance, or exports those of one: the instance chosen above the list, or the one of the
    /// selected backups. If it can be any of several, a menu under the button asks which.
    /// </summary>
    private async Task ForBackupsOfAsync(Control button, bool import)
    {
        Task Go(Instance instance) => ForAsync(RunOf(instance), import ? ImportBackupsAsync : ExportBackupsAsync);
        var possible = import ? AllInstances : [.. AllInstances.Where(i => _backups.Any(b => b.Instance == i))];
        var selected = import ? [] : SelectedBackups.Select(b => b.Instance).Distinct().ToList();
        if (ShownInstance is { } shown) await Go(shown);
        else if (selected is [var one]) await Go(one);
        else if (possible is [var only]) await Go(only);
        else if (possible.Count > 0)
        {
            _instanceMenu.Items.Clear();
            _instanceMenu.Items.Add(new ToolStripMenuItem(import ? T("Import for which instance?") : T("Export the backups of which instance?")) { Enabled = false });
            foreach (var instance in possible)
                _instanceMenu.Items.Add(new ToolStripMenuItem(instance.Name.Replace("&", "&&"), null, async (_, _) => await Go(instance)));
            _instanceMenu.Show(button, new Point(0, button.Height));
        }
    }

    private readonly ContextMenuStrip _instanceMenu = new();

    private async Task ImportBackupsAsync()
    {
        if (_busy || BackupRoot is not { } root) return;
        using var picker = new FolderBrowserDialog
        {
            Description = T("Import Backups"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        var folder = picker.SelectedPath;
        if (IsSame(folder, root))
        {
            Info(T("These are the backups BDS Manager already lists here. Choose the folder with the backups of the other PC."));
            return;
        }

        IReadOnlyList<BackupSet>? found = null;
        if (!await RunBackupTransferAsync("Look for backups to import", T("Import Backups"), T("Looking for backups…"), folder, quick: true,
                (_, cancel) => found = BackupTransfer.Find(folder, cancel), T("The backups could not be imported.")) || found == null) return;
        if (found.Count == 0)
        {
            Info(T($"No backups made by BDS Manager were found in this folder:\n\n{folder}\n\nThey are in a \"{WorldBackup.FolderName}\" folder, in BDS Manager's Data folder or where you chose to keep them. For a world in a .zip or .mcworld file, use Import World… on the Worlds page."));
            return;
        }

        // Worlds of Minecraft Preview and of the full release are kept apart.
        IReadOnlyList<BackupSet> others = [];
        var preview = ServerIsPreview;
        if (!await RunBackupTransferAsync("Look for backups to import", T("Import Backups"), T("Looking for backups…"), folder, quick: true,
                (_, _) => others = found.Where(s => BackupTransfer.IsPreview(s) != preview).ToList(), T("The backups could not be imported."))) return;
        if (others.Count > 0)
        {
            found = found.Except(others).ToList();
            var names = string.Join("\n", others.Select(s => s.World).Distinct(StringComparer.OrdinalIgnoreCase).Select(w => "    " + w));
            Log($"{others.Count} backup set(s) left out: they are from {(preview ? "the full release" : "Minecraft Preview")}.");
            Prompt.Message(this, (preview
                    ? T("These worlds are from the full release of Minecraft, and your server is a Preview server:")
                    : T("These worlds are from Minecraft Preview (beta), and your server is the full release:")) + "\n" + names + "\n\n" +
                T("Backups of the two are kept apart, so these can't be imported here."),
                TaskDialogIcon.Warning, found.Count == 0 ? T("No backups were imported") : T("Some backups are left out"));
            if (found.Count == 0) return;
        }

        using var dialog = InstanceMark.OnTopOf(new BackupSetsDialog(_appIcon, import: true, combine => BackupTransfer.PlanImport(found, root, WorldsDirectory, combine)), HereMark, OreIcons.Backups);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Chosen is not { Count: > 0 } chosen) return;
        Log($"Importing backups from {folder}…");
        if (await CopyBackupsAsync(chosen, root, import: true) is not { } result) return;
        RefreshBackupList();
        RefreshBackupUi();
        ShowBackupsCopied(result, root, import: true);
    }

    /// <summary>Exports the sets the user ticks. At first those are the ones with a selected backup, or else the ones of the world shown.</summary>
    private async Task ExportBackupsAsync()
    {
        if (_busy || BackupRoot is not { } root) return;
        IReadOnlyList<BackupSet>? found = null;
        if (!await RunBackupTransferAsync("Look for backups to export", T("Export Backups"), T("Looking for backups…"), root, quick: true,
                (_, cancel) => found = BackupTransfer.FindOwn(root, cancel), T("The backups could not be exported.")) || found == null) return;
        if (found.Count == 0)
        {
            Info(T("No backups yet. Use Backup now, or turn on automatic backups."));
            return;
        }

        var selected = SelectedBackups.Select(b => b.Info.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shown = _backupWorldFilter.SelectedIndex <= 0 ? null : _backupWorldFilter.SelectedItem as string;
        // Nothing is there yet as far as the window knows: where they go is asked afterwards.
        using var dialog = InstanceMark.OnTopOf(new BackupSetsDialog(_appIcon, import: false, _ => found.Select(s => new BackupTransferPlan(s, s.World, Present: 0)).ToList(),
            set => selected.Count > 0 ? set.Backups.Any(b => selected.Contains(b.Path))
                : shown == null || set.World.Equals(shown, StringComparison.OrdinalIgnoreCase)), HereMark, OreIcons.Backups);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Chosen is not { Count: > 0 } chosen) return;

        using var picker = new FolderBrowserDialog
        {
            Description = T("Export Backups"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        var target = BackupTransfer.RootIn(picker.SelectedPath);
        if (IsSame(target, root) || IsInside(target, root))
        {
            Info(T("That is the folder BDS Manager keeps its own backups in. Choose another one."));
            return;
        }

        var plans = BackupTransfer.PlanExport(chosen.Select(p => p.Set).ToList(), target);
        Log($"Exporting backups to {target}…");
        if (await CopyBackupsAsync(plans, target, import: false) is { } result) ShowBackupsCopied(result, target, import: false);
    }

    private async Task<BackupTransferResult?> CopyBackupsAsync(IReadOnlyList<BackupTransferPlan> plans, string root, bool import)
    {
        BackupTransferResult? result = null;
        await RunBackupTransferAsync(import ? "Import backups" : "Export backups", import ? T("Importing backups") : T("Exporting backups"), T("Getting ready…"),
            T("Each backup is copied and then checked. Cancel keeps the sets that are finished."), quick: false,
            (progress, cancel) => result = BackupTransfer.Copy(plans, root, keep: import, progress, cancel),
            import ? T("The backups could not be imported.") : T("The backups could not be exported."));
        return result;
    }

    /// <summary>Runs the work with a progress window (for quick work, only if it takes a while). False if it failed or was cancelled.</summary>
    private async Task<bool> RunBackupTransferAsync(string process, string title, string firstStep, string note, bool quick,
        Action<IProgress<BackupProgress>?, CancellationToken> work, string failed)
    {
        using var cancel = new CancellationTokenSource();
        BackupProgressForm? window = null;
        Exception? failure = null;
        SetBusy(true, process);
        UseWaitCursor = true;
        // Run in Background hides the window; its progress is then at the top left of the main window, which stays usable.
        BackupProgressForm Show()
        {
            var shown = ShowAddonProgress(title, firstStep, note, cancel.Cancel, canRunInBackground: true);
            shown.RanInBackground += () =>
            {
                UseWaitCursor = false;
                Log($"{title} goes on in the background. Click the notice at the top of the window to see it again.");
                FollowImport(shown, title);
            };
            return shown;
        }
        try
        {
            if (!quick) window = Show();
            var progress = window;
            var task = Task.Run(() => work(progress, cancel.Token));
            if (quick && await Task.WhenAny(task, Task.Delay(700)) != task) window = Show();
            await task;
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { failure = ex; }
        finally
        {
            FollowImport(null, "");
            window?.Finish();
            window?.Dispose();
            UseWaitCursor = false;
            SetBusy(false);
        }
        Log($"{title} failed: {failure.Message}");
        Error($"{failed}\n\n{failure.Message}");
        return false;
    }

    private void ShowBackupsCopied(BackupTransferResult result, string root, bool import)
    {
        Log($"{(import ? "Imported" : "Exported")} {result.Added} backup(s){(result.Worlds.Count > 0 ? $" of {string.Join(", ", result.Worlds.Select(w => $"\"{w}\""))}" : "")}" +
            (result.Present > 0 ? $"; {result.Present} already there" : "") + (result.Cancelled ? "; then cancelled" : "") + ".");
        foreach (var (backup, reason) in result.Problems) Log($"Not {(import ? "imported" : "exported")}: {backup}: {reason}");

        var lines = new List<string>();
        var (count, present, more) = (result.Added, result.Present, result.Problems.Count - 8);
        if (result.Worlds.Count > 0) lines.Add(T("Worlds:") + "\n" + string.Join("\n", result.Worlds.Select(w => "    " + w)));
        if (result.Present > 0) lines.Add(result.Present == 1 ? T("1 backup was already there.") : T($"{present} backups were already there."));
        if (result.Problems.Count > 0)
            lines.Add(T("Not copied:") + "\n" + string.Join("\n", result.Problems.Take(8).Select(p => $"    {p.Backup}: {p.Reason}")) +
                      (more > 0 ? "\n    " + T($"and {more} more (see the activity log)") : ""));
        if (result.Cancelled) lines.Add(T("It was cancelled. The sets that were finished are kept."));
        if (result.Added > 0)
            lines.Add(import ? T("They are in the World backups list. To use one, select it and click Restore World….")
                : T("On the other PC, click Import… on the Backups page and choose this folder:") + $"\n{root}");

        var open = new TaskDialogButton(T("Open Folder"));
        var page = new TaskDialogPage
        {
            Heading = (import, result.Added) switch
            {
                (true, 0) => T("No backups were imported"),
                (true, 1) => T("1 backup was imported"),
                (true, _) => T($"{count} backups were imported"),
                (false, 0) => T("No backups were exported"),
                (false, 1) => T("1 backup was exported"),
                (false, _) => T($"{count} backups were exported"),
            },
            Text = string.Join("\n\n", lines),
            Icon = result.Problems.Count > 0 ? TaskDialogIcon.Warning : result.Added > 0 ? TaskDialogIcon.ShieldSuccessGreenBar : TaskDialogIcon.Information,
            AllowCancel = true,
        };
        var canOpen = !import && Directory.Exists(root);
        if (canOpen) page.Buttons.Add(open);
        page.Buttons.Add(TaskDialogButton.Close);
        page.DefaultButton = canOpen ? open : TaskDialogButton.Close; // with Close as the default, the other one would be red
        if (Prompt.Show(this, page) == open) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
    }

    private static bool IsSame(string a, string b) => Normal(a).Equals(Normal(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder) => Normal(path).StartsWith(Normal(folder) + "\\", StringComparison.OrdinalIgnoreCase);

    private static string Normal(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
