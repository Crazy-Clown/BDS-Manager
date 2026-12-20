using System.Drawing;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

[Collection("Language")]
public sealed class NewInstanceWindowTests : IDisposable
{
    public NewInstanceWindowTests() => Lang.Use(Lang.English);

    private readonly string _root = Directory.CreateTempSubdirectory("bds-new-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly InstancePorts Free = new(19134, null, new UdpPortRange(19300, 19400), new UdpPortRange(19300, 19400), false);

    private NewInstanceWindow Window(string? firewallNote = null, bool? firewall = true, IReadOnlyList<InterfaceChoice>? interfaces = null, Func<bool, Task<ServerSource?>>? sources = null) => new(
        new NewInstanceSurroundings([], _root, interfaces ?? [], [("A", new InstancePorts(19132, null, new UdpPortRange(19194, 19294), new UdpPortRange(19194, 19294), false))], Free,
            port => port == 25000, firewall, firewallNote, sources ?? (_ => Task.FromResult<ServerSource?>(null)), [BackupStrategies.First(), new BackupStrategy { Name = "Nightly", Minutes = 720 }]), SystemIcons.Application);

    private static IEnumerable<Control> All(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));
    private static SetupStep Step(Control window, string title) => All(window).OfType<SetupStep>().First(s => s.Title == title && s.Controls.Contains(s.Body));
    private static SetupStep Stage(Control window, string title) => All(window).OfType<SetupStep>().First(s => s.Title == title && !s.Controls.Contains(s.Body));
    private static T Named<T>(Control parent, string name) where T : Control => All(parent).OfType<T>().First(c => c.AccessibleName == name);
    private static OreButton Button(Control window, string text) => All(window).OfType<OreButton>().First(b => b.Text == text);

    [Fact]
    public void Everything_is_filled_in_so_it_can_be_created_at_once() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        Assert.Equal(["Instance", "World", "Players", "Network", "Windows Firewall", "Backups"], All(window).OfType<SetupStep>().Where(s => s.Controls.Contains(s.Body)).Select(s => s.Title));
        Assert.All(All(window).OfType<SetupStep>().Where(s => s.Controls.Contains(s.Body)), s => Assert.Equal((SetupState.Ready, false), (s.State, s.Open)));
        Assert.True(Button(window, "Create Instance").Enabled);

