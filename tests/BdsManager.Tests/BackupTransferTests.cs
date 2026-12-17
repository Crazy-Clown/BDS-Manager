using System.IO.Compression;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>Importing backups from another PC's backups folder and exporting the ones here.</summary>
public sealed class BackupTransferTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string OtherWorlds => Path.Combine(_root, "other", "worlds");
    private string OtherBackups => Path.Combine(_root, "other", "world_backups");
    private string Worlds => Path.Combine(_root, "server", "worlds");
    private string Backups => Path.Combine(_root, "server", "world_backups");
    private static long _tick;

    public BackupTransferTests() => Directory.CreateDirectory(Backups);

    public void Dispose() => TestFolders.Delete(_root);

    private static void Write(string worlds, string world, string file, string text)
    {
        var path = Path.Combine(worlds, world, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref _tick)));
    }

    /// <summary>Another world: made in the same second, its backup must not have the same size too, or it would be taken for the same one.</summary>
    private const string Mine = "mine, 0123456789 abcdefghijklmnopqrstuvwxyz ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>A full backup and <paramref name="incrementals"/> more; level.dat holds "name-0", "name-1" and so on.</summary>
    private static List<string> Chain(string worlds, string backups, string world, int incrementals, string text = "level")
    {
        var made = new List<string>();
        Write(worlds, world, "db/000001.ldb", "table of " + text);
        for (var n = 0; n <= incrementals; n++)
        {
            Write(worlds, world, "level.dat", $"{text}-{n}");
            made.Add(WorldBackup.BackupStoppedServer(worlds, world, backups, 24, incremental: n > 0).ArchivePath);
        }
        return made;
    }

    private BackupTransferResult Import(string from, bool combine = false, CancellationToken cancel = default) =>
        BackupTransfer.Copy(BackupTransfer.PlanImport(BackupTransfer.Find(from), Backups, Worlds, combine), Backups, keep: true, cancel: cancel);

    private string[] Here(string world) => Directory.Exists(Path.Combine(Backups, world))
        ? Directory.GetFiles(Path.Combine(Backups, world), "*.zip").Select(f => Path.GetFileName(f)!).Order().ToArray() : [];

    private static byte[] Level(params int[] version)
    {
        using var body = new MemoryStream();
        using var w = new BinaryWriter(body);
        void Tag(byte type, string name) { w.Write(type); w.Write((ushort)name.Length); w.Write(System.Text.Encoding.UTF8.GetBytes(name)); }
        Tag(10, "");
        Tag(9, "lastOpenedWithVersion"); w.Write((byte)3); w.Write(version.Length); foreach (var n in version) w.Write(n);
        w.Write((byte)0);
        return [.. BitConverter.GetBytes(10), .. BitConverter.GetBytes((int)body.Length), .. body.ToArray()];
    }

    [Theory]
    [InlineData(new[] { 1, 27, 0, 22, 1 }, "world_backups", true)]
    [InlineData(new[] { 1, 26, 71, 1, 0 }, "world_backups", false)]
    [InlineData(new[] { 1, 16, 40, 2, 0 }, "world_backups", false)] // an older release is not kept out: the server upgrades the world
    [InlineData(new[] { 1, 27, 0, 22, 0 }, "world_backups_preview", true)]
    public void Backups_of_Preview_and_of_the_full_release_are_told_apart(int[] version, string folder, bool preview)
    {
        var backups = Path.Combine(_root, "other", folder);
        Directory.CreateDirectory(Path.Combine(OtherWorlds, "W", "db"));
        File.WriteAllBytes(Path.Combine(OtherWorlds, "W", "level.dat"), Level(version));
        File.WriteAllText(Path.Combine(OtherWorlds, "W", "db", "1.ldb"), "a");
        WorldBackup.BackupStoppedServer(OtherWorlds, "W", backups, 24, incremental: false);
        Write(OtherWorlds, "W", "db/1.ldb", "b"); // level.dat is then only in the full backup
        WorldBackup.BackupStoppedServer(OtherWorlds, "W", backups, 24, incremental: true);

        var set = Assert.Single(BackupTransfer.Find(Path.Combine(_root, "other")));
        Assert.Equal("W", set.World);
        Assert.Equal(1, set.Incrementals);
        Assert.Equal(preview, BackupTransfer.IsPreview(set));
        Assert.Equal((string.Join('.', version[..4]), version[4] == 1), WorldBackup.OpenedWith(set.Backups[^1]));
    }

    [Fact]
    public void Exports_of_Preview_worlds_go_in_a_folder_of_their_own()
    {
        Assert.Equal(@"E:\x\world_backups_preview", BackupTransfer.RootIn(@"E:\x", WorldBackup.PreviewFolderName));
        Assert.Equal(@"E:\x\world_backups_preview", BackupTransfer.RootIn(@"E:\x\world_backups", WorldBackup.PreviewFolderName));
        Assert.Equal(@"E:\x\world_backups", BackupTransfer.RootIn(@"E:\x\world_backups_preview"));
    }

    private static void Damage(string zip)
    {
        File.SetAttributes(zip, FileAttributes.Normal);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        var entry = archive.Entries.First(e => e.FullName.EndsWith("level.dat"));
        var name = entry.FullName;
        entry.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write("level-X");
    }

    [Theory]
    [InlineData("other/world_backups/Survival")]
    [InlineData("other/world_backups")]
    [InlineData("other")]
    [InlineData("")]
    public void A_full_backup_and_its_incrementals_are_one_set_wherever_the_search_starts(string from)
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 2);
        var set = Assert.Single(BackupTransfer.Find(Path.Combine(_root, from)));
        Assert.Equal("Survival", set.World);
        Assert.Equal(2, set.Incrementals);
        Assert.Equal(3, set.Backups.Count);
        Assert.Equal(BackupType.Full, set.Backups[0].Type);
        Assert.Equal(0, set.Broken);
    }

    [Fact]
    public void A_copy_of_a_worlds_folder_under_another_name_still_gives_the_worlds_name()
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 0);
        Directory.Move(Path.Combine(OtherBackups, "Survival"), Path.Combine(_root, "stick"));
        Assert.Equal("Survival", Assert.Single(BackupTransfer.Find(Path.Combine(_root, "stick"))).World);
    }

    [Fact]
    public void Imported_backups_restore_and_the_originals_stay()
    {
        var made = Chain(OtherWorlds, OtherBackups, "Survival", 2);
        var result = Import(OtherBackups);
        Assert.Equal(3, result.Added);
        Assert.Equal(["Survival"], result.Worlds);
        Assert.All(made, f => Assert.True(File.Exists(f)));
        Assert.True(File.GetAttributes(Path.Combine(Backups, "Survival", Path.GetFileName(made[0]))).HasFlag(FileAttributes.ReadOnly));

        var middle = WorldBackup.ListAllBackups(Backups).Single(b => Path.GetFileName(b.Path) == Path.GetFileName(made[1]));
        WorldBackup.Restore(middle, Worlds, Backups);
        Assert.Equal("level-1", File.ReadAllText(Path.Combine(Worlds, "Survival", "level.dat")));
    }

    [Fact]
    public void A_world_name_in_use_gets_a_name_of_its_own_and_restores_under_it()
    {
        Chain(Worlds, Backups, "Survival", 0, Mine);
        var mine = Here("Survival");
        Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Assert.Equal(["Survival (imported)"], Import(OtherBackups).Worlds);
        Assert.Equal(mine, Here("Survival"));
        Assert.Equal(2, Here("Survival (imported)").Length);

        WorldBackup.Restore(WorldBackup.ListAllBackups(Backups).First(b => b.World == "Survival (imported)"), Worlds, Backups);
        Assert.Equal("level-1", File.ReadAllText(Path.Combine(Worlds, "Survival (imported)", "level.dat")));
        Assert.Equal(Mine + "-0", File.ReadAllText(Path.Combine(Worlds, "Survival", "level.dat")));
    }

    [Fact]
    public void A_third_world_of_the_same_name_is_numbered()
    {
        Chain(Worlds, Backups, "Survival", 0, Mine);
        Chain(OtherWorlds, OtherBackups, "Survival", 0);
        Import(OtherBackups);
        var third = Path.Combine(_root, "third");
        Chain(Path.Combine(third, "worlds"), Path.Combine(third, "world_backups"), "Survival", 0, "a much longer text, so that the size differs");
        Assert.Equal(["Survival (imported 2)"], Import(third).Worlds);
    }

    [Fact]
    public void Importing_again_adds_only_what_is_new()
    {
        Chain(Worlds, Backups, "Survival", 0, Mine);
        Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Import(OtherBackups);
        Assert.Equal(0, Import(OtherBackups).Added);
        Assert.True(Assert.Single(BackupTransfer.PlanImport(BackupTransfer.Find(OtherBackups), Backups, Worlds, combine: false)).Complete);

        Write(OtherWorlds, "Survival", "level.dat", "later");
        WorldBackup.BackupStoppedServer(OtherWorlds, "Survival", OtherBackups, 24, incremental: true);
        var result = Import(OtherBackups);
        Assert.Equal((1, 2), (result.Added, result.Present));
        Assert.Equal(["Survival (imported)"], result.Worlds);
    }

    [Fact]
    public void Combining_puts_them_with_the_world_of_the_same_name()
    {
        Chain(Worlds, Backups, "Survival", 0, Mine);
        Thread.Sleep(1100); // backups are named after the second they are made in
        Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Assert.Equal(["Survival"], Import(OtherBackups, combine: true).Worlds);
        Assert.Equal(3, Here("Survival").Length);
    }

    [Fact]
    public void Backups_whose_full_backup_is_missing_are_not_offered()
    {
        var made = Chain(OtherWorlds, OtherBackups, "Survival", 2);
        WorldBackup.DeleteArchive(made[0]);
        var set = Assert.Single(BackupTransfer.Find(OtherBackups));
        Assert.Empty(set.Backups);
        Assert.Equal(2, set.Broken);
        Assert.Equal(0, Import(OtherBackups).Added);
        Assert.False(Directory.Exists(Path.Combine(Backups, "Survival")));
    }

    [Fact]
    public void A_damaged_backup_is_left_out_with_those_built_on_it()
    {
        var made = Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Chain(OtherWorlds, OtherBackups, "Creative", 0);
        Damage(made[0]);
        var result = Import(OtherBackups);
        Assert.Equal(1, result.Added);
        Assert.Equal(2, result.Problems.Count);
        Assert.Equal(["Creative"], result.Worlds);
        Assert.False(Directory.Exists(Path.Combine(Backups, "Survival")));
    }

    [Fact]
    public void Cancelling_leaves_nothing_of_the_set_in_hand()
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 2);
        using var cancel = new CancellationTokenSource();
        var plans = BackupTransfer.PlanImport(BackupTransfer.Find(OtherBackups), Backups, Worlds, combine: false);
        var checks = 0;
        var result = BackupTransfer.Copy(plans, Backups, keep: true, new Now(p =>
        {
            if (p.Step.StartsWith("Checking") && ++checks == 2) cancel.Cancel();
        }), cancel.Token);
        Assert.True(result.Cancelled);
        Assert.Equal(0, result.Added);
        Assert.False(Directory.Exists(Path.Combine(Backups, "Survival")));
    }

    private sealed class Now(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => report(value);
    }

    [Fact]
    public void The_clean_up_of_old_backups_leaves_imported_ones_alone()
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 2);
        Import(OtherBackups);
        var imported = Here("Survival");
        for (var n = 0; n < 4; n++)
        {
            Write(Worlds, "Survival", "level.dat", $"mine-{n}");
            WorldBackup.BackupStoppedServer(Worlds, "Survival", Backups, keep: 2, incremental: false);
        }
        Assert.All(imported, f => Assert.Contains(f, Here("Survival")));
        Assert.Equal(imported.Length + 2, Here("Survival").Length);
    }

    [Fact]
    public void This_worlds_own_backups_do_not_build_on_imported_ones()
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Import(OtherBackups);
        Write(Worlds, "Survival", "level.dat", "mine");
        Assert.Equal(BackupType.Full, WorldBackup.BackupStoppedServer(Worlds, "Survival", Backups, 24, incremental: true).Type);
    }

    [Fact]
    public void Exported_backups_can_be_imported_elsewhere()
    {
        Chain(OtherWorlds, OtherBackups, "Survival", 1);
        Chain(OtherWorlds, OtherBackups, "Creative", 0);
        var stick = BackupTransfer.RootIn(Path.Combine(_root, "stick"));
        Assert.Equal(stick, BackupTransfer.RootIn(stick));
        var sets = BackupTransfer.FindOwn(OtherBackups);
        Assert.Equal(2, sets.Count);
        Assert.Equal(3, BackupTransfer.Copy(BackupTransfer.PlanExport(sets, stick), stick, keep: false).Added);
        Assert.Equal(0, BackupTransfer.Copy(BackupTransfer.PlanExport(sets, stick), stick, keep: false).Added);
        Assert.Empty(WorldBackup.ImportedIn(Path.Combine(stick, "Survival")));

        Assert.Equal(3, Import(Path.Combine(_root, "stick")).Added);
        Assert.Equal(2, Here("Survival").Length);
    }

    [Fact]
    public void Older_backups_without_a_manifest_are_sets_of_their_own()
    {
        var folder = Path.Combine(OtherBackups, "Old");
        Directory.CreateDirectory(Path.Combine(folder, "2024-01-02_03-04-05", "Old"));
        File.WriteAllText(Path.Combine(folder, "2024-01-02_03-04-05", "Old", "level.dat"), "folder");
        using (var zip = ZipFile.Open(Path.Combine(folder, "2024-02-02_03-04-05.zip"), ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("Old/level.dat").Open())) writer.Write("zip");
        Directory.CreateDirectory(Path.Combine(Worlds, "Old"));

        Assert.Equal(2, BackupTransfer.Find(OtherBackups).Count);
        Assert.Equal(2, Import(OtherBackups).Added);
        foreach (var backup in WorldBackup.ListAllBackups(Backups).Where(b => b.World == "Old (imported)").ToList())
        {
            WorldBackup.Restore(backup, Worlds, Backups);
            Assert.Equal(backup.IsZip ? "zip" : "folder", File.ReadAllText(Path.Combine(Worlds, "Old (imported)", "level.dat")));
        }
    }

    [Fact]
    public void A_manifest_that_points_outside_the_folder_is_not_restorable()
    {
        var folder = Path.Combine(OtherBackups, "Bad");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(_root, "secret.zip"), "x");
        using (var zip = ZipFile.Open(Path.Combine(folder, "2024-02-02_03-04-05_full.zip"), ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry(WorldBackup.ManifestEntry).Open()))
            writer.Write("""{"World":"..\\..\\x","Archive":"2024-02-02_03-04-05_full.zip","Base":"2024-02-02_03-04-05_full.zip","Files":[{"Path":"x/level.dat","Length":1,"Modified":0,"Sha256":"00","Source":"../../../secret.zip"}]}""");
        var set = Assert.Single(BackupTransfer.Find(folder));
        Assert.Empty(set.Backups);
        Assert.Equal("Bad", set.World);
    }
}
