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

    private string Package(string properties, string packetLimits = "limits v1", params (string, string)[] extra) => MakePackage(
        [("bedrock_server.exe", "exe"), ("server.properties", properties), ("packetlimitconfig.json", packetLimits),
            ("permissions.json", "[]"), .. extra]);

    [Fact]
    public void Server_properties_is_merged_and_the_previous_file_backed_up()
    {
        WriteServerFile("bedrock_server.exe", "old exe");
        WriteServerFile("server.properties", "max-players=25\n");

        var result = ServerInstaller.Install(Package("# New comment\nmax-players=10\nnew-feature=true\n"), ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("# New comment\nmax-players=25\nnew-feature=true\n", ReadServerFile("server.properties"));
        Assert.Equal("max-players=25\n", File.ReadAllText(Path.Combine(result.BackupDirectory, "server.properties")));
        Assert.Equal(["new-feature=true"], result.Merge!.Added);
        Assert.DoesNotContain("server.properties", result.FilesRetained);
    }

    [Fact]
    public void Ticked_server_properties_is_replaced_not_merged()
    {
        WriteServerFile("server.properties", "max-players=25\n");

        var result = ServerInstaller.Install(Package("max-players=10\n"), ServerDir, new HashSet<string> { "server.properties" }, WorkDir);

        Assert.Equal("max-players=10\n", ReadServerFile("server.properties"));
        Assert.Null(result.Merge);
    }

    [Fact]
    public void A_failed_install_puts_the_unmerged_server_properties_back()
    {
        WriteServerFile("server.properties", "max-players=25\n");
        WriteServerFile("zz/locked.txt", "old");

        using (new FileStream(Path.Combine(ServerDir, "zz", "locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => ServerInstaller.Install(
                Package("max-players=10\nnew-feature=true\n", extra: ("zz/locked.txt", "new")), ServerDir, OverwriteNothing, WorkDir));

        Assert.Equal("max-players=25\n", ReadServerFile("server.properties"));
    }

    [Fact]
    public void A_server_properties_that_cant_be_written_is_kept_and_the_install_goes_on()
    {
        WriteServerFile("bedrock_server.exe", "old exe");
        WriteServerFile("server.properties", "max-players=25\n");
        var path = Path.Combine(ServerDir, "server.properties");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var result = ServerInstaller.Install(Package("max-players=10\nnew-feature=true\n"), ServerDir, OverwriteNothing, WorkDir);

            Assert.Equal("max-players=25\n", ReadServerFile("server.properties"));
            Assert.Contains("server.properties", result.FilesRetained);
            Assert.Equal("exe", ReadServerFile("bedrock_server.exe"));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            foreach (var copy in Directory.EnumerateFiles(WorkDir, "server.properties", SearchOption.AllDirectories))
                File.SetAttributes(copy, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Lists_never_edited_follow_the_new_version_and_edited_ones_are_kept()
    {
        ServerInstaller.Install(Package("a=1\n", "limits v1"), ServerDir, OverwriteNothing, WorkDir);

        var updated = ServerInstaller.Install(Package("a=1\n", "limits v2"), ServerDir, OverwriteNothing, WorkDir);
        Assert.Equal("limits v2", ReadServerFile("packetlimitconfig.json"));
        Assert.Equal(["packetlimitconfig.json"], updated.DefaultsUpdated);

        WriteServerFile("packetlimitconfig.json", "my limits");
        var kept = ServerInstaller.Install(Package("a=1\n", "limits v3"), ServerDir, OverwriteNothing, WorkDir);
        Assert.Equal("my limits", ReadServerFile("packetlimitconfig.json"));
        Assert.Contains("packetlimitconfig.json", kept.FilesRetained);
    }

    [Fact]
    public void The_first_time_a_kept_download_shows_the_list_was_never_edited()
    {
        WriteServerFile("packetlimitconfig.json", "limits v1");
        Directory.CreateDirectory(Path.Combine(WorkDir, "downloads"));
        File.Move(Package("a=1\n", "limits v1"), Path.Combine(WorkDir, "downloads", "bedrock-server-1.0.0.0.zip"));
        File.WriteAllText(Path.Combine(WorkDir, "downloads", "broken.zip"), "not a zip");

        ServerInstaller.Install(Package("a=1\n", "limits v2"), ServerDir, OverwriteNothing, WorkDir);

        Assert.Equal("limits v2", ReadServerFile("packetlimitconfig.json"));
    }

    [Fact]
    public void Permissions_are_kept_even_when_they_are_the_default()
    {
        ServerInstaller.Install(Package("a=1\n"), ServerDir, OverwriteNothing, WorkDir);

        var result = ServerInstaller.Install(Package("a=1\n"), ServerDir, OverwriteNothing, WorkDir);

        Assert.Contains("permissions.json", result.FilesRetained);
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
