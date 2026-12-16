using System.IO.Compression;
using System.Text.Json;
using BdsManager;

namespace BdsManager.Tests;

[Collection("Language")] // the suggested names are texts
public sealed class InstancesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bds-instances-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Data => Path.Combine(_root, "Data");
    private SettingsStore Store => new(Data);

    private string Server(string name, params string[] worlds)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bedrock_server.exe"), "");
        foreach (var world in worlds) Directory.CreateDirectory(Path.Combine(folder, "worlds", world));
        return folder;
    }

    private static void Backup(string folder)
    {
        Directory.CreateDirectory(folder);
        using var zip = ZipFile.Open(Path.Combine(folder, "2026-01-01_12-00-00_full.zip"), ZipArchiveMode.Create);
        zip.CreateEntry("level.dat");
    }

    // ───────────────────────────── The list ─────────────────────────────

    [Fact]
    public void Names_are_suggested_and_counted()
    {
        Lang.Use(Lang.English);
        List<Instance> all = [];
        Assert.Equal("Instance 1", Instances.SuggestName(all, _root));
        Instances.Add(all, Server("Instance 1"));
        Assert.Equal("Instance 2", Instances.SuggestName(all, _root));
        Directory.CreateDirectory(Path.Combine(_root, "Instance 2")); // something else has the name
        Assert.Equal("Instance 3", Instances.SuggestName(all, _root));
    }

    [Fact]
    public void An_instance_gets_the_name_of_its_folder_and_is_listed_once()
    {
        List<Instance> all = [];
        var first = Instances.Add(all, Server(@"a\BDS"));
        Assert.Same(first, Instances.Add(all, Path.Combine(_root, "A", "bds") + "\\"));
        var second = Instances.Add(all, Server(@"b\BDS"));
        Assert.Equal(["BDS", "BDS (2)"], all.Select(i => i.Name));
        Assert.NotEqual(first.BackupFolder, second.BackupFolder);
        Assert.Equal("Bedrock Server", Instances.Add(all, Path.GetPathRoot(_root)!).Name);
    }

    [Fact]
    public void Servers_put_in_the_Instances_folder_are_found()
    {
        var place = Path.Combine(_root, "Instances");
        List<Instance> all = [];
        Assert.False(Instances.Discover(all, place));
        Server(@"Instances\Survival");
        Directory.CreateDirectory(Path.Combine(place, "Empty"));
        Assert.True(Instances.Discover(all, place));
        Assert.False(Instances.Discover(all, place));
        Assert.Equal("Survival", Assert.Single(all).Name);
    }

    [Fact]
    public void A_chosen_folder_can_hold_the_server_folder()
    {
        var server = Server(@"outer\BDS");
        Assert.Equal(server, Instances.Locate(server));
        Assert.Equal(server, Instances.Locate(Path.Combine(_root, "outer")));
        Server(@"outer\Other");
        Assert.Null(Instances.Locate(Path.Combine(_root, "outer"))); // which one is meant?
        Assert.Null(Instances.Locate(Path.Combine(_root, "nowhere")));
    }

    [Fact]
    public void A_new_instance_needs_a_free_name_and_a_folder_of_its_own()
    {
        var place = Path.Combine(_root, "Instances");
        List<Instance> all = [];
        Instances.Add(all, Server("Main"));
        string? Problem(string name, string? where = null) => Instances.Problem(all, where ?? place, name, place);

        Assert.Null(Problem("My Beta"));
        foreach (var bad in new[] { "", "a/b", "..", ".hidden", "a:b", "CON", "x.", "main" }) Assert.NotNull(Problem(bad));
        Directory.CreateDirectory(Path.Combine(place, "Full", "x"));
        Assert.NotNull(Problem("Full"));
        Directory.CreateDirectory(Path.Combine(place, "Empty"));
        Assert.Null(Problem("Empty"));
        Assert.NotNull(Problem("Inside", Path.Combine(_root, "Main")));
        Assert.NotNull(Problem(Path.GetFileName(_root), Path.GetDirectoryName(_root))); // holds the other one
        Assert.Null(Instances.Problem(all, Path.Combine(_root, "Main", "Instances"), "New", Path.Combine(_root, "Main", "Instances"))); // BDS Manager is in the server folder
    }

    // ───────────────────────────── Settings ─────────────────────────────

    [Fact]
    public void Each_instance_has_its_own_settings_and_the_apps_are_shared()
    {
        var (a, b) = (Server("A"), Server("B"));
        var settings = new AppSettings { Instances = [] };
        Store.Open(settings, a);
        settings.BackupsToKeep = 5;
        settings.PlayersPerWorld = true;
        settings.KnownPlayers["1"] = "Alex";
        settings.Language = "german";
        settings.BackupLocation = @"X:\Backups";

        Store.Open(settings, b, "Second");
        Assert.Equal((24, false, "german", (string?)null), (settings.BackupsToKeep, settings.PlayersPerWorld, settings.Language, settings.BackupLocation));
        Assert.Empty(settings.KnownPlayers);
        settings.DarkConsole = false;
        settings.BackupsToKeep = 9;

        Store.Open(settings, a);
        Assert.Equal((5, true, @"X:\Backups"), (settings.BackupsToKeep, settings.PlayersPerWorld, settings.BackupLocation));
        Assert.Equal("Alex", settings.KnownPlayers["1"]);
        Assert.False(settings.DarkConsole);

        var loaded = Store.Load();
        Assert.Equal(("A", 5, "german"), (loaded.CurrentInstance!.Name, loaded.BackupsToKeep, loaded.Language));
        Assert.Equal(9, Store.ReadInstance(Instances.Named(loaded.Instances!, "second")!).BackupsToKeep);
        Assert.DoesNotContain("BackupsToKeep", File.ReadAllText(Path.Combine(Data, "settings.json")));
        Assert.DoesNotContain("Language", File.ReadAllText(Path.Combine(Data, "instances", "A", "settings.json")));
    }

    [Fact]
    public void Removing_deletes_nothing_and_the_settings_come_back_with_the_same_folder()
    {
        var (a, b) = (Server("A"), Server("B"));
        var settings = new AppSettings { Instances = [] };
        Store.Open(settings, b);
        var removed = Store.Open(settings, a)!;
        settings.BackupsToKeep = 5;
        Store.Remove(settings, [removed]);
        Assert.Null(settings.CurrentInstance);
        Assert.Null(settings.ServerDirectory);
        Assert.Equal("B", Assert.Single(Store.Load().Instances!).Name);
        Assert.True(File.Exists(Path.Combine(a, "bedrock_server.exe")));

        Store.Open(settings, Server(@"elsewhere\A")); // the same name, another server
        Assert.Equal(24, settings.BackupsToKeep);
        Assert.True(Directory.Exists(Path.Combine(Data, "instances", "A (old)")));

        Store.Remove(settings, [settings.CurrentInstance!]);
        Directory.Delete(Path.Combine(Data, "instances", "A"), true);
        Directory.Move(Path.Combine(Data, "instances", "A (old)"), Path.Combine(Data, "instances", "A"));
        Store.Open(settings, a);
        Assert.Equal(5, settings.BackupsToKeep);
    }

    [Fact]
    public void One_taken_off_the_list_is_not_found_again_until_it_is_opened()
    {
        var place = Path.Combine(_root, "Instances");
        var a = Server(@"Instances\A");
        var settings = new AppSettings { Instances = [] };
        Assert.True(Instances.Discover(settings.Instances, place, settings.HiddenInstances));
        Store.Remove(settings, [settings.Instances[0]]);
        settings = Store.Load();
        Assert.False(Instances.Discover(settings.Instances!, place, settings.HiddenInstances));
        Store.Open(settings, a);
        Assert.Empty(settings.HiddenInstances);

        File.Delete(Path.Combine(a, "bedrock_server.exe")); // one set up there later is a new one
        Store.Remove(settings, [settings.CurrentInstance!]);
        Assert.Empty(settings.HiddenInstances);
    }

    [Fact]
    public void A_moved_folder_is_found_again_with_everything_saved_for_it()
    {
        var a = Server("A", "World");
        var settings = new AppSettings { Instances = [], PreviewServers = [a] };
        var instance = Store.Open(settings, a)!;
        settings.WorldSettings[Path.Combine(a, "worlds", "World")] = new() { ["gamemode"] = "creative" };
        settings.WaitingPermissions[a] = new() { ["1"] = "operator" };
        settings.BackupLocation = a;
        Store.Save(settings);
        Assert.Empty(Store.FollowMoved(settings)); // notes where it is
        var b = Store.Open(settings, Server("B"))!;
        settings.BackupLocation = Path.Combine(a, "backups here");
        Directory.CreateDirectory(settings.BackupLocation);
        Store.Save(settings);

        var moved = Path.Combine(_root, "Instances", "Renamed");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(a, moved);
        settings = Store.Load();
        Assert.Single(Store.FollowMoved(settings));
        Assert.False(Instances.Discover(settings.Instances!, Path.Combine(_root, "Instances"), settings.HiddenInstances));
        Assert.Equal(Path.Combine(moved, "backups here"), settings.BackupLocation);
        Assert.Equal([moved], settings.PreviewServers);
        Store.Open(settings, moved);
        Assert.Equal("A", settings.CurrentInstance!.Name);
        Assert.Equal("creative", settings.WorldSettings[Path.Combine(moved, "worlds", "World")]["gamemode"]);
        Assert.Equal(moved, Assert.Single(settings.WaitingPermissions).Key);
        Assert.Equal(moved, settings.BackupLocation);

        Directory.Delete(moved, recursive: true);
        Assert.Empty(Store.FollowMoved(settings));
        Assert.Equal(moved, settings.ServerDirectory);
    }

    [Fact]
    public void One_found_under_another_name_goes_back_to_the_missing_instance()
    {
        var place = Path.Combine(_root, "Instances");
        var settings = new AppSettings { Instances = [] };
        Store.Open(settings, Server("BDS"));
        settings.BackupsToKeep = 5;
        Store.Save(settings);
        Directory.Delete(Path.Combine(_root, "BDS"), recursive: true); // moved from another drive: a new folder to Windows
        var found = Server(@"Instances\BDS");
        Server(@"Instances\Other");
        Instances.Discover(settings.Instances!, place, settings.HiddenInstances);
        Assert.NotNull(Instances.Named(settings.Instances!, "BDS (2)"));

        var missing = settings.CurrentInstance!;
        Assert.Equal(found, Instances.LooksMoved(missing, settings.Instances!, place));
        Instances.Named(settings.Instances!, "BDS (2)")!.LastOpened = DateTime.Now; // used as an instance of its own
        Assert.NotEqual(found, Instances.LooksMoved(missing, settings.Instances!, place));
        Store.Relocate(settings, missing, found);
        Assert.Equal((found, 5), (Store.Load().ServerDirectory, Store.Load().BackupsToKeep));
        Assert.Equal(["BDS", "Other"], settings.Instances!.Select(i => i.Name));
        Assert.False(Instances.Discover(settings.Instances!, place, settings.HiddenInstances));
        Store.Open(settings, null);
        Store.Open(settings, found);
        Assert.Equal(5, settings.BackupsToKeep);
    }

    [Fact]
    public void Deleting_a_server_leaves_what_is_not_part_of_it()
    {
        var folder = Server("BDS", "World");
        var backups = Path.Combine(folder, "world_backups");
        Assert.Equal([folder], Instances.ToDelete(folder + "\\", [backups, Path.Combine(_root, "BDS 2")])); // neither is there
        Backup(Path.Combine(backups, "BDS", "World"));
        Server(@"BDS\tools\Other");
        Assert.Equal([Path.Combine(folder, "bedrock_server.exe"), Path.Combine(folder, "worlds")],
            Instances.ToDelete(folder, [backups, Path.Combine(folder, "tools", "Other"), _root])!.Order());
        Assert.Null(Instances.ToDelete(folder, [folder]));
    }

    [Fact]
    public void A_folder_that_is_more_than_a_server_is_never_deleted()
    {
        Assert.Null(Instances.ToDelete(Path.GetPathRoot(_root)!, []));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Null(Instances.ToDelete(profile, []));
        Assert.Null(Instances.ToDelete(Path.Combine(profile, "Downloads"), []));
        Assert.Null(Instances.ToDelete(Path.GetDirectoryName(profile)!, []));
    }

    [Fact]
    public void Settings_from_before_instances_become_instances()
    {
        var (current, other, gone) = (Server("BDS", "World"), Server("Beta", "World"), Path.Combine(_root, "Gone"));
        var old = new AppSettings
        {
            ServerDirectory = current, InstalledVersion = "1.2.3.4", PreviewServers = [other, gone], BackupsToKeep = 7, Language = "french",
            LastBackup = new DateTime(2026, 1, 1), KnownPlayers = { ["1"] = "Alex" }, PlayersPerWorld = true,
            WorldSettings = { [Path.Combine(current, "worlds", "World")] = new() { ["gamemode"] = "creative" }, [Path.Combine(other, "worlds", "World")] = new() { ["gamemode"] = "survival" } },
        };
        Directory.CreateDirectory(Path.Combine(Data, "backups", "20260101-120000"));
        File.WriteAllText(Path.Combine(Data, "backups", "20260101-120000", "server.properties"), "a");
        Directory.CreateDirectory(Path.Combine(Data, "preview", "backups", "20260202-120000"));
        File.WriteAllText(Path.Combine(Data, "preview", "backups", "20260202-120000", "server.properties"), "b");
        var json = JsonSerializer.Serialize(old).Replace("\"Instances\":null,", "");
        File.WriteAllText(Path.Combine(Data, "settings.json"), json);

        var settings = Store.Load();
        Assert.Equal(7, settings.BackupsToKeep); // read as it was
        Assert.NotEmpty(Store.Upgrade(settings));
        Assert.Empty(Store.Upgrade(settings)); // only once

        settings = Store.Load();
        Assert.Equal(["BDS", "Beta"], settings.Instances!.Select(i => i.Name)); // not the one without a server
        Assert.Equal(("BDS", "1.2.3.4", 7, "french", true), (settings.CurrentInstance!.Name, settings.InstalledVersion, settings.BackupsToKeep, settings.Language, settings.PlayersPerWorld));
        Assert.Equal(new DateTime(2026, 1, 1), settings.LastBackup);
        Assert.Equal(current, Path.GetDirectoryName(Path.GetDirectoryName(Assert.Single(settings.WorldSettings).Key)));
        var beta = Store.ReadInstance(settings.Instances![1]);
        Assert.Equal((null, 7, null), (beta.InstalledVersion, beta.BackupsToKeep, beta.LastBackup));
        Assert.Equal("survival", Assert.Single(beta.WorldSettings).Value["gamemode"]);
        Assert.Equal("Alex", beta.KnownPlayers["1"]);
        Assert.Equal("a", File.ReadAllText(Path.Combine(Data, "instances", "BDS", "backups", "20260101-120000", "server.properties")));
        Assert.Equal("b", File.ReadAllText(Path.Combine(Data, "instances", "Beta", "backups", "20260202-120000", "server.properties")));
        Assert.Equal(json, File.ReadAllText(Path.Combine(Data, SettingsStore.BeforeInstances)));
    }

    [Fact]
    public void A_first_start_has_no_instances()
    {
        var settings = Store.Load();
        Assert.Empty(Store.Upgrade(settings));
        Assert.Empty(Store.Load().Instances!);
        Assert.Null(Store.Load().CurrentInstance);
    }

    // ───────────────────────────── Backups ─────────────────────────────

    [Fact]
    public void Backups_go_to_the_instance_that_has_the_world()
    {
        List<Instance> all = [];
        var a = Instances.Add(all, Server("A", "Survival", "Both"));
        var b = Instances.Add(all, Server("B", "Both"));
        var location = Path.Combine(_root, "Backups");
        foreach (var world in new[] { "Survival", "Both", "Deleted" }) Backup(Path.Combine(location, "world_backups", world));
        Backup(Path.Combine(location, "world_backups_preview", "Beta"));
        Backup(Path.Combine(location, "world_backups", "B", "Sorted")); // in an instance's folder already

        var found = InstanceBackups.Find(location);
        Assert.Equal(["Beta", "Both", "Deleted", "Survival"], found.Select(f => f.World).Order());
        Assert.True(found.Single(f => f.World == "Beta").Preview);
        UnsortedBackups Of(string world) => found.Single(f => f.World == world);
        Assert.Same(a, InstanceBackups.OwnerOf(Of("Survival"), all));
        Assert.Null(InstanceBackups.OwnerOf(Of("Both"), all));
        Assert.Null(InstanceBackups.OwnerOf(Of("Deleted"), all));
        Assert.Same(b, InstanceBackups.OwnerOf(Of("Deleted"), [b])); // there is no other
        Assert.Same(b, InstanceBackups.OwnerOf(Of("Deleted") with { Location = b.Folder }, all)); // they are in its own folder

        Assert.Equal(Path.Combine(location, "world_backups", "A", "Survival"), InstanceBackups.Move(Of("Survival"), a));
        Assert.Equal("Survival", Assert.Single(WorldBackup.ListAllBackups(InstanceBackups.RootOf(location, a, preview: false))).World);
        Assert.DoesNotContain(InstanceBackups.Find(location), f => f.World == "Survival");
    }

    [Fact]
    public void A_world_with_the_name_of_its_instance_keeps_its_backups()
    {
        List<Instance> all = [];
        var a = Instances.Add(all, Server("A", "A"));
        Backup(Path.Combine(_root, "world_backups", "A"));
        var moved = InstanceBackups.Move(Assert.Single(InstanceBackups.Find(_root)), a);
        Assert.Equal(Path.Combine(_root, "world_backups", "A", "A"), moved);
        Assert.Single(WorldBackup.ListAllBackups(InstanceBackups.RootOf(_root, a, false)));
        Assert.Empty(InstanceBackups.Find(_root));
    }

    [Theory]
    [InlineData(@"D:\Backups", @"D:\Backups")]
    [InlineData(@"D:\Backups\world_backups\", @"D:\Backups")]
    [InlineData(@"D:\Backups\world_backups\BDS", @"D:\Backups")]
    [InlineData(@"D:\Backups\world_backups_preview\Beta", @"D:\Backups")]
    public void Picking_the_backups_folder_itself_does_not_nest_another(string chosen, string expected) =>
        Assert.Equal(expected, InstanceBackups.LocationFrom(chosen));

    [Fact]
    public void Backups_of_another_instance_can_be_imported_by_world()
    {
        Backup(Path.Combine(_root, "Data", "world_backups_preview", "Beta", "Survival"));
        var set = Assert.Single(BackupTransfer.Find(_root));
        Assert.Equal("Survival", set.World);
        Assert.True(BackupTransfer.IsPreview(set));
    }
}
