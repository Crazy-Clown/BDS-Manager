using BdsManager;

namespace BdsManager.Tests;

public sealed class WorldCopiesTests
{
    [Fact]
    public void A_copy_is_named_after_the_world_and_counts_on_when_taken()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Skyblock (Copy)", WorldCopies.FreeName("Skyblock", taken.Contains));
        taken.Add("Skyblock (Copy)");
        Assert.Equal("Skyblock (Copy) (1)", WorldCopies.FreeName("Skyblock", taken.Contains));
        taken.Add("Skyblock (Copy) (1)");
        Assert.Equal("Skyblock (Copy) (2)", WorldCopies.FreeName("Skyblock", taken.Contains));
        // A copy of a copy counts on from the original, rather than "(Copy) (Copy)".
        Assert.Equal("Skyblock (Copy) (2)", WorldCopies.FreeName("Skyblock (Copy) (1)", taken.Contains));
        Assert.Equal("Skyblock (Copy) (2)", WorldCopies.FreeName("Skyblock (Copy)", taken.Contains));
    }

    [Fact]
    public void The_copy_has_all_files_and_its_own_name()
    {
        var worlds = Directory.CreateTempSubdirectory("bdsm-copy-").FullName;
        try
        {
            var source = Path.Combine(worlds, "Island");
            Directory.CreateDirectory(Path.Combine(source, "db"));
            File.WriteAllText(Path.Combine(source, "level.dat"), "level");
            File.WriteAllText(Path.Combine(source, "db", "000001.ldb"), new string('x', 5000));
            File.WriteAllText(Path.Combine(source, WorldImport.LevelNameFile), "Island");

            var reports = new List<BackupProgress>();
            var copy = WorldCopies.Copy(source, "Island (Copy)", new SyncProgress(reports.Add));

            Assert.Equal(Path.Combine(worlds, "Island (Copy)"), copy);
            Assert.Equal("level", File.ReadAllText(Path.Combine(copy, "level.dat")));
            Assert.Equal(5000, new FileInfo(Path.Combine(copy, "db", "000001.ldb")).Length);
            Assert.Equal("Island (Copy)", File.ReadAllText(Path.Combine(copy, WorldImport.LevelNameFile)));
            Assert.Equal("Island", File.ReadAllText(Path.Combine(source, WorldImport.LevelNameFile))); // the original is untouched
            Assert.Equal(100, reports[^1].Percent);
            Assert.DoesNotContain(Directory.GetDirectories(worlds), d => Path.GetFileName(d).StartsWith('.')); // no staging folder left

            Assert.Throws<IOException>(() => WorldCopies.Copy(source, "Island (Copy)")); // never over an existing world
        }
        finally { Directory.Delete(worlds, recursive: true); }
    }

    private sealed class SyncProgress(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => report(value);
    }
}
