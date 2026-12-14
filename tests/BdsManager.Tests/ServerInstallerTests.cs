using System.IO.Compression;
using BdsManager;

namespace BdsManager.Tests;

public sealed class ServerInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string ServerDir => Path.Combine(_root, "server");
    private string WorkDir => Path.Combine(_root, "work");

    private static readonly HashSet<string> OverwriteNothing = new(StringComparer.OrdinalIgnoreCase);

    public ServerInstallerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string MakePackage(params (string Path, string Content)[] entries)
    {
        var zipPath = Path.Combine(_root, $"pkg-{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (path, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(content);
        }
        return zipPath;
    }

    private string NewVersionPackage(params (string, string)[] extra) => MakePackage(
        [
            ("bedrock_server.exe", "new exe"),
            ("server.properties", "new properties"),
            ("permissions.json", "new permissions"),
            ("allowlist.json", "new allowlist"),
            ("packetlimitconfig.json", "new packetlimit"),
            ("profanity_filter.wlist", "new profanity"),
            ("behavior_packs/vanilla/manifest.json", "new pack"),
            .. extra,
        ]);

    private void WriteServerFile(string relative, string content)
    {
        var path = Path.Combine(ServerDir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string ReadServerFile(string relative) => File.ReadAllText(Path.Combine(ServerDir, relative));

    private void WriteExistingServer()
    {
        WriteServerFile("bedrock_server.exe", "old exe");
        foreach (var name in ProtectedFiles.All) WriteServerFile(name, "my " + name);
        WriteServerFile("behavior_packs/vanilla/manifest.json", "old pack");
        WriteServerFile("worlds/Bedrock level/level.dat", "my world");
        WriteServerFile("worlds/Bedrock level/db/000001.ldb", "my chunks");
    }

    [Fact]
    public void Update_keeps_all_protected_files_by_default_and_replaces_everything_else()
    {
        WriteExistingServer();

        var result = ServerInstaller.Install(NewVersionPackage(), ServerDir, OverwriteNothing, WorkDir);

        foreach (var name in ProtectedFiles.All)
            Assert.Equal("my " + name, ReadServerFile(name));
        Assert.Equal("new exe", ReadServerFile("bedrock_server.exe"));
        Assert.Equal("new pack", ReadServerFile("behavior_packs/vanilla/manifest.json"));
        Assert.Equal(ProtectedFiles.All.Count, result.FilesRetained.Count);
    }

    [Fact]
    public void Update_never_touches_existing_worlds()
    {
        WriteExistingServer();
        var package = NewVersionPackage(
            ("worlds/Bedrock level/level.dat", "packaged world"),
            ("worlds/Another/level.dat", "packaged other world"));

        var result = ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("my world", ReadServerFile("worlds/Bedrock level/level.dat"));
        Assert.Equal("my chunks", ReadServerFile("worlds/Bedrock level/db/000001.ldb"));
        Assert.False(Directory.Exists(Path.Combine(ServerDir, "worlds", "Another")));
        Assert.Equal(2, result.WorldEntriesSkipped.Count);
    }

    [Fact]
    public void Ticked_files_are_overwritten_and_the_rest_kept()
    {
        WriteExistingServer();
        var overwrite = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "packetlimitconfig.json" };

        ServerInstaller.Install(NewVersionPackage(), ServerDir, overwrite, WorkDir);

        Assert.Equal("new packetlimit", ReadServerFile("packetlimitconfig.json"));
        Assert.Equal("my server.properties", ReadServerFile("server.properties"));
    }

    [Fact]
    public void Protected_files_and_replaced_files_are_backed_up()
    {
        WriteExistingServer();

        var result = ServerInstaller.Install(NewVersionPackage(), ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("my server.properties", File.ReadAllText(Path.Combine(result.BackupDirectory, "server.properties")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(result.BackupDirectory, "bedrock_server.exe")));
    }

    [Fact]
    public void Fresh_install_into_empty_folder_writes_default_configs()
    {
        ServerInstaller.Install(NewVersionPackage(), ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("new properties", ReadServerFile("server.properties"));
        Assert.Equal("new exe", ReadServerFile("bedrock_server.exe"));
    }

    [Fact]
    public void Package_without_server_exe_is_rejected_and_nothing_changes()
    {
        WriteExistingServer();
        var package = MakePackage(("server.properties", "bad"));

        Assert.Throws<InvalidDataException>(() => ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir));

        Assert.Equal("old exe", ReadServerFile("bedrock_server.exe"));
        Assert.Equal("my server.properties", ReadServerFile("server.properties"));
    }

    [Fact]
    public void Failed_install_restores_replaced_files()
    {
        WriteExistingServer();
        // Hold a file open without sharing, as a still-running server would, so the copy fails part-way.
        var lockedPath = Path.Combine(ServerDir, "behavior_packs", "vanilla", "manifest.json");
        var package = NewVersionPackage(("zz_new_file.txt", "new"));

        using (new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir));
        }

        Assert.Equal("old exe", ReadServerFile("bedrock_server.exe"));
        Assert.Equal("old pack", ReadServerFile("behavior_packs/vanilla/manifest.json"));
        Assert.Equal("my world", ReadServerFile("worlds/Bedrock level/level.dat"));
    }

    [Fact]
    public void Installing_the_same_package_again_skips_every_unchanged_file()
    {
        WriteExistingServer();
        var package = NewVersionPackage();
        var first = ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir);
        Assert.Equal(2, first.FilesWritten);
        Directory.Delete(Path.Combine(WorkDir, "backups"), recursive: true); // both installs may share a timestamp

        var second = ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal(0, second.FilesWritten);
        Assert.Equal(2, second.FilesUnchanged);
        Assert.False(File.Exists(Path.Combine(second.BackupDirectory, "bedrock_server.exe")));
    }

    [Fact]
    public void Identical_files_are_skipped_even_without_stored_hashes()
    {
        WriteServerFile("bedrock_server.exe", "new exe");
        WriteServerFile("behavior_packs/vanilla/manifest.json", "old pack");

        var result = ServerInstaller.Install(NewVersionPackage(), ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal(1, result.FilesUnchanged); // the exe
        Assert.Equal("new pack", ReadServerFile("behavior_packs/vanilla/manifest.json"));
        Assert.True(File.Exists(FileHashStore.PathFor(WorkDir, ServerDir)));
    }

    [Fact]
    public void A_file_changed_since_the_last_install_is_replaced()
    {
        var package = NewVersionPackage();
        ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir);
        var pack = Path.Combine(ServerDir, "behavior_packs", "vanilla", "manifest.json");
        File.WriteAllText(pack, "edit pack"); // same length, different contents
        File.SetLastWriteTimeUtc(pack, DateTime.UtcNow.AddMinutes(5));

        var result = ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("new pack", ReadServerFile("behavior_packs/vanilla/manifest.json"));
        Assert.Equal("edit pack", File.ReadAllText(Path.Combine(result.BackupDirectory, "behavior_packs", "vanilla", "manifest.json")));
    }

    [Fact]
    public void Package_with_an_unsafe_path_is_rejected_and_nothing_changes()
    {
        WriteExistingServer();
        var package = NewVersionPackage(("../outside.txt", "bad"));

        Assert.Throws<InvalidDataException>(() => ServerInstaller.Install(package, ServerDir, OverwriteNothing, WorkDir));

        Assert.Equal("old exe", ReadServerFile("bedrock_server.exe"));
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
    }

    [Fact]
    public void Progress_goes_through_every_stage_and_ends_at_100()
    {
        WriteExistingServer();
        var reports = new List<InstallProgress>();
        var progress = new SyncProgress<InstallProgress>(reports.Add);

        ServerInstaller.Install(NewVersionPackage(), ServerDir, OverwriteNothing, WorkDir, progress);

        Assert.Contains(reports, r => r.Stage == InstallStage.Checking);
        Assert.Contains(reports, r => r.Stage == InstallStage.Installing && r.CurrentFile == "bedrock_server.exe");
        Assert.Equal(100, reports[^1].Percent);
        Assert.Equal(reports.Select(r => r.Percent).Order(), reports.Select(r => r.Percent)); // never goes backwards
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    [Theory]
    [InlineData("worlds/x/level.dat", true)]
    [InlineData(@"Worlds\x\level.dat", true)]
    [InlineData("config/worlds/x.json", true)]
    [InlineData("worlds", false)]
    [InlineData("behavior_packs/a.json", false)]
    public void IsWorldPath_detects_world_folders(string path, bool expected) =>
        Assert.Equal(expected, ServerInstaller.IsWorldPath(path));
}
