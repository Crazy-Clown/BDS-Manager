using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace BdsManager;

/// <summary>The parts of a running server that a backup needs: send a command and read its output.</summary>
public interface IServerConsole
{
    bool SendCommand(string command);
    event Action<string>? OutputReceived;
}

public sealed record BackupFile(string RelativePath, long Length);

/// <summary>What a backup holds.</summary>
public enum BackupType
{
    /// <summary>An uncompressed backup folder made by BDS Manager 1.2 or earlier.</summary>
    Folder,
    /// <summary>A complete ZIP made by BDS Manager 1.3 to 1.8, without a manifest.</summary>
    Legacy,
    /// <summary>A complete ZIP with a manifest: the locked master at the start of a backup chain.</summary>
    Full,
    /// <summary>Only the files that changed since the previous backup in the chain, plus a manifest of the whole world.</summary>
    Incremental,
}

/// <param name="ArchivePath">The ZIP file written.</param>
/// <param name="FileCount">Files in the world at the time of the backup.</param>
/// <param name="BytesBackedUp">Size of the world data before compression.</param>
/// <param name="ArchiveSize">Size of the ZIP file.</param>
/// <param name="HoldTime">How long the server's saving was paused (zero when the server was stopped).</param>
public sealed record BackupResult(string ArchivePath, int FileCount, long BytesBackedUp, long ArchiveSize, TimeSpan HoldTime)
{
    public BackupType Type { get; init; } = BackupType.Full;

    /// <summary>Files whose contents were stored in this ZIP (all of them for a full backup).</summary>
    public int ChangedFiles { get; init; }

    public long ChangedBytes { get; init; }

    /// <summary>When an incremental backup was asked for but a full one was made, why.</summary>
    public string? FullBackupReason { get; init; }
}

/// <summary>Progress of a backup: the current step, how far through it, and the file being handled.</summary>
public readonly record struct BackupProgress(string Step, long Done, long Total, string? File)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Clamp(Done * 100 / Total, 0, 100);
}

/// <summary>One saved backup of a world, as shown in the backup list.</summary>
/// <param name="IsZip">False for a backup folder made by earlier versions of BDS Manager.</param>
/// <param name="Note">"before restore" for the automatic backup taken before a restore, otherwise null.</param>
/// <param name="UserNote">What the user typed for this backup (the ZIP's comment), or null.</param>
public sealed record WorldBackupInfo(string World, DateTime Created, string Path, bool IsZip, long Size, string? Note,
    BackupType Type = BackupType.Legacy, string? UserNote = null);

/// <param name="All">Everything that is deleted, in the order to delete it.</param>
/// <param name="FullChains">Each selected full backup that has incremental backups, with all of them.</param>
/// <param name="AlsoDeleted">Backups deleted although not selected, because they need a selected one.</param>
public sealed record DeletionPlan(IReadOnlyList<WorldBackupInfo> All,
    IReadOnlyList<(WorldBackupInfo Full, IReadOnlyList<WorldBackupInfo> Incrementals)> FullChains,
    IReadOnlyList<WorldBackupInfo> AlsoDeleted);

/// <param name="ConfigFilesRestored">Settings files put back into the server folder from the backup (empty if kept).</param>
public sealed record RestoreResult(string WorldDirectory, string? SafetyBackup, IReadOnlyList<string> ConfigFilesRestored);

/// <summary>What to back up, and how. Sent as JSON to the backup process.</summary>
public sealed class BackupJob
{
    public string WorldsDirectory { get; set; } = "";
    public string WorldName { get; set; } = "";
    public string BackupsRoot { get; set; } = "";
    public int Keep { get; set; } = 24;

    /// <summary>Store only what changed since the previous backup, if there's a usable chain to add to.</summary>
    public bool Incremental { get; set; }

    /// <summary>The files to back up, as "save query" listed them; null means every file in the world folder.</summary>
    public List<BackupFile>? Files { get; set; }

    /// <summary>
    /// Copy the files that need reading into a staging folder first (while the server's saving is paused), so the
    /// slower hashing and compressing happen after the server has resumed.
    /// </summary>
    public bool CopyFirst { get; set; }

    /// <summary>The server folder whose settings files are saved with the world; null for none.</summary>
    public string? ConfigDirectory { get; set; }

    /// <summary>The network settings BDS Manager keeps for the instance, as <see cref="InstanceNetwork"/> writes them; null for none.</summary>
    public string? NetworkSettings { get; set; }

    /// <summary>Added to the ZIP's name, e.g. "_before-restore".</summary>
    public string Suffix { get; set; } = "";

    /// <summary>The user's note about this backup, kept as the ZIP's comment.</summary>
    public string? Note { get; set; }
}

/// <summary>
/// The record inside every full and incremental backup ("backup-manifest.json"): every file of the world at that
/// moment, with its size, time, SHA-256 hash and the backup ZIP that holds its contents. Restoring reads each file
/// from that ZIP and checks its hash, so a chain of incremental backups restores exactly.
/// </summary>
public sealed class BackupManifest
{
    public int Format { get; set; } = 1;
    public BackupType Type { get; set; } = BackupType.Full;
    public string World { get; set; } = "";
    public DateTime Created { get; set; }

    /// <summary>This backup's own file name.</summary>
    public string Archive { get; set; } = "";

    /// <summary>The backup this one was compared with (null for a full backup).</summary>
    public string? Parent { get; set; }

    /// <summary>The full backup at the start of the chain (this backup's own name for a full backup).</summary>
    public string Base { get; set; } = "";

    /// <summary>Incremental backups since the full one: 0 for a full backup.</summary>
    public int ChainLength { get; set; }

    public List<ManifestFile> Files { get; set; } = [];
    public List<string> ConfigFiles { get; set; } = [];

