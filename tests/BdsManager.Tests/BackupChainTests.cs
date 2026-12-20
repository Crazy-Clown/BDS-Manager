using System.IO.Compression;
using BdsManager;

namespace BdsManager.Tests;

internal static class TestFolders
{
    /// <summary>Deletes a test folder, including read-only (locked master) backups.</summary>
    public static void Delete(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}

/// <summary>Full and incremental backups, the locked master, chains, pruning and restoring from a chain.</summary>
public sealed class BackupChainTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string Worlds => Path.Combine(_root, "worlds");
    private string Backups => Path.Combine(_root, "world_backups");
    private string WorldBackups => Path.Combine(Backups, "My World");

    public BackupChainTests()
    {
        Directory.CreateDirectory(Path.Combine(Worlds, "My World", "db"));
        Write("level.dat", "LEVEL-1");
        Write("db/000005.ldb", "TABLE-5");
        Write("db/000007.ldb", "TABLE-7");
        Write("db/CURRENT", "MANIFEST-000003\n");
        File.WriteAllText(Path.Combine(_root, "server.properties"), "level-name=My World\n# version 1\n");
        File.WriteAllText(Path.Combine(_root, "allowlist.json"), "[]");
    }

    public void Dispose() => TestFolders.Delete(_root);

    private string WorldFile(string relative) => Path.Combine(Worlds, "My World", relative.Replace('/', '\\'));

