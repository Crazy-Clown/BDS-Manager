using BdsManager;

namespace BdsManager.Tests;

/// <summary>Several instances at once: ports, colours, labels, backup strategies, and the settings they share.</summary>
public sealed class SeveralInstancesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bds-several-").FullName;
    private string Data => Path.Combine(_root, "Data");
    private SettingsStore Store => new(Data);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Server(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bedrock_server.exe"), "");
        return folder;
    }

    private static Dictionary<string, string> Properties(int port, int v6, string udp, bool lan = true) => new()
    {
        ["server-port"] = $"{port}", ["server-portv6"] = $"{v6}", ["server-udp-ports"] = udp, ["enable-lan-visibility"] = lan ? "true" : "false",
    };

    [Fact]
    public void A_second_server_gets_ports_of_its_own_and_both_can_run()
    {
        var first = InstancePorts.Of(Properties(19132, 19133, "19135-19155"));
        var current = Properties(19132, 19133, "19135-19155");
        Assert.NotEmpty(InstancePorts.Of(current).ClashesWith(first));
        var free = InstancePorts.Of(current).FreeFrom([first]);
        Assert.Empty(free.ClashesWith(first));
        foreach (var (key, value) in free.ChangesTo(current)) current[key] = value;
        Assert.Empty(InstancePorts.Of(current).ClashesWith(first));
        // And a third next to both.
        Assert.Empty(InstancePorts.Of(Properties(19132, 19133, "19135-19155")).FreeFrom([first, InstancePorts.Of(current)]).ClashesWith(InstancePorts.Of(current)));
    }

    [Theory]
    [InlineData("19194-19294", "19250-19350", "UDP 19250-19294")] // the end of one in the start of the other
    [InlineData("19250-19350", "19194-19294", "UDP 19250-19294")]
    [InlineData("19194-19294", "19200-19210", "UDP 19200-19210")] // one inside the other
    [InlineData("19194-19294", "19294-19394", "UDP 19294")] // a single port
    public void Ranges_of_udp_ports_that_overlap_in_part_clash(string one, string other, string clash)
    {
        var (first, second) = (InstancePorts.Of(Properties(19132, 19133, one)), InstancePorts.Of(Properties(19140, 19141, other, lan: false)));
        Assert.Equal([clash], first.ClashesWith(second));
        Assert.Equal([clash], second.ClashesWith(first));
    }

    [Fact]
    public void A_shared_range_and_a_shared_port_are_told_apart()
    {
        var first = InstancePorts.Of(Properties(19132, 19133, "19194-19294"));
        var range = InstancePorts.Of(Properties(19140, 19141, "19250-19350"));
        var port = InstancePorts.Of(Properties(19132, 19133, "19400-19500"));
        Assert.True(first.SharesRangeWith(range));
        Assert.False(first.SharesPortWith(range));
        Assert.True(first.SharesPortWith(port));
        Assert.False(first.SharesRangeWith(port));
    }

    [Fact]
    public void Ranges_of_udp_ports_next_to_each_other_do_not_clash() =>
        Assert.Empty(InstancePorts.Of(Properties(19132, 19133, "19194-19294")).ClashesWith(InstancePorts.Of(Properties(19140, 19141, "19295-19395", lan: false))));

    [Fact]
    public void Two_servers_with_ports_of_their_own_that_both_show_on_the_local_network_clash_in_that_only() =>
        Assert.Equal([InstancePorts.ShownOnLan], InstancePorts.Of(Properties(19132, 19133, "19194-19294")).ClashesWith(InstancePorts.Of(Properties(19140, 19141, "19295-19395"))));

    [Fact]
    public void New_instances_get_the_next_port_and_the_next_block_of_udp_ports()
    {
        var all = new List<InstancePorts>();
        Dictionary<string, string> installed() => new() { ["server-port"] = "19132", ["enable-lan-visibility"] = "true" }; // as the server brings it
        InstancePorts add()
        {
            var current = installed();
            var made = InstancePorts.Of(current).ForNew(all);
            foreach (var (key, value) in made.ChangesTo(current)) current[key] = value;
            Assert.True(InstancePorts.AreSet(current));
            var written = InstancePorts.Of(current);
            Assert.All(all, o => Assert.Empty(written.ClashesWith(o)));
            all.Add(written);
            return written;
        }
        Assert.Equal((19132, "19194-19294"), (add().Tcp, $"{all[^1].Udp}"));
        Assert.Equal((19133, "19295-19395"), (add().Tcp, $"{all[^1].Udp}"));
        Assert.Equal((19134, "19396-19496"), (add().Tcp, $"{all[^1].Udp}"));

        all.RemoveAt(1); // removed from BDS Manager: its ports are free again
        Assert.Equal((19133, "19295-19395"), (add().Tcp, $"{all[^1].Udp}"));
        Assert.Equal((19135, "19497-19597"), (add().Tcp, $"{all[^1].Udp}"));
    }

    [Fact]
    public void New_ports_keep_clear_of_ranges_set_by_hand_and_of_other_programs()
    {
        InstancePorts[] others = [InstancePorts.Of(Properties(19132, 19133, "19200-19250")), InstancePorts.Of(Properties(19134, 19135, "19300-19400"))];
        var free = InstancePorts.Of(new Dictionary<string, string>()).ForNew(others, port => port == 19133, port => port == 19450);
        Assert.Equal(19135, free.Tcp);
        Assert.Equal("19451-19551", $"{free.Udp}");
        Assert.All(others, o => Assert.Empty(free.ClashesWith(o)));
    }

    [Theory]
    [InlineData("19132", "19194-19294", true)]
    [InlineData("19132", "", false)]
    [InlineData("19132", null, false)]
    [InlineData("", "19194-19294", false)]
    [InlineData("70000", "19194-19294", false)]
    [InlineData("19132", "19294-19194", false)]
    public void Missing_or_wrong_ports_are_noticed_before_a_start(string port, string? udp, bool set)
    {
        var current = new Dictionary<string, string> { ["server-port"] = port };
        if (udp != null) current["server-udp-ports"] = udp;
        Assert.Equal(set, InstancePorts.AreSet(current));
    }

    [Fact]
    public void New_instances_get_the_colours_in_the_order_shown_white_first()
    {
        var all = new List<Instance>();
        var names = new List<string>();
        for (var n = 0; n < 17; n++)
        {
            all.Add(new Instance { Name = $"{n}", Colour = InstanceColours.Next(all) });
            names.Add(InstanceColours.NameOf(all[^1].Colour!.Value));
        }
        Assert.Equal(["White", "Light gray", "Gray", "Black", "Brown", "Red", "Orange", "Yellow", "Lime", "Green", "Cyan", "Light blue", "Blue", "Purple", "Magenta", "Pink", "White"], names);
        Assert.Equal(System.Drawing.Color.FromArgb(0xF9, 0xFF, 0xFE), InstanceColours.All[InstanceColours.Default]);
        Assert.Equal(System.Drawing.Color.FromArgb(0xF3, 0x8B, 0xAA), InstanceColours.All[all[15].Colour!.Value]);
    }

    [Fact]
    public void Instances_get_different_colours_until_all_sixteen_are_used()
    {
        var all = Enumerable.Range(1, 16).Select(n => new Instance { Name = $"{n}" }).ToList();
        all[3].Colour = 0; // chosen by the user
        Assert.True(InstanceColours.Assign(all));
        Assert.Equal(0, all[3].Colour);
        Assert.Equal(16, all.Select(i => i.Colour).Distinct().Count());
        Assert.False(InstanceColours.Assign(all));
    }

    [Fact]
    public void Labels_are_found_and_completed()
    {
        Assert.Equal(["family", "test"], InstanceTags.Parse(" #family, test ,, Family"));
        Assert.True(InstanceTags.Matches("surv fam", "Survival", ["family"], @"D:\a"));
        Assert.False(InstanceTags.Matches("creative", "Survival", ["family"], @"D:\a"));
        Assert.Equal("family", InstanceTags.Complete("fa", [("Survival", ["family"])]));
    }

    [Fact]
    public void A_removed_strategy_falls_back_to_the_default()
    {
        List<BackupStrategy> all = [new() { Name = "Default" }, new() { Name = "Hourly", Keep = 5 }];
        var instance = new Instance { Strategy = "Hourly" };
        BackupStrategies.Change(all[1], new BackupStrategy { Name = "Often", Keep = 6 }, [instance]);
        Assert.Equal(6, BackupStrategies.Of(all, instance).Keep);
        Assert.NotNull(BackupStrategies.NameProblem(all, "often"));
        Assert.True(BackupStrategies.Remove(all, all[1], [instance]));
        Assert.Null(instance.Strategy);
        Assert.Equal("Default", BackupStrategies.Of(all, instance).Name);
        Assert.False(BackupStrategies.Remove(all, all[0], [instance])); // the last one stays
    }

    [Fact]
    public void A_new_instance_begins_with_Default_No_backup_wherever_it_is_in_the_list()
    {
        Assert.Equal(0, BackupStrategies.ForNewInstance(BackupStrategies.ForNew()));
        Assert.Equal(2, BackupStrategies.ForNewInstance([new() { Name = "Normal" }, new() { Name = "Hourly" }, BackupStrategies.DefaultNone()]));
        Assert.Equal(0, BackupStrategies.ForNewInstance([new() { Name = "Normal" }, new() { Name = "Hourly" }])); // the user deleted it: the default
        Assert.Equal(0, BackupStrategies.ForNewInstance([new() { Name = "Normal" }, new() { Name = "Default (No backup)" }])); // one of that name that makes backups
    }

    [Fact]
    public void Default_No_backup_becomes_the_default_and_the_instances_there_are_keep_their_backups()
    {
        List<BackupStrategy> all = [new() { Name = "Normal", Automatic = true }, new() { Name = "Hourly", Automatic = true }, BackupStrategies.DefaultNone()];
        var (follows, own, gone) = (new Instance(), new Instance { Strategy = "Hourly" }, new Instance { Strategy = "Deleted" });
        Assert.True(BackupStrategies.MakeDefaultNoneTheDefault(all, [follows, own, gone]));
        Assert.Equal(["Default (No backup)", "Normal", "Hourly"], all.Select(s => s.Name));
        Assert.Equal("Normal", follows.Strategy); // what it followed is its own now
        Assert.Equal("Hourly", own.Strategy);
        Assert.Equal("Normal", gone.Strategy); // its strategy was removed, so it followed the default too
        Assert.All(new[] { follows, own, gone }, i => Assert.True(BackupStrategies.Of(all, i).Automatic));
        Assert.True(BackupStrategies.Of(all, new Instance()).Off); // a new instance
        Assert.Equal(0, BackupStrategies.ForNewInstance(all));
        Assert.False(BackupStrategies.MakeDefaultNoneTheDefault(all, [follows, own, gone])); // it is already

        // One where the user deleted it gets it back, as the default.
        all = [new() { Name = "Normal", Automatic = true }];
        Assert.True(BackupStrategies.MakeDefaultNoneTheDefault(all, [follows]));
        Assert.Equal(["Default (No backup)", "Normal"], all.Select(s => s.Name));
        Assert.True(all[0].Off);

        // A new BDS Manager has it already.
        Assert.False(BackupStrategies.MakeDefaultNoneTheDefault(BackupStrategies.ForNew(), []));
    }

    [Fact]
    public void A_strategy_without_backups_differs_from_one_by_hand_and_can_be_copied()
    {
        var none = BackupStrategies.DefaultNone();
        Assert.True(none.Off);
        Assert.False(none.Automatic);
        Assert.False(none.SameAs(new BackupStrategy { Automatic = false }));

        var copy = new BackupStrategy { Name = "Default" };
        var instance = new Instance { Strategy = "Default" };
        BackupStrategies.Change(copy, none, [instance]);
        Assert.True(copy.Off);
    }

    [Fact]
    public void A_new_BDS_Manager_makes_no_backups_by_default_and_has_a_strategy_that_does()
    {
        var settings = Store.Load();
        Store.Prepare(settings);
        Assert.Equal(2, settings.BackupStrategies!.Count);
        var (byDefault, other) = (settings.BackupStrategies[0], settings.BackupStrategies[1]);
        Assert.Equal(("Default (No backup)", true, false), (byDefault.Name, byDefault.Off, byDefault.Automatic));
        Assert.Equal(("Normal", false, true, 15, 24, true), (other.Name, other.Off, other.Automatic, other.Minutes, other.Keep, other.Incremental));
        Assert.True(BackupStrategies.Of(settings.BackupStrategies, new Instance()).Off); // a new instance, which has none of its own
        Assert.True(BackupStrategies.SaysDefault(byDefault.Name));
        Store.Prepare(settings = Store.Load());
        Assert.Equal(2, settings.BackupStrategies!.Count); // nothing added the second time
        Assert.True(settings.BackupStrategies![0].Off); // saved
    }

    [Fact]
    public void Settings_of_an_instance_that_is_not_open_are_saved_beside_the_open_one()
    {
        var main = new AppSettings { Instances = [] };
        var b = Store.Open(main, Server("B"))!;
        Store.Open(main, Server("A"));
        main.InstalledVersion = "1";
        var own = Store.ReadInstance(b).For(b, main);
        own.InstalledVersion = "2";
        own.LogDays = 77; // the same for all
        Store.SaveBeside(own, main);

        var read = Store.Load();
        Assert.Equal(("A", "1", 77), (read.CurrentInstance!.Name, read.InstalledVersion, read.LogDays));
        Assert.Equal("2", Store.ReadInstance(read.Instances!.Single(i => i.Name == "B")).InstalledVersion);
    }

    [Fact]
    public void The_backups_folder_follows_the_name_and_never_takes_one_in_use()
    {
        var instance = new Instance { Name = "New", BackupFolder = "Old" };
        var root = Path.Combine(_root, WorldBackup.FolderName);
        Directory.CreateDirectory(Path.Combine(root, "Old", "World"));
        InstanceBackups.FollowName(_root, instance, [instance]);
        Assert.Equal("New", instance.BackupFolder);
        Assert.True(Directory.Exists(Path.Combine(root, "New", "World")));
        Directory.CreateDirectory(Path.Combine(root, "Third"));
        instance.Name = "Third";
        InstanceBackups.FollowName(_root, instance, [instance]);
        Assert.NotEqual("Third", instance.BackupFolder);
        Assert.True(Directory.Exists(Path.Combine(root, instance.BackupFolder, "World")));
    }

    [Fact]
    public void Firewall_rules_have_the_name_of_the_instance()
    {
        const string exe = @"D:\S\bedrock_server.exe";
        FirewallRuleInfo Rule(string name, string protocol, string port) => new(name, FirewallRules.GroupName, true, true, true, protocol, port, exe);
        var rules = new[] { Rule(FirewallRules.TcpRuleName("Instance 1"), "TCP", "19132"), Rule(FirewallRules.UdpRuleName("Instance 1"), "UDP", "19135-19155") };
        Assert.Equal("Bedrock Dedicated Server (Instance 1) TCP", rules[0].Name);
        Assert.Equal(FirewallState.Allowed, FirewallRules.Check(rules, exe, 19132, new UdpPortRange(19135, 19155), "Instance 1").State);
        Assert.Equal(FirewallState.OldName, FirewallRules.Check(rules, exe, 19132, new UdpPortRange(19135, 19155), "Renamed").State);
    }
}
