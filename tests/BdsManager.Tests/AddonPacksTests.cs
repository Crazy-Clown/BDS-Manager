using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>Reading pack manifests, importing .mcaddon / .mcpack files into a world, and the world's pack lists.</summary>
public sealed class AddonPacksTests : IDisposable
{
    private const string BehaviorId = "aaaaaaaa-1111-4111-8111-000000000001";
    private const string ResourceId = "aaaaaaaa-1111-4111-8111-000000000002";
    private const string SoundsId = "aaaaaaaa-1111-4111-8111-000000000003";
    private const string MobsFolder = "Example Mobs 1.0.1 Add-on"; // folders are named after the pack
    private const string SoundsFolder = "Example Sounds Pack";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bds-manager-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _discarded = [];
    private string Server => Path.Combine(_root, "bds");
    private string World => Path.Combine(Server, "worlds", "My World");

    public AddonPacksTests() => Directory.CreateDirectory(World);

    public void Dispose() => TestFolders.Delete(_root);

    private void Discard(string folder)
    {
        _discarded.Add(folder);
        Directory.Delete(folder, recursive: true);
    }

    private static string Manifest(string uuid, string version, string type, string name = "pack.name", string? subpacks = null, string? dependencies = null) =>
        $$"""{"format_version":3,"header":{"description":"pack.description","name":"{{name}}","uuid":"{{uuid}}","version":"{{version}}","min_engine_version":"1.26.40"},"modules":[{"type":"{{type}}","uuid":"{{Guid.NewGuid()}}","version":"{{version}}"}]{{(subpacks == null ? "" : ",\"subpacks\":" + subpacks)}}{{(dependencies == null ? "" : ",\"dependencies\":" + dependencies)}}}""";

