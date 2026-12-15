using System.IO.Compression;

namespace BdsManager;

public sealed record InstallResult(
    int FilesWritten,
    int FilesUnchanged,
    IReadOnlyList<string> FilesRetained,
    IReadOnlyList<string> WorldEntriesSkipped,
    string BackupDirectory,
    IReadOnlyList<string> DefaultsUpdated,
    PropertiesMerge? Merge);

public enum InstallStage { Checking, Installing, Finishing }

/// <summary>Where an install is up to: the stage, files done out of the stage's total, and the file being handled.</summary>
public readonly record struct InstallProgress(InstallStage Stage, int Done, int Total, string? CurrentFile)
{
    /// <summary>Overall percentage. Checking the package is the first 40%, installing the next 58%, finishing the rest.</summary>
    public int Percent => Stage switch
    {
        InstallStage.Checking => Total == 0 ? 0 : Done * 40 / Total,
        InstallStage.Installing => 40 + (Total == 0 ? 0 : Done * 58 / Total),
        _ => 98 + (Done > 0 ? 2 : 0),
    };

    public string StageText => Stage switch
    {
        InstallStage.Checking => T("Checking the package"),
        InstallStage.Installing => T("Installing changed files"),
        _ => T("Finishing up"),
    };
}

/// <summary>
/// Installs a server package over an existing server folder.
/// Rules: anything under a "worlds" folder is never written; protected config files that already exist are kept
/// unless listed in filesToOverwrite, except that server.properties is merged (the new version's file with the user's
/// settings) and lists nobody edited are updated; files are never deleted; files whose contents already match the package
/// (by SHA-256) are left alone; every file replaced is backed up first and restored if the install fails part-way.
/// </summary>
public static class ServerInstaller
{
    public const string ServerExe = "bedrock_server.exe";
    private const int KeepBackups = 5;

    private sealed record PackageFile(ZipArchiveEntry Entry, string Relative, string Destination, string Sha256);

