using System.IO.Compression;
using System.Text;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>Importing .mcworld and .zip files as worlds, refusing files that aren't one, and exporting a world again.</summary>
public sealed class WorldImportTests : IDisposable
{
    private const string PackId = "aaaaaaaa-1111-4111-8111-000000000001";
    private const string OtherId = "aaaaaaaa-1111-4111-8111-000000000002";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private string Server => Path.Combine(_root, "bds");
    private string Worlds => Path.Combine(Server, "worlds");

    public WorldImportTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestFolders.Delete(_root);

    private static byte[] LevelDat(int gameType = 1, int difficulty = 3, bool cheats = true, int[]? openedWith = null)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        void Tag(byte type, string n) { w.Write(type); var b = Encoding.UTF8.GetBytes(n); w.Write((ushort)b.Length); w.Write(b); }
        Tag(10, "");
        Tag(3, "GameType"); w.Write(gameType);
        Tag(3, "Difficulty"); w.Write(difficulty);
        Tag(4, "LastPlayed"); w.Write(1_700_000_000L);
        Tag(4, "RandomSeed"); w.Write(-42L);
        if (openedWith != null) { Tag(9, "lastOpenedWithVersion"); w.Write((byte)3); w.Write(openedWith.Length); foreach (var n in openedWith) w.Write(n); }
        Tag(1, "commandsEnabled"); w.Write(cheats);
        w.Write((byte)0);
        return [.. BitConverter.GetBytes(10), .. BitConverter.GetBytes((int)body.Length), .. body.ToArray()];
    }

    private static string Manifest(string uuid, string type, string name) =>
        $$"""{"format_version":2,"header":{"name":"{{name}}","uuid":"{{uuid}}","version":[1,0,0]},"modules":[{"type":"{{type}}","uuid":"{{Guid.NewGuid()}}","version":[1,0,0]}]}""";

    private static (string, object)[] WorldFiles(string prefix = "", string name = "My §lWorld") =>
    [
        (prefix + "level.dat", LevelDat()),
        (prefix + "levelname.txt", name),
        (prefix + "db/CURRENT", "MANIFEST-000004\n"),
        (prefix + "db/MANIFEST-000004", "manifest"),
        (prefix + "db/000005.ldb", "blocks"),
    ];

    private static byte[] Zip(params (string Path, object Data)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in files)
            {
                using var output = zip.CreateEntry(path).Open();
                output.Write(data as byte[] ?? Encoding.UTF8.GetBytes((string)data));
            }
        return stream.ToArray();
    }

    private string File_(string name, byte[] data)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private string Import(string file, string name, CancellationToken cancel = default, IProgress<BackupProgress>? progress = null) =>
        WorldImport.Import(file, WorldImport.Inspect(file), name, Server, Worlds, f => Directory.Delete(f, true), progress, cancel);

    private string Refused(string file) => Assert.Throws<InvalidDataException>(() => WorldImport.Inspect(file)).Message;

    [Theory]
    [InlineData("")]
    [InlineData("Some Folder/")]
    public void A_world_is_described_and_extracted(string prefix)
    {
        var file = File_("a.mcworld", Zip(WorldFiles(prefix)));

        var world = WorldImport.Inspect(file);
        Assert.Equal("My World", world.Name);
        Assert.Equal(-42, world.Seed);
        Assert.Equal("creative", world.Settings[NewWorldDialog.GameMode]);
        Assert.Equal("hard", world.Settings[NewWorldDialog.Difficulty]);
        Assert.Equal("true", world.Settings[NewWorldDialog.AllowCheats]);

        var before = DateTime.Now.AddSeconds(-2);
        var folder = Import(file, "Renamed");
        Assert.Equal(Path.Combine(Worlds, "Renamed"), folder);
        Assert.Equal("blocks", File.ReadAllText(Path.Combine(folder, "db", "000005.ldb")));
        Assert.Equal("Renamed", File.ReadAllText(Path.Combine(folder, "levelname.txt")));
        Assert.Empty(AddonPacks.ReadList(folder, PackKind.Resource));
        Assert.True(File.Exists(AddonPacks.ListPath(folder, PackKind.Behavior)));
        Assert.InRange(Directory.GetCreationTime(folder), before, DateTime.Now.AddSeconds(2));
        Assert.Equal(["Renamed"], Directory.GetDirectories(Worlds).Select(Path.GetFileName));
    }

    [Fact]
    public void A_mcworld_file_inside_a_zip_is_found()
    {
        var file = File_("a.zip", Zip(("World.mcworld", Zip(WorldFiles()))));
        Assert.Equal("My World", WorldImport.Inspect(file).Name);
        Assert.True(LevelDat_Exists(Import(file, "X")));
        static bool LevelDat_Exists(string folder) => File.Exists(Path.Combine(folder, "level.dat"));
    }

    [Fact]
    public void Its_packs_go_into_the_world_and_to_the_server()
    {
        var list = $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]},{"pack_id":"{{OtherId}}","version":[1,0,0]}]""";
        var file = File_("a.mcworld", Zip([.. WorldFiles(),
            ("world_resource_packs.json", list),
            ("resource_packs/rp0/manifest.json", Manifest(PackId, "resources", "Nice Pack")),
            ("resource_packs/rp0/a.txt", "a")]));

        Assert.Equal("Nice Pack", Assert.Single(WorldImport.Inspect(file).Packs).Name);
        var folder = Import(file, "W");

        Assert.True(File.Exists(Path.Combine(folder, "resource_packs", "Nice Pack", "a.txt")));
        Assert.True(File.Exists(Path.Combine(Server, "resource_packs", "Nice Pack", "a.txt")));
        Assert.Single(WorldImport.MissingPacks(folder, Server)); // the other one isn't in the file
    }

    [Fact]
    public void Missing_packs_are_named_and_can_be_taken_out()
    {
        const string third = "cccccccc-1111-4111-8111-000000000003";
        var file = File_("a.mcworld", Zip([.. WorldFiles(),
            ("world_resource_packs.json", $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]},{"pack_id":"{{OtherId}}","version":[1,0,4]}]"""),
            ("world_behavior_packs.json", $$"""[{"pack_id":"{{third}}","version":[2,0,0]}]"""),
            ("world_resource_pack_history.json", $$"""{"packs":[{"name":{"de_DE":"Dorf","en_US":"§aVillage  News"},"uuid":"{{OtherId}}","version":[1,0,4]},{"uuid":7}]}"""),
            ("world_behavior_pack_history.json", $$"""{"packs":[{"name":"Mobs","uuid":"{{third.ToUpperInvariant()}}","version":[2,0,0]}]}"""),
            ("resource_packs/rp0/manifest.json", Manifest(PackId, "resources", "Nice Pack"))]));
        var folder = Import(file, "W");

        var missing = WorldImport.MissingPacks(folder, Server);
        Assert.Equal([(PackKind.Resource, "Village News", "1.0.4"), (PackKind.Behavior, "Mobs", "2.0.0")],
            missing.Select(m => (m.Kind, m.Pack.DisplayName, m.Pack.VersionText)));

        AddonPacks.RemoveMissing(folder, missing, _ => Assert.Fail("there are no folders"));
        Assert.Empty(WorldImport.MissingPacks(folder, Server));
        Assert.Equal(PackId, Assert.Single(AddonPacks.ReadList(folder, PackKind.Resource)).PackId);
        Assert.Empty(AddonPacks.ReadList(folder, PackKind.Behavior));
    }

    [Fact]
    public void Marketplace_packs_are_recognised_before_and_after_the_import()
    {
        var file = File_("a.mcworld", Zip([.. WorldFiles(),
            ("world_resource_packs.json", $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]},{"pack_id":"{{OtherId}}","version":[1,0,4]}]"""),
            ("world_resource_pack_history.json", $$"""{"packs":[{"can_be_redownloaded":true,"name":{"en_US":"Fancy Village"},"uuid":"{{OtherId}}","version":[1,0,4]},{"can_be_redownloaded":false,"name":"Mine","uuid":"{{PackId}}"},{"can_be_redownloaded":true,"name":"No longer used","uuid":"dddddddd-1111-4111-8111-000000000004"}]}""")]));
        Assert.Equal("Fancy Village", Assert.Single(WorldImport.Inspect(file).Unusable).Pack.DisplayName);

        var missing = WorldImport.MissingPacks(Import(file, "W"), Server);
        Assert.Equal([("Mine", false), ("Fancy Village", true)], missing.Select(m => (m.Pack.DisplayName, m.Pack.Marketplace)));
    }

    [Fact]
    public void An_encrypted_pack_inside_the_world_is_recognised_and_removed_with_its_folder()
    {
        var file = File_("a.mcworld", Zip([.. WorldFiles(),
            ("world_resource_packs.json", $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]}]"""),
            ("resource_packs/rp0/manifest.json", Manifest(PackId, "resources", "Nice Pack")),
            ("resource_packs/rp0/contents.json", new byte[] { 0, 0, 0, 0, 0xFC, 0xB9, 0xCF, 0x9B, 0, 0 })]));
        var world = WorldImport.Inspect(file);
        Assert.Empty(world.Packs);
        Assert.Equal("Nice Pack", Assert.Single(world.Unusable).Pack.DisplayName);

        var folder = Import(file, "W");
        var missing = WorldImport.MissingPacks(folder, Server);
        Assert.True(Assert.Single(missing).Pack.Marketplace);
        AddonPacks.RemoveMissing(folder, missing, f => Directory.Delete(f, true));
        Assert.Empty(WorldImport.MissingPacks(folder, Server));
        Assert.Empty(Directory.GetDirectories(Path.Combine(folder, "resource_packs")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(Server, "resource_packs"))); // and it never went to the server
    }

    [Fact]
    public void Removing_packs_changes_only_the_imported_world()
    {
        // The running world lists the same encrypted pack, and it is in the folder all worlds share.
        var list = $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]}]""";
        var running = Directory.CreateDirectory(Path.Combine(Server, "worlds", "Running")).FullName;
        File.WriteAllText(Path.Combine(running, "world_resource_packs.json"), list);
        foreach (var packs in new[] { Path.Combine(Server, "resource_packs"), Path.Combine(running, "resource_packs") })
        {
            var pack = Directory.CreateDirectory(Path.Combine(packs, "Shared")).FullName;
            File.WriteAllText(Path.Combine(pack, "manifest.json"), Manifest(PackId, "resources", "Shared"));
            File.WriteAllBytes(Path.Combine(pack, "contents.json"), [0, 0, 0, 0, 0xFC, 0xB9, 0xCF, 0x9B, 0, 0]);
        }
        var folder = Import(File_("a.mcworld", Zip([.. WorldFiles(), ("world_resource_packs.json", list)])), "W");

        AddonPacks.RemoveMissing(folder, WorldImport.MissingPacks(folder, Server), f => Directory.Delete(f, true));

        Assert.Empty(AddonPacks.ReadList(folder, PackKind.Resource));
        Assert.Equal(list, File.ReadAllText(Path.Combine(running, "world_resource_packs.json")));
        Assert.True(File.Exists(Path.Combine(running, "resource_packs", "Shared", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(Server, "resource_packs", "Shared", "manifest.json")));
    }

    [Fact]
    public void A_world_of_Minecraft_Preview_is_recognised()
    {
        WorldArchive With(int[]? version) => WorldImport.Inspect(File_("p.mcworld", Zip([.. WorldFiles()[1..], ("level.dat", LevelDat(openedWith: version))])));
        Assert.Equal(("1.26.70.26", true), With([1, 26, 70, 26, 1]).OpenedWith);
        Assert.Equal(("1.26.71.1", false), With([1, 26, 71, 1, 0]).OpenedWith);
        Assert.Null(With(null).OpenedWith);
        Assert.Null(With([1, 26]).OpenedWith);
        Assert.Equal(-42, With([1, 26, 70, 26, 1]).Seed); // what comes after and before the list is still read
        Assert.NotEmpty(With([1, 26, 70, 26, 1]).Settings);
    }

    [Fact]
    public void A_damaged_pack_history_only_leaves_the_names_out()
    {
        var file = File_("a.mcworld", Zip([.. WorldFiles(),
            ("world_resource_packs.json", $$"""[{"pack_id":"{{OtherId}}","version":[1,0,4]}]"""),
            ("world_resource_pack_history.json", "{\"packs\":[")]));
        Assert.Contains(OtherId, Assert.Single(WorldImport.MissingPacks(Import(file, "W"), Server)).Pack.DisplayName);
    }

    [Fact]
    public void Packs_are_refused_by_name()
    {
        var resource = Manifest(PackId, "resources", "Nice Pack");
        var behavior = Manifest(OtherId, "data", "Nice Mobs");
        Assert.Contains("resource pack (\"Nice Pack\")", Refused(File_("a.zip", Zip(("manifest.json", resource)))));
        Assert.Contains("behavior pack (\"Nice Mobs\")", Refused(File_("b.mcworld", Zip(("x/manifest.json", behavior)))));
        Assert.Contains("add-on", Refused(File_("c.zip", Zip(("a.mcpack", Zip(("manifest.json", resource))), ("b.mcpack", Zip(("manifest.json", behavior)))))));
        Assert.Contains("pack, not a world", Refused(File_("d.zip", Zip(("manifest.json", "nonsense")))));
    }

    [Fact]
    public void Files_that_are_no_world_are_refused()
    {
        Assert.Contains("valid .mcworld", Refused(File_("a.mcworld", Encoding.UTF8.GetBytes("not a zip"))));
        Assert.Contains("no Minecraft world", Refused(File_("b.zip", Zip(("readme.txt", "hello")))));
        Assert.Contains("level.dat is damaged", Refused(File_("c.zip", Zip([.. WorldFiles()[1..], ("level.dat", "rubbish, not a level.dat")]))));
        Assert.Contains("level.dat is damaged", Refused(File_("d.zip", Zip([.. WorldFiles()[1..], ("level.dat", LevelDat()[..40])]))));
        Assert.Contains("db folder) is missing", Refused(File_("e.zip", Zip(WorldFiles()[..2]))));
        Assert.Contains("can't be read", Refused(File_("f.zip", Zip([.. WorldFiles()[..2], ("db/CURRENT", "MANIFEST-000009\n")]))));
        Assert.Contains("more than one world", Refused(File_("g.zip", Zip([.. WorldFiles("A/"), .. WorldFiles("B/")]))));
        Assert.Contains("Java Edition", Refused(File_("h.zip", Zip(("w/level.dat", new byte[] { 0x1F, 0x8B, 8, 0 }), ("w/region/r.0.0.mca", "x")))));
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("db/../../../evil.txt")]
    [InlineData("db/x:stream")]
    public void Unsafe_paths_are_refused_and_nothing_is_left(string path)
    {
        var file = File_("a.mcworld", Zip([.. WorldFiles(), (path, "evil")]));
        Assert.Throws<InvalidDataException>(() => Import(file, "W"));
        Assert.Empty(Directory.GetFileSystemEntries(Worlds));
        Assert.Empty(Directory.GetFiles(_root, "evil*", SearchOption.AllDirectories));
    }

    [Fact]
    public void An_existing_world_is_never_replaced()
    {
        var file = File_("a.mcworld", Zip(WorldFiles()));
        Directory.CreateDirectory(Path.Combine(Worlds, "W"));
        Assert.Throws<IOException>(() => Import(file, "W"));
        Assert.Equal("W (3)", WorldImport.FreeName("W", n => n is "W" or "W (2)"));
    }

    private sealed class CancelAt(CancellationTokenSource source) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => source.Cancel();
    }

    [Fact]
    public void Cancelling_leaves_nothing_behind()
    {
        using var cancel = new CancellationTokenSource();
        var file = File_("a.mcworld", Zip(WorldFiles()));
        Assert.ThrowsAny<OperationCanceledException>(() => Import(file, "W", cancel.Token, new CancelAt(cancel)));
        Assert.Empty(Directory.GetFileSystemEntries(Worlds));
    }

    [Theory]
    [InlineData("§aTest: one/two", "Test one two")]
    [InlineData("CON", "")]
    [InlineData(" . ", "")]
    public void World_names_are_made_fit_for_a_folder(string name, string expected) => Assert.Equal(expected, WorldImport.CleanName(name));

    [Fact]
    public void An_exported_world_can_be_imported_again_with_its_packs()
    {
        var folder = Import(File_("a.mcworld", Zip(WorldFiles())), "W");
        File.WriteAllText(Path.Combine(folder, "db", "LOCK"), "");
        // One pack is only in the server's folder, another is disabled.
        var pack = Path.Combine(Server, "behavior_packs", "Mobs");
        Directory.CreateDirectory(pack);
        File.WriteAllText(Path.Combine(pack, "manifest.json"), Manifest(PackId, "data", "Mobs"));
        File.WriteAllText(AddonPacks.ListPath(folder, PackKind.Behavior),
            $$"""
            [
            { "pack_id" : "{{PackId}}", "version" : [ 1, 0, 0 ] }
            // { "pack_id" : "{{OtherId}}", "version" : [ 1, 0, 0 ] }
            ]
            """);

        var target = Path.Combine(_root, "out.mcworld");
        File.WriteAllText(target, "an older export");
        WorldExport.Write(Worlds, "W", Server, target);

        using (var zip = ZipFile.OpenRead(target))
        {
            Assert.NotNull(zip.GetEntry("level.dat")); // at the top, as Minecraft expects
            Assert.NotNull(zip.GetEntry("behavior_packs/Mobs/manifest.json"));
            Assert.Null(zip.GetEntry("db/LOCK"));
            Assert.Equal(zip.Entries.Count, zip.Entries.Select(e => e.FullName).Distinct().Count());
            using var list = new StreamReader(zip.GetEntry("world_behavior_packs.json")!.Open());
            Assert.DoesNotContain("//", list.ReadToEnd());
        }
        Assert.False(File.Exists(target + ".partial"));
        var back = WorldImport.Inspect(target);
        Assert.Equal("W", back.Name);
        Assert.Equal("Mobs", Assert.Single(back.Packs).Name);
        Assert.Equal("blocks", File.ReadAllText(Path.Combine(Import(target, "W2"), "db", "000005.ldb")));
    }

    // ───────────────────────────── Worlds of Minecraft on this PC ─────────────────────────────

    private string Data(string account) => Path.Combine(_root, "roaming", "Minecraft Bedrock", "Users", account, "games", "com.mojang");

    private string LocalWorld(string data, string id, string name)
    {
        var folder = Path.Combine(data, "minecraftWorlds", id);
        foreach (var (path, content) in WorldFiles(name: name))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllBytes(Path.Combine(folder, path), content as byte[] ?? Encoding.UTF8.GetBytes((string)content));
        }
        return folder;
    }

    [Fact]
    public void Worlds_of_every_account_and_version_are_listed()
    {
        LocalWorld(Data("1"), "abc=", "First");
        LocalWorld(Data("2"), "def=", "Second");
        LocalWorld(Path.Combine(_root, "local", "Packages", "Microsoft.MinecraftWindowsBeta_8wekyb3d8bbwe", "LocalState", "games", "com.mojang"), "x", "Beta");
        Directory.CreateDirectory(Path.Combine(Data("2"), "minecraftWorlds", "no world"));

        var found = LocalWorlds.List(LocalWorlds.DataFolders(Path.Combine(_root, "roaming"), Path.Combine(_root, "local")));

        Assert.Equal([("Beta", true), ("First", false), ("Second", false)], found.Select(w => (w.Name, w.Preview)));
        Assert.All(found, w => Assert.Equal("creative", w.GameMode));
        Assert.Empty(LocalWorlds.DataFolders(Path.Combine(_root, "nothing"), Path.Combine(_root, "here")));
    }

    [Fact]
    public void A_local_world_is_copied_with_packs_from_the_shared_folder()
    {
        var source = LocalWorld(Data("1"), "abc=", "First");
        File.WriteAllText(Path.Combine(source, "db", "LOCK"), "");
        File.WriteAllText(AddonPacks.ListPath(source, PackKind.Resource), $$"""[{"pack_id":"{{PackId}}","version":[1,0,0]}]""");
        var pack = Path.Combine(Data("Shared"), "resource_packs", "NicePk");
        Directory.CreateDirectory(pack);
        File.WriteAllText(Path.Combine(pack, "manifest.json"), Manifest(PackId, "resources", "Nice Pack"));
        var before = Directory.GetFiles(source, "*", SearchOption.AllDirectories);

        var world = WorldImport.Inspect(source);
        Assert.Equal("First", world.Name);
        Assert.Equal("Nice Pack", Assert.Single(world.Packs).Name);
        var folder = Import(source, world.Name);

        Assert.Equal("First", Path.GetFileName(folder));
        Assert.False(File.Exists(Path.Combine(folder, "db", "LOCK")));
        Assert.True(File.Exists(Path.Combine(folder, "resource_packs", "Nice Pack", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(Server, "resource_packs", "Nice Pack", "manifest.json")));
        Assert.Empty(WorldImport.MissingPacks(folder, Server));
        Assert.Equal(before, Directory.GetFiles(source, "*", SearchOption.AllDirectories)); // the original is untouched
    }

    [Fact]
    public void A_local_world_that_is_open_is_not_copied()
    {
        var source = LocalWorld(Data("1"), "abc=", "First");
        using (new FileStream(Path.Combine(source, "db", "000005.ldb"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            Assert.Contains("world open", Assert.Throws<IOException>(() => Import(source, "First")).Message);
        Assert.Empty(Directory.GetFileSystemEntries(Worlds));
    }

    /// <summary>The helper and BDS Manager talking to each other, as they do once Windows has given permission.</summary>
    private static async Task WithHelper(IReadOnlyList<LocalWorld> worlds, Func<OtherUsersWorlds, Task> use)
    {
        var name = $"bds-manager-test-{Guid.NewGuid():N}";
        var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        var helper = Task.Run(() =>
        {
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut);
            client.Connect(5000);
            OtherUsersWorlds.Serve(client, worlds);
        });
        await server.WaitForConnectionAsync();
        await using (var app = await OtherUsersWorlds.ConnectAsync(server)) await use(app);
        await helper.WaitAsync(TimeSpan.FromSeconds(10)); // it ends by itself
    }

    private IReadOnlyList<LocalWorld> OtherWorlds() =>
        [.. LocalWorlds.List([(Data("1"), false)]).Select(w => w with { Owner = "Sam" })];

    [Fact]
    public async Task A_world_of_another_user_is_listed_and_copied_by_the_helper()
    {
        LocalWorld(Data("1"), "abc=", "First");
        LocalWorld(Data("1"), "def=", "Second");
        var copy = Path.Combine(_root, "copy");
        Directory.CreateDirectory(copy);

        await WithHelper(OtherWorlds(), async app =>
        {
            Assert.Equal([("First", "Sam", ""), ("Second", "Sam", "")], app.Worlds.Select(w => (w.Name, w.Owner!, w.Folder))); // no paths
            await app.CopyAsync(app.Worlds[1], copy);
        });

        Assert.Equal("Second", Path.GetFileName(Import(copy, WorldImport.Inspect(copy).Name)));
    }

    [Fact]
    public async Task The_helper_reports_problems_and_ends_when_nothing_is_chosen()
    {
        LocalWorld(Data("1"), "abc=", "First");
        var full = Path.Combine(_root, "full");
        Directory.CreateDirectory(Path.Combine(full, "something"));

        await WithHelper(OtherWorlds(), async app => await Assert.ThrowsAsync<IOException>(() => app.CopyAsync(app.Worlds[0], full)));
        await WithHelper(OtherWorlds(), async app => await Assert.ThrowsAsync<IOException>(() => app.CopyAsync(new LocalWorld("x", "Not listed", null, null, 0, false), full)));
        await WithHelper(OtherWorlds(), _ => Task.CompletedTask);

        Assert.Equal(["something"], Directory.GetFileSystemEntries(full).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("Microsoft.MinecraftUWP_1.26.7101.0_x64__8wekyb3d8bbwe", true)]
    [InlineData("Microsoft.MinecraftWindowsBeta_1.26.0.0_x64__8wekyb3d8bbwe", true)]
    [InlineData("Microsoft.MinecraftDungeons2_1.2.2.0_x64__8wekyb3d8bbwe", false)]
    public void Only_minecraft_itself_counts_as_installed(string package, bool expected) => Assert.Equal(expected, LocalWorlds.IsMinecraft(package));

    [Fact]
    public void A_failed_export_keeps_the_file_that_was_there()
    {
        var folder = Import(File_("a.mcworld", Zip(WorldFiles())), "W");
        var target = Path.Combine(_root, "out.mcworld");
        File.WriteAllText(target, "an older export");
        using (new FileStream(Path.Combine(folder, "db", "000005.ldb"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) // the server has it open
            Assert.ThrowsAny<IOException>(() => WorldExport.Write(Worlds, "W", Server, target));
        Assert.Equal("an older export", File.ReadAllText(target));
        Assert.False(File.Exists(target + ".partial"));
    }
}
