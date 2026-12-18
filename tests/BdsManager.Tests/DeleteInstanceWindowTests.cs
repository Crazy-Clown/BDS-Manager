using System.Drawing;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

[Collection("Language")]
public sealed class DeleteInstanceWindowTests : IDisposable
{
    public DeleteInstanceWindowTests() => Lang.Use(Lang.English);

    private readonly string _root = Directory.CreateTempSubdirectory("bds-delete-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private DeleteInstanceFacts Facts(bool running = false, bool missing = false, bool deletable = true, bool backups = true, bool bin = true, FirewallRemoval? rules = null) =>
        new("Survival", Path.Combine(_root, "Survival"), true, running, running ? ["Alex", "Steve"] : [], missing, deletable, ["Hills", "Caves"], [], null, bin,
            backups ? Path.Combine(_root, "world_backups", "Survival") : null, backups ? ["Hills"] : [], true, Path.Combine(_root, "logs", "archive", "Survival"), false, Color.Aqua,
            () => Task.FromResult(rules ?? new FirewallRemoval(["TCP rule", "UDP rule"], [@"C:\x\bedrock_server.exe"])));

    private static DeleteInstanceWindow Shown(DeleteInstanceFacts facts, Func<DeletePlan, Task>? run = null, Action<string, string>? done = null)
    {
        var window = new DeleteInstanceWindow(facts, SystemIcons.Application) { Run = run ?? (_ => Task.CompletedTask), Done = done, Opacity = 0 };
        window.Show();
        Application.DoEvents();
        return window;
    }

    private static IEnumerable<Control> All(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));
    private static OreButton Button(Control window, string text) => All(window).OfType<OreButton>().First(b => b.Text == text);
    private static OreCheckBox Box(Control window, string text) => All(window).OfType<OreCheckBox>().First(b => b.Text == text);
    private static OreRadioButton Option(Control window, string text) => All(window).OfType<OreRadioButton>().First(b => b.Text == text);
    private static SetupStep Step(Control window, string title) => All(window).OfType<SetupStep>().First(s => s.Title == title);
    private const string Sure = "Confirm Deletion";