    /// <summary>Every backup ZIP needed to restore this one, including itself.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> RequiredArchives =>
        Files.Select(f => f.Source).Append(Base).Append(Archive)
            .Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <param name="Path">"World/db/000005.ldb": the same layout as the server's worlds folder.</param>
/// <param name="Modified">Last-write time (UTC ticks), used to skip reading files that can't have changed.</param>
/// <param name="Source">The backup ZIP holding this file's contents.</param>
public sealed record ManifestFile(string Path, long Length, long Modified, string Sha256, string Source);

/// <summary>
/// World backups, each a ZIP file at "&lt;location&gt;\world_backups\&lt;world&gt;\yyyy-MM-dd_HH-mm-ss_full.zip" (or _incr).
/// Inside, files sit under a folder named after the world, the same layout as the server's "worlds" folder, with the
/// server's settings files in "server config" and the manifest at the top.
/// </summary>
public static partial class WorldBackup
{
    public const string FolderName = "world_backups";
    /// <summary>Where the worlds of a Preview server are backed up, so they never mix with those of the full release.</summary>
    public const string PreviewFolderName = "world_backups_preview";
    /// <summary>The folder name used by BDS Manager 1.2 and earlier.</summary>
    public const string LegacyFolderName = "world backups";
    public const string BeforeRestoreNote = "before restore";
    public const string ManifestEntry = "backup-manifest.json";
    private const string BeforeRestoreSuffix = "_before-restore";
    private const string FullSuffix = "_full";
    private const string IncrementalSuffix = "_incr";
    private const string ReadyText = "Files are now ready to be copied";
    private const string TimestampFormat = "yyyy-MM-dd_HH-mm-ss";
    private const string StagingFolder = ".staging";
    internal const string PartialExtension = ".partial";

    /// <summary>The longest chain of incremental backups before a new full backup is started.</summary>
    public const int MaxChainLength = 50;

    /// <summary>
    /// Folder inside each backup ZIP holding the server's settings files (allowlist.json, permissions.json,
    /// profanity_filter.wlist, server.properties and packetlimitconfig.json) as they were when the backup was taken.
    /// </summary>
    public const string ConfigFolder = "server config";

    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true };

    // ───────────────────────────── Pausing the server's saving ─────────────────────────────

    /// <summary>
    /// Runs <paramref name="whileHeld"/> with the server's saving paused: "save hold" pauses it, "save query" reports
    /// which files to copy and how many bytes of each, and "save resume" lets the server carry on, whatever happens.
    /// Returns how long saving was paused.
    /// </summary>
    public static async Task<TimeSpan> RunWithSaveHoldAsync(IServerConsole console, TimeSpan timeout,
        Func<IReadOnlyList<BackupFile>, Task> whileHeld, CancellationToken ct = default)
    {
        var lines = Channel.CreateUnbounded<string>();
        void OnLine(string line) => lines.Writer.TryWrite(StripLogPrefix(line));

        var held = false;
        var heldSince = DateTime.UtcNow;
        console.OutputReceived += OnLine;
        try
        {
            if (!console.SendCommand("save hold")) throw new InvalidOperationException(T("The server is not running."));
            held = true;
            heldSince = DateTime.UtcNow;
            var files = await WaitForFileListAsync(console, lines.Reader, timeout, ct);
            await whileHeld(files);
        }
        finally
        {
            console.OutputReceived -= OnLine;
            if (held) console.SendCommand("save resume");
        }
        return DateTime.UtcNow - heldSince;
    }

    /// <summary>
    /// Backs up a running server in this process (BDS Manager itself runs backups in a separate process; see
    /// <see cref="BackupWorker"/>). Files are copied while saving is paused; the ZIP is written after it resumes.
    /// </summary>
    public static async Task<BackupResult> BackupRunningServerAsync(IServerConsole console, string worldsDirectory,
        string worldName, string backupsRoot, int keep, TimeSpan timeout, CancellationToken ct = default, bool incremental = false)
    {
        var copied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resumed = new ManualResetEventSlim();
        Task<BackupResult>? work = null;
        TimeSpan hold;
        try
        {
            hold = await RunWithSaveHoldAsync(console, timeout, async files =>
            {
                var job = new BackupJob
                {
                    WorldsDirectory = worldsDirectory, WorldName = worldName, BackupsRoot = backupsRoot, Keep = keep,
                    Incremental = incremental, Files = files.ToList(), CopyFirst = true,
                    ConfigDirectory = ServerDirectoryOf(worldsDirectory),
                };
                work = Task.Run(() => CreateBackup(job, null, () => { copied.TrySetResult(); resumed.Wait(); }, ct), ct);
                await Task.WhenAny(copied.Task, work);
                if (work.IsFaulted || work.IsCanceled) await work; // failed while copying: report it (saving still resumes)
            }, ct);
        }
        finally
        {
            resumed.Set(); // the ZIP is written only once saving has resumed
        }
        var result = await work!;
        return result with { HoldTime = hold };
    }

    /// <summary>Backs up a world while the server is stopped, by reading the world folder directly.</summary>
    public static BackupResult BackupStoppedServer(string worldsDirectory, string worldName, string backupsRoot, int keep,
        bool incremental = false, IProgress<BackupProgress>? progress = null, CancellationToken ct = default) =>
        CreateBackup(new BackupJob
        {
            WorldsDirectory = worldsDirectory, WorldName = worldName, BackupsRoot = backupsRoot, Keep = keep,
            Incremental = incremental, ConfigDirectory = ServerDirectoryOf(worldsDirectory),
        }, progress, null, ct);

    /// <summary>
    /// Writes the listed files (paths relative to <paramref name="worldsDirectory"/>, each cut to its listed length)
    /// into a new full backup, then keeps only the newest <paramref name="keep"/> backups of the world.
    /// </summary>
    public static BackupResult CreateSnapshot(string worldsDirectory, string worldName, IReadOnlyList<BackupFile> files,
        string backupsRoot, int keep, string? configDirectory = null) =>
        CreateBackup(new BackupJob
        {
            WorldsDirectory = worldsDirectory, WorldName = worldName, BackupsRoot = backupsRoot, Keep = keep,
            Files = files.ToList(), ConfigDirectory = configDirectory,
        });