    private string Archive(string fileName, params (string Path, string Text)[] files)
    {
        Directory.CreateDirectory(Path.Combine(_root, "in"));
        var path = Path.Combine(_root, "in", fileName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    /// <summary>Shaped like mobs.mcaddon: a behavior pack in "data" and a resource pack in "resources".</summary>
    private string MobsAddon(string version = "1.0.6", string fileName = "mobs.mcaddon") => Archive(fileName,
        ("data/manifest.json", Manifest(BehaviorId, version, "data", dependencies: $$"""[{"uuid":"{{ResourceId}}","version":"{{version}}"},{"module_name":"@minecraft/server","version":"2.8.0"}]""")),
        ("data/texts/en_US.lang", "pack.name=Example Mobs 1.0.1 Add-on\t#\r\npack.description=By Example Author\t#\r\n"),
        ("data/entities/example_mob.json", "{}"),
        ("resources/manifest.json", Manifest(ResourceId, version, "resources", dependencies: $$"""[{"uuid":"{{BehaviorId}}","version":"{{version}}"}]""")),
        ("resources/texts/en_US.lang", "pack.name=Example Mobs 1.0.1 Add-on\t#\r\n"),
        ("resources/sounds.json", "{}"));

    /// <summary>Shaped like sounds-pack.mcpack: one resource pack at the top of the file, with two subpacks.</summary>
    private string SoundsPack() => Archive("sounds-pack.mcpack",
        ("manifest.json", Manifest(SoundsId, "1.0.5", "resources", subpacks:
            """[{"folder_name":"SP0","memory_performance_tier":0,"name":"Compatibility Mode"},{"folder_name":"SP1","memory_performance_tier":0,"name":"Full Experience"}]""")),
        ("texts/en_US.lang", "pack.name=Example Sounds Pack\t#\n"),
        ("subpacks/SP1/sounds.json", "{}"),
        ("sounds/sound_definitions.json", "{}"));

    private List<ImportedPack> Import(string archive, string? subpack = null) =>
        AddonPacks.Import(archive, AddonPacks.Inspect(archive).Select(p => new PackImport(p, p.Manifest.Subpacks.Count > 0 ? subpack : null)).ToList(),
            World, Server, Discard);

    private string ListText(PackKind kind) => File.ReadAllText(AddonPacks.ListPath(World, kind));

    // ───────────────────────────── Manifests ─────────────────────────────

    [Fact]
    public void Manifest_names_are_looked_up_in_the_language_file()
    {
        var m = AddonPacks.ParseManifest(Manifest(SoundsId, "1.1.69", "resources"),
            path => path == "texts/en_US.lang" ? "## comment\npack.name=Example Sounds Pack\t#\npack.description=x" : null);

        Assert.Equal("Example Sounds Pack", m.Name);
        Assert.Equal([1, 1, 69], m.Version);
        Assert.Equal(PackKind.Resource, m.Kind);
        Assert.Equal(SoundsId, m.Uuid);
        Assert.Equal("1.26.40", m.MinEngineVersion);
    }

    [Theory]
    [InlineData("[1, 1, 69]", new[] { 1, 1, 69 })]
    [InlineData("\"1.1.69\"", new[] { 1, 1, 69 })]
    [InlineData("\"2.0\"", new[] { 2, 0, 0 })]
    [InlineData("\"1.0.0-beta\"", new[] { 1, 0, 0 })]
    public void Versions_are_read_from_arrays_and_strings(string json, int[] expected) =>
        Assert.Equal(expected, AddonPacks.ParseVersion(JsonNode.Parse(json)));

    [Fact]
    public void Script_and_data_modules_make_a_behavior_pack()
    {
        Assert.Equal(PackKind.Behavior, AddonPacks.ParseManifest(Manifest(BehaviorId, "1.0.0", "script"), _ => null).Kind);
        Assert.Equal(PackKind.Behavior, AddonPacks.ParseManifest(Manifest(BehaviorId, "1.0.0", "data"), _ => null).Kind);
    }

    [Fact]
    public void Skin_packs_are_refused() =>
        Assert.Throws<InvalidDataException>(() => AddonPacks.ParseManifest(Manifest(BehaviorId, "1.0.0", "skin_pack"), _ => null));

    [Fact]
    public void A_pack_whose_modules_dont_say_follows_its_folder_and_is_otherwise_a_resource_pack()
    {
        Assert.Equal(PackKind.Behavior, AddonPacks.ParseManifest(Manifest(BehaviorId, "1.0.0", "unknown"), _ => null, "data").Kind);
        Assert.Equal(PackKind.Resource, AddonPacks.ParseManifest(Manifest(BehaviorId, "1.0.0", "unknown"), _ => null).Kind);
    }

    [Fact]
    public void An_mcaddon_holds_a_behavior_pack_and_a_resource_pack()
    {
        var packs = AddonPacks.Inspect(MobsAddon());

        Assert.Equal(2, packs.Count);
        Assert.Contains(packs, p => p.Manifest.Kind == PackKind.Behavior && p.Root == "data/" && p.Manifest.Name == "Example Mobs 1.0.1 Add-on");
        Assert.Contains(packs, p => p.Manifest.Kind == PackKind.Resource && p.Root == "resources/");
    }

    [Fact]
    public void Packs_inside_mcpack_files_inside_an_mcaddon_are_found()
    {
        var inner = SoundsPack();
        var path = Path.Combine(_root, "in", "bundle.mcaddon");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntryFromFile(inner, "Sounds.mcpack");

        var pack = Assert.Single(AddonPacks.Inspect(path));
        Assert.Equal(["Sounds.mcpack"], pack.Nesting);

        Import(path, "SP1");
        Assert.True(File.Exists(Path.Combine(World, "resource_packs", SoundsFolder, "manifest.json")));
    }

    [Fact]
    public void A_file_without_a_manifest_is_refused() =>
        Assert.Throws<InvalidDataException>(() => AddonPacks.Inspect(Archive("empty.zip", ("readme.txt", "hi"))));

    // ───────────────────────────── Import ─────────────────────────────

    [Fact]
    public void Importing_an_mcaddon_extracts_both_packs_lists_them_and_copies_them_to_the_server()
    {
        var imported = Import(MobsAddon());

        Assert.Equal(2, imported.Count);
        Assert.True(File.Exists(Path.Combine(World, "behavior_packs", MobsFolder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(World, "behavior_packs", MobsFolder, "entities", "example_mob.json")));
        Assert.True(File.Exists(Path.Combine(World, "resource_packs", MobsFolder, "sounds.json")));
        Assert.True(File.Exists(Path.Combine(Server, "behavior_packs", MobsFolder, "entities", "example_mob.json")));
        Assert.True(File.Exists(Path.Combine(Server, "resource_packs", MobsFolder, "sounds.json")));

        Assert.Equal($"[\n\t{{\n\t\t\"pack_id\" : \"{BehaviorId}\",\n\t\t\"version\" : [ 1, 0, 6 ]\n\t}}\n]\n", ListText(PackKind.Behavior));
        Assert.Equal($"[\n\t{{\n\t\t\"pack_id\" : \"{ResourceId}\",\n\t\t\"version\" : [ 1, 0, 6 ]\n\t}}\n]\n", ListText(PackKind.Resource));
        Assert.Empty(Directory.GetDirectories(Path.Combine(World, "behavior_packs"), ".*")); // no leftovers
    }

    [Fact]
    public void An_mcpack_goes_to_resource_packs_with_its_subpack()
    {
        Import(SoundsPack(), "SP1");

        Assert.True(File.Exists(Path.Combine(World, "resource_packs", SoundsFolder, "subpacks", "SP1", "sounds.json")));
        Assert.Equal($"[\n\t{{\n\t\t\"pack_id\" : \"{SoundsId}\",\n\t\t\"subpack\" : \"SP1\",\n\t\t\"version\" : [ 1, 0, 5 ]\n\t}}\n]\n",
            ListText(PackKind.Resource));
        Assert.Equal("[]\n", ListText(PackKind.Behavior)); // both lists are made
        Assert.True(Directory.Exists(Path.Combine(World, "behavior_packs")));
    }

    [Fact]
    public void A_second_import_is_added_after_the_first_with_a_comma_between_them_only()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP0");

        Assert.Equal(
            "[\n" +
            $"\t{{\n\t\t\"pack_id\" : \"{ResourceId}\",\n\t\t\"version\" : [ 1, 0, 6 ]\n\t}},\n" +
            $"\t{{\n\t\t\"pack_id\" : \"{SoundsId}\",\n\t\t\"subpack\" : \"SP0\",\n\t\t\"version\" : [ 1, 0, 5 ]\n\t}}\n" +
            "]\n",
            ListText(PackKind.Resource));
        Assert.IsType<JsonArray>(JsonNode.Parse(ListText(PackKind.Resource)));
    }

    [Fact]
    public void Existing_entries_are_kept_and_not_overwritten()
    {
        File.WriteAllText(AddonPacks.ListPath(World, PackKind.Resource),
            """[ { "pack_id" : "11111111-2222-3333-4444-555555555555", "version" : [ 2, 0, 0 ], "extra" : true } ]""");

        Import(SoundsPack(), "SP1");

        var list = AddonPacks.ReadList(World, PackKind.Resource);
        Assert.Equal(["11111111-2222-3333-4444-555555555555", SoundsId], list.Select(e => e.PackId));
        Assert.True(list[0].Data["extra"]!.GetValue<bool>());
    }

    [Fact]
    public void Importing_a_newer_version_replaces_the_pack_where_it_is_in_the_list()
    {
        Import(MobsAddon("1.0.6"));
        Import(SoundsPack(), "SP1");
        AddonPacks.Move(World, PackKind.Resource, 1, -1); // sounds first

        var again = Import(MobsAddon("1.0.7", "mobs-update.mcaddon"));

        Assert.All(again, p => Assert.True(p.Replaced));
        Assert.All(again, p => Assert.Equal(MobsFolder, p.FolderName)); // the pack keeps its folder
        var packs = AddonPacks.ListPacks(World, Server, PackKind.Resource);
        Assert.Equal([SoundsId, ResourceId], packs.Select(p => p.PackId));
        Assert.Equal("1.0.7", packs[1].VersionText);
        Assert.Equal("1.0.7", AddonPacks.ReadManifest(Path.Combine(Server, "resource_packs", MobsFolder))!.VersionText);
        Assert.Contains(_discarded, d => d.EndsWith(".old"));
        Assert.False(Directory.Exists(Path.Combine(World, "resource_packs", "mobs-update")));
    }

    [Fact]
    public void A_different_pack_with_the_same_folder_name_in_the_server_is_never_replaced()
    {
        var vanilla = Path.Combine(Server, "resource_packs", SoundsFolder);
        Directory.CreateDirectory(vanilla);
        File.WriteAllText(Path.Combine(vanilla, "manifest.json"), Manifest("00000000-1111-2222-3333-444444444444", "1.0.0", "resources", "Vanilla"));

        var imported = Assert.Single(Import(SoundsPack(), "SP1"));

        Assert.Equal(SoundsFolder + "_2", imported.FolderName);
        Assert.Equal("Vanilla", AddonPacks.ReadManifest(vanilla)!.Name);
        Assert.Equal(SoundsId, AddonPacks.ReadManifest(Path.Combine(Server, "resource_packs", SoundsFolder + "_2"))!.Uuid);
    }

    [Fact]
    public void A_list_that_isnt_valid_json_is_left_alone()
    {
        var path = AddonPacks.ListPath(World, PackKind.Resource);
        File.WriteAllText(path, "{ not json");

        Assert.Throws<InvalidDataException>(() => Import(SoundsPack(), "SP1"));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    // ───────────────────────────── Order and removal ─────────────────────────────

    // ───────────────────────────── Enable and disable ─────────────────────────────

    private static PackEntry Entry(string id, bool enabled, params int[] version) =>
        new(new JsonObject { ["pack_id"] = id, ["version"] = new JsonArray(version.Select(v => (JsonNode)v).ToArray()) }, enabled);

    [Fact]
    public void Disabled_packs_are_commented_out_with_commas_only_between_enabled_ones()
    {
        var text = AddonPacks.FormatList([Entry("a", true, 1, 0, 0), Entry("b", false, 2, 0, 0), Entry("c", true, 3, 0, 0), Entry("d", false, 4, 0, 0)]);

        Assert.Equal(
            "[\n" +
            "\t{\n\t\t\"pack_id\" : \"a\",\n\t\t\"version\" : [ 1, 0, 0 ]\n\t},\n" +
            "\t// {\n\t// \t\"pack_id\" : \"b\",\n\t// \t\"version\" : [ 2, 0, 0 ]\n\t// }\n" +
            "\t{\n\t\t\"pack_id\" : \"c\",\n\t\t\"version\" : [ 3, 0, 0 ]\n\t}\n" +
            "\t// {\n\t// \t\"pack_id\" : \"d\",\n\t// \t\"version\" : [ 4, 0, 0 ]\n\t// }\n" +
            "]\n",
            text);
        // What the server reads (comments skipped) is a valid list of just the enabled packs.
        var seen = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!.AsArray();
        Assert.Equal(["a", "c"], seen.Select(n => n!["pack_id"]!.GetValue<string>()));
    }

    [Fact]
    public void A_list_with_only_disabled_packs_is_still_valid_json()
    {
        var text = AddonPacks.FormatList([Entry("a", false, 1, 0, 0)]);

        var seen = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!.AsArray();
        Assert.Empty(seen);
    }

    [Fact]
    public void Disabled_packs_are_read_back_in_their_place()
    {
        var list = AddonPacks.ParseList(AddonPacks.FormatList([Entry("a", true, 1, 0, 0), Entry("b", false, 2, 0, 0), Entry("c", true, 3, 0, 0)]));

        Assert.Equal(["a", "b", "c"], list.Select(e => e.PackId));
        Assert.Equal([true, false, true], list.Select(e => e.Enabled));
        Assert.Equal([2, 0, 0], AddonPacks.ParseVersion(list[1].Data["version"])!);
    }

    [Fact]
    public void Commented_entries_written_by_hand_are_understood_and_other_comments_ignored()
    {
        var list = AddonPacks.ParseList("""
            // my packs
            [
              /* { "pack_id" : "x", "version" : [ 1, 0, 0 ] }, */
              { "pack_id" : "a", "version" : [ 1, 0, 0 ] }, // the main one
              // ,{ "pack_id" : "y", "version" : [ 1, 0, 0 ] }
            ]
            """);

        Assert.Equal(["x", "a", "y"], list.Select(e => e.PackId));
        Assert.Equal([false, true, false], list.Select(e => e.Enabled));
    }

    [Fact]
    public void Disabling_a_behavior_pack_disables_its_linked_resource_pack_too()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP1");

        var changed = AddonPacks.SetEnabled(World, Server, PackKind.Behavior, BehaviorId, enabled: false);

        Assert.Equal([(PackKind.Behavior, BehaviorId), (PackKind.Resource, ResourceId)], changed.Select(c => (c.Kind, c.Pack.PackId)));
        Assert.False(AddonPacks.ListPacks(World, Server, PackKind.Behavior).Single().Enabled);
        var resources = AddonPacks.ListPacks(World, Server, PackKind.Resource);
        Assert.Equal([false, true], resources.Select(p => p.Enabled)); // mobs off, sounds (not linked) still on
        Assert.Contains($"\t// \t\"pack_id\" : \"{ResourceId}\",", ListText(PackKind.Resource));
        Assert.True(Directory.Exists(Path.Combine(World, "behavior_packs", MobsFolder))); // folders are kept
        Assert.True(Directory.Exists(Path.Combine(Server, "resource_packs", MobsFolder)));
    }

    [Fact]
    public void Enabling_a_resource_pack_enables_its_behavior_pack_and_keeps_the_order()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP1");
        AddonPacks.SetEnabled(World, Server, PackKind.Resource, ResourceId, enabled: false);

        var changed = AddonPacks.SetEnabled(World, Server, PackKind.Resource, ResourceId, enabled: true);

        Assert.Equal(2, changed.Count);
        Assert.All(AddonPacks.ListPacks(World, Server, PackKind.Resource), p => Assert.True(p.Enabled));
        Assert.True(AddonPacks.ListPacks(World, Server, PackKind.Behavior).Single().Enabled);
        Assert.Equal([ResourceId, SoundsId], AddonPacks.ReadList(World, PackKind.Resource).Select(e => e.PackId));
        Assert.Empty(AddonPacks.SetEnabled(World, Server, PackKind.Resource, ResourceId, enabled: true)); // nothing left to change
    }

    [Fact]
    public void Disabled_packs_can_be_moved_and_importing_one_again_enables_it()
    {
        Import(MobsAddon());
        var sounds = SoundsPack();
        Import(sounds, "SP1");
        AddonPacks.SetEnabled(World, Server, PackKind.Resource, SoundsId, enabled: false);

        AddonPacks.Move(World, PackKind.Resource, 1, -1);
        var list = AddonPacks.ReadList(World, PackKind.Resource);
        Assert.Equal([(SoundsId, false), (ResourceId, true)], list.Select(e => (e.PackId, e.Enabled)));

        Import(sounds, "SP0");
        list = AddonPacks.ReadList(World, PackKind.Resource);
        Assert.Equal([(SoundsId, true), (ResourceId, true)], list.Select(e => (e.PackId, e.Enabled)));
        Assert.Equal("SP0", AddonPacks.ListPacks(World, Server, PackKind.Resource)[0].Subpack);
    }

    [Fact]
    public void A_disabled_pack_can_be_removed()
    {
        Import(SoundsPack(), "SP1");
        AddonPacks.SetEnabled(World, Server, PackKind.Resource, SoundsId, enabled: false);

        AddonPacks.Remove(World, PackKind.Resource, AddonPacks.PlanRemoval(World, Server, PackKind.Resource, SoundsId), Discard);

        Assert.Empty(AddonPacks.ReadList(World, PackKind.Resource));
        Assert.Equal("[]\n", ListText(PackKind.Resource));
    }

    [Fact]
    public void Import_reports_its_progress_in_bytes_up_to_the_total()
    {
        var reports = new List<BackupProgress>();
        var archive = MobsAddon();
        AddonPacks.Import(archive, AddonPacks.Inspect(archive).Select(p => new PackImport(p, null)).ToList(), World, Server, Discard,
            new SyncProgress(reports.Add));

        Assert.NotEmpty(reports);
        Assert.True(reports.Zip(reports.Skip(1)).All(p => p.Second.Done >= p.First.Done)); // never goes backwards
        Assert.Equal(reports[^1].Total, reports[^1].Done);
        Assert.Contains(reports, r => r.Step.StartsWith("Extracting behavior pack"));
        Assert.Contains(reports, r => r.Step.StartsWith("Copying"));
    }

    /// <summary>Imports, cancelling as soon as a progress step starting with <paramref name="cancelAt"/> has copied some bytes.</summary>
    private void ImportAndCancel(string archive, string cancelAt)
    {
        using var cancel = new CancellationTokenSource();
        var picks = AddonPacks.Inspect(archive).Select(p => new PackImport(p, null)).ToList();
        Assert.Throws<OperationCanceledException>(() => AddonPacks.Import(archive, picks, World, Server, Discard,
            new SyncProgress(r => { if (r.Step.StartsWith(cancelAt) && r.File != null) cancel.Cancel(); }), cancel.Token));
    }

    private static string[] Tree(string folder) => !Directory.Exists(folder) ? [] :
        Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(folder, p)).Order().ToArray();