    [Fact]
    public void Without_the_Windows_Firewall_there_is_no_step_for_it_and_no_rules_are_removed() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts() with { FirewallOff = true, Rules = () => throw new InvalidOperationException("The rules are not looked for.") });
        Assert.DoesNotContain(All(window).OfType<SetupStep>(), s => s.Title == "Windows Firewall");
        Box(window, Sure).Checked = true;
        Assert.True(Button(window, "Delete Instance").Enabled);
        Assert.Null(window.Plan().Firewall);
    });

    [Fact]
    public void Nothing_is_deleted_before_the_tick_and_backups_are_kept_at_first() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts(running: true));
        Assert.Contains("Alex, Steve", Step(window, "Stop the server").Summary);
        Assert.False(Button(window, "Delete Instance").Enabled);
        Box(window, Sure).Checked = true;
        Assert.True(Button(window, "Delete Instance").Enabled);
        var plan = window.Plan();
        Assert.Equal((true, 2, false, LogsPlan.Delete, true), (plan.Files, plan.Firewall!.Names.Count, plan.Backups, plan.Logs, plan.SkipBin)); // its log lines go with it, and nothing goes to the Recycle Bin

        Box(window, "Delete its backups too").Checked = true; // more is deleted now, so it has to be ticked again
        Assert.False(Button(window, "Delete Instance").Enabled);
        Assert.True(window.Plan().Backups);
        Assert.Contains("deleted for good", All(All(window).OfType<DeleteStatus>().Single()).OfType<Label>().Select(l => l.Text));
        Box(window, "Delete for good, without the Recycle Bin").Checked = false; // the Recycle Bin after all
        Assert.False(window.Plan().SkipBin);
        Assert.Equal(["Survival", "Server:", "moved to the Recycle Bin", "Worlds:", "Hills, Caves  ·  moved to the Recycle Bin", "Players:", "Alex, Steve  ·  disconnected",
            "Backups:", "moved to the Recycle Bin", "Logs:", "deleted for good"], All(All(window).OfType<DeleteStatus>().Single()).OfType<Label>().Select(l => l.Text).Where(t => t != "Pending"));
    });

    [Fact]
    public void Without_the_files_it_is_only_taken_off_the_list() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts());
        Box(window, "Delete the server's files and worlds").Checked = false;
        Assert.True(Button(window, "Remove from List").Enabled); // nothing is lost, so there is nothing to tick
        Assert.Equal(new DeletePlan(false, null, false, LogsPlan.Keep) { SkipBin = true }, window.Plan());
        Option(window, "Delete them").Checked = true;
        Assert.False(Button(window, "Remove from List").Enabled);
        Assert.Equal(LogsPlan.Delete, window.Plan().Logs);
    });

    [Fact]
    public void Disconnecting_players_has_to_be_confirmed_even_if_nothing_is_deleted() => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts(running: true));
        Box(window, "Delete the server's files and worlds").Checked = false;
        Assert.False(Button(window, "Remove from List").Enabled);
        Assert.Contains(All(window).OfType<Label>(), l => l.Text == "Hills, Caves  ·  kept");
        Box(window, "Confirm Removal").Checked = true;
        Assert.True(Button(window, "Remove from List").Enabled);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Files_that_cannot_be_deleted_are_kept(bool missing, bool deletable) => OreTests.OnUiThread(() =>
    {
        using var window = Shown(Facts(missing: missing, deletable: deletable, backups: false, rules: new FirewallRemoval([], [])));
        Assert.Equal(SetupState.Skipped, Step(window, "Server files and worlds").State);
        Assert.Equal("It has no rules.", Step(window, "Windows Firewall").Summary);
        Assert.Equal("It has no backups.", Step(window, "Backups").Summary);
        Assert.Equal(new DeletePlan(false, null, false, LogsPlan.Keep) { SkipBin = true }, window.Plan());
        Assert.True(Button(window, "Remove from List").Enabled);
    });

    [Fact]
    public void The_window_stays_while_it_works_then_says_how_it_ended_and_closes() => OreTests.OnUiThread(() =>
    {
        var done = new TaskCompletionSource();
        var said = new List<(string, string, bool)>();
        DeleteInstanceWindow window = null!;
        using var shown = window = Shown(Facts(), _ => done.Task, (heading, text) => said.Add((heading, text, window.Visible)));
        Box(window, Sure).Checked = true;
        Button(window, "Delete Instance").PerformClick();
        Assert.True(window.Working);
        window.Close();
        Assert.True(window.Visible);
        var bar = All(window).OfType<SetupProgress>().Single();
        window.Begin(DeleteStage.Server, "");
        Assert.Equal((0, "Step 1 of 6: Stop the server"), (bar.Percent, bar.AccessibleName));
        window.End(DeleteStage.Server, "");
        window.End(DeleteStage.Files, "", SetupState.Skipped);
        Assert.Equal(33, bar.Percent);
        window.Warn(DeleteStage.Firewall, "Its rules were not removed", "They are still there.");
        window.Succeed("Done.");
        Assert.Equal((100, true), (bar.Percent, bar.Visible));
        Assert.Empty(said); // not before everything else is done too
        done.SetResult();
        Application.DoEvents();
        // One message says how it ended, over the window, which closes with it.
        Assert.Equal([("Instance Deleted", "Instance Survival has been successfully deleted.\n\nThey are still there.", true)], said);
        Assert.False(window.Visible);
    });

    [Fact]
    public void Only_the_rules_of_the_deleted_instance_are_removed()
    {
        static FirewallRuleInfo Rule(string name, string program, string? group = FirewallRules.GroupName) => new(name, group, true, true, true, "TCP", "19132", program);
        const string exe = @"C:\A\bedrock_server.exe", other = @"C:\B\bedrock_server.exe", before = @"C:\Old\bedrock_server.exe";
        var found = FirewallRules.ToRemove(
        [
            Rule(FirewallRules.TcpRuleName("A"), exe), Rule(FirewallRules.UdpRuleName("A"), before), Rule("Called otherwise", exe.ToUpperInvariant()),
            Rule(FirewallRules.TcpRuleName("B"), other), Rule(FirewallRules.UdpRuleName("A"), other), Rule("Made by Windows", exe, null),
        ], "A", exe, [other]);
        Assert.Equal([FirewallRules.TcpRuleName("A"), FirewallRules.UdpRuleName("A"), "Called otherwise"], found.Names);
        Assert.Equal([exe, before], found.Programs);
    }

    // ───────────────────────────── Logs ─────────────────────────────

    private static readonly string[] Day1 =
    [
        "[10:00:00] BDS Manager 4.1.0 started.",
        "[Survival] [10:00:01] Backup strategy chosen.",
        "[Survival] [10:00:02] Server started (process 1, instance \"Survival\").",
        "[Survival] [2026-12-01 10:00:03:000 INFO] Level Name: Hills: part 1",
        "[Beta] [10:00:04] Server started (process 2, instance \"Beta\").",
        "[Survival] [10:00:05] A message",
        "of two lines",
        "[Survival 2] [10:00:06] Another instance.",
    ];
    private static readonly string[] Day2 = ["[Survival] [2026-12-02 00:00:01:000 INFO] Running", "[Survival] [00:10:00] Server stopped (exit code 0).", "[Survival] [00:10:01] Idle."];

    [Fact]
    public void Log_lines_are_archived_by_world_and_the_others_stay()
    {
        var logs = Path.Combine(_root, "logs");
        Directory.CreateDirectory(logs);
        using var log = new ActivityLog(logs, () => new DateTime(2026, 12, 2, 12, 0, 0));
        File.WriteAllLines(log.PathFor(new DateTime(2026, 12, 1)), Day1);
        foreach (var line in Day2) log.Write(line); // open, as BDS Manager writes to it
        var archive = InstanceLogs.ArchiveFor(logs, "Survival");
        Assert.Equal(Path.Combine(logs, "archive", "Survival"), archive);

        Assert.Equal(8, InstanceLogs.Take(log, "Survival", only: false, archive));
        Assert.Equal([Day1[0], Day1[4], Day1[7]], File.ReadAllLines(log.PathFor(new DateTime(2026, 12, 1))));
        Assert.False(File.Exists(log.TodayPath)); // nothing was left in it
        Assert.Equal(["[10:00:01] Backup strategy chosen."], File.ReadAllLines(Path.Combine(archive, "2026-12-01.log")));
        Assert.Equal(["[10:00:02] Server started (process 1, instance \"Survival\").", "[2026-12-01 10:00:03:000 INFO] Level Name: Hills: part 1", "[10:00:05] A message", "of two lines"],
            File.ReadAllLines(Path.Combine(archive, "Hills_ part 1", "2026-12-01.log")));
        Assert.Equal(["[2026-12-02 00:00:01:000 INFO] Running", "[00:10:00] Server stopped (exit code 0)."], File.ReadAllLines(Path.Combine(archive, "Hills_ part 1", "2026-12-02.log")));
        Assert.Equal(["[00:10:01] Idle."], File.ReadAllLines(Path.Combine(archive, "2026-12-02.log")));

        log.Write("[12:00:00] Written afterwards");
        Assert.Equal(["[12:00:00] Written afterwards"], LogFiles.Read(log.TodayPath));
        Assert.Equal([("Survival", null), ("Survival", "Hills_ part 1")], InstanceLogs.Archives(logs).Select(a => (a.Instance, a.World)));
        Assert.Equal(Path.Combine(logs, "archive", "Survival (2)"), InstanceLogs.ArchiveFor(logs, "Survival"));
    }

    [Fact]
    public void Of_the_only_instance_the_lines_without_a_name_count_too()
    {
        var (own, others) = InstanceLogs.Split(["[10:00:00] BDS Manager 4.1.0 started.", "NO LOG FILE! - setting up", "[Beta] [10:00:04] Of one deleted before."], "Survival", only: true);
        Assert.Equal((2, 1), (own.Count, others.Count));
    }

    [Fact]
    public void Deleted_log_lines_are_not_archived()
    {
        var logs = Path.Combine(_root, "logs");
        Directory.CreateDirectory(logs);
        using var log = new ActivityLog(logs, () => new DateTime(2026, 12, 2, 12, 0, 0));
        File.WriteAllLines(log.PathFor(new DateTime(2026, 12, 1)), Day1);
        Assert.Equal(5, InstanceLogs.Take(log, "Survival", only: false, null));
        Assert.Empty(InstanceLogs.Archives(logs));
    }

    [Fact]
    public void The_log_filters_know_whose_lines_are_whose_with_several_instances()
    {
        Assert.Equal([Day1[0], Day1[1], Day1[2], Day1[4], Day1[5], Day1[7]], LogFiles.Filter(Day1, LogFilter.Manager, ""));
        Assert.Equal([Day1[3], Day1[6]], LogFiles.Filter(Day1, LogFilter.Server, ""));
    }
}