    /// <summary>Writes a world file and gives it a new time (as the server does), so the quick size-and-time check sees it.</summary>
    private void Write(string relative, string text)
    {
        var path = WorldFile(relative);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref _tick)));
    }

    private static long _tick;

    private BackupResult Backup(bool incremental, int keep = 24) =>
        WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep, incremental);

    private static List<string> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList();
    }

    private WorldBackupInfo Info(BackupResult result) => WorldBackup.ListAllBackups(Backups).Single(b => b.Path == result.ArchivePath);

    private Dictionary<string, string> WorldContents() =>
        Directory.GetFiles(Path.Combine(Worlds, "My World"), "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Path.Combine(Worlds, "My World"), f).Replace('\\', '/'), File.ReadAllText);

    [Fact]
    public void A_note_stays_with_a_full_and_an_incremental_backup()
    {
        BackupResult Noted(bool incremental, string? note) => WorldBackup.CreateBackup(new BackupJob
            { WorldsDirectory = Worlds, WorldName = "My World", BackupsRoot = Backups, Incremental = incremental, Note = note });

        var full = Noted(false, "  Vor dem Schloss: größer, schöner 🏰 \n zweite Zeile ");
        Write("level.dat", "LEVEL-2");
        var changed = Noted(true, "before restore");
        Write("level.dat", "LEVEL-3");
        var none = Noted(true, "   ");

        Assert.Equal((BackupType.Full, "Vor dem Schloss: größer, schöner 🏰 zweite Zeile"), (Info(full).Type, Info(full).UserNote));
        Assert.Equal((BackupType.Incremental, "before restore"), (Info(changed).Type, Info(changed).UserNote));
        Assert.Null(Info(changed).Note); // only the automatic backup before a restore has this one
        Assert.Null(Info(none).UserNote);
        Assert.Equal(WorldBackup.MaxNoteLength, WorldBackup.CleanNote(new string('x', 500))!.Length);
    }

    [Fact]
    public void The_first_backup_is_a_full_locked_master_even_when_incremental_is_asked_for()
    {
        var result = Backup(incremental: true);

        Assert.Equal(BackupType.Full, result.Type);
        Assert.EndsWith("_full.zip", result.ArchivePath);
        Assert.NotNull(result.FullBackupReason);
        Assert.True(File.GetAttributes(result.ArchivePath).HasFlag(FileAttributes.ReadOnly)); // the locked master
        Assert.Equal(4, result.ChangedFiles);
        var manifest = WorldBackup.TryReadManifest(result.ArchivePath)!;
        Assert.Equal(4, manifest.Files.Count);
        Assert.All(manifest.Files, f => Assert.Equal(64, f.Sha256.Length));
        Assert.Contains("server config/server.properties", Entries(result.ArchivePath));
        Assert.Equal(BackupType.Full, Info(result).Type);
    }

    [Fact]
    public void Backups_are_stored_without_compression()
    {
        Write("db/000009.log", new string('a', 100_000)); // would shrink to almost nothing if it were compressed
        var full = Backup(incremental: true);
        Write("db/000009.log", new string('b', 100_000));
        var incremental = Backup(incremental: true);

        foreach (var zip in new[] { full.ArchivePath, incremental.ArchivePath })
        {
            using var archive = ZipFile.OpenRead(zip);
            Assert.All(archive.Entries, e => Assert.Equal(e.Length, e.CompressedLength));
        }
        Assert.Equal(BackupType.Incremental, incremental.Type);
    }

    [Fact]
    public void A_missing_world_fails_without_creating_a_backup_folder()
    {
        var job = new BackupJob { WorldsDirectory = Worlds, WorldName = "No Such World", BackupsRoot = Backups, Keep = 5, Incremental = true };

        Assert.Throws<DirectoryNotFoundException>(() => WorldBackup.CreateBackup(job));
        Assert.False(Directory.Exists(Path.Combine(Backups, "No Such World")));
    }

    [Fact]
    public void An_incremental_backup_stores_only_new_and_changed_files_and_records_deleted_ones()
    {
        Backup(incremental: true);
        Write("level.dat", "LEVEL-2 longer");
        Write("db/000009.ldb", "TABLE-9");
        File.Delete(WorldFile("db/000005.ldb"));

        var result = Backup(incremental: true);

        Assert.Equal(BackupType.Incremental, result.Type);
        Assert.EndsWith("_incr.zip", result.ArchivePath);
        Assert.Equal(2, result.ChangedFiles);
        Assert.False(File.GetAttributes(result.ArchivePath).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(["My World/db/000009.ldb", "My World/level.dat", "backup-manifest.json",
                      "server config/allowlist.json", "server config/server.properties"], Entries(result.ArchivePath));
        var manifest = WorldBackup.TryReadManifest(result.ArchivePath)!;
        Assert.Equal(["My World/db/000007.ldb", "My World/db/000009.ldb", "My World/db/CURRENT", "My World/level.dat"],
            manifest.Files.Select(f => f.Path));
        Assert.Equal(1, manifest.ChainLength);
    }

    [Fact]
    public void A_file_with_the_same_size_but_different_contents_is_caught_by_its_hash()
    {
        Backup(incremental: true);
        Write("db/CURRENT", "MANIFEST-000004\n"); // same length

        var result = Backup(incremental: true);

        Assert.Equal(1, result.ChangedFiles);
        Assert.Contains("My World/db/CURRENT", Entries(result.ArchivePath));
    }

    [Fact]
    public void A_file_that_was_only_touched_is_not_stored_again()
    {
        Backup(incremental: true);
        File.SetLastWriteTimeUtc(WorldFile("level.dat"), DateTime.UtcNow.AddDays(1)); // new time, same contents

        var result = Backup(incremental: true);

        Assert.Equal(0, result.ChangedFiles);
        Assert.DoesNotContain("My World/level.dat", Entries(result.ArchivePath));
    }

    [Fact]
    public void Files_whose_size_and_time_are_unchanged_are_not_even_opened()
    {
        Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        using var locked = new FileStream(WorldFile("db/000005.ldb"), FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Backup(incremental: true); // would fail if it tried to read the locked file

        Assert.Equal(1, result.ChangedFiles);
    }

    [Fact]
    public void Full_backups_are_made_every_time_when_incremental_is_off()
    {
        Backup(incremental: false);
        var second = Backup(incremental: false);

        Assert.Equal(BackupType.Full, second.Type);
        Assert.Null(second.FullBackupReason);
        Assert.Equal(4, second.ChangedFiles);
    }

    [Fact]
    public void Restoring_an_incremental_backup_rebuilds_the_world_exactly_as_it_was()
    {
        Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        Write("db/000009.ldb", "TABLE-9");
        File.Delete(WorldFile("db/000005.ldb"));
        var second = Backup(incremental: true);
        var expected = WorldContents();
        var expectedTime = File.GetLastWriteTimeUtc(WorldFile("level.dat"));
        Write("level.dat", "LEVEL-3");
        Write("db/000011.ldb", "TABLE-11");
        Backup(incremental: true);

        WorldBackup.Restore(Info(second), Worlds, Backups);

        Assert.Equal(expected, WorldContents());
        Assert.Equal(expectedTime, File.GetLastWriteTimeUtc(WorldFile("level.dat"))); // original times come back too
    }

    [Fact]
    public void Every_backup_in_a_chain_restores_its_own_moment()
    {
        var states = new List<(BackupResult Backup, Dictionary<string, string> World)>();
        for (var i = 1; i <= 4; i++)
        {
            Write("level.dat", $"LEVEL-{i}");
            Write($"db/0000{i}0.ldb", $"TABLE-{i}0");
            states.Add((Backup(incremental: true), WorldContents()));
        }

        foreach (var (backup, world) in states)
        {
            WorldBackup.Restore(Info(backup), Worlds, Backups);
            Assert.Equal(world, WorldContents());
        }
    }

    [Fact]
    public void Settings_files_are_saved_in_incremental_backups_and_can_be_restored_from_them()
    {
        Backup(incremental: true);
        File.WriteAllText(Path.Combine(_root, "server.properties"), "level-name=My World\n# version 2\n");
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);
        File.WriteAllText(Path.Combine(_root, "server.properties"), "level-name=My World\n# version 3\n");

        var result = WorldBackup.Restore(Info(second), Worlds, Backups, restoreConfig: true, configBackupDir: Path.Combine(_root, "previous"));

        Assert.Contains("# version 2", File.ReadAllText(Path.Combine(_root, "server.properties")));
        Assert.Contains("server.properties", result.ConfigFilesRestored);
        Assert.Contains("# version 3", File.ReadAllText(Path.Combine(_root, "previous", "server.properties")));
    }

    [Fact]
    public void A_damaged_file_in_the_chain_stops_the_restore_before_the_world_is_touched()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);
        Write("level.dat", "CURRENT WORLD");

        WorldBackup.Unlock(full.ArchivePath);
        using (var zip = ZipFile.Open(full.ArchivePath, ZipArchiveMode.Update))
        {
            zip.GetEntry("My World/db/000005.ldb")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("My World/db/000005.ldb").Open());
            writer.Write("TAMPERS"); // same length, different contents
        }

        var error = Assert.Throws<InvalidDataException>(() => WorldBackup.Restore(Info(second), Worlds, Backups));

        Assert.Contains("damaged", error.Message);
        Assert.Equal("CURRENT WORLD", File.ReadAllText(WorldFile("level.dat")));
    }

    [Fact]
    public void A_missing_master_is_reported_and_the_next_backup_starts_a_new_full_chain()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);
        WorldBackup.DeleteArchive(full.ArchivePath);

        Assert.Equal([Path.GetFileName(full.ArchivePath)], WorldBackup.MissingArchives(Info(second)));
        Assert.Throws<InvalidDataException>(() => WorldBackup.Restore(Info(second), Worlds, Backups));
        var next = Backup(incremental: true);
        Assert.Equal(BackupType.Full, next.Type);
        Assert.Contains("incomplete", next.FullBackupReason);
    }

    [Fact]
    public void A_new_full_backup_starts_when_the_chain_is_as_long_as_the_backups_kept()
    {
        var types = new List<BackupType>();
        for (var i = 0; i < 5; i++)
        {
            Write("level.dat", $"LEVEL-{i}");
            types.Add(Backup(incremental: true, keep: 3).Type);
        }

        Assert.Equal([BackupType.Full, BackupType.Incremental, BackupType.Incremental, BackupType.Full, BackupType.Incremental], types);
    }

    [Fact]
    public void Pruning_keeps_every_backup_a_kept_backup_needs_and_removes_old_chains()
    {
        var made = new List<BackupResult>();
        for (var i = 0; i < 7; i++)
        {
            Write("level.dat", $"LEVEL-{i}");
            made.Add(Backup(incremental: true, keep: 3));
        }

        var left = WorldBackup.ListBackups(WorldBackups, "My World");
        Assert.All(left, b => Assert.Empty(WorldBackup.MissingArchives(b))); // everything left can be restored
        Assert.Contains(left, b => b.Type == BackupType.Full);               // a master is always there
        Assert.Contains(left, b => b.Path == made[^1].ArchivePath);
        Assert.DoesNotContain(left, b => b.Path == made[0].ArchivePath);      // the oldest chain is gone
        Assert.True(left.Count <= 5);
    }

    [Fact]
    public void Backups_that_depend_on_a_master_are_found()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);
        Write("level.dat", "LEVEL-3");
        var third = Backup(incremental: true);

        var dependents = WorldBackup.DependentsOf(Info(full)).Select(b => b.Path).ToList();

        Assert.Equal([third.ArchivePath, second.ArchivePath], dependents);
        // The third backup replaced the only file the second one stored, so it needs just the master and itself.
        Assert.Equal((Path.GetFileName(full.ArchivePath), 1), WorldBackup.ChainOf(Info(third)));
        Assert.Empty(WorldBackup.DependentsOf(Info(second)));
    }

    [Fact]
    public void Deleting_a_full_backup_also_deletes_its_incrementals_newest_first()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);
        Write("level.dat", "LEVEL-3");
        var third = Backup(incremental: true);

        var plan = WorldBackup.PlanDeletion([Info(full)]);

        var chain = Assert.Single(plan.FullChains);
        Assert.Equal(full.ArchivePath, chain.Full.Path);
        Assert.Equal([third.ArchivePath, second.ArchivePath], chain.Incrementals.Select(b => b.Path));
        Assert.Equal([third.ArchivePath, second.ArchivePath], plan.AlsoDeleted.Select(b => b.Path));
        // Incrementals go before the master they're built from.
        Assert.Equal([third.ArchivePath, second.ArchivePath, full.ArchivePath], plan.All.Select(b => b.Path));
    }

    [Fact]
    public void Selecting_a_full_backup_and_its_incrementals_lists_each_once()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var second = Backup(incremental: true);

        var plan = WorldBackup.PlanDeletion([Info(second), Info(full), Info(second)]);

        Assert.Equal([second.ArchivePath, full.ArchivePath], plan.All.Select(b => b.Path));
        Assert.Empty(plan.AlsoDeleted);
        Assert.Single(plan.FullChains);
    }

    [Fact]
    public void Deleting_only_an_incremental_leaves_the_rest_of_the_chain()
    {
        var full = Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        Backup(incremental: true);
        Write("level.dat", "LEVEL-3");
        var third = Backup(incremental: true);

        var plan = WorldBackup.PlanDeletion([Info(third)]);

        Assert.Equal([third.ArchivePath], plan.All.Select(b => b.Path));
        Assert.Empty(plan.FullChains);
        Assert.Empty(plan.AlsoDeleted);
        Assert.Contains(WorldBackup.ListAllBackups(Backups), b => b.Path == full.ArchivePath);
    }

    [Fact]
    public async Task Live_incremental_backups_store_only_what_changed()
    {
        Backup(incremental: true);
        Write("level.dat", "LEVEL-2");
        var console = new FakeConsole("My World/db/000005.ldb:7, My World/db/000007.ldb:7, My World/db/CURRENT:16, My World/level.dat:7");

        var result = await WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 24,
            TimeSpan.FromSeconds(30), incremental: true);

        Assert.Equal(BackupType.Incremental, result.Type);
        Assert.Equal(1, result.ChangedFiles);
        Assert.Equal("save resume", console.Commands[^1]);
    }

    /// <summary>What "save query" lists: only the database and level.dat, as the real server does.</summary>
    private const string ServerFileList = "My World/db/000005.ldb:7, My World/db/000007.ldb:7, My World/db/CURRENT:16, My World/level.dat:7";

    private void AddPacks()
    {
        Directory.CreateDirectory(Path.Combine(Worlds, "My World", "behavior_packs", "mobs", "entities"));
        Directory.CreateDirectory(Path.Combine(Worlds, "My World", "resource_packs", "sounds"));
        Write("behavior_packs/mobs/manifest.json", "{\"header\":{}}");
        Write("behavior_packs/mobs/entities/example_mob.json", "{}");
        Write("resource_packs/sounds/sounds.json", "{\"a\":1}");
        Write("world_behavior_packs.json", "[]");
        Write("world_resource_packs.json", "[]");
        Write("levelname.txt", "My World");
    }

    [Fact]
    public async Task Live_backups_include_the_whole_world_folder_not_just_what_the_server_lists()
    {
        AddPacks();
        Write("db/000003.log", "OLD-LOG"); // a database file the server didn't list: not part of the held world
        var console = new FakeConsole(ServerFileList);

        var result = await WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 24, TimeSpan.FromSeconds(30));

        var entries = Entries(result.ArchivePath);
        Assert.Contains("My World/behavior_packs/mobs/manifest.json", entries);
        Assert.Contains("My World/behavior_packs/mobs/entities/example_mob.json", entries);
        Assert.Contains("My World/resource_packs/sounds/sounds.json", entries);
        Assert.Contains("My World/world_behavior_packs.json", entries);
        Assert.Contains("My World/world_resource_packs.json", entries);
        Assert.Contains("My World/levelname.txt", entries);
        Assert.Contains("My World/db/CURRENT", entries);
        Assert.DoesNotContain("My World/db/000003.log", entries);
    }

    [Fact]
    public async Task Live_incremental_backups_store_only_the_pack_files_that_changed()
    {
        AddPacks();
        await WorldBackup.BackupRunningServerAsync(new FakeConsole(ServerFileList), Worlds, "My World", Backups, keep: 24,
            TimeSpan.FromSeconds(30), incremental: true);
        Write("world_resource_packs.json", "[ { \"pack_id\" : \"x\" } ]"); // only this changed

        var result = await WorldBackup.BackupRunningServerAsync(new FakeConsole(ServerFileList), Worlds, "My World", Backups, keep: 24,
            TimeSpan.FromSeconds(30), incremental: true);

        Assert.Equal(BackupType.Incremental, result.Type);
        Assert.Equal(1, result.ChangedFiles);
        Assert.Contains("My World/world_resource_packs.json", Entries(result.ArchivePath));
        Assert.DoesNotContain("My World/behavior_packs/mobs/manifest.json", Entries(result.ArchivePath));
    }

    [Fact]
    public async Task Restoring_a_live_backup_brings_back_the_packs()
    {
        AddPacks();
        var result = await WorldBackup.BackupRunningServerAsync(new FakeConsole(ServerFileList), Worlds, "My World", Backups, keep: 24,
            TimeSpan.FromSeconds(30), incremental: true);
        Directory.Delete(Path.Combine(Worlds, "My World", "behavior_packs"), recursive: true);
        File.Delete(Path.Combine(Worlds, "My World", "world_resource_packs.json"));

        WorldBackup.Restore(Info(result), Worlds, Backups);

        Assert.Equal("{}", File.ReadAllText(Path.Combine(Worlds, "My World", "behavior_packs", "mobs", "entities", "example_mob.json")));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(Worlds, "My World", "world_resource_packs.json")));
    }

    [Fact]
    public void Several_backups_in_the_same_second_keep_their_order()
    {
        var made = Enumerable.Range(0, 4).Select(i =>
        {
            Write("level.dat", $"LEVEL-{i}");
            return Backup(incremental: true).ArchivePath;
        }).ToList();

        var listed = WorldBackup.ListBackups(WorldBackups, "My World").Select(b => b.Path).ToList();

        Assert.Equal(Enumerable.Reverse(made), listed);
    }

    private sealed class FakeConsole(string fileList) : IServerConsole
    {
        public List<string> Commands { get; } = [];
        public event Action<string>? OutputReceived;

        public bool SendCommand(string command)
        {
            Commands.Add(command);
            if (command == "save query")
                Task.Run(() =>
                {
                    OutputReceived?.Invoke("Data saved. Files are now ready to be copied.");
                    OutputReceived?.Invoke(fileList);
                });
            return true;
        }
    }
}

