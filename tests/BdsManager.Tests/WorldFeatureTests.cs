using System.IO.Compression;
using System.Text;
using BdsManager;

namespace BdsManager.Tests;

public sealed class LevelDatTests
{
    /// <summary>Builds a minimal Bedrock level.dat: 8-byte header, then a little-endian NBT compound.</summary>
    private static byte[] LevelDat(long seed, bool includeSeed = true, long? lastPlayed = null)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        void Name(string n) { var b = Encoding.UTF8.GetBytes(n); w.Write((ushort)b.Length); w.Write(b); }

        w.Write((byte)10); Name("");
        w.Write((byte)8); Name("LevelName"); Name("Island Run");               // string
        w.Write((byte)3); Name("GameType"); w.Write(0);                          // int
        if (lastPlayed is { } played) { w.Write((byte)4); Name("LastPlayed"); w.Write(played); }
        w.Write((byte)9); Name("lastOpenedWithVersion"); w.Write((byte)3); w.Write(2); w.Write(1); w.Write(26); // list of ints
        w.Write((byte)10); Name("abilities");                                     // nested compound
        w.Write((byte)1); Name("flying"); w.Write((byte)0);
        w.Write((byte)5); Name("walkSpeed"); w.Write(0.1f);
        w.Write((byte)0);
        if (includeSeed) { w.Write((byte)4); Name("RandomSeed"); w.Write(seed); }
        w.Write((byte)0);

        var payload = body.ToArray();
        var file = new MemoryStream();
        var fw = new BinaryWriter(file);
        fw.Write(10); fw.Write(payload.Length); fw.Write(payload);
        return file.ToArray();
    }

    [Theory]
    [InlineData(-1234567890123L)]
    [InlineData(42L)]
    public void Reads_seed_after_skipping_other_tags(long seed) =>
        Assert.Equal(seed, LevelDatReader(LevelDat(seed)));

    [Fact]
    public void Reads_last_played_time_as_local_time()
    {
        var played = new DateTimeOffset(2026, 12, 13, 15, 30, 0, TimeSpan.Zero);

        var details = BdsManager.LevelDat.ReadDetails(new MemoryStream(LevelDat(99, lastPlayed: played.ToUnixTimeSeconds())));

        Assert.Equal(99, details.Seed);
        Assert.Equal(played.LocalDateTime, details.LastPlayed);
    }

    [Fact]
    public void Missing_last_played_is_null() =>
        Assert.Null(BdsManager.LevelDat.ReadDetails(new MemoryStream(LevelDat(1))).LastPlayed);

    [Fact]
    public void Missing_seed_is_null() => Assert.Null(LevelDatReader(LevelDat(0, includeSeed: false)));

    [Fact]
    public void Truncated_file_throws()
    {
        var bytes = LevelDat(42)[..20];
        Assert.ThrowsAny<IOException>(() => LevelDatReader(bytes));
    }

    [Fact]
    public void Lists_only_folders_that_look_like_worlds()
    {
        var worlds = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(worlds, "Zeta", "db"));
            Directory.CreateDirectory(Path.Combine(worlds, "alpha"));
            File.WriteAllBytes(Path.Combine(worlds, "alpha", "level.dat"), LevelDat(7));
            Directory.CreateDirectory(Path.Combine(worlds, "not a world"));
            Directory.CreateDirectory(Path.Combine(worlds, ".restore-20261213", "db")); // BDS Manager's temporary folder

            Assert.Equal(["alpha", "Zeta"], BdsManager.LevelDat.ListWorlds(worlds));
            Assert.Equal(7, BdsManager.LevelDat.TryReadSeed(Path.Combine(worlds, "alpha")));
            Assert.Null(BdsManager.LevelDat.TryReadSeed(Path.Combine(worlds, "Zeta")));
        }
        finally
        {
            Directory.Delete(worlds, recursive: true);
        }
    }

    private static long? LevelDatReader(byte[] bytes) => BdsManager.LevelDat.ReadSeed(new MemoryStream(bytes));
}

