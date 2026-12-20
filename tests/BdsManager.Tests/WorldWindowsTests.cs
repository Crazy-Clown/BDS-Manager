using System.Drawing;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>The New World and Delete World windows.</summary>
[Collection("Language")]
public sealed class WorldWindowsTests : IDisposable
{
    public WorldWindowsTests() => Lang.Use(Lang.English);

    private readonly string _root = Directory.CreateTempSubdirectory("bds-world-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static IEnumerable<Control> All(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));
    private static SetupStep Step(Control window, string title) => All(window).OfType<SetupStep>().First(s => s.Title == title);
    private static T Named<T>(Control parent, string name) where T : Control => All(parent).OfType<T>().First(c => c.AccessibleName == name);
    private static T Called<T>(Control window, string text) where T : ButtonBase => All(window).OfType<T>().First(b => b.Text == text);

    // ───────────────────────────── New World ─────────────────────────────

    private NewWorldFacts Facts(bool running = false, bool allowlist = false, bool ownPlayers = false, IReadOnlyList<string>? listed = null) =>
        new("Survival", Color.Aqua, _root, ["Waiting"], new Dictionary<string, string>
            {
                ["gamemode"] = "Creative", ["allow-list"] = allowlist ? "true" : "false", ["tick-distance"] = "50", ["difficulty"] = "odd",
            }, false, running, ownPlayers, listed ?? [], 0,
            "\"Other\" uses TCP 19140 too");

    /// <param name="overview">Folds the World step it opens with, so all the steps are in view, with Create World.</param>
    private static NewWorldWindow Shown(NewWorldFacts facts, Func<NewWorldPlan, Task>? run = null, bool overview = true)
    {
        var window = new NewWorldWindow(facts, SystemIcons.Application) { Run = run ?? (_ => Task.CompletedTask), Opacity = 0 };
        window.Show();
        Application.DoEvents();
        if (overview) Step(window, "World").Edit.PerformClick();
        return window;
    }

    [Fact]
    public void Back_in_New_World_opens_each_step_before_down_to_the_first() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts() with { Clash = null }, overview: false);
        string[] titles = ["World", "Players", "Load and start"];
        var back = Called<OreButton>(window, "Back");
        Assert.False(back.Visible);
        Called<OreButton>(window, "Continue").PerformClick();
        Called<OreButton>(window, "Continue").PerformClick();
        for (var i = titles.Length - 1; i > 0; i--)
        {
            Assert.Equal([titles[i]], titles.Where(t => Step(window, t).Open));
            Assert.True(back.Visible);
            back.PerformClick();
        }
        Assert.Equal(["World"], titles.Where(t => Step(window, t).Open));
        Assert.False(back.Visible);
        foreach (var _ in titles) Called<OreButton>(window, "Continue").PerformClick();
        Assert.False(back.Visible); // the overview, with Create World
    });

    [Fact]
    public void It_opens_at_the_World_step_from_the_top_and_Continue_goes_through_them_all_to_Create_World() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts() with { Clash = null }, overview: false);
        Assert.Equal(Point.Empty, All(window).OfType<ScrollableControl>().First(s => s.AutoScroll).AutoScrollPosition); // the instance on top is in view
        Assert.Equal("Configure Your World…", All(window).OfType<Label>().First(l => l.Text.StartsWith("Configure")).Text);
        string[] titles = ["World", "Players", "Load and start"];
        foreach (var title in titles)
        {
            Assert.Equal([title], titles.Where(t => Step(window, t).Open));
            Called<OreButton>(window, "Continue").PerformClick();
        }
        Assert.DoesNotContain(titles, t => Step(window, t).Open);
        Assert.True(Called<OreButton>(window, "Create World").Enabled);
        var ready = All(window).OfType<Label>().First(l => l.Text == "Ready to create…");
        Assert.Equal(Ore.Green, ready.ForeColor);
    });

    [Fact]
    public void A_new_world_starts_with_the_settings_there_are_and_shows_its_instance() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts() with { Clash = null });
        var plan = window.Plan();
        Assert.Equal(("New World", NewWorldUse.Start), (plan.Name, plan.Use));
        Assert.Equal(("creative", "easy", "12"), (plan.Settings["gamemode"], plan.Settings["difficulty"], plan.Settings["tick-distance"]));
        Assert.DoesNotContain("server-port", plan.Settings); // the server name, the player limit and the ports belong to the instance
        Assert.Equal(["World", "Players", "Load and start"], All(window).OfType<SetupStep>().Select(s => s.Title));
        Assert.Equal(["The world is created in this instance", "Survival", "Folder:", _root], All(All(window).OfType<DeleteStatus>().Single()).OfType<Label>().Select(l => l.Text));
        Assert.True(Called<OreButton>(window, "Create World").Enabled);
    });

    [Fact]
    public void Names_that_are_taken_are_refused() => OreTests.OnUiThread(() =>
    {
        Directory.CreateDirectory(Path.Combine(_root, "New World", "db"));
        File.WriteAllText(Path.Combine(_root, "New World", "db", "CURRENT"), "");
        File.WriteAllText(Path.Combine(_root, "New World", "level.dat"), "");
        using var window = Shown(Facts());
        Assert.Equal("New World (2)", window.Plan().Name);
        Named<OreTextBox>(window, "World name").Text = "waiting";
        Assert.Equal(SetupState.Problem, Step(window, "World").State);
        Assert.False(Called<OreButton>(window, "Create World").Enabled);
    });

    [Fact]
    public void A_running_server_is_left_alone_unless_the_user_wants_otherwise() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts(running: true) with { Clash = null });
        Assert.Equal((NewWorldUse.ListOnly, SetupState.Ready), (window.Plan().Use, Step(window, "Load and start").State));
        Called<OreRadioButton>(window, "Load it and start server").Checked = true;
        Assert.Equal((NewWorldUse.Start, SetupState.Warning), (window.Plan().Use, Step(window, "Load and start").State));
        Assert.Equal("The world will be prepared and started. A server is currently running and players will be disconnected.", Step(window, "Load and start").Summary);
    });

    [Fact]
    public void A_server_with_the_same_ports_is_pointed_out_only_if_this_one_starts() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts());
        Assert.Equal(SetupState.Ready, Step(window, "Load and start").State);
        Called<OreRadioButton>(window, "Load it and start server").Checked = true;
        Assert.Contains("\"Other\"", Step(window, "Load and start").Summary);
    });

    [Fact]
    public void Players_can_be_added_with_the_allowlist_on_or_off() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts());
        Step(window, "Players").Edit.PerformClick();
        Assert.True(Named<OreTextBox>(window, "Gamertag").Visible);
        Called<OreCheckBox>(window, "Only players on the allowlist can join").Checked = true;
        Assert.Equal(SetupState.Warning, Step(window, "Players").State); // nobody could join
        Assert.True(Named<OreTextBox>(window, "Gamertag").Visible);
        Named<OreTextBox>(window, "Gamertag").Text = "Alex";
        Called<OreButton>(window, "Add").PerformClick();
        Assert.Equal((SetupState.Ready, "true"), (Step(window, "Players").State, window.Plan().Settings["allow-list"]));
        Assert.Equal("Alex", Assert.Single(window.Plan().Allowlist()).Name);
        // Off again: they stay on it all the same, so switching it on later doesn't lock them out.
        Called<OreCheckBox>(window, "Only players on the allowlist can join").Checked = false;
        Assert.Equal("Alex", Assert.Single(window.Plan().Players).Name);
    });

    [Fact]
    public void Players_from_a_file_are_planned_and_the_button_is_Continue_while_a_step_is_open() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts());
        Assert.Equal("Create World", All(window).OfType<OreButton>().First(b => b.Kind == ButtonKind.Primary && b.Visible).Text);
        Step(window, "Players").Edit.PerformClick();
        var go = Called<OreButton>(window, "Continue");
        Assert.False(Called<OreButton>(window, "Import").Enabled);
        Called<OreCheckBox>(window, "Import player permissions from a file").Checked = true;
        Assert.True(Called<OreButton>(window, "Import").Enabled);

        window.TakeImport([new PlannedPlayer("Steve", PlayerLists.Operator, Xuid: "2533274800000001"), new PlannedPlayer("Guest", PlayerLists.Visitor, false)], 0, allowList: false);
        Assert.Equal(2, window.Plan().Players.Count);
        Assert.Equal("2533274800000001", Assert.Single(window.Plan().Allowlist()).Xuid);

        go.PerformClick(); // on to the next step, the last one
        Assert.Equal((false, true), (Step(window, "Players").Open, Step(window, "Load and start").Open));
        go.PerformClick(); // after the last one: back to all the steps
        Assert.False(Step(window, "Load and start").Open);
        Assert.Equal("Create World", go.Text);

        Step(window, "Players").Edit.PerformClick();
        Called<OreCheckBox>(window, "Import player permissions from a file").Checked = false;
        Assert.Empty(window.Plan().Players);
    });

    [Fact]
    public void With_a_list_for_each_world_the_players_can_be_copied_or_not() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts(allowlist: true, ownPlayers: true, listed: ["Steve"]));
        Assert.Contains("Steve", Step(window, "Players").Summary);
        Assert.False(window.Plan().StartEmpty);
        Called<OreRadioButton>(window, "Start with an empty allowlist and no permissions").Checked = true;
        Assert.True(window.Plan().StartEmpty);
        Assert.Equal(SetupState.Warning, Step(window, "Players").State);
    });

    [Fact]
    public void The_steps_stay_in_the_window_while_it_is_created() => OreTests.OnUiThread(() =>
    {
        NewWorldWindow window = null!;
        IReadOnlyList<(string, SetupState)> steps = [];
        var (bar, percent) = ("", 0);
        window = Shown(Facts() with { Clash = null }, _ =>
        {
            Assert.True(window.Working);
            steps = [.. All(window).OfType<SetupStep>().Where(s => s.Visible && !s.Open && !s.Edit.Visible).Select(s => (s.Title, s.State))];
            window.Begin(NewWorldStage.List);
            bar = All(window).OfType<SetupProgress>().Single().AccessibleName!;
            window.End(NewWorldStage.List);
            window.Begin(NewWorldStage.Players);
            window.End(NewWorldStage.Players);
            window.Begin(NewWorldStage.Load, "Loading");
            window.End(NewWorldStage.Load, "Loaded");
            percent = All(window).OfType<SetupProgress>().Single().Percent;
            Assert.Equal((SetupState.Working, "Loaded"), (Step(window, "Load and start").State, Step(window, "Load and start").Summary)); // starting it follows
            window.End(NewWorldStage.Start, "Created");
            window.Succeed("Ready", "", canStart: true);
            return Task.CompletedTask;
        });
        using (window)
        {
            Called<OreButton>(window, "Create World").PerformClick();
            Application.DoEvents();
            Assert.Equal([("World", SetupState.Waiting), ("Players", SetupState.Waiting), ("Load and start", SetupState.Waiting)], steps);
            Assert.Equal(("Step 1 of 3: World", 83), (bar, percent));
            Assert.All(All(window).OfType<SetupStep>(), s => Assert.Equal(SetupState.Done, s.State));
            Assert.StartsWith("New World", Step(window, "World").Summary); // what was chosen can still be read
            Assert.False(window.Working);
            Called<OreButton>(window, "Start Server").PerformClick();
            Assert.True(window.StartWanted);
        }
    });

    [Fact]
    public void Only_adding_it_to_the_list_ticks_off_every_step() => OreTests.OnUiThread(() =>
    {
        NewWorldWindow window = null!;
        window = Shown(Facts(running: true), _ =>
        {
            window.End(NewWorldStage.List);
            window.End(NewWorldStage.Players);
            window.End(NewWorldStage.Load);
            window.Succeed("In the list", "");
            return Task.CompletedTask;
        });
        using (window)
        {
            Called<OreButton>(window, "Create World").PerformClick();
            Application.DoEvents();
            Assert.Equal([SetupState.Done, SetupState.Done, SetupState.Done], All(window).OfType<SetupStep>().Where(s => s.Visible).Select(s => s.State));
            Assert.Equal("Add the world to the list, start it later", Step(window, "Load and start").Summary);
        }
    });

    // ───────────────────────────── Delete World ─────────────────────────────

    private static DeleteWorldFacts Doomed(bool stop = false, bool active = true, IReadOnlyList<string>? successors = null, params DoomedWorld[] worlds) =>
        new("Survival", Color.Aqua, worlds.Length > 0 ? worlds : [new DoomedWorld("Hills", true, 3)], active ? "Hills" : null, successors ?? ["Caves", "Sea"], stop, stop ? ["Alex"] : [], true, true);

    private static DeleteWorldWindow Shown(DeleteWorldFacts facts, Func<DeleteWorldPlan, Task>? run = null)
    {
        var window = new DeleteWorldWindow(facts, SystemIcons.Application) { Run = run ?? (_ => Task.CompletedTask), Opacity = 0 };
        window.Show();
        Application.DoEvents();
        return window;
    }

    [Fact]
    public void A_world_is_backed_up_and_its_other_backups_are_deleted_unless_chosen_otherwise() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Doomed(stop: true));
        var (delete, sure) = (Called<OreButton>(window, "Delete World"), Called<OreCheckBox>(window, "Confirm Deletion"));
        Assert.False(delete.Enabled);
        Assert.Equal(new DeleteWorldPlan(true, true, "Caves") { SkipBin = true }, window.Plan());
        sure.Checked = true;
        Assert.True(delete.Enabled);
        Assert.True(Called<OreCheckBox>(window, "Delete for good, without the Recycle Bin").Visible); // there to be unticked
        Called<OreCheckBox>(window, "Delete for good, without the Recycle Bin").Checked = false; // something else happens, so it is confirmed again
        Assert.False(delete.Enabled);
        Named<OreComboBox>(window, "World to load").SelectedIndex = 1;
        Assert.Equal(new DeleteWorldPlan(true, true, "Sea"), window.Plan());
        Assert.Equal(["Survival", "Worlds:", "Hills  ·  moved to the Recycle Bin", "Players:", "Alex  ·  disconnected", "New backup:", "made first", "Historical backups:", "moved to the Recycle Bin", "Next world:", "Sea"],
            All(All(window).OfType<DeleteStatus>().Single()).OfType<Label>().Select(l => l.Text).Where(t => t != "Pending"));
    });

    [Fact]
    public void A_world_that_was_never_played_has_nothing_to_back_up() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Doomed(active: false, successors: [], worlds: [new DoomedWorld("A", false, 0), new DoomedWorld("B", false, 0)]));
        Assert.Equal(new DeleteWorldPlan(false, false, null) { SkipBin = true }, window.Plan());
        Assert.Equal(SetupState.Skipped, Step(window, "Backups").State);
        Called<OreCheckBox>(window, "Confirm Deletion").Checked = true;
        Assert.True(Called<OreButton>(window, "Delete 2 Worlds").Enabled);
    });

    [Fact]
    public void Deleting_the_only_world_says_what_the_server_does_next() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Doomed(stop: true, successors: []));
        Assert.Null(window.Plan().Successor);
        Assert.Equal(SetupState.Warning, Step(window, "Next world").State);
    });

    [Fact]
    public void The_next_world_is_only_a_step_if_the_server_runs() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Doomed());
        Assert.Equal(["Stop the server", "Backups", "World files"], All(window).OfType<SetupStep>().Select(s => s.Title));
        Assert.Equal("Caves", window.Plan().Successor); // the server still needs one
    });

    [Fact]
    public void Historical_backups_are_only_said_to_be_deleted_if_they_are() => OreTests.OnUiThread(() =>
    {
        using (var kept = Shown(Doomed()))
        {
            Assert.Equal("A new backup is made first  ·  Historical backups: deleted for good (3)", Step(kept, "Backups").Summary);
            Assert.True(kept.Plan().Backups);
            Called<OreCheckBox>(kept, "Delete for good, without the Recycle Bin").Checked = false;
            Assert.Equal("A new backup is made first  ·  Historical backups: moved to the Recycle Bin (3)", Step(kept, "Backups").Summary);
            Called<OreCheckBox>(kept, "Delete historical backups").Checked = false;
            Assert.Equal("A new backup is made first  ·  Historical backups: kept (3)", Step(kept, "Backups").Summary);
            Assert.False(kept.Plan().Backups);
        }
        using var none = Shown(Doomed(worlds: [new DoomedWorld("Hills", true, 0)]));
        var choice = Called<OreCheckBox>(none, "Delete historical backups");
        Assert.False(choice.Enabled);
        choice.Checked = true; // even then
        Assert.Equal("A new backup is made first", Step(none, "Backups").Summary);
        Assert.False(none.Plan().Backups);
        Assert.DoesNotContain(All(none).OfType<Label>(), l => l.Visible && l.Text.Contains("Historical"));
    });

    [Fact]
    public void Both_choices_about_backups_are_one_step_at_work_too() => OreTests.OnUiThread(() =>
    {
        DeleteWorldWindow window = null!;
        var seen = new List<SetupState>();
        window = Shown(Doomed(), _ =>
        {
            var step = Step(window, "Backups");
            window.Begin(DeleteWorldStage.BackUp);
            window.End(DeleteWorldStage.BackUp);
            seen.Add(step.State); // ticked while the world files are deleted
            window.Begin(DeleteWorldStage.Files);
            window.End(DeleteWorldStage.Files);
            window.Begin(DeleteWorldStage.Backups);
            seen.Add(step.State);
            window.End(DeleteWorldStage.Backups);
            seen.Add(step.State);
            window.Succeed("Deleted", "");
            return Task.CompletedTask;
        });
        using (window)
        {
            Called<OreCheckBox>(window, "Delete historical backups").Checked = true;
            Called<OreCheckBox>(window, "Confirm Deletion").Checked = true;
            Called<OreButton>(window, "Delete World").PerformClick();
            Application.DoEvents();
            Assert.Equal([SetupState.Done, SetupState.Working, SetupState.Done], seen);
        }
    });
}