    public static InstallResult Install(string zipPath, string serverDirectory, IReadOnlySet<string> filesToOverwrite,
        string workRoot, IProgress<InstallProgress>? progress = null, IProgress<string>? log = null)
    {
        var serverDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverDirectory));
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var backupDir = Path.Combine(workRoot, "backups", stamp);

        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList(); // skip folder entries

        // Stage 1: read and hash every entry, so a damaged or unsafe package is caught before the server folder is touched.
        log?.Report("Checking the package…");
        if (!entries.Any(e => FileHashStore.Normalize(e.FullName).Equals(ServerExe, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(T($"The package does not contain {ServerExe}. Nothing was changed."));

        var package = new List<PackageFile>();
        var worldEntries = new List<string>();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var relative = FileHashStore.Normalize(entry.FullName);
            progress?.Report(new InstallProgress(InstallStage.Checking, i + 1, entries.Count, relative));

            if (IsWorldPath(relative))
            {
                worldEntries.Add(relative);
                continue;
            }

            var destination = Path.GetFullPath(Path.Combine(serverDir, relative));
            if (!destination.StartsWith(serverDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T($"Unsafe path in package: {relative}. Nothing was changed."));

            using var stream = entry.Open();
            package.Add(new PackageFile(entry, relative, destination, FileHashStore.HashStream(stream)));
        }

        Directory.CreateDirectory(serverDir);
        var hashes = FileHashStore.Load(workRoot, serverDir);

        // Always keep a copy of the user's configuration, whatever the overwrite choices are.
        foreach (var name in ProtectedFiles.All)
        {
            var existing = Path.Combine(serverDir, name);
            if (File.Exists(existing)) BackUp(existing, backupDir, name);
        }

        // Stage 2: write only the files whose contents differ from the package.
        var replaced = new List<string>();
        var created = new List<string>();
        var retained = new List<string>();
        var defaultsUpdated = new List<string>();
        PropertiesMerge? merge = null;
        var unchanged = 0;

        log?.Report("Installing changed files…");
        try
        {
            for (var i = 0; i < package.Count; i++)
            {
                var file = package[i];
                progress?.Report(new InstallProgress(InstallStage.Installing, i + 1, package.Count, file.Relative));

                if (File.Exists(file.Destination))
                {
                    var name = Path.GetFileName(file.Relative);
                    var keep = ProtectedFiles.IsProtected(name) && !filesToOverwrite.Contains(name);
                    if (keep && name.Equals(ServerProperties.FileName, StringComparison.OrdinalIgnoreCase)
                        && TryMerge(file, log) is { } merged)
                    {
                        BackUp(file.Destination, backupDir, file.Relative);
                        if (TryReplace(file.Destination, merged.Content, log))
                        {
                            replaced.Add(file.Relative);
                            merge = merged;
                            continue;
                        }
                    }
                    if (keep && !(ProtectedFiles.UpdatesWhenUnchanged(name) && IsShippedDefault(file, hashes, workRoot, zipPath)))
                    {
                        retained.Add(file.Relative);
                        continue;
                    }
                    if (hashes.Matches(file.Destination, file.Relative, file.Sha256, file.Entry.Length))
                    {
                        unchanged++;
                        continue;
                    }
                    BackUp(file.Destination, backupDir, file.Relative);
                    replaced.Add(file.Relative);
                    if (keep) defaultsUpdated.Add(file.Relative);
                }
                else
                {
                    created.Add(file.Relative);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
                file.Entry.ExtractToFile(file.Destination, overwrite: true);
                hashes.Record(file.Relative, file.Sha256, new FileInfo(file.Destination));
            }
        }
        catch
        {
            log?.Report("Install failed. Restoring the previous files…");
            Rollback(serverDir, backupDir, replaced, created);
            throw;
        }

        progress?.Report(new InstallProgress(InstallStage.Finishing, 0, 1, null));
        foreach (var file in package.Where(f => ProtectedFiles.UpdatesWhenUnchanged(f.Relative)))
            hashes.RecordDefault(file.Relative, file.Sha256);
        try { hashes.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Report("Couldn't save the file hashes (" + ex.Message + "); the next update will check every file again.");
        }
        PruneOldBackups(Path.Combine(workRoot, "backups"), KeepBackups);
        progress?.Report(new InstallProgress(InstallStage.Finishing, 1, 1, null));

        return new InstallResult(replaced.Count + created.Count, unchanged, retained, worldEntries, backupDir, defaultsUpdated, merge);
    }

    /// <summary>The merged server.properties, or null to keep the user's file: nothing to merge, nothing would change, or it can't be read.</summary>
    private static PropertiesMerge? TryMerge(PackageFile file, IProgress<string>? log)
    {
        try
        {
            using var reader = new StreamReader(file.Entry.Open());
            var mine = File.ReadAllText(file.Destination);
            return ServerProperties.Merge(mine, reader.ReadToEnd()) is { } merged && merged.Content != mine ? merged : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Report($"Couldn't merge {file.Relative} ({ex.Message}); your file is kept as it is.");
            return null;
        }
    }

    /// <summary>Writes the whole file or leaves the old one untouched.</summary>
    private static bool TryReplace(string path, string content, IProgress<string>? log)
    {
        var temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, content); // UTF-8 without a byte order mark
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Report($"Couldn't update {Path.GetFileName(path)} ({ex.Message}); your file is kept as it is.");
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>
    /// True if the file in the server folder is exactly what some version shipped: one installed before (remembered with
    /// the file hashes), or one whose download is still kept.
    /// </summary>
    private static bool IsShippedDefault(PackageFile file, FileHashStore hashes, string workRoot, string zipPath)
    {
        try
        {
            var current = FileHashStore.HashFile(file.Destination);
            if (hashes.Defaults.TryGetValue(file.Relative, out var shipped) &&
                shipped.Contains(current, StringComparer.OrdinalIgnoreCase)) return true;

            var downloads = Path.Combine(workRoot, "downloads");
            if (!Directory.Exists(downloads)) return false;
            foreach (var path in Directory.EnumerateFiles(downloads, "*.zip"))
            {
                if (Path.GetFullPath(path).Equals(Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using var zip = ZipFile.OpenRead(path);
                    if (zip.GetEntry(file.Entry.FullName) is not { } entry) continue;
                    using var stream = entry.Open();
                    if (FileHashStore.HashStream(stream).Equals(current, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>True if any folder in the path is named "worlds".</summary>
    public static bool IsWorldPath(string relativePath) =>
        relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
            .SkipLast(1)
            .Any(segment => segment.Equals("worlds", StringComparison.OrdinalIgnoreCase));

    private static void BackUp(string source, string backupDir, string relative)
    {
        var target = Path.Combine(backupDir, relative);
        if (File.Exists(target)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
    }

    private static void Rollback(string serverDir, string backupDir, List<string> replaced, List<string> created)
    {
        foreach (var relative in replaced)
        {
            try { File.Copy(Path.Combine(backupDir, relative), Path.Combine(serverDir, relative), overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var relative in created)
        {
            try { File.Delete(Path.Combine(serverDir, relative)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void PruneOldBackups(string backupsRoot, int keep)
    {
        if (!Directory.Exists(backupsRoot)) return;
        foreach (var old in new DirectoryInfo(backupsRoot).GetDirectories()
                     .OrderByDescending(d => d.Name, StringComparer.Ordinal).Skip(keep))
            TryDeleteDirectory(old.FullName);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