    [Theory]
    [InlineData("Extracting behavior pack")]
    [InlineData("Extracting resource pack")]
    [InlineData("Copying")]
    public void Cancelling_a_new_import_leaves_no_folders_or_lists_behind(string cancelAt)
    {
        ImportAndCancel(MobsAddon(), cancelAt);

        Assert.Empty(Tree(World));
        Assert.Equal(["worlds", Path.Combine("worlds", "My World")], Tree(Server));
        Assert.Empty(_discarded);
    }

    [Theory]
    [InlineData("Extracting resource pack")]
    [InlineData("Copying")]
    public void Cancelling_an_update_keeps_the_installed_version_untouched(string cancelAt)
    {
        Import(MobsAddon("1.0.6"));
        Import(SoundsPack(), "SP1");
        var world = Tree(World);
        var server = Tree(Server);
        var behaviorList = ListText(PackKind.Behavior);
        var resourceList = ListText(PackKind.Resource);
        _discarded.Clear();

        ImportAndCancel(MobsAddon("1.0.7", "mobs-update.mcaddon"), cancelAt);

        Assert.Equal(world, Tree(World));
        Assert.Equal(server, Tree(Server));
        Assert.Equal(behaviorList, ListText(PackKind.Behavior));
        Assert.Equal(resourceList, ListText(PackKind.Resource));
        Assert.Equal("1.0.6", AddonPacks.ReadManifest(Path.Combine(Server, "resource_packs", MobsFolder))!.VersionText);
        Assert.Empty(_discarded);
    }