        var plan = window.Plan();
        Assert.Equal(("World 1", plan.Name), (plan.World, plan.Settings[NewWorldDialog.ServerName])); // the world has a name of its own, the server that of the instance
        Assert.Equal((19134, "19300-19400", "19300-19400"), (plan.Ports.Tcp, plan.Ports.Udp.ToString(), plan.Ports.Local.ToString()));
        Assert.True(plan.Firewall);
        Assert.False(plan.Preview);
        Assert.Null(plan.Strategy);
        Assert.Null(plan.OwnStrategy);
        Assert.Equal("false", plan.Settings[NewWorldDialog.AllowList]);
        Assert.Equal("easy", plan.Properties()["difficulty"]);
        Assert.Equal(plan.World, plan.Properties()[ServerProperties.LevelName]);
    });

    [Fact]
    public void The_bar_shows_the_progress_of_all_steps_together() => OreTests.OnUiThread(() =>
    {
        using var window = Window(firewall: null); // without that step there are six
        window.ShowProgress();
        var bar = All(window).OfType<SetupProgress>().Single();
        window.Begin(SetupStage.Download);
        window.Status("Downloading", marquee: false, 50);
        Assert.Equal((8, "Step 1 of 6: Get the server"), (bar.Percent, bar.AccessibleName));
        window.Status("Again", marquee: false, 0);
        Assert.Equal(8, bar.Percent); // never back
        window.End(SetupStage.Download, "");
        window.Begin(SetupStage.Install);
        window.Fail("No room", canGoBack: true);
        Assert.InRange(bar.Percent, 16, 17); // one of six
        Assert.Equal("Stopped", bar.AccessibleName);
        window.ShowProgress();
        Assert.Equal(0, bar.Percent);
    });

    [Fact]
    public void The_colour_can_be_chosen_and_the_first_instance_starts_white() => OreTests.OnUiThread(() =>
    {
        using var window = TitleStrip.OnTopOf(Window(), OreIcons.Instances);
        Assert.Equal(InstanceColours.Default, window.Plan().Colour);
        Assert.Equal("White", InstanceColours.NameOf(InstanceColours.Default));
        window.Opacity = 0;
        window.Show();
        Assert.True(Step(window, "Instance").Open); // it opens there
        Named<ColourSwatch>(window, "Red").PerformClick();
        Assert.Equal("Red", InstanceColours.NameOf(window.Plan().Colour!.Value));
        Assert.Equal("Red", Assert.Single(All(window).OfType<ColourSwatch>(), s => s.Chosen).AccessibleName);
        Assert.Equal(window.Plan().Name, All(window).OfType<TitleStrip>().Single().AccessibleDescription);
    });

    [Fact]
    public void The_server_is_called_like_the_instance_and_the_world_keeps_its_own_name() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        var name = Named<OreTextBox>(window, "Instance name");
        name.Text = "Survival";
        Assert.Equal(("World 1", "Survival"), (window.Plan().World, window.Plan().Settings[NewWorldDialog.ServerName]));
        Named<OreTextBox>(window, "World name").Text = "Hills";
        name.Text = "Other";
        Assert.Equal(("Hills", "Other"), (window.Plan().World, window.Plan().Settings[NewWorldDialog.ServerName]));
    });

    [Fact]
    public void A_step_with_a_problem_says_so_and_nothing_can_be_created() => OreTests.OnUiThread(() =>
    {
        Directory.CreateDirectory(Path.Combine(_root, "Taken", "worlds"));
        using var window = Window();
        Named<OreTextBox>(window, "Instance name").Text = "Taken";
        Assert.Equal(SetupState.Problem, Step(window, "Instance").State);
        Assert.False(Button(window, "Create Instance").Enabled);
        Named<OreTextBox>(window, "Instance name").Text = "Fine";
        Assert.True(Button(window, "Create Instance").Enabled);
        Named<OreTextBox>(window, "UDP ports").Text = "19200-";
        Assert.Equal(SetupState.Problem, Step(window, "Network").State);
        Named<OreTextBox>(window, "UDP ports").Text = "19500-19510";
        Named<OreTextBox>(window, "Local ports").Text = "19500-19501";
        Assert.False(Button(window, "Create Instance").Enabled);
        Named<OreTextBox>(window, "Local ports").Text = "19600-19610";
        Assert.True(Button(window, "Create Instance").Enabled);
        Assert.Equal("19600-19610", window.Plan().Ports.Local.ToString());
    });

    [Fact]
    public void Ports_of_another_instance_or_program_are_a_warning_only() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        Named<OreNumberBox>(window, "Server port, TCP").Value = 19132;
        Assert.Equal(SetupState.Warning, Step(window, "Network").State);
        Assert.Contains("\"A\"", Step(window, "Network").Summary);
        Named<OreNumberBox>(window, "Server port, TCP").Value = 25000;
        Assert.Contains("Another program", Step(window, "Network").Summary);
        Assert.True(Button(window, "Create Instance").Enabled);
    });

    [Fact]
    public void It_says_whether_the_server_is_on_this_PC_already() => OreTests.OnUiThread(() =>
    {
        using var window = Window(sources: preview => Task.FromResult<ServerSource?>(new ServerSource(preview ? "2.0.0.1" : "1.0.0.1", Stored: !preview, Checked: true)));
        window.Opacity = 0;
        window.Show();
        Assert.Contains("1.0.0.1", Step(window, "Instance").Summary);
        Assert.Contains(All(window), c => c.Text.Contains("nothing has to be downloaded"));
        All(window).OfType<OreRadioButton>().First(r => r.Text.StartsWith("Preview")).Checked = true;
        Assert.Contains("2.0.0.1", Step(window, "Instance").Summary);
        Assert.DoesNotContain(All(window), c => c.Text.Contains("nothing has to be downloaded"));
        Assert.Contains(All(window), c => c.Text.Contains("is downloaded from minecraft.net"));
    });

    [Fact]
    public void It_opens_at_the_first_step_and_Continue_goes_through_them_all_to_Create_Instance() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        string[] titles = ["Instance", "World", "Players", "Network", "Windows Firewall", "Backups"];
        foreach (var title in titles)
        {
            Assert.Equal([title], titles.Where(t => Step(window, t).Open));
            Button(window, "Continue").PerformClick();
        }
        Assert.DoesNotContain(titles, t => Step(window, t).Open); // the overview, with all of them closed
        Assert.True(Button(window, "Create Instance").Enabled);
        Assert.Equal(DialogResult.None, window.DialogResult); // nothing is created before Create Instance is clicked
    });

    [Fact]
    public void Back_opens_each_step_before_down_to_the_first_and_is_hidden_there_and_on_the_overview() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        string[] titles = ["Instance", "World", "Players", "Network", "Windows Firewall", "Backups"];
        var back = Button(window, "Back");
        Assert.False(back.Visible); // at the first step
        for (var i = 1; i < titles.Length; i++) Button(window, "Continue").PerformClick();
        for (var i = titles.Length - 1; i > 0; i--)
        {
            Assert.Equal([titles[i]], titles.Where(t => Step(window, t).Open));
            Assert.True(back.Visible);
            back.PerformClick();
        }
        Assert.Equal(["Instance"], titles.Where(t => Step(window, t).Open));
        Assert.False(back.Visible);
        for (var i = 0; i < titles.Length; i++) Button(window, "Continue").PerformClick();
        Assert.DoesNotContain(titles, t => Step(window, t).Open);
        Assert.False(back.Visible); // the overview, with Create Instance
    });

    [Fact]
    public void The_world_is_World_1_or_the_next_number_no_world_has_and_keeps_it_when_the_instance_is_renamed() => OreTests.OnUiThread(() =>
    {
        Assert.Equal("World 1", WorldNames.Suggest([]));
        Assert.Equal("World 2", WorldNames.Suggest(["world 1", "Survival Island"]));
        Assert.Equal("World 3", WorldNames.Suggest(["World 1", "World 2", "World 4"]));
        using var window = new NewInstanceWindow(new NewInstanceSurroundings([], _root, [], [], Free, _ => false, true, null, _ => Task.FromResult<ServerSource?>(null), [BackupStrategies.First()])
            { Worlds = ["World 1"] }, SystemIcons.Application);
        Assert.Equal("World 2", window.Plan().World);
        Named<OreTextBox>(window, "Instance name").Text = "Skyblock";
        Assert.Equal(("World 2", "Skyblock"), (window.Plan().World, window.Plan().Name));
    });

    [Fact]
    public void Edit_unfolds_one_step_at_a_time() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "World").Edit.PerformClick();
        Assert.True(Step(window, "World").Open);
        Assert.Equal("Done", Step(window, "World").Edit.Text);
        Step(window, "Network").Edit.PerformClick();
        Assert.Equal((false, true), (Step(window, "World").Open, Step(window, "Network").Open));
        Step(window, "Network").Edit.PerformClick();
        Assert.False(Step(window, "Network").Open);
    });

    [Fact]
    public void The_import_window_starts_with_the_planned_players_and_gives_back_what_was_applied()
    {
        using var host = new PlannedPlayersHost("Bedrock level", PlayerLists.Member, allowList: false,
            [new PlannedPlayer("Herobrine", PlayerLists.Operator), new PlannedPlayer("Guest", null, Allowlisted: false)]);
        var (start, none) = host.Result();
        Assert.Equal([new PlannedPlayer("Herobrine", PlayerLists.Operator), new PlannedPlayer("Guest", null, false)], start);
        Assert.Equal(0, none);

        // What the players list does when an import is applied.
        var folder = host.ServerDirectory!;
        PlayerLists.WriteAllowlist(Path.Combine(folder, PlayerLists.AllowlistFile),
            [new AllowlistEntry("Herobrine", null, false), new AllowlistEntry("Steve", "2533274800000001", false), new AllowlistEntry("Alex", "2533274800000002", false)], null);
        PlayerLists.WritePermissions(Path.Combine(folder, PlayerLists.PermissionsFile),
            [new PermissionEntry("2533274800000001", PlayerLists.Operator), new PermissionEntry("2533274800000003", PlayerLists.Visitor), new PermissionEntry("2533274800000009", PlayerLists.Operator)], null);
        host.KeepPlayers(new Dictionary<string, string> { ["2533274800000003"] = "Notch" });
        host.SetAllowListEnabled(true);
        var applied = false;
        host.Applied += () => applied = true;
        host.PlayerListsChanged();

        var (players, nameless) = host.Result();
        Assert.True(applied && host.AllowList);
        Assert.Equal(1, nameless); // a permission for an XUID alone can't wait for a gamertag
        Assert.Equal(
        [
            new PlannedPlayer("Herobrine", PlayerLists.Operator), new PlannedPlayer("Steve", PlayerLists.Operator, Xuid: "2533274800000001"), new PlannedPlayer("Alex", null, Xuid: "2533274800000002"),
            new PlannedPlayer("Notch", PlayerLists.Visitor, false, "2533274800000003"), new PlannedPlayer("Guest", null, false),
        ], players);
        host.Dispose();
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Imported_players_are_in_the_list_and_taken_out_again_with_the_switch() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "Players").Edit.PerformClick();
        var (tag, add) = (Named<OreTextBox>(window, "Gamertag"), Button(window, "Add"));
        tag.Text = "Herobrine";
        add.PerformClick();

        var toggle = All(window).OfType<OreCheckBox>().First(c => c.Text == "Import player permissions from a file");
        var import = Named<OreButton>(window, "Import Player Permissions");
        Assert.False(import.Enabled);
        toggle.Checked = true;
        Assert.True(import.Enabled);

        window.TakeImport([new PlannedPlayer("Herobrine", null), new PlannedPlayer("Steve", PlayerLists.Operator), new PlannedPlayer("Guest", PlayerLists.Visitor, false)], 0, allowList: true);
        var plan = window.Plan();
        Assert.Equal(["Herobrine", "Steve"], plan.Allowlist().Select(p => p.Name));
        Assert.Equal(new Dictionary<string, string?> { ["Steve"] = PlayerLists.Operator, ["Guest"] = PlayerLists.Visitor }, plan.Permissions());
        Assert.Equal("true", plan.Settings[NewWorldDialog.AllowList]);

        toggle.Checked = false; // without the file's players again
        Assert.False(import.Enabled);
        Assert.Equal(["Herobrine"], window.Plan().Players.Select(p => p.Name));
    });

    [Fact]
    public void Players_go_on_the_allowlist_and_get_a_permission_if_it_is_not_the_default_one() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "Players").Edit.PerformClick();
        All(window).OfType<OreCheckBox>().First(c => c.Text == "Only players on the allowlist can join").Checked = true;
        Assert.Equal(SetupState.Warning, Step(window, "Players").State); // nobody could join

        var (tag, level, add) = (Named<OreTextBox>(window, "Gamertag"), Named<OreComboBox>(window, "Permission"), Button(window, "Add"));
        tag.Text = "Steve";
        add.PerformClick();
        tag.Text = "steve"; // again
        add.PerformClick();
        (tag.Text, level.SelectedIndex) = ("Alex", 2);
        add.PerformClick();

        var plan = window.Plan();
        Assert.Equal(["Steve", "Alex"], plan.Allowlist().Select(p => p.Name));
        Assert.Equal(PlayerLists.Operator, Assert.Single(plan.Permissions()).Value);
        Assert.Equal("true", plan.Settings[NewWorldDialog.AllowList]);
        Assert.Equal(SetupState.Ready, Step(window, "Players").State);
        Assert.Contains("Alex", Step(window, "Players").Summary);
    });

    [Fact]
    public void Create_Instance_goes_back_to_an_allowlist_that_is_on_and_empty() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "Instance").Edit.PerformClick(); // it opens at the first step: back to all of them
        All(window).OfType<OreCheckBox>().First(c => c.Text == "Only players on the allowlist can join").Checked = true;
        var note = All(window).OfType<Label>().First(l => l.Text.StartsWith("Nobody can join while the allowlist is on and empty"));
        Assert.False(note.Visible);

        Button(window, "Create Instance").PerformClick();
        Assert.Equal(DialogResult.None, window.DialogResult); // not created
        Assert.True(Step(window, "Players").Open);
        Assert.True(note.Visible);

        All(window).OfType<OreCheckBox>().First(c => c.Text == "Only players on the allowlist can join").Checked = false;
        Assert.False(note.Visible);
        // The step is open, so the button closes it first: back to all the steps, where it is Create Instance again.
        Button(window, "Continue").PerformClick();
        Assert.False(Step(window, "Players").Open);
        Assert.Equal(DialogResult.None, window.DialogResult);
        Button(window, "Create Instance").PerformClick();
        Assert.Equal(DialogResult.OK, window.DialogResult);
    });

    [Fact]
    public void Progress_has_a_Backups_step_of_its_own_unless_backups_are_off() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        Assert.Equal("Players and Permissions", Stage(window, "Players and Permissions").Title);
        Assert.Equal("Backups", Stage(window, "Backups").Title);
    });

    [Fact]
    public void A_strategy_of_its_own_backs_up_every_so_many_minutes_hours_or_days() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        Named<OreComboBox>(window, "Backup strategy").SelectedIndex = 2; // Custom (create new)
        var (every, unit) = (Named<OreNumberBox>(window, "Automatic Backup every"), Named<OreComboBox>(window, "Unit of the backup interval"));
        Assert.Equal((15m, "minutes"), (every.Value, unit.Text));
        unit.SelectedIndex = (int)DurationUnit.Hours;
        every.Value = 6;
        Assert.Equal((360, DurationUnit.Hours), (window.Plan().OwnStrategy!.Minutes, window.Plan().OwnStrategy!.Unit));
        unit.SelectedIndex = (int)DurationUnit.Days;
        Assert.Equal(6m, every.Value);
        Assert.Equal(30m, every.Maximum); // 30 days at most
        every.Value = 30;
        Assert.Equal((30 * 1440, DurationUnit.Days, "Every 30 days"), (window.Plan().OwnStrategy!.Minutes, window.Plan().OwnStrategy!.Unit, window.Plan().OwnStrategy!.Summary().Split("  ·  ")[0]));
        unit.SelectedIndex = (int)DurationUnit.Minutes;
        Assert.Equal((5m, 30m * 1440, 30m), (every.Minimum, every.Maximum, every.Value)); // 5 minutes at least; the number stays
        Assert.Equal(30, window.Plan().OwnStrategy!.Minutes);
    });

    [Fact]
    public void A_strategy_shows_its_interval_in_the_unit_it_was_entered_in()
    {
        Assert.Equal("Every 120 minutes", new BackupStrategy { Automatic = true, Minutes = 120, Unit = DurationUnit.Minutes }.Summary().Split("  ·  ")[0]);
        Assert.Equal("Every 2 hours", new BackupStrategy { Automatic = true, Minutes = 120, Unit = DurationUnit.Hours }.Summary().Split("  ·  ")[0]);
        Assert.Equal(new DurationSetting(90, DurationUnit.Minutes), BackupInterval.Of(new BackupStrategy { Minutes = 90, Unit = DurationUnit.Hours })); // doesn't fit the unit: in minutes
        Assert.Equal(new DurationSetting(6, DurationUnit.Hours), BackupInterval.Of(new BackupStrategy { Minutes = 360 })); // from before units: the largest unit it fits
        Assert.Equal(new DurationSetting(2, DurationUnit.Days), BackupInterval.Of(new BackupStrategy { Minutes = 2880 }));
        Assert.Equal(new DurationSetting(45, DurationUnit.Minutes), BackupInterval.Of(new BackupStrategy { Minutes = 45 }));
        Assert.Equal(30 * 1440, new BackupStrategy { Minutes = int.MaxValue }.Minutes);
    }

    [Fact]
    public void Only_the_strategy_that_comes_with_BDS_Manager_is_built_in()
    {
        Assert.True(BackupStrategies.IsBuiltIn(BackupStrategies.DefaultNone()));
        Assert.False(BackupStrategies.IsBuiltIn(BackupStrategies.First()));
        Assert.False(BackupStrategies.IsBuiltIn(new BackupStrategy { Name = "Default (No backup)", Automatic = true })); // one that backs up is the user's own
    }

    [Fact]
    public void Backups_use_a_strategy_of_the_list_or_one_of_their_own() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        var strategy = Named<OreComboBox>(window, "Backup strategy");
        strategy.SelectedIndex = 1;
        Assert.Equal("Nightly", window.Plan().Strategy);
        strategy.SelectedIndex = 2;
        Named<OreTextBox>(window, "Instance name").Text = "Nightly"; // a strategy is called that already
        Named<OreNumberBox>(window, "Total snapshots to retain in Backup chain").Value = 5;
        var plan = window.Plan();
        Assert.Null(plan.Strategy);
        Assert.Equal((15, 5, true, true), (plan.OwnStrategy!.Minutes, plan.OwnStrategy.Keep, plan.OwnStrategy.Automatic, plan.OwnStrategy.Incremental));
        Assert.NotEqual("Nightly", plan.OwnStrategy.Name);
        Assert.False(plan.OwnDefault);

        var name = Named<OreTextBox>(window, "Strategy name");
        name.Text = "nightly"; // taken
        Assert.Equal(SetupState.Problem, Step(window, "Backups").State);
        Assert.False(Button(window, "Create Instance").Enabled);
        name.Text = "Weekend";
        All(window).OfType<OreCheckBox>().First(c => c.Text == "Make it the default strategy").Checked = true;
        plan = window.Plan();
        Assert.Equal(("Weekend", true), (plan.OwnStrategy!.Name, plan.OwnDefault));
        Assert.Contains("New default strategy \"Weekend\"", Step(window, "Backups").Summary);

        name.Text = ""; // a default one needs a name of its own
        Assert.Equal(SetupState.Problem, Step(window, "Backups").State);
        Assert.False(Button(window, "Create Instance").Enabled);
        All(window).OfType<OreCheckBox>().First(c => c.Text == "Make it the default strategy").Checked = false;
        Assert.True(Button(window, "Create Instance").Enabled); // without, it gets the name of the instance
    });

    [Fact]
    public void The_Windows_Firewall_can_be_turned_on_here_if_BDS_Manager_does_not_use_it_yet() => OreTests.OnUiThread(() =>
    {
        using var window = Window(firewallNote: "Not used now", firewall: false);
        Assert.Equal(SetupState.Skipped, Step(window, "Windows Firewall").State);
        Assert.Contains(All(Step(window, "Windows Firewall")), c => c.Text == "Not used now");
        Assert.False(window.Plan().Firewall);
        All(window).OfType<OreCheckBox>().First(c => c.Text == "Let players through the Windows Firewall").Checked = true;
        Assert.Equal(SetupState.Ready, Step(window, "Windows Firewall").State);
        Assert.True(window.Plan().Firewall);
    });

    [Fact]
    public void While_another_firewall_decides_there_is_no_step_for_the_one_of_Windows() => OreTests.OnUiThread(() =>
    {
        using var window = Window(firewallNote: "Other firewall", firewall: null);
        Assert.DoesNotContain(All(window).OfType<SetupStep>(), s => s.Title == "Windows Firewall");
        Assert.Contains(All(Step(window, "Network")), c => c.Text == "Other firewall");
        Assert.True(Button(window, "Create Instance").Enabled);
        Assert.False(window.Plan().Firewall);
    });

    [Fact]
    public void The_interface_is_only_asked_for_if_there_is_a_choice() => OreTests.OnUiThread(() =>
    {
        using (var window = Window()) Assert.DoesNotContain(All(window), c => c.AccessibleName == "Network interface");
        var adapter = new NetworkAdapter("{1}", "Ethernet 2", "", "", true, 0, null!, [], null, [], 0, 0);
        using var several = Window(interfaces: [new(null, "Default interface", "", Color.White), new(adapter, "Ethernet 2", "", Color.White)]);
        Assert.Null(several.Plan().Adapter);
        Named<OreComboBox>(several, "Network interface").SelectedIndex = 1;
        Assert.Equal(adapter, several.Plan().Adapter);
    });

    [Fact]
    public void The_window_shows_how_far_it_is_and_ends_with_Start_Server() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "Instance").Edit.PerformClick(); // it opens at the first step: back to all of them, with Create Instance
        window.ShowProgress();
        Assert.False(Button(window, "Create Instance").Visible);
        window.Begin(SetupStage.Download);
        window.Status("Downloading…", marquee: false, 40);
        Assert.Equal((SetupState.Working, "Downloading…"), (Stage(window, "Get the server").State, Stage(window, "Get the server").Summary));

        // It can't be closed before the set-up has ended: Close is greyed out, and the window stays.
        Assert.False(Button(window, "Close").Enabled);
        window.Close();
        Assert.True(window.Visible);
        Assert.False(window.ClosedAsync().IsCompleted);
        window.End(SetupStage.Download, "Version 1");
        window.Warn(SetupStage.Firewall, "Not set", "Set them later.");
        window.Succeed("Ready");
        Assert.True(window.Visible);
        Assert.True(Button(window, "Close").Enabled);
        Assert.Contains(All(window), c => c is Label { Visible: true, Text: "Set them later." });
        Button(window, "Start Server").PerformClick();
        Assert.Equal(NewInstanceWindow.After.Start, window.ClosedAsync().Result);
    });

    [Fact]
    public void After_a_failure_the_choices_are_still_there() => OreTests.OnUiThread(() =>
    {
        using var window = Window();
        window.Opacity = 0;
        window.Show();
        Step(window, "Instance").Edit.PerformClick(); // back to all the steps, with Create Instance
        Named<OreTextBox>(window, "Instance name").Text = "Mine";
        window.ShowProgress();
        window.Begin(SetupStage.Download);
        window.Fail("No internet", canGoBack: true);
        Assert.Equal(SetupState.Failed, Stage(window, "Get the server").State);
        Assert.Equal(SetupState.Skipped, Stage(window, "Create the world").State);
        Assert.False(All(window).OfType<OreButton>().First(b => b.Text == "Start Server").Visible);
        Button(window, "Back to the Choices").PerformClick();
        Assert.Equal(NewInstanceWindow.After.Back, window.ClosedAsync().Result);
        window.ShowChoices();
        Assert.Equal("Mine", window.Plan().Name);
        Assert.True(Button(window, "Create Instance").Enabled);
    });

    [Fact]
    public void Chosen_ports_keep_what_else_the_server_has()
    {
        var plan = new InstancePlan("A", "", false, "A", "", new Dictionary<string, string>(), [], null,
            new InstancePorts(20000, null, new UdpPortRange(20100, 20110), new UdpPortRange(20200, 20210), false), true, null, null);
        Assert.Equal(new InstancePorts(20000, 20001, new UdpPortRange(20100, 20110), new UdpPortRange(20200, 20210), true), plan.PortsFrom(Free with { V6 = 19135, Lan = true }));
        Assert.Null(plan.PortsFrom(Free).V6);
    }
}