    private static async Task<IReadOnlyList<BackupFile>> WaitForFileListAsync(IServerConsole console,
        ChannelReader<string> lines, TimeSpan timeout, CancellationToken ct)
    {
        using var overall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overall.CancelAfter(timeout);
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), overall.Token);
                while (lines.TryRead(out _)) { } // ignore output from before this query
                console.SendCommand("save query");

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                attempt.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    while (true)
                    {
                        var line = await lines.ReadAsync(attempt.Token);
                        var at = line.IndexOf(ReadyText, StringComparison.OrdinalIgnoreCase);
                        if (at < 0) continue; // e.g. "A previous save has not been completed."
                        var rest = line[(at + ReadyText.Length)..].TrimStart('.', ' ');
                        if (rest.Length == 0) rest = await lines.ReadAsync(attempt.Token);
                        return ParseFileList(rest);
                    }
                }
                catch (OperationCanceledException) when (!overall.IsCancellationRequested)
                {
                    // Not ready yet: ask again.
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(T($"The server did not finish preparing the backup within {timeout.TotalSeconds:N0} seconds."));
        }
    }

    /// <summary>Parses "world/db/000005.ldb:2048, world/db/CURRENT:16, …" from "save query".</summary>
    public static IReadOnlyList<BackupFile> ParseFileList(string text)
    {
        var files = new List<BackupFile>();
        foreach (var part in text.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.LastIndexOf(':');
            if (colon <= 0 || !long.TryParse(part[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var length))
                throw new InvalidDataException(T($"Unexpected entry in the server's backup file list: \"{part}\""));
            files.Add(new BackupFile(part[..colon], length));
        }
        if (files.Count == 0) throw new InvalidDataException(T("The server reported no files to back up."));
        return files;
    }

    [GeneratedRegex(@"^(NO LOG FILE! - )?\[\d{4}-\d{2}-\d{2}[^\]]*\]\s*")]
    private static partial Regex LogPrefix();

    public static string StripLogPrefix(string line) => LogPrefix().Replace(line, "");

    // ───────────────────────────── The backup engine ─────────────────────────────

    /// <summary>
    /// Makes one backup. A full backup stores every file; an incremental one stores only files that changed since the
    /// newest backup in the chain. A file is only read if its size or time differs from that backup, and only stored
    /// if its SHA-256 hash differs too. The new ZIP is checked against its manifest before it's given its final name,
    /// and a full backup is made read-only (the locked master). Afterwards older backups are pruned, never removing a
    /// backup that a kept one still needs.
    /// </summary>
    /// <param name="onFilesCopied">Called once the files have been read from the world folder (or copied to staging).</param>
    public static BackupResult CreateBackup(BackupJob job, IProgress<BackupProgress>? progress = null,
        Action? onFilesCopied = null, CancellationToken ct = default)
    {
        var worldsDir = Path.GetFullPath(job.WorldsDirectory);
        var world = job.WorldName;
        var worldRoot = Path.Combine(job.BackupsRoot, world);
        var worldDir = Path.Combine(worldsDir, world);
        if (job.Files == null && !Directory.Exists(worldDir))
            throw new DirectoryNotFoundException(T($"The world folder \"{world}\" does not exist yet."));
        Directory.CreateDirectory(worldRoot);
        CleanUpLeftovers(job);

        // 1. The files, with their times.
        progress?.Report(new BackupProgress(T("Listing the world's files"), 0, 0, null));
        List<(BackupFile File, long Modified)> files;
        var fromWorld = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // read straight from the world folder, never staged
        if (job.Files is { } listed)
        {
            files = listed.Select(f => (new BackupFile(f.RelativePath.Replace('\\', '/'), f.Length),
                File.GetLastWriteTimeUtc(WorldFilePath(worldsDir, world, f)).Ticks)).ToList();
            // The rest of the world folder (packs, pack lists…) isn't written by the server, so it is read from the world
            // folder after saving resumes rather than copied while saving is paused.
            var unlisted = UnlistedWorldFiles(worldsDir, world, files.Select(f => f.File.RelativePath)).ToList();
            files.AddRange(unlisted);
            fromWorld.UnionWith(unlisted.Select(u => u.File.RelativePath));
        }
        else
        {
            files = new DirectoryInfo(worldDir).EnumerateFiles("*", SearchOption.AllDirectories)
                .Select(f => (new BackupFile(Path.GetRelativePath(worldsDir, f.FullName).Replace('\\', '/'), f.Length), f.LastWriteTimeUtc.Ticks))
                .ToList();
        }

        // 2. Full or incremental, and what to read: files whose size and time match the previous backup are unchanged.
        string? fullReason = null;
        BackupManifest? parent = null;
        if (job.Incremental) (parent, fullReason) = FindParent(worldRoot, world, job.Keep);
        var type = parent == null ? BackupType.Full : BackupType.Incremental;
        var previous = parent?.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase) ?? [];

        var manifestFiles = new List<ManifestFile>();
        var toRead = new List<(BackupFile File, long Modified)>();
        foreach (var (file, modified) in files)
        {
            if (previous.TryGetValue(file.RelativePath, out var before) && before.Length == file.Length && before.Modified == modified)
                manifestFiles.Add(before); // unchanged: its contents stay in the backup that already holds them
            else
                toRead.Add((file, modified));
        }

        // 3. With the server running, copy what has to be read while its saving is paused.
        var readRoot = worldsDir;
        string? staging = null;
        try
        {
            if (job.CopyFirst && toRead.Count > 0)
            {
                staging = Path.Combine(job.BackupsRoot, StagingFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
                StageFiles(worldsDir, world, toRead.Select(t => t.File).Where(f => !fromWorld.Contains(f.RelativePath)).ToList(), staging, progress, ct);
                readRoot = staging;
            }
            onFilesCopied?.Invoke();

            // 4. Write the ZIP.
            var stamp = DateTime.Now.ToString(TimestampFormat, CultureInfo.InvariantCulture);
            var kind = type == BackupType.Full ? FullSuffix : IncrementalSuffix;
            // Several backups in the same second are numbered (_2, _3, …) so their order is never ambiguous.
            var taken = Directory.GetFiles(worldRoot, stamp + "*.zip").Select(p => BackupName().Match(Path.GetFileNameWithoutExtension(p)))
                .Where(m => m.Success && m.Groups["stamp"].Value == stamp).Select(SequenceOf).ToList();
            if (Directory.Exists(Path.Combine(worldRoot, stamp))) taken.Add(1);
            var sequence = taken.Count == 0 ? 1 : taken.Max() + 1;
            var archive = Path.Combine(worldRoot, (sequence == 1 ? stamp : $"{stamp}_{sequence}") + kind + job.Suffix + ".zip");
            var name = Path.GetFileName(archive);
            var partial = archive + PartialExtension;

            var changed = 0;
            long changedBytes = 0, done = 0;
            var total = toRead.Sum(t => t.File.Length);
            var step = type == BackupType.Full ? T("Compressing the world") : T("Comparing and compressing changed files");
            var manifest = new BackupManifest
            {
                Type = type, World = world, Created = DateTime.Now, Archive = name, Parent = parent?.Archive,
                Base = parent?.Base ?? name, ChainLength = parent == null ? 0 : parent.ChainLength + 1,
            };
            try
            {
                using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
                {
                    if (CleanNote(job.Note) is { } note) zip.Comment = note;
                    foreach (var (file, modified) in toRead)
                    {
                        ct.ThrowIfCancellationRequested();
                        var source = WorldFilePath(fromWorld.Contains(file.RelativePath) ? worldsDir : readRoot, world, file);
                        progress?.Report(new BackupProgress(step, done, total, file.RelativePath));

                        // Same size as before: compare hashes first, and only store the file if its contents changed.
                        if (previous.TryGetValue(file.RelativePath, out var before) && before.Length == file.Length)
                        {
                            string hash;
                            using (var input = OpenPrefix(source, file.Length))
                                hash = HashBytes(input, file.Length, ct);
                            if (hash.Equals(before.Sha256, StringComparison.OrdinalIgnoreCase))
                            {
                                manifestFiles.Add(before with { Modified = modified });
                                done += file.Length;
                                continue;
                            }
                        }

                        var entry = zip.CreateEntry(file.RelativePath, CompressionLevel.Fastest);
                        entry.LastWriteTime = ZipTime(new DateTime(modified, DateTimeKind.Utc));
                        string written;
                        using (var input = OpenPrefix(source, file.Length))
                        using (var output = entry.Open())
                            written = CopyAndHash(input, output, file.Length, ct, n =>
                            {
                                done += n;
                                progress?.Report(new BackupProgress(step, done, total, file.RelativePath));
                            });
                        manifestFiles.Add(new ManifestFile(file.RelativePath, file.Length, modified, written, name));
                        changed++;
                        changedBytes += file.Length;
                    }

                    // The server's settings files, so a restore can bring them back too: in every backup, full or not.
                    if (job.ConfigDirectory is { } configDir)
                        foreach (var configName in ProtectedFiles.All)
                        {
                            var configPath = Path.Combine(configDir, configName);
                            if (!File.Exists(configPath)) continue;
                            var entry = zip.CreateEntry($"{ConfigFolder}/{configName}", CompressionLevel.Fastest);
                            entry.LastWriteTime = ZipTime(File.GetLastWriteTimeUtc(configPath));
                            using var input = new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            using var output = entry.Open();
                            input.CopyTo(output);
                            manifest.ConfigFiles.Add(configName);
                        }
                    if (job.NetworkSettings is { } network)
                    {
                        using var output = new StreamWriter(zip.CreateEntry($"{ConfigFolder}/{InstanceNetwork.FileName}", CompressionLevel.Fastest).Open());
                        output.Write(network);
                        manifest.ConfigFiles.Add(InstanceNetwork.FileName);
                    }

                    manifest.Files = manifestFiles.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
                    using (var output = zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal).Open())
                        JsonSerializer.Serialize(output, manifest, ManifestJson);
                }

                // 5. Check the new ZIP before trusting it: every stored file must read back with the right hash.
                Verify(partial, manifest, progress, ct);
                File.Move(partial, archive);
                if (type == BackupType.Full) File.SetAttributes(archive, File.GetAttributes(archive) | FileAttributes.ReadOnly);
            }
            catch
            {
                TryDeleteFile(partial);
                throw;
            }

            // 6. Prune, keeping anything a kept backup still needs.
            progress?.Report(new BackupProgress(T("Finishing"), 1, 1, null));
            Prune(worldRoot, world, job.Keep);
            return new BackupResult(archive, files.Count, files.Sum(f => f.File.Length), new FileInfo(archive).Length, TimeSpan.Zero)
            {
                Type = type,
                ChangedFiles = changed,
                ChangedBytes = changedBytes,
                FullBackupReason = job.Incremental && type == BackupType.Full ? fullReason : null,
            };
        }
        finally
        {
            if (staging != null) TryDeleteDirectory(staging);
        }
    }

    /// <summary>
    /// The newest backup of the world that an incremental backup can be added to, or null and the reason a full
    /// backup is needed: none yet, its chain is incomplete, or the chain is long enough to start a new one.
    /// </summary>
    private static (BackupManifest? Parent, string? Reason) FindParent(string worldRoot, string world, int keep)
    {
        var limit = Math.Min(keep - 1, MaxChainLength);
        if (limit < 1) return (null, "only one backup of each world is kept, so every backup is a full one");
        var imported = ImportedIn(worldRoot); // another server's backups: this world's own chain doesn't build on them
        var newest = ListBackups(worldRoot, world).FirstOrDefault(b =>
            b.Type is BackupType.Full or BackupType.Incremental && !imported.Contains(Path.GetFileName(b.Path)));
        if (newest == null) return (null, "there is no full backup of this world yet, so this one becomes the locked master");
        var manifest = TryReadManifest(newest.Path);
        if (manifest == null) return (null, "the newest backup can't be read, so a new full backup was made");
        if (MissingArchives(worldRoot, manifest).Count > 0)
            return (null, "the newest backup's chain is incomplete, so a new full backup was made");
        if (manifest.ChainLength >= limit)
            return (null, $"the chain reached {manifest.ChainLength} incremental backups, so a new full backup starts a new chain");
        return (manifest, null);
    }

    /// <summary>
    /// The rest of the world folder, for a backup of a running server: "save query" lists only the files the server
    /// itself writes (the world database, level.dat and so on), so the world's behavior_packs and resource_packs folders,
    /// its world_behavior_packs.json and world_resource_packs.json, and any other file in it are added from the folder.
    /// Database files the server didn't list are left out: they are not part of the world it is holding still.
    /// </summary>
    public static IEnumerable<(BackupFile File, long Modified)> UnlistedWorldFiles(string worldsDirectory, string worldName,
        IEnumerable<string> listed)
    {
        var worldsDir = Path.GetFullPath(worldsDirectory);
        var worldDir = Path.Combine(worldsDir, worldName);
        if (!Directory.Exists(worldDir)) yield break;
        var known = new HashSet<string>(listed.Select(p => p.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
        var database = worldName + "/db/";
        foreach (var file in new DirectoryInfo(worldDir).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(worldsDir, file.FullName).Replace('\\', '/');
            if (known.Contains(relative) || relative.StartsWith(database, StringComparison.OrdinalIgnoreCase)) continue;
            yield return (new BackupFile(relative, file.Length), file.LastWriteTimeUtc.Ticks);
        }
    }

    /// <summary>Copies the listed length of each file into a staging folder with the same layout as "worlds".</summary>
    private static void StageFiles(string worldsDirectory, string worldName, IReadOnlyList<BackupFile> files, string staging,
        IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(staging);
        long done = 0;
        var total = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new BackupProgress(T("Copying world files (saving is paused)"), done, total, file.RelativePath));
            var source = WorldFilePath(worldsDirectory, worldName, file);
            var target = Path.Combine(staging, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = OpenPrefix(source, file.Length);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            CopyBytes(input, output, file.Length);
            done += file.Length;
        }
    }

    private static void Verify(string zipPath, BackupManifest manifest, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var own = manifest.Files.Where(f => f.Source.Equals(manifest.Archive, StringComparison.OrdinalIgnoreCase)).ToList();
        long done = 0;
        var total = own.Sum(f => f.Length);
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.GetEntry(ManifestEntry) == null) throw new IOException(T("The new backup is incomplete (no manifest)."));
        foreach (var file in own)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new BackupProgress(T("Checking the new backup"), done, total, file.Path));
            var entry = zip.GetEntry(file.Path) ?? throw new IOException(T($"The new backup is missing {file.Path}."));
            using var input = entry.Open();
            if (!HashBytes(input, file.Length, ct).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException(T($"The new backup didn't read back correctly ({file.Path}). It was not kept."));
            done += file.Length;
        }
    }

    /// <summary>Removes what an interrupted backup left behind: unfinished ZIPs and staging copies.</summary>
    public static void CleanUpLeftovers(BackupJob job)
    {
        var worldRoot = Path.Combine(job.BackupsRoot, job.WorldName);
        if (Directory.Exists(worldRoot))
            foreach (var partial in Directory.GetFiles(worldRoot, "*" + PartialExtension)) TryDeleteFile(partial);
        TryDeleteDirectory(Path.Combine(job.BackupsRoot, StagingFolder));
    }

    /// <summary>The server folder: the one that contains "worlds".</summary>
    private static string? ServerDirectoryOf(string worldsDirectory) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldsDirectory)));

    /// <summary>
    /// Keeps the newest <paramref name="keep"/> backups of the world, plus every backup they need to be restored (the
    /// full backup and earlier incremental ones in their chain), plus the newest full backup. Deletes the rest.
    /// Imported backups don't count and are never deleted: only the user does that.
    /// </summary>
    private static void Prune(string worldRoot, string world, int keep)
    {
        var imported = ImportedIn(worldRoot);
        var (kept, all) = (new List<WorldBackupInfo>(), new List<WorldBackupInfo>());
        foreach (var backup in ListBackups(worldRoot, world)) (imported.Contains(Path.GetFileName(backup.Path)) ? kept : all).Add(backup);
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var backup in all.Take(Math.Max(1, keep)).Concat(kept))
        {
            needed.Add(Path.GetFileName(backup.Path));
            if (backup.Type is BackupType.Full or BackupType.Incremental && TryReadManifest(backup.Path) is { } manifest)
                foreach (var archive in manifest.RequiredArchives) needed.Add(archive);
        }
        if (all.FirstOrDefault(b => b.Type == BackupType.Full) is { } master) needed.Add(Path.GetFileName(master.Path));

        foreach (var old in all.Where(b => !needed.Contains(Path.GetFileName(b.Path))))
        {
            try
            {
                if (old.IsZip) DeleteArchive(old.Path);
                else Directory.Delete(old.Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The file in a world's backup folder that names the backups imported from elsewhere, one on each line.</summary>
    internal const string ImportedList = ".imported";

    /// <summary>The names of the imported backups in a world's backup folder.</summary>
    public static IReadOnlySet<string> ImportedIn(string worldBackupDirectory)
    {
        var list = Path.Combine(worldBackupDirectory, ImportedList);
        return (File.Exists(list) ? File.ReadAllLines(list) : []).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Notes that a backup is an imported one. Done before it is in place, so it's never there without the mark.</summary>
    internal static void MarkImported(string worldBackupDirectory, string name)
    {
        if (!ImportedIn(worldBackupDirectory).Contains(name)) File.AppendAllLines(Path.Combine(worldBackupDirectory, ImportedList), [name]);
    }

    /// <summary>Deletes a backup ZIP, including a locked (read-only) full backup.</summary>
    public static void DeleteArchive(string path)
    {
        Unlock(path);
        File.Delete(path);
    }

    /// <summary>Clears the read-only lock on a full backup, so it can be deleted or moved to the Recycle Bin.</summary>
    public static void Unlock(string path)
    {
        if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
    }

    private static string WorldFilePath(string worldsDirectory, string worldName, BackupFile file)
    {
        var worldDir = Path.Combine(Path.GetFullPath(worldsDirectory), worldName) + Path.DirectorySeparatorChar;
        var source = Path.GetFullPath(Path.Combine(worldsDirectory, file.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!source.StartsWith(worldDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(T($"The server listed a file outside the world folder: {file.RelativePath}"));
        return source;
    }

    /// <summary>Opens a file for copying its first <paramref name="length"/> bytes: the server may still be appending to it.</summary>
    private static FileStream OpenPrefix(string source, long length)
    {
        var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16,
            FileOptions.SequentialScan);
        if (input.Length < length)
        {
            input.Dispose();
            throw new IOException(T($"{Path.GetFileName(source)} is shorter than the server reported ({input.Length:N0} < {length:N0} bytes)."));
        }
        return input;
    }

    private static void CopyBytes(Stream input, Stream output, long length)
    {
        var buffer = new byte[1 << 16];
        for (var remaining = length; remaining > 0;)
        {
            var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (n == 0) throw new EndOfStreamException();
            output.Write(buffer, 0, n);
            remaining -= n;
        }
    }

    /// <summary>Copies <paramref name="length"/> bytes and returns their SHA-256, in one pass.</summary>
    private static string CopyAndHash(Stream input, Stream output, long length, CancellationToken ct, Action<int>? advanced = null)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 17];
        for (var remaining = length; remaining > 0;)
        {
            ct.ThrowIfCancellationRequested();
            var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (n == 0) throw new EndOfStreamException();
            sha.AppendData(buffer, 0, n);
            output.Write(buffer, 0, n);
            remaining -= n;
            advanced?.Invoke(n);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    internal static string HashBytes(Stream input, long length, CancellationToken ct) =>
        CopyAndHash(input, Stream.Null, length, ct);

    /// <summary>ZIP entries hold local times from 1980 to 2107.</summary>
    internal static DateTimeOffset ZipTime(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return local.Year is < 1980 or > 2107 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero) : new DateTimeOffset(local);
    }

    // ───────────────────────────── Listing ─────────────────────────────

    [GeneratedRegex(@"^(?<stamp>\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})(_(?<n>\d+))?(?<type>_full|_incr)?(?<before>_before-restore)?$")]
    private static partial Regex BackupName();

    private static int SequenceOf(Match match) =>
        match.Groups["n"].Success && int.TryParse(match.Groups["n"].Value, CultureInfo.InvariantCulture, out var n) ? n : 1;

    /// <summary>The order backups were made in: their time, then their number within the same second.</summary>
    private static int SequenceOf(string path) =>
        BackupName().Match(File.Exists(path) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path)) is { Success: true } m ? SequenceOf(m) : 1;

    /// <summary>Every backup of every world under the "world_backups" folder, newest first.</summary>
    public static IReadOnlyList<WorldBackupInfo> ListAllBackups(string backupsRoot) =>
        !Directory.Exists(backupsRoot) ? [] :
        Directory.GetDirectories(backupsRoot)
            .Where(d => !Path.GetFileName(d).StartsWith('.'))
            .SelectMany(d => ListBackups(d, Path.GetFileName(d)))
            .OrderByDescending(b => b.Created)
            .ThenByDescending(b => SequenceOf(b.Path))
            .ToList();

    /// <summary>Backups of one world (its folder under "world_backups"), newest first.</summary>
    public static IReadOnlyList<WorldBackupInfo> ListBackups(string worldBackupDirectory, string worldName)
    {
        if (!Directory.Exists(worldBackupDirectory)) return [];
        var found = new List<WorldBackupInfo>();

        foreach (var zip in Directory.GetFiles(worldBackupDirectory, "*.zip"))
            if (Describe(zip, worldName, isZip: true) is { } info) found.Add(info);

        // Folders from earlier versions of BDS Manager, which stored backups uncompressed.
        foreach (var folder in Directory.GetDirectories(worldBackupDirectory))
            if (Describe(folder, worldName, isZip: false) is { } info) found.Add(info);

        return found.OrderByDescending(b => b.Created).ThenByDescending(b => SequenceOf(b.Path))
            .ThenByDescending(b => Path.GetFileName(b.Path), StringComparer.Ordinal).ToList();
    }

    private static WorldBackupInfo? Describe(string path, string worldName, bool isZip)
    {
        var name = isZip ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
        var match = BackupName().Match(name);
        if (!match.Success || (!isZip && match.Groups["type"].Success)) return null;
        var created = DateTime.ParseExact(match.Groups["stamp"].Value, TimestampFormat, CultureInfo.InvariantCulture);
        long size;
        try
        {
            size = isZip
                ? new FileInfo(path).Length
                : Directory.GetFiles(path, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            size = 0;
        }
        var type = !isZip ? BackupType.Folder
            : match.Groups["type"].Value == FullSuffix ? BackupType.Full
            : match.Groups["type"].Value == IncrementalSuffix ? BackupType.Incremental
            : BackupType.Legacy;
        return new WorldBackupInfo(worldName, created, path, isZip, size,
            match.Groups["before"].Success ? BeforeRestoreNote : null, type,
            type is BackupType.Full or BackupType.Incremental ? ReadNote(path) : null);
    }

    public const int MaxNoteLength = 100;

    /// <summary>The note on one line and not too long, or null if there is nothing in it.</summary>
    public static string? CleanNote(string? note)
    {
        note = string.Join(' ', (note ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (note.Length > MaxNoteLength) note = note[..(char.IsHighSurrogate(note[MaxNoteLength - 1]) ? MaxNoteLength - 1 : MaxNoteLength)];
        return note.Length == 0 ? null : note;
    }

    // Backups don't change once made, so each ZIP is opened for its note only once, not whenever the list is filled.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Written, string? Note)> Notes = new(StringComparer.OrdinalIgnoreCase);

    private static string? ReadNote(string zipPath)
    {
        try
        {
            var written = File.GetLastWriteTimeUtc(zipPath);
            if (Notes.TryGetValue(zipPath, out var known) && known.Written == written) return known.Note;
            using var zip = ZipFile.OpenRead(zipPath);
            var note = CleanNote(zip.Comment);
            Notes[zipPath] = (written, note);
            return note;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null; // still listed, without its note
        }
    }

    /// <summary>The version of Minecraft that last opened the world in a backup. Null if that can't be told.</summary>
    public static (string Version, bool Preview)? OpenedWith(WorldBackupInfo backup)
    {
        try
        {
            if (!backup.IsZip)
            {
                using var file = File.OpenRead(Path.Combine(WorldIn(backup), "level.dat"));
                return LevelDat.OpenedWith(LevelDat.ReadValues(file));
            }
            string? path = null;
            var zipPath = backup.Path;
            if (TryReadManifest(backup.Path) is { Files: not null } manifest)
            {
                // An incremental backup can have it in an earlier one, in the same folder.
                if (manifest.Files.FirstOrDefault(f => f.Path.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase) && f.Path.Count(c => c == '/') == 1) is not { } level) return null;
                path = level.Path;
                zipPath = Path.Combine(Path.GetDirectoryName(backup.Path)!, Path.GetFileName(level.Source));
            }
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = path != null ? zip.GetEntry(path) : zip.Entries.FirstOrDefault(e => e.Name.Equals("level.dat", StringComparison.OrdinalIgnoreCase));
            if (entry is null or { Length: > 64 << 20 }) return null;
            using var data = new MemoryStream();
            using (var stream = entry.Open()) stream.CopyTo(data);
            data.Position = 0;
            return LevelDat.OpenedWith(LevelDat.ReadValues(data));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The manifest of a full or incremental backup, or null if it has none or can't be read.</summary>
    public static BackupManifest? TryReadManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return TryReadManifest(zip);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    public static BackupManifest? TryReadManifest(ZipArchive zip)
    {
        if (zip.GetEntry(ManifestEntry) is not { } entry) return null;
        try
        {
            using var stream = entry.Open();
            return JsonSerializer.Deserialize<BackupManifest>(stream, ManifestJson);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    private static List<string> MissingArchives(string worldRoot, BackupManifest manifest) =>
        manifest.RequiredArchives.Where(a => !File.Exists(Path.Combine(worldRoot, a))).ToList();

    /// <summary>Backups that a full or incremental backup needs but that no longer exist (empty if it can be restored).</summary>
    public static IReadOnlyList<string> MissingArchives(WorldBackupInfo backup) =>
        backup.Type is BackupType.Full or BackupType.Incremental && TryReadManifest(backup.Path) is { } manifest
            ? MissingArchives(Path.GetDirectoryName(backup.Path)!, manifest)
            : [];

    /// <summary>Later backups that need <paramref name="backup"/> to be restored: deleting it would break them.</summary>
    public static IReadOnlyList<WorldBackupInfo> DependentsOf(WorldBackupInfo backup)
    {
        if (backup.Type is not (BackupType.Full or BackupType.Incremental)) return [];
        var name = Path.GetFileName(backup.Path);
        return ListBackups(Path.GetDirectoryName(backup.Path)!, backup.World)
            .Where(b => b.Path != backup.Path && b.Type == BackupType.Incremental)
            .Where(b => TryReadManifest(b.Path)?.RequiredArchives.Contains(name, StringComparer.OrdinalIgnoreCase) == true)
            .ToList();
    }

    /// <summary>
    /// What deleting <paramref name="selection"/> really deletes. Incremental backups that need a selected backup can't be
    /// restored without it, so they go too: deleting a full backup deletes every incremental backup built on it.
    /// <see cref="DeletionPlan.All"/> is in a safe order: incremental backups newest first, full backups last, so a
    /// failure part-way never leaves an incremental backup whose full backup is gone.
    /// </summary>
    public static DeletionPlan PlanDeletion(IReadOnlyList<WorldBackupInfo> selection)
    {
        var selected = selection.DistinctBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var selectedPaths = selected.Select(b => b.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chains = new List<(WorldBackupInfo Full, IReadOnlyList<WorldBackupInfo> Incrementals)>();
        var alsoDeleted = new List<WorldBackupInfo>();
        var alsoPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var backup in selected)
        {
            var dependents = DependentsOf(backup);
            if (backup.Type == BackupType.Full && dependents.Count > 0) chains.Add((backup, dependents));
            foreach (var dependent in dependents)
                if (!selectedPaths.Contains(dependent.Path) && alsoPaths.Add(dependent.Path))
                    alsoDeleted.Add(dependent);
        }
        var all = selected.Concat(alsoDeleted)
            .OrderBy(b => b.Type is BackupType.Full or BackupType.Legacy or BackupType.Folder ? 1 : 0)
            .ThenByDescending(b => b.Created)
            .ThenByDescending(b => SequenceOf(b.Path))
            .ToList();
        return new DeletionPlan(all, chains, alsoDeleted);
    }

    /// <summary>For an incremental backup: the full backup and how many incremental backups it is rebuilt from.</summary>
    public static (string? Base, int Incrementals) ChainOf(WorldBackupInfo backup) =>
        backup.Type == BackupType.Incremental && TryReadManifest(backup.Path) is { } manifest
            ? (manifest.Base, manifest.RequiredArchives.Count(a => !a.Equals(manifest.Base, StringComparison.OrdinalIgnoreCase)))
            : (null, 0);

    // ───────────────────────────── Renamed folder ─────────────────────────────

    /// <summary>
    /// Moves backups from the old "world backups" folder in <paramref name="location"/> to "world_backups".
    /// If "world_backups" doesn't exist yet the folder is simply renamed; otherwise each backup is moved across
    /// unless one with the same name is already there. Returns a message for the log, or null if there was nothing to do.
    /// </summary>
    public static string? MigrateLegacyFolder(string location)
    {
        var legacy = Path.Combine(location, LegacyFolderName);
        var current = Path.Combine(location, FolderName);
        if (!Directory.Exists(legacy)) return null;

        if (!Directory.Exists(current))
        {
            Directory.Move(legacy, current);
            return $"Renamed the backups folder \"{LegacyFolderName}\" to \"{FolderName}\" in {location}.";
        }

        var moved = 0;
        var left = 0;
        foreach (var worldDir in Directory.GetDirectories(legacy))
        {
            var world = Path.GetFileName(worldDir);
            if (world.StartsWith('.')) { TryDeleteDirectory(worldDir); continue; } // leftover staging
            var targetWorld = Path.Combine(current, world);
            Directory.CreateDirectory(targetWorld);
            foreach (var entry in Directory.GetFileSystemEntries(worldDir))
            {
                var target = Path.Combine(targetWorld, Path.GetFileName(entry));
                if (File.Exists(target) || Directory.Exists(target)) { left++; continue; }
                if (Directory.Exists(entry)) Directory.Move(entry, target);
                else File.Move(entry, target);
                moved++;
            }
            if (!Directory.EnumerateFileSystemEntries(worldDir).Any()) Directory.Delete(worldDir);
        }
        if (!Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy);
        return $"Moved {moved} backup(s) from \"{LegacyFolderName}\" to \"{FolderName}\" in {location}." +
               (left > 0 ? $" {left} item(s) with the same name were left in \"{LegacyFolderName}\"." : "");
    }

    // ───────────────────────────── Restoring ─────────────────────────────

    /// <summary>Names of the settings files saved in a backup (none for folder backups from earlier versions).</summary>
    public static IReadOnlyList<string> ConfigFilesIn(WorldBackupInfo backup) =>
        backup.IsZip ? ReadConfigFiles(backup.Path).Keys.Order(StringComparer.OrdinalIgnoreCase).ToList() : [];

    /// <summary>One settings file from a backup as text, or null if the backup doesn't have it.</summary>
    public static string? ReadConfigFile(WorldBackupInfo backup, string name) =>
        backup.IsZip && ReadConfigFiles(backup.Path).TryGetValue(name, out var bytes) ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    private static Dictionary<string, byte[]> ReadConfigFiles(string zipPath)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !parts[0].Equals(ConfigFolder, StringComparison.OrdinalIgnoreCase)) continue;
            if (!ProtectedFiles.IsProtected(parts[1]) && !parts[1].Equals(InstanceNetwork.FileName, StringComparison.OrdinalIgnoreCase)) continue; // only the known settings files
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            files[parts[1]] = memory.ToArray();
        }
        return files;
    }

    /// <summary>
    /// Replaces the world folder with the backup's contents. The backup is unpacked and checked first (for a full or
    /// incremental backup, every file is read from the ZIP that holds it and its hash checked); then, if the world
    /// folder exists, it is backed up (as a "before restore" full backup that pruning doesn't remove straight away) and
    /// swapped for the restored copy. With <paramref name="restoreConfig"/>, the settings files saved in the backup are
    /// also put back into the server folder, but not <see cref="InstanceNetwork"/> (the current ones are copied to <paramref name="configBackupDir"/> first).
    /// The server must not be using the world.
    /// </summary>
    public static RestoreResult Restore(WorldBackupInfo backup, string worldsDirectory, string backupsRoot,
        bool restoreConfig = false, string? configBackupDir = null, string? networkSettings = null)
    {
        var worldsDir = Path.GetFullPath(worldsDirectory);
        // Read the settings files up front, so a damaged backup is caught before anything changes.
        var config = restoreConfig && backup.IsZip ? ReadConfigFiles(backup.Path) : [];
        config.Remove(InstanceNetwork.FileName); // not a file of the server: BDS Manager takes it back itself
        Directory.CreateDirectory(worldsDir);
        var target = Path.Combine(worldsDir, backup.World);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var temp = Path.Combine(worldsDir, $".restore-{stamp}");
        TryDeleteDirectory(temp);

        try
        {
            if (backup.Type is BackupType.Full or BackupType.Incremental) ExtractFromChain(backup, temp);
            else if (backup.IsZip) ExtractWorld(backup.Path, temp);
            else CopyDirectory(WorldIn(backup), temp);

            if (!File.Exists(Path.Combine(temp, "level.dat")) && !Directory.Exists(Path.Combine(temp, "db")))
                throw new InvalidDataException(T("The backup doesn't contain a world (no level.dat or db folder). Nothing was changed."));

            string? safety = null;
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                safety = CreateBackup(new BackupJob
                {
                    WorldsDirectory = worldsDir, WorldName = backup.World, BackupsRoot = backupsRoot, Keep = int.MaxValue,
                    ConfigDirectory = ServerDirectoryOf(worldsDir), NetworkSettings = networkSettings, Suffix = BeforeRestoreSuffix,
                }).ArchivePath;

            var old = Path.Combine(worldsDir, $".replaced-{stamp}");
            DateTime? created = Directory.Exists(target) ? Directory.GetCreationTime(target) : null;
            if (Directory.Exists(target)) Directory.Move(target, old);
            try
            {
                Directory.Move(temp, target);
            }
            catch
            {
                if (Directory.Exists(old) && !Directory.Exists(target)) Directory.Move(old, target);
                throw;
            }
            TryDeleteDirectory(old);
            try { if (created is { } createdAt) Directory.SetCreationTime(target, createdAt); } // keep the world's original date
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

            var restored = new List<string>();
            if (config.Count > 0 && ServerDirectoryOf(worldsDir) is { } serverDir)
            {
                foreach (var (name, bytes) in config.OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var path = Path.Combine(serverDir, name);
                    if (configBackupDir != null && File.Exists(path))
                    {
                        Directory.CreateDirectory(configBackupDir);
                        File.Copy(path, Path.Combine(configBackupDir, name), overwrite: true);
                    }
                    var tmp = path + ".restore-tmp";
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, path, overwrite: true);
                    restored.Add(name);
                }
            }
            return new RestoreResult(target, safety, restored);
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    /// <summary>The world in a folder backup: in a folder with its name (another one if it was imported under a new name), or the backup itself.</summary>
    private static string WorldIn(WorldBackupInfo backup)
    {
        if (Directory.Exists(Path.Combine(backup.Path, backup.World))) return Path.Combine(backup.Path, backup.World);
        return File.Exists(Path.Combine(backup.Path, "level.dat")) ? backup.Path
            : Directory.GetDirectories(backup.Path).FirstOrDefault(d => File.Exists(Path.Combine(d, "level.dat"))) ?? backup.Path;
    }

    /// <summary>
    /// Rebuilds the world from a full or incremental backup: every file in its manifest is read from the backup ZIP
    /// that holds it, checked against its SHA-256 hash and given back its original time.
    /// </summary>
    private static void ExtractFromChain(WorldBackupInfo backup, string destination)
    {
        var manifest = TryReadManifest(backup.Path) ?? throw new InvalidDataException(T("The backup's manifest can't be read. Nothing was changed."));
        var folder = Path.GetDirectoryName(backup.Path)!;
        var missing = MissingArchives(folder, manifest);
        if (missing.Count > 0)
            throw new InvalidDataException(T($"This backup can't be restored because backups it is built on are missing: {string.Join(", ", missing)}. Nothing was changed."));
        if (manifest.Files.Count == 0) throw new InvalidDataException(T("The backup is empty. Nothing was changed."));

        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        var zips = new Dictionary<string, ZipArchive>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in manifest.Files)
            {
                if (!zips.TryGetValue(file.Source, out var zip))
                    zips[file.Source] = zip = ZipFile.OpenRead(Path.Combine(folder, file.Source));
                var entry = zip.GetEntry(file.Path)
                            ?? throw new InvalidDataException(T($"{file.Source} is missing {file.Path}. Nothing was changed."));
                var parts = file.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) throw new InvalidDataException(T($"Unexpected path in backup: {file.Path}. Nothing was changed."));
                var target = Path.GetFullPath(Path.Combine(root, Path.Combine(parts[1..])));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T($"Unsafe path in backup: {file.Path}. Nothing was changed."));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                string hash;
                using (var input = entry.Open())
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                    hash = CopyAndHash(input, output, file.Length, CancellationToken.None);
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T($"{file.Path} in {file.Source} is damaged (its hash doesn't match). Nothing was changed."));
                File.SetLastWriteTimeUtc(target, new DateTime(file.Modified, DateTimeKind.Utc));
            }
        }
        finally
        {
            foreach (var zip in zips.Values) zip.Dispose();
        }
    }

    /// <summary>Unpacks an older backup ZIP into <paramref name="destination"/>, dropping the world folder at the top of each path.</summary>
    private static void ExtractWorld(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        var count = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0) continue; // folder entry
            var parts = entry.FullName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue; // not inside a world folder
            if (parts[0].Equals(ConfigFolder, StringComparison.OrdinalIgnoreCase)) continue; // settings files, handled separately
            var target = Path.GetFullPath(Path.Combine(root, Path.Combine(parts[1..])));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(T($"Unsafe path in backup: {entry.FullName}. Nothing was changed."));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: false);
            count++;
        }
        if (count == 0) throw new InvalidDataException(T("The backup is empty. Nothing was changed."));
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