public sealed class WorldBackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string Worlds => Path.Combine(_root, "worlds");
    private string Backups => Path.Combine(_root, "world backups");

    public WorldBackupTests()
    {
        Directory.CreateDirectory(Path.Combine(Worlds, "My World", "db"));
        Write("My World/level.dat", "LEVEL");
        Write("My World/db/000005.ldb", "TABLE-5");
        Write("My World/db/MANIFEST-000003", "MANIFEST-CONTENT-PLUS-UNSAVED-TAIL");
        Write("My World/db/CURRENT", "MANIFEST-000003\n");
    }

    public void Dispose() => TestFolders.Delete(_root);

    private void Write(string relative, string text) => File.WriteAllText(Path.Combine(Worlds, relative), text);

    [Fact]
    public void Parses_save_query_file_list()
    {
        var files = WorldBackup.ParseFileList("My World/db/000005.ldb:2048, My World/db/CURRENT:16, My World/level.dat:2000");

        Assert.Equal(3, files.Count);
        Assert.Equal(new BackupFile("My World/db/000005.ldb", 2048), files[0]);
        Assert.Equal(new BackupFile("My World/level.dat", 2000), files[2]);
    }

    [Fact]
    public void Rejects_malformed_file_list() =>
        Assert.Throws<InvalidDataException>(() => WorldBackup.ParseFileList("Saving..."));

    [Theory]
    [InlineData("[2026-12-13 09:00:00:123 INFO] Data saved.", "Data saved.")]
    [InlineData("NO LOG FILE! - [2026-12-13 09:00:00 INFO] Saving...", "Saving...")]
    [InlineData("My World/db/CURRENT:16", "My World/db/CURRENT:16")]
    public void Strips_log_prefixes(string line, string expected) =>
        Assert.Equal(expected, WorldBackup.StripLogPrefix(line));

    private static string ReadEntry(string zipPath, string entryName)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.GetEntry(entryName) ?? throw new FileNotFoundException(entryName);
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private string WorldsFile(string relative) => File.ReadAllText(Path.Combine(Worlds, relative));

    [Fact]
    public void Backups_are_zip_files_with_the_world_folder_inside()
    {
        var result = WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);

        Assert.EndsWith(".zip", result.ArchivePath);
        Assert.Equal(Path.Combine(Backups, "My World"), Path.GetDirectoryName(result.ArchivePath));
        Assert.Equal(4, result.FileCount);
        Assert.Equal("TABLE-5", ReadEntry(result.ArchivePath, "My World/db/000005.ldb"));
        Assert.Equal("LEVEL", ReadEntry(result.ArchivePath, "My World/level.dat"));
        Assert.Empty(Directory.GetFiles(Path.Combine(Backups, "My World"), "*.partial"));
    }

    [Fact]
    public void Copies_only_the_reported_length_of_each_file()
    {
        var files = new[] { new BackupFile("My World/db/MANIFEST-000003", "MANIFEST-CONTENT".Length) };

        var result = WorldBackup.CreateSnapshot(Worlds, "My World", files, Backups, keep: 5);

        Assert.Equal("MANIFEST-CONTENT", ReadEntry(result.ArchivePath, "My World/db/MANIFEST-000003"));
    }

    [Fact]
    public void Keeps_only_the_newest_backups()
    {
        for (var i = 0; i < 3; i++) WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 2);

        Assert.Equal(2, WorldBackup.ListBackups(Path.Combine(Backups, "My World"), "My World").Count);
    }

    [Fact]
    public void Rejects_files_outside_the_world_folder()
    {
        var files = new[] { new BackupFile("Other World/level.dat", 5) };

        Assert.Throws<InvalidDataException>(() => WorldBackup.CreateSnapshot(Worlds, "My World", files, Backups, keep: 5));
        Assert.Empty(WorldBackup.ListAllBackups(Backups));
        Assert.Empty(Directory.GetFiles(Path.Combine(Backups, "My World")));
    }

    [Fact]
    public async Task Running_server_backup_holds_queries_until_ready_then_resumes()
    {
        var console = new FakeServerConsole(readyAfterQueries: 2,
            "My World/db/000005.ldb:7, My World/db/CURRENT:16, My World/level.dat:5");

        var result = await WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 5, TimeSpan.FromSeconds(30));

        Assert.Equal(["save hold", "save query", "save query", "save resume"], console.Commands);
        Assert.Equal(3, result.FileCount);
        Assert.True(result.HoldTime > TimeSpan.Zero);
        Assert.Equal("TABLE-5", ReadEntry(result.ArchivePath, "My World/db/000005.ldb"));
        Assert.False(Directory.Exists(Path.Combine(Backups, ".staging")) && Directory.EnumerateFileSystemEntries(Path.Combine(Backups, ".staging")).Any());
    }

    [Fact]
    public async Task Running_server_resumes_saving_before_the_zip_is_written()
    {
        string? zipsWhenResumed = null;
        var console = new FakeServerConsole(readyAfterQueries: 1, "My World/db/000005.ldb:7, My World/level.dat:5")
        {
            OnCommand = c =>
            {
                if (c == "save resume")
                    zipsWhenResumed = string.Join(",", Directory.Exists(Backups) ? Directory.GetFiles(Backups, "*.zip", SearchOption.AllDirectories) : []);
            },
        };

        var result = await WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 5, TimeSpan.FromSeconds(30));

        Assert.Equal("", zipsWhenResumed);
        Assert.True(File.Exists(result.ArchivePath));
    }

    [Fact]
    public async Task Running_server_backup_resumes_even_when_it_times_out()
    {
        var console = new FakeServerConsole(readyAfterQueries: int.MaxValue, "");

        await Assert.ThrowsAsync<TimeoutException>(() =>
            WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 5, TimeSpan.FromSeconds(3)));

        Assert.Equal("save resume", console.Commands[^1]);
    }

    [Fact]
    public void Lists_backups_of_every_world_newest_first_including_old_folder_backups()
    {
        WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);
        var legacy = Path.Combine(Backups, "Old World", "2025-01-02_03-04-05", "Old World");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "level.dat"), "OLD");
        Directory.CreateDirectory(Path.Combine(Backups, "Old World", "not a backup"));

        var all = WorldBackup.ListAllBackups(Backups);

        Assert.Equal(2, all.Count);
        Assert.Equal("My World", all[0].World);
        Assert.True(all[0].IsZip);
        Assert.Equal("Old World", all[1].World);
        Assert.False(all[1].IsZip);
        Assert.Equal(new DateTime(2025, 1, 2, 3, 4, 5), all[1].Created);
        Assert.Equal(3, all[1].Size);
    }

    [Fact]
    public void Restore_replaces_the_world_and_saves_the_current_one_first()
    {
        var backup = WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);
        Write("My World/level.dat", "CHANGED");
        Write("My World/db/000009.ldb", "NEWER TABLE");
        var info = WorldBackup.ListBackups(Path.Combine(Backups, "My World"), "My World").Single(b => b.Path == backup.ArchivePath);

        var result = WorldBackup.Restore(info, Worlds, Backups);

        Assert.Equal("LEVEL", WorldsFile("My World/level.dat"));
        Assert.False(File.Exists(Path.Combine(Worlds, "My World", "db", "000009.ldb")));
        Assert.NotNull(result.SafetyBackup);
        Assert.Equal("CHANGED", ReadEntry(result.SafetyBackup!, "My World/level.dat"));
        var safety = WorldBackup.ListBackups(Path.Combine(Backups, "My World"), "My World").Single(b => b.Path == result.SafetyBackup);
        Assert.Equal(WorldBackup.BeforeRestoreNote, safety.Note);
        Assert.Equal(["My World"], Directory.GetDirectories(Worlds).Select(Path.GetFileName)); // no temporary folders left
    }

    [Fact]
    public void Restore_recreates_a_deleted_world()
    {
        var backup = WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);
        Directory.Delete(Path.Combine(Worlds, "My World"), recursive: true);
        var info = WorldBackup.ListAllBackups(Backups).Single();

        var result = WorldBackup.Restore(info, Worlds, Backups);

        Assert.Null(result.SafetyBackup);
        Assert.Equal("TABLE-5", WorldsFile("My World/db/000005.ldb"));
    }

    [Fact]
    public void Restore_from_an_old_folder_backup()
    {
        var legacy = Path.Combine(Backups, "My World", "2025-01-02_03-04-05", "My World");
        Directory.CreateDirectory(Path.Combine(legacy, "db"));
        File.WriteAllText(Path.Combine(legacy, "level.dat"), "OLD LEVEL");
        var info = WorldBackup.ListAllBackups(Backups).Single();

        WorldBackup.Restore(info, Worlds, Backups);

        Assert.Equal("OLD LEVEL", WorldsFile("My World/level.dat"));
    }

    [Fact]
    public void Restore_refuses_a_backup_without_a_world_and_changes_nothing()
    {
        var worldRoot = Path.Combine(Backups, "My World");
        Directory.CreateDirectory(worldRoot);
        var zipPath = Path.Combine(worldRoot, "2025-01-02_03-04-05.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("My World/readme.txt").Open()))
            writer.Write("not a world");
        var info = WorldBackup.ListAllBackups(Backups).Single();

        Assert.Throws<InvalidDataException>(() => WorldBackup.Restore(info, Worlds, Backups));

        Assert.Equal("LEVEL", WorldsFile("My World/level.dat"));
        Assert.Single(WorldBackup.ListAllBackups(Backups)); // no "before restore" backup either
    }

    [Fact]
    public void Old_backups_folder_is_renamed_to_world_backups()
    {
        var location = Path.Combine(_root, "location");
        Directory.CreateDirectory(Path.Combine(location, "world backups", "My World"));
        File.WriteAllText(Path.Combine(location, "world backups", "My World", "2025-01-02_03-04-05.zip"), "zip");

        var message = WorldBackup.MigrateLegacyFolder(location);

        Assert.NotNull(message);
        Assert.False(Directory.Exists(Path.Combine(location, "world backups")));
        Assert.True(File.Exists(Path.Combine(location, "world_backups", "My World", "2025-01-02_03-04-05.zip")));
        Assert.Null(WorldBackup.MigrateLegacyFolder(location)); // nothing left to do
    }

    [Fact]
    public void Old_backups_are_merged_into_an_existing_world_backups_folder()
    {
        var location = Path.Combine(_root, "location");
        var legacy = Path.Combine(location, "world backups", "My World");
        var current = Path.Combine(location, "world_backups", "My World");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(current);
        File.WriteAllText(Path.Combine(legacy, "2025-01-01_00-00-00.zip"), "old");
        File.WriteAllText(Path.Combine(legacy, "2025-01-02_00-00-00.zip"), "clash-old");
        File.WriteAllText(Path.Combine(current, "2025-01-02_00-00-00.zip"), "clash-new");

        WorldBackup.MigrateLegacyFolder(location);

        Assert.Equal("old", File.ReadAllText(Path.Combine(current, "2025-01-01_00-00-00.zip")));
        Assert.Equal("clash-new", File.ReadAllText(Path.Combine(current, "2025-01-02_00-00-00.zip"))); // never overwritten
        Assert.True(File.Exists(Path.Combine(legacy, "2025-01-02_00-00-00.zip")));                     // left where it was
    }

    [Fact]
    public void Restore_keeps_the_world_folders_created_date()
    {
        var created = new DateTime(2024, 5, 6, 7, 8, 9);
        Directory.SetCreationTime(Path.Combine(Worlds, "My World"), created);
        WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);

        WorldBackup.Restore(WorldBackup.ListAllBackups(Backups)[^1], Worlds, Backups);

        Assert.Equal(created, Directory.GetCreationTime(Path.Combine(Worlds, "My World")));
    }

    // The worlds folder is <_root>\worlds, so the "server folder" holding the settings files is _root.
    private void WriteServerConfig(string tag)
    {
        File.WriteAllText(Path.Combine(_root, "server.properties"), $"level-name=My World\nserver-port=1913{tag.Length}\n# {tag}\n");
        File.WriteAllText(Path.Combine(_root, "allowlist.json"), $"[{{\"name\":\"{tag}\"}}]");
        File.WriteAllText(Path.Combine(_root, "permissions.json"), "[]");
    }

    [Fact]
    public void Backups_include_the_server_settings_files()
    {
        WriteServerConfig("then");

        var result = WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);

        Assert.Contains("# then", ReadEntry(result.ArchivePath, "server config/server.properties"));
        Assert.Equal("[{\"name\":\"then\"}]", ReadEntry(result.ArchivePath, "server config/allowlist.json"));
        var info = WorldBackup.ListAllBackups(Backups).Single();
        Assert.Equal(["allowlist.json", "permissions.json", "server.properties"], WorldBackup.ConfigFilesIn(info));
    }

    [Fact]
    public async Task Live_backups_include_the_settings_files_from_the_server_folder_not_the_staging_copy()
    {
        WriteServerConfig("live");
        var console = new FakeServerConsole(readyAfterQueries: 1, "My World/level.dat:5");

        var result = await WorldBackup.BackupRunningServerAsync(console, Worlds, "My World", Backups, keep: 5, TimeSpan.FromSeconds(30));

        Assert.Contains("# live", ReadEntry(result.ArchivePath, "server config/server.properties"));
    }

    [Fact]
    public void Restore_can_bring_back_the_settings_files_and_backs_up_the_current_ones()
    {
        WriteServerConfig("then");
        WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);
        WriteServerConfig("now!");
        var info = WorldBackup.ListAllBackups(Backups).Single();
        var previous = Path.Combine(_root, "previous-settings");

        var result = WorldBackup.Restore(info, Worlds, Backups, restoreConfig: true, configBackupDir: previous);

        Assert.Contains("# then", File.ReadAllText(Path.Combine(_root, "server.properties")));
        Assert.Equal("[{\"name\":\"then\"}]", File.ReadAllText(Path.Combine(_root, "allowlist.json")));
        Assert.Contains("# now!", File.ReadAllText(Path.Combine(previous, "server.properties")));
        Assert.Equal(["allowlist.json", "permissions.json", "server.properties"], result.ConfigFilesRestored);
        Assert.False(Directory.Exists(Path.Combine(Worlds, "My World", "server config"))); // never unpacked into the world
    }

    [Fact]
    public void Restore_keeps_the_current_settings_files_unless_asked()
    {
        WriteServerConfig("then");
        WorldBackup.BackupStoppedServer(Worlds, "My World", Backups, keep: 5);
        WriteServerConfig("now!");

        var result = WorldBackup.Restore(WorldBackup.ListAllBackups(Backups).Single(), Worlds, Backups);

        Assert.Contains("# now!", File.ReadAllText(Path.Combine(_root, "server.properties")));
        Assert.Empty(result.ConfigFilesRestored);
    }

    /// <summary>Answers like bedrock_server.exe: "save query" isn't ready the first few times.</summary>
    private sealed class FakeServerConsole(int readyAfterQueries, string fileList) : IServerConsole
    {
        private int _queries;
        public List<string> Commands { get; } = [];
        public Action<string>? OnCommand { get; init; }
        public event Action<string>? OutputReceived;

        public bool SendCommand(string command)
        {
            Commands.Add(command);
            OnCommand?.Invoke(command);
            Task.Run(() =>
            {
                if (command == "save hold") OutputReceived?.Invoke("[2026-12-13 09:00:00:000 INFO] Saving...");
                if (command != "save query") return;
                if (++_queries < readyAfterQueries)
                {
                    OutputReceived?.Invoke("A previous save has not been completed.");
                    return;
                }
                OutputReceived?.Invoke("Data saved. Files are now ready to be copied.");
                OutputReceived?.Invoke(fileList);
            });
            return true;
        }
    }
}