    [Fact]
    public void An_import_cancelled_before_it_starts_changes_nothing()
    {
        var archive = MobsAddon();
        var picks = AddonPacks.Inspect(archive).Select(p => new PackImport(p, null)).ToList();
        Assert.Throws<OperationCanceledException>(() =>
            AddonPacks.Import(archive, picks, World, Server, Discard, cancel: new CancellationToken(canceled: true)));
        Assert.Empty(Tree(World));
    }

    private sealed class SyncProgress(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => report(value);
    }

    [Fact]
    public void Moving_a_pack_changes_the_order_in_the_list_file()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP1");

        Assert.Equal(0, AddonPacks.Move(World, PackKind.Resource, 1, -1));
        Assert.Equal([SoundsId, ResourceId], AddonPacks.ReadList(World, PackKind.Resource).Select(e => e.PackId));
        Assert.Equal(0, AddonPacks.Move(World, PackKind.Resource, 0, -1)); // already at the top

        var packs = AddonPacks.ListPacks(World, Server, PackKind.Resource);
        Assert.Equal(["Example Sounds Pack", "Example Mobs 1.0.1 Add-on"], packs.Select(p => p.DisplayName));
        Assert.Equal("SP1", packs[0].Subpack);
    }

    [Fact]
    public void Removing_a_pack_takes_it_out_of_the_list_and_both_folders()
    {
        Import(MobsAddon());

        var plan = AddonPacks.PlanRemoval(World, Server, PackKind.Behavior, BehaviorId);
        AddonPacks.Remove(World, PackKind.Behavior, plan, Discard);

        Assert.Empty(AddonPacks.ReadList(World, PackKind.Behavior));
        Assert.False(Directory.Exists(Path.Combine(World, "behavior_packs", MobsFolder)));
        Assert.False(Directory.Exists(Path.Combine(Server, "behavior_packs", MobsFolder)));
        Assert.True(Directory.Exists(Path.Combine(World, "resource_packs", MobsFolder))); // the other pack stays
    }

    [Fact]
    public void Dependencies_on_other_packs_are_read_and_script_modules_skipped()
    {
        var m = AddonPacks.Inspect(MobsAddon()).Single(p => p.Manifest.Kind == PackKind.Behavior).Manifest;

        Assert.Equal([ResourceId], m.Dependencies);
    }

    [Fact]
    public void The_two_halves_of_an_addon_are_linked_both_ways()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP1");

        var fromBehavior = Assert.Single(AddonPacks.FindLinkedPacks(World, Server, PackKind.Behavior, BehaviorId));
        Assert.Equal((PackKind.Resource, ResourceId), (fromBehavior.Kind, fromBehavior.Pack.PackId));

        var fromResource = Assert.Single(AddonPacks.FindLinkedPacks(World, Server, PackKind.Resource, ResourceId));
        Assert.Equal((PackKind.Behavior, BehaviorId), (fromResource.Kind, fromResource.Pack.PackId));

        Assert.Empty(AddonPacks.FindLinkedPacks(World, Server, PackKind.Resource, SoundsId)); // a pack on its own
    }

    [Fact]
    public void A_pack_that_only_lists_another_is_still_linked_to_it()
    {
        // The resource pack doesn't name the behavior pack, but the behavior pack needs it.
        var path = Archive("oneway.mcaddon",
            ("data/manifest.json", Manifest(BehaviorId, "1.0.0", "data", dependencies: $$"""[{"uuid":"{{ResourceId}}","version":"1.0.0"}]""")),
            ("resources/manifest.json", Manifest(ResourceId, "1.0.0", "resources")));
        Import(path);

        Assert.Single(AddonPacks.FindLinkedPacks(World, Server, PackKind.Resource, ResourceId));
        Assert.Single(AddonPacks.FindLinkedPacks(World, Server, PackKind.Behavior, BehaviorId));
    }

    [Fact]
    public void The_servers_copy_stays_while_another_world_uses_the_pack()
    {
        Import(MobsAddon());
        var other = Path.Combine(Server, "worlds", "Other");
        Directory.CreateDirectory(other);
        File.Copy(AddonPacks.ListPath(World, PackKind.Behavior), AddonPacks.ListPath(other, PackKind.Behavior));

        var plan = AddonPacks.PlanRemoval(World, Server, PackKind.Behavior, BehaviorId);
        AddonPacks.Remove(World, PackKind.Behavior, plan, Discard);

        Assert.Equal(["Other"], plan.OtherWorldsUsingIt);
        Assert.Null(plan.ServerCopy);
        Assert.True(Directory.Exists(Path.Combine(Server, "behavior_packs", MobsFolder)));
        Assert.False(Directory.Exists(Path.Combine(World, "behavior_packs", MobsFolder)));
    }

    [Fact]
    public void A_new_world_gets_empty_pack_lists_before_the_server_creates_it()
    {
        var fresh = Path.Combine(Server, "worlds", "Fresh");
        var created = AddonPacks.CreateWorldLists(fresh);

        Assert.Equal(2, created.Count);
        Assert.Equal("[]\n", File.ReadAllText(AddonPacks.ListPath(fresh, PackKind.Behavior)));
        Assert.Equal("[]\n", File.ReadAllText(AddonPacks.ListPath(fresh, PackKind.Resource)));
        Assert.False(LevelDat.IsCreated(fresh));
        Assert.DoesNotContain("Fresh", LevelDat.ListWorlds(Path.Combine(Server, "worlds")));

        Assert.Empty(AddonPacks.ListPacks(fresh, Server, PackKind.Behavior));
        Assert.Empty(AddonPacks.ListPacks(fresh, Server, PackKind.Resource));
    }

    [Fact]
    public void Creating_the_pack_lists_again_keeps_the_ones_there()
    {
        Import(MobsAddon());
        var before = File.ReadAllText(AddonPacks.ListPath(World, PackKind.Behavior));

        Assert.Empty(AddonPacks.CreateWorldLists(World));
        Assert.Equal(before, File.ReadAllText(AddonPacks.ListPath(World, PackKind.Behavior)));
    }

    // ───────────────────────────── Skipping packs already there, and changing subpacks ─────────────────────────────

    private static PackManifest ManifestIn(string archive, PackKind kind) =>
        AddonPacks.Inspect(archive).First(p => p.Manifest.Kind == kind).Manifest;

    [Fact]
    public void A_new_pack_is_installed()
    {
        var plan = AddonPacks.PlanImport(World, ManifestIn(MobsAddon(), PackKind.Behavior));
        Assert.Equal(ImportAction.Install, plan.Action);
        Assert.Null(plan.InstalledVersion);
    }

    [Fact]
    public void The_same_version_is_skipped_and_a_newer_one_updates()
    {
        var first = MobsAddon("1.0.6");
        Import(first);

        Assert.Equal(ImportAction.Skip, AddonPacks.PlanImport(World, ManifestIn(first, PackKind.Behavior)).Action);
        Assert.Equal(ImportAction.Skip, AddonPacks.PlanImport(World, ManifestIn(MobsAddon("1.0.5", "older.mcaddon"), PackKind.Behavior)).Action);
        var newer = AddonPacks.PlanImport(World, ManifestIn(MobsAddon("1.0.10", "newer.mcaddon"), PackKind.Resource));
        Assert.Equal(ImportAction.Update, newer.Action);
        Assert.Equal([1, 0, 6], newer.InstalledVersion!);
    }

    [Fact]
    public void A_pack_whose_folder_is_there_but_not_listed_is_installed_again()
    {
        var archive = MobsAddon();
        Import(archive);
        AddonPacks.WriteList(World, PackKind.Behavior, []);

        Assert.Equal(ImportAction.Install, AddonPacks.PlanImport(World, ManifestIn(archive, PackKind.Behavior)).Action);
    }

    [Fact]
    public void The_plan_shows_the_current_subpack()
    {
        var sounds = SoundsPack();
        Import(sounds, "SP1");

        var plan = AddonPacks.PlanImport(World, ManifestIn(sounds, PackKind.Resource));
        Assert.Equal(ImportAction.Skip, plan.Action);
        Assert.Equal("SP1", plan.CurrentSubpack);
    }

    [Fact]
    public void Changing_the_subpack_keeps_the_place_and_the_enabled_state()
    {
        Import(MobsAddon());
        Import(SoundsPack(), "SP1");
        AddonPacks.Move(World, PackKind.Resource, 1, -1); // sounds first
        AddonPacks.SetEnabled(World, Server, PackKind.Resource, SoundsId, enabled: false);

        Assert.True(AddonPacks.SetSubpack(World, PackKind.Resource, SoundsId, "SP0"));

        var list = AddonPacks.ReadList(World, PackKind.Resource);
        Assert.Equal(SoundsId, list[0].PackId);
        Assert.False(list[0].Enabled);
        Assert.Equal("SP0", list[0].Data["subpack"]!.GetValue<string>());
        Assert.Equal(["pack_id", "subpack", "version"], list[0].Data.Select(p => p.Key));
        Assert.Equal(ResourceId, list[1].PackId);
    }

    [Fact]
    public void Changing_the_subpack_of_a_pack_not_listed_does_nothing()
    {
        Import(MobsAddon());
        var before = ListText(PackKind.Resource);

        Assert.False(AddonPacks.SetSubpack(World, PackKind.Resource, SoundsId, "SP0"));
        Assert.Equal(before, ListText(PackKind.Resource));
    }

    [Theory]
    [InlineData(new[] { 1, 0, 6 }, new[] { 1, 0, 10 }, -1)]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2, 0 }, 0)]
    [InlineData(new[] { 2, 0, 0 }, new[] { 1, 9, 9 }, 1)]
    public void Versions_compare_part_by_part(int[] a, int[] b, int expected) =>
        Assert.Equal(expected, Math.Sign(AddonPacks.CompareVersions(a, b)));

    // ───────────────────────────── Folder names ─────────────────────────────

    [Fact]
    public void Folders_are_named_after_the_pack_not_the_file()
    {
        var imported = Import(MobsAddon(fileName: "some download (1).mcaddon"));

        Assert.All(imported, p => Assert.Equal(MobsFolder, p.FolderName));
        Assert.True(Directory.Exists(Path.Combine(World, "behavior_packs", MobsFolder)));
        Assert.True(Directory.Exists(Path.Combine(Server, "resource_packs", MobsFolder)));
        Assert.False(Directory.Exists(Path.Combine(World, "behavior_packs", "some download (1)")));
    }

    [Fact]
    public void An_update_moves_a_pack_from_its_old_file_named_folder()
    {
        Import(MobsAddon("1.0.6"));
        // As imported by an earlier BDS Manager: folders named after the file.
        foreach (var root in new[] { World, Server })
            foreach (var kind in new[] { "behavior_packs", "resource_packs" })
                Directory.Move(Path.Combine(root, kind, MobsFolder), Path.Combine(root, kind, "mobs"));

        Import(MobsAddon("1.0.7", "mobs-update.mcaddon"));

        foreach (var root in new[] { World, Server })
            foreach (var kind in new[] { "behavior_packs", "resource_packs" })
            {
                Assert.Equal("1.0.7", AddonPacks.ReadManifest(Path.Combine(root, kind, MobsFolder))!.VersionText);
                Assert.False(Directory.Exists(Path.Combine(root, kind, "mobs")));
                Assert.Contains(Path.Combine(root, kind, "mobs"), _discarded);
            }
    }

    [Fact]
    public void A_skipped_pack_keeps_its_old_folder()
    {
        var archive = MobsAddon("1.0.6");
        Import(archive);
        Directory.Move(Path.Combine(World, "behavior_packs", MobsFolder), Path.Combine(World, "behavior_packs", "mobs"));

        Assert.Equal(ImportAction.Skip, AddonPacks.PlanImport(World, ManifestIn(archive, PackKind.Behavior)).Action);
        Assert.True(Directory.Exists(Path.Combine(World, "behavior_packs", "mobs")));
    }

    [Theory]
    [InlineData("§aSuper §lSounds§r", "Super Sounds")]
    [InlineData("Packs: \"Best\" <Ever>?", "Packs Best Ever")]
    [InlineData("  Spaced   out  .", "Spaced out")]
    [InlineData("pack.name", "fallback")]
    [InlineData("CON", "fallback")]
    [InlineData("§c", "fallback")]
    public void Pack_names_are_made_into_folder_names(string name, string expected)
    {
        var manifest = new PackManifest(SoundsId, [1, 0, 0], name, PackKind.Resource, [], null, []);
        Assert.Equal(expected, AddonPacks.PackFolderName(manifest, "fallback"));
    }
}
