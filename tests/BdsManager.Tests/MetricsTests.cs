using System.Drawing;
using Xunit;

namespace BdsManager.Tests;

public class MetricsTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 20, 0, 0);

    private static MetricSample At(double secondsAgo, double? cpu, double? players = null) => new(Now.AddSeconds(-secondsAgo), cpu, null, players, null);

    [Fact]
    public void Keeps_the_last_ten_minutes()
    {
        var history = new MetricHistory();
        for (var s = 1200; s >= 0; s -= 2) history.Add(At(s, s));
        Assert.Equal(301, history.Samples.Count);
        Assert.Equal(0, history.Latest!.ServerCpu);
        history.Add(new(Now.AddHours(-1), 5, null, null, null)); // the clock was set back
        Assert.Single(history.Samples);
    }

    [Fact]
    public void Columns_show_the_highest_value_and_leave_unknown_times_empty()
    {
        var history = new MetricHistory();
        history.Add(At(590, 10));
        history.Add(At(550, 30));
        history.Add(At(310, null)); // the server was stopped
        history.Add(At(10, 7));
        var columns = history.Columns(10, Now, s => s.ServerCpu, TimeSpan.FromSeconds(2));
        Assert.Equal([30, null, null, null, null, null, null, null, null, 7], columns);
        Assert.Empty(history.Columns(0, Now, s => s.ServerCpu, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void A_wide_graph_has_no_holes_between_samples()
    {
        var history = new MetricHistory();
        for (var s = 600; s >= 0; s -= 2) history.Add(At(s, 5));
        Assert.DoesNotContain(null, history.Columns(900, Now, s => s.ServerCpu, TimeSpan.FromSeconds(3)));
    }

    [Theory]
    [InlineData(0, 10, 10)]
    [InlineData(10, 10, 10)]
    [InlineData(11, 10, 20)]
    [InlineData(230, 10, 250)]
    [InlineData(251, 10, 500)]
    [InlineData(5001, 10, 10000)]
    public void The_top_of_a_graph_is_a_round_number(double highest, double least, double top) => Assert.Equal(top, MetricHistory.NiceTop(highest, least));

    [Fact]
    public void The_share_is_of_all_processors()
    {
        Assert.Equal(25, MetricReader.Share(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), 4));
        Assert.Equal(0, MetricReader.Share(TimeSpan.FromSeconds(1), TimeSpan.Zero, 4));
    }

    [Fact]
    public void Reads_a_process_and_the_PC()
    {
        var reader = new MetricReader();
        Assert.Null(reader.Server(Environment.ProcessId).Cpu); // needs two readings
        Assert.Null(reader.Pc());
        var until = DateTime.Now.AddMilliseconds(200);
        while (DateTime.Now < until) { }
        var (cpu, memory) = reader.Server(Environment.ProcessId);
        Assert.InRange(cpu!.Value, 0.1, 100);
        Assert.True(memory > 1 << 20);
        Assert.InRange(reader.Pc()!.Value, 0, 100);
        Assert.Equal(default, reader.Server(null));
        Assert.Equal(default, reader.Server(int.MaxValue)); // gone
    }

    [Fact]
    public void Storage_counts_each_file_once()
    {
        var folder = Directory.CreateTempSubdirectory("bds-metrics-").FullName;
        try
        {
            void Put(string name, int size)
            {
                var path = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, new byte[size]);
            }
            Put(@"server\bedrock_server.exe", 100);
            Put(@"server\worlds\A\db\1.ldb", 2000);
            Put(@"server\world_backups\A\1.zip", 300);
            var use = StorageUse.Read(Path.Combine(folder, "server"), Path.Combine(folder, "server", "world_backups"))!;
            Assert.Equal((2000, 300, 100, 2400), (use.Worlds, use.Backups, use.Server, use.Total));
            Assert.True(use.DriveSize > use.DriveFree && use.DriveFree > 0);
            Assert.Equal(0, StorageUse.Read(Path.Combine(folder, "server"), null)!.Backups);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_cards_are_drawn_with_and_without_data_and_wrap_in_a_narrow_window()
    {
        var history = new MetricHistory();
        using var panel = new MetricsPanel(history, TimeSpan.FromSeconds(2));
        Assert.True(panel.GetPreferredSize(new Size(500, 0)).Height > panel.GetPreferredSize(new Size(1200, 0)).Height);
        using var one = new MetricsPanel(history, TimeSpan.FromSeconds(2)) { WholePc = false, Dock = System.Windows.Forms.DockStyle.None };
        foreach (var width in new[] { 60, 500, 1200 })
        {
            panel.Dock = System.Windows.Forms.DockStyle.None;
            panel.Size = new Size(width, 400);
            using var picture = new Bitmap(width, 400);
            panel.DrawToBitmap(picture, new Rectangle(0, 0, width, 400));
            history.Add(new(DateTime.Now, 12, 5e8, 3, 40));
            one.Size = panel.Size;
            foreach (var each in new[] { panel, one })
            {
                each.Show(true, 10, new StorageUse(5, 0, 1_000_000_000, 10, 100, "C:"));
                each.DrawToBitmap(picture, new Rectangle(0, 0, width, 400));
            }
        }
    }

    [Fact]
    public void A_paused_card_stays_paused_and_says_when_that_changes() => OreTests.OnUiThread(() =>
    {
        var history = new MetricHistory();
        history.Add(new(DateTime.Now, 12, 5e8, 3, 40));
        using var panel = new MetricsPanel(history, TimeSpan.FromSeconds(2), [MetricsPanel.Storage, "gone"]) { Dock = System.Windows.Forms.DockStyle.None, Size = new Size(1200, 400) };
        Assert.Equal([MetricsPanel.Storage], panel.Paused);
        var changes = 0;
        panel.PauseChanged += (_, _) => changes++;
        var buttons = panel.Controls.OfType<System.Windows.Forms.Button>().Where(b => b is not OreButton).ToList();
        Assert.Equal(4, buttons.Count);
        using var picture = new Bitmap(1200, 400);
        Assert.True(buttons[0].Left > 0 && buttons[0].Right < buttons[1].Left);

        static void Click(System.Windows.Forms.Button button) =>
            typeof(System.Windows.Forms.Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(button, [EventArgs.Empty]);
        Click(buttons[0]);
        Assert.Equal([MetricsPanel.Cpu, MetricsPanel.Storage], panel.Paused);
        panel.DrawToBitmap(picture, new Rectangle(0, 0, 1200, 400));
        Click(buttons[3]);
        Click(buttons[0]);
        Assert.Empty(panel.Paused);
        Assert.Equal(3, changes);
        panel.DrawToBitmap(picture, new Rectangle(0, 0, 1200, 400));
    });

    [Fact]
    public void The_cards_of_a_stopped_server_are_paused_and_go_on_when_it_runs() => OreTests.OnUiThread(() =>
    {
        using var panel = new MetricsPanel(new MetricHistory(), TimeSpan.FromSeconds(2), [MetricsPanel.Storage], "Survival");
        panel.Show(false, null, null);
        Assert.All(MetricsPanel.Cards, c => Assert.True(panel.IsPaused(c)));
        Assert.Equal([MetricsPanel.Storage], panel.Paused); // the choice of the user stays
        panel.Show(true, 10, null);
        Assert.False(panel.IsPaused(MetricsPanel.Cpu));
        Assert.True(panel.IsPaused(MetricsPanel.Storage));
        panel.SetAllPaused(true);
        Assert.Equal(4, panel.Paused.Count());
    });

    [Fact]
    public void Metrics_are_off_and_instances_paused_at_first()
    {
        var settings = new AppSettings();
        Assert.False(settings.MetricsOn);
        Assert.Empty(settings.FollowedMetrics);
    }
}
