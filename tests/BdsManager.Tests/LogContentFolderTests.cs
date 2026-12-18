using BdsManager;

namespace BdsManager.Tests;

public sealed class LogContentFolderTests : IDisposable
{
    private readonly string _logs = Path.Combine(Path.GetTempPath(), "bds-logcontent-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_logs)) Directory.Delete(_logs, recursive: true);
    }

    [Fact]
    public void Daily_files_and_the_archive_move_into_the_content_folder_once()
    {
        Directory.CreateDirectory(Path.Combine(_logs, "archive", "Old Server", "Island"));
        File.WriteAllText(Path.Combine(_logs, "2026-12-16.log"), "old 16\n");
        File.WriteAllText(Path.Combine(_logs, "2026-12-17.log"), "old 17\n");
        File.WriteAllText(Path.Combine(_logs, "notes.log"), "not a day");
        File.WriteAllText(Path.Combine(_logs, "archive", "Old Server", "Island", "2026-12-01.log"), "archived");
        Directory.CreateDirectory(Path.Combine(_logs, AppLog.FolderName));
        File.WriteAllText(Path.Combine(_logs, AppLog.FolderName, "2026-12-17.log"), "app");
        Directory.CreateDirectory(Path.Combine(_logs, "content"));
        File.WriteAllText(Path.Combine(_logs, "content", "2026-12-17.log"), "new 17\n"); // written already today

        Assert.Equal(3, InstanceLogs.MoveIntoContent(_logs));

        var content = Path.Combine(_logs, "content");
        Assert.Equal("old 16\n", File.ReadAllText(Path.Combine(content, "2026-12-16.log")));
        Assert.Equal("old 17\nnew 17\n", File.ReadAllText(Path.Combine(content, "2026-12-17.log")));
        Assert.Equal("archived", File.ReadAllText(Path.Combine(content, "archive", "Old Server", "Island", "2026-12-01.log")));
        Assert.False(Directory.Exists(Path.Combine(_logs, "archive")));
        Assert.True(File.Exists(Path.Combine(_logs, "notes.log"))); // not a daily file
        Assert.Equal("app", File.ReadAllText(Path.Combine(_logs, AppLog.FolderName, "2026-12-17.log"))); // BDS Manager's own: left alone
        Assert.Equal(0, InstanceLogs.MoveIntoContent(_logs)); // nothing left to move
    }
}