public sealed class InternetSettingsTests
{
    [Theory]
    [InlineData("19135-19140", 19135, 19140, "19135-19140")]
    [InlineData(" 19135 - 19140 ", 19135, 19140, "19135-19140")]
    [InlineData("19132", 19132, 19132, "19132")]
    public void Parses_port_ranges(string text, int start, int end, string formatted)
    {
        Assert.True(UdpPortRange.TryParse(text, out var range, out _));
        Assert.Equal(new UdpPortRange(start, end), range);
        Assert.Equal(formatted, range.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("19140-19135")]
    [InlineData("0-10")]
    [InlineData("19135-70000")]
    [InlineData("abc")]
    [InlineData("1-2-3")]
    [InlineData("205.55.44.111:19135-19140")]
    public void Rejects_invalid_port_ranges(string text) =>
        Assert.False(UdpPortRange.TryParse(text, out _, out _));

    // Excerpt of the server.properties shipped with 1.26.70.3.
    private const string Shipped = """
        server-port=19132
        # Which IPv4 port the server should listen to.
        # server-public-ip=
        # Must be set if the server is behind a NAT, firewall, or any other network configuration that requires port forwarding.
        # server-udp-ports=
        # Configures UDP client transport ports. Defaults to the same value as `server-port`.
        #   server-udp-ports=19489                   (Single UDP port shared by all clients, local and public values are the same)
        #   server-udp-ports=19400-19500             (UDP port range, local and public values are the same)

        """;

    private static UdpPortRange Range(string text) => UdpPortRange.TryParse(text, out var range, out _) ? range : throw new ArgumentException(text);

    private static Dictionary<string, string> Properties(string? publicIp, string? udpPorts)
    {
        var values = new Dictionary<string, string>();
        if (publicIp != null) values["server-public-ip"] = publicIp;
        if (udpPorts != null) values["server-udp-ports"] = udpPorts;
        return values;
    }

    [Theory]
    [InlineData("19135-19155", "19135-19155", "19135-19155")]
    [InlineData("19135", "19135", "19135")]
    [InlineData("21200-21220", "19135-19155", "21200-21220:19135-19155")]
    public void Writes_one_range_unless_the_local_ports_differ(string udp, string local, string expected) =>
        Assert.Equal(expected, UdpPortsSetting.Format(Range(udp), Range(local)));

    [Theory]
    [InlineData("203.0.113.10:19135-19155:19135-19155", "203.0.113.10", "19135-19155", "19135-19155")]
    [InlineData("203.0.113.10:19135-19140", "203.0.113.10", "19135-19140", null)]
    [InlineData("19135-19140", null, "19135-19140", null)]
    [InlineData("29489:19489", null, "29489", "19489")]
    [InlineData("", null, null, null)]
    public void Reads_existing_udp_ports_values(string value, string? ip, string? publicPorts, string? localPorts) =>
        Assert.Equal((ip, publicPorts, localPorts), UdpPortsSetting.Parse(value));

    [Theory]
    [InlineData(null, null, "203.0.113.11", null)]                                             // ports aren't needed
    [InlineData("203.0.113.10", "19135-19140", "203.0.113.11", null)]
    [InlineData("203.0.113.11", "19135-19140", null, null)]                                    // already right
    [InlineData(null, "203.0.113.10:19135-19155:19200-19220", "203.0.113.11", "19135-19155:19200-19220")]
    [InlineData("203.0.113.11", " 203.0.113.10 : 29489:19489", null, "29489:19489")]           // two different IPs stop the server
    public void A_new_ip_goes_in_server_public_ip_and_keeps_the_ports(string? ip, string? ports, string? newIp, string? newPorts) =>
        Assert.Equal(Properties(newIp, newPorts),
            UdpPortsSetting.IpChanges(Properties(ip, ports), System.Net.IPAddress.Parse("203.0.113.11")));

    [Theory]
    [InlineData(null, "19135-19140", null)]
    [InlineData("203.0.113.10", "19135-19140", null)]                                          // the IP isn't touched
    [InlineData(null, "203.0.113.10:19135-19140:19135-19140", "203.0.113.10")]                 // moved, not lost
    [InlineData("203.0.113.11", "203.0.113.10:19135-19140", "203.0.113.11")]
    public void New_ports_keep_the_public_ip(string? ip, string ports, string? writtenIp) =>
        Assert.Equal(Properties(writtenIp, "19200-19210"),
            UdpPortsSetting.PortChanges(Properties(ip, ports), Range("19200-19210"), Range("19200-19210")));

    [Theory]
    [InlineData("19135-19140", true)]
    [InlineData("203.0.113.10:19135-19140:19135-19140", true)]
    [InlineData("19135-19140:19200-19205", false)]
    [InlineData("19135-19141", false)]
    public void Recognises_ports_already_in_the_file(string value, bool expected) =>
        Assert.Equal(expected, UdpPortsSetting.HasPorts(Properties(null, value), Range("19135-19140"), Range("19135-19140")));

    [Theory]
    [InlineData("203.0.113.10", true)]
    [InlineData("29489", false)]
    [InlineData("10.1", false)]
    [InlineData("256.1.1.1", false)]
    [InlineData("::1", false)]
    public void Accepts_only_dotted_ipv4_addresses(string text, bool expected) =>
        Assert.Equal(expected, UdpPortsSetting.IsIPv4(text));

    [Theory]
    [InlineData("203.0.113.10", "203.0.113.10")]
    [InlineData("2a02:1234::10", "2a02:1234::10")]
    [InlineData("[2A02:1234:0:0::10]", "2a02:1234::10")] // written without brackets, in the short form
    [InlineData("[2a02:1234::10", null)]
    [InlineData("[2a02:1234::10]:19132", null)]
    [InlineData("fe80::1", null)]                          // only works inside the network
    [InlineData("fd00::1", null)]
    [InlineData("::1", null)]
    [InlineData("::ffff:203.0.113.10", null)]
    [InlineData("19132", null)]
    [InlineData("mc.example.com", null)]
    [InlineData("", null)]
    public void Accepts_public_addresses_of_both_kinds(string text, string? expected) =>
        Assert.Equal(expected, UdpPortsSetting.ParseIp(text)?.ToString());

    [Fact]
    public void Reads_the_older_format_with_an_ipv6_address() =>
        Assert.Equal(("2a02:1234::10", "19135-19155", "19200-19220"), UdpPortsSetting.Parse("[2a02:1234::10]:19135-19155:19200-19220"));

    [Theory]
    [InlineData("203.0.113.10", "19135", "2a02:1234::10", null)]                       // IPv4 to IPv6: the same setting
    [InlineData("[2A02:1234::0010]", "19135", null, null)]                              // the same address, written differently
    [InlineData(null, "[2a02:1234::9]:19135:19200", "2a02:1234::10", "19135:19200")]
    public void An_ipv6_address_goes_in_the_same_setting(string? ip, string ports, string? newIp, string? newPorts) =>
        Assert.Equal(Properties(newIp, newPorts),
            UdpPortsSetting.IpChanges(Properties(ip, ports), System.Net.IPAddress.Parse("2a02:1234::10")));

    [Fact]
    public void Uncomments_the_public_ip_and_ports_in_place()
    {
        var result = ServerProperties.Apply(Shipped, Properties("203.0.113.10", "19135-19155"));

        var lines = result.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("server-public-ip=203.0.113.10", lines[2]);
        Assert.Equal("server-udp-ports=19135-19155", lines[4]);
        Assert.Contains("#   server-udp-ports=19489                   (Single UDP port shared by all clients, local and public values are the same)", lines);
        Assert.Equal(lines.Count, Shipped.Split('\n').Length); // nothing appended
    }

    [Fact]
    public void Uncomments_a_setting_that_was_commented_out_with_its_value() =>
        Assert.Equal("a=1\nserver-public-ip=203.0.113.10\nb=2\n",
            ServerProperties.Apply("a=1\n#server-public-ip=198.51.100.7\nb=2\n", Properties("203.0.113.10", null)));

    [Fact]
    public void Examples_in_the_comments_are_never_uncommented() =>
        Assert.Equal("#   server-udp-ports=203.0.113.10:19132-19140:32000-32008\nserver-udp-ports=19135\n",
            ServerProperties.Apply("#   server-udp-ports=203.0.113.10:19132-19140:32000-32008\n", Properties(null, "19135")));

    [Fact]
    public void Extra_lines_for_the_same_setting_are_commented_out() =>
        Assert.Equal("server-udp-ports=19135\n#server-udp-ports=203.0.113.10:19200:19200\n",
            ServerProperties.Apply("server-udp-ports=19489\nserver-udp-ports=203.0.113.10:19200:19200\n", Properties(null, "19135")));

    [Fact]
    public void Updates_values_already_uncommented()
    {
        var once = ServerProperties.Apply(Shipped, new Dictionary<string, string> { ["server-udp-ports"] = "19135-19140" });
        var twice = ServerProperties.Apply(once, new Dictionary<string, string> { ["server-udp-ports"] = "19200-19210" });

        Assert.Contains("server-udp-ports=19200-19210", twice);
        Assert.DoesNotContain("server-udp-ports=19135-19140", twice);
    }
}
