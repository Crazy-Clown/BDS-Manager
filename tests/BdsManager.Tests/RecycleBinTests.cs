using Xunit;

namespace BdsManager.Tests;

public class RecycleBinTests
{
    [Fact]
    public void Deleting_for_good_takes_a_folder_with_read_only_files_and_nothing_else()
    {
        var root = Path.Combine(Path.GetTempPath(), "bdsm-bin-" + Guid.NewGuid().ToString("N"));
        var (doomed, kept) = (Path.Combine(root, "doomed"), Path.Combine(root, "kept.txt"));
        Directory.CreateDirectory(Path.Combine(doomed, "db"));
        File.WriteAllText(kept, "stays");
        var locked = Path.Combine(doomed, "db", "CURRENT");
        File.WriteAllText(locked, "x");
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try
        {
            RecycleBin.Delete(doomed, isFolder: true, forGood: true);
            Assert.False(Directory.Exists(doomed));
            Assert.True(File.Exists(kept));
            RecycleBin.Delete(kept, isFolder: false, forGood: true);
            Assert.False(File.Exists(kept));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