/// <summary>The separate backup process, run for real (BDS-Manager.exe is copied next to the tests).</summary>
public sealed class BackupWorkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string Worlds => Path.Combine(_root, "worlds");
    private string Backups => Path.Combine(_root, "world_backups");
    private static string Exe => Path.Combine(AppContext.BaseDirectory, "BDS-Manager.exe");

    public BackupWorkerTests()
    {
        Directory.CreateDirectory(Path.Combine(Worlds, "Wörld ✓", "db"));
        File.WriteAllText(Path.Combine(Worlds, "Wörld ✓", "level.dat"), "LEVEL");
        File.WriteAllBytes(Path.Combine(Worlds, "Wörld ✓", "db", "000005.ldb"), RandomBytes(3 << 20));
        File.WriteAllText(Path.Combine(_root, "permissions.json"), "[]");
    }

    public void Dispose() => TestFolders.Delete(_root);

    private static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        new Random(5).NextBytes(bytes);
        return bytes;
    }

    private BackupJob Job(bool incremental = true) => new()
    {
        WorldsDirectory = Worlds, WorldName = "Wörld ✓", BackupsRoot = Backups, Keep = 24, Incremental = incremental, ConfigDirectory = _root,
    };

    [Fact]
    public async Task Backups_run_in_a_separate_process_and_report_progress()
    {
        var progress = new List<BackupProgress>();
        var copied = false;

        var result = await BackupWorker.RunAsync(Job(), new SyncProgress(progress.Add), () => copied = true, exePath: Exe);

        Assert.True(copied);
        Assert.Contains(progress, p => p.Total > 0 && p.File != null);
        Assert.Equal(BackupType.Full, result.Type);
        Assert.True(File.Exists(result.ArchivePath));
        Assert.Equal(["permissions.json"], WorldBackup.TryReadManifest(result.ArchivePath)!.ConfigFiles);

        File.WriteAllText(Path.Combine(Worlds, "Wörld ✓", "level.dat"), "LEVEL-2");
        var second = await BackupWorker.RunAsync(Job(), exePath: Exe);
        Assert.Equal(BackupType.Incremental, second.Type);
        Assert.Equal(1, second.ChangedFiles);
    }

    [Fact]
    public async Task Errors_in_the_backup_process_come_back_as_exceptions()
    {
        var job = Job();
        job.WorldName = "No Such World";

        var error = await Assert.ThrowsAsync<IOException>(() => BackupWorker.RunAsync(job, exePath: Exe));

        Assert.Contains("No Such World", error.Message);
    }

    [Fact]
    public async Task Cancelling_stops_the_process_and_leaves_nothing_behind()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackupWorker.RunAsync(Job(), ct: cancel.Token, exePath: Exe));

        Assert.Empty(Directory.Exists(Backups) ? Directory.GetFiles(Backups, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public void The_backup_process_speaks_a_simple_line_protocol()
    {
        var input = new StringReader(System.Text.Json.JsonSerializer.Serialize(Job()));
        var output = new StringWriter();

        var exitCode = BackupWorker.Run(input, output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(0, exitCode);
        Assert.Contains("COPIED", lines);
        Assert.StartsWith("PROGRESS ", lines[0]);
        Assert.StartsWith("RESULT ", lines[^1]);
    }

    [Theory]
    [InlineData("PROGRESS 5 10 Compressing the world|Wörld ✓/db/000005.ldb", "Compressing the world", 5, 10, "Wörld ✓/db/000005.ldb")]
    [InlineData("PROGRESS 0 0 Finishing|", "Finishing", 0, 0, null)]
    public void Progress_lines_are_read_back(string line, string step, long done, long total, string? file) =>
        Assert.Equal(new BackupProgress(step, done, total, file), BackupWorker.ParseProgress(line));

    /// <summary>Progress&lt;T&gt; reports on another thread; this reports straight away.</summary>
    private sealed class SyncProgress(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) { lock (this) report(value); }
    }
}
