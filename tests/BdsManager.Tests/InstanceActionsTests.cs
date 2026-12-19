using System.Drawing;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>Renaming and duplicating instances, and the windows for it.</summary>
[Collection("Language")]
public sealed class InstanceActionsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bds-actions-").FullName;

    public InstanceActionsTests() => Lang.Use(Lang.English);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Data => Path.Combine(_root, "Data");
    private SettingsStore Store => new(Data);

    private string Server(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, "worlds", "World", "db"));
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        File.WriteAllText(Path.Combine(folder, "bedrock_server.exe"), "program");
        File.WriteAllText(Path.Combine(folder, "server.properties"), "level-name=World");
        File.WriteAllText(Path.Combine(folder, "worlds", "World", "db", "1.ldb"), "blocks");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "server.properties"), new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        return folder;
    }

    // ───────────────────────────── Renaming ─────────────────────────────

    [Theory]
    [InlineData("Creative")]
    [InlineData("survival")] // only its capitals
    public void Renaming_keeps_the_settings_the_folder_and_the_backups(string name)
    {
        var settings = new AppSettings { Instances = [] };
        var instance = Store.Open(settings, Server("Survival"))!;
        settings.BackupsToKeep = 7;
        Store.Save(settings);
        File.WriteAllText(Path.Combine(Store.FolderOf(instance), "something"), "kept");
        var (folder, backups) = (instance.Folder, instance.BackupFolder);

        Store.Rename(settings, instance, name);

        settings = Store.Load();
        Assert.Equal(name, settings.CurrentInstance!.Name);
        Assert.Equal((folder, backups), (settings.CurrentInstance.Folder, settings.CurrentInstance.BackupFolder));
        Assert.Equal(7, settings.BackupsToKeep);
        Assert.Equal(name, Assert.Single(Directory.GetDirectories(Path.Combine(Data, "instances")).Select(Path.GetFileName)));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(Store.FolderOf(settings.CurrentInstance), "something")));
    }

    [Fact]
    public void Settings_left_under_the_new_name_are_put_aside()
    {
        var settings = new AppSettings { Instances = [] };
        var instance = Store.Open(settings, Server("A"))!;
        var left = Path.Combine(Data, "instances", "B");
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "settings.json"), "{\"BackupsToKeep\": 99}");
        Store.Rename(settings, instance, "B");
        Assert.Equal(24, Store.Load().BackupsToKeep);
        Assert.Contains("99", File.ReadAllText(Path.Combine(Data, "instances", "B (old)", "settings.json")));
    }

    [Fact]
    public void Visits_go_on_after_the_instance_was_renamed()
    {
        var (old, renamed) = (Path.Combine(_root, "old"), Path.Combine(_root, "new"));
        Directory.CreateDirectory(old);
        var now = DateTime.UtcNow;
        var history = new PlayerHistory(old, now, 0);
        history.Joined("1", "Steve", "World", now);
        Directory.Move(old, renamed);
        history.MovedTo(renamed);
        history.Left("1", now.AddMinutes(5));
        Assert.Null(history.Problem);
        Assert.False(Directory.Exists(old));
        Assert.Equal(TimeSpan.FromMinutes(5), Assert.Single(new PlayerHistory(renamed, now, 0).Visits).Length(now));
    }

    [Fact]
    public void A_new_name_has_to_be_free_and_fit_for_a_folder()
    {
        List<Instance> all = [];
        var a = Instances.Add(all, Server("A"));
        Instances.Add(all, Server("B"));
        Assert.Null(Instances.NameProblem(all, "a", a));
        Assert.Null(Instances.NameProblem(all, "C", a));
        foreach (var name in new[] { "", "b", "x/y", "CON", ".hidden", "dot." }) Assert.NotNull(Instances.NameProblem(all, name, a));
    }

    // ───────────────────────────── Duplicating ─────────────────────────────

    [Fact]
    public void A_copy_has_the_same_settings_under_its_own_folder()
    {
        var a = Server("A");
        var settings = new AppSettings { Instances = [], PreviewServers = [a] };
        var source = Store.Open(settings, a)!;
        settings.BackupsToKeep = 7;
        settings.LastBackup = DateTime.Now;
        settings.BackupLocation = Path.Combine(a, "my backups");
        settings.Discord.Public.ProtectedAddress = "secret";
        settings.WorldSettings[Path.Combine(a, "worlds", "World")] = new() { ["gamemode"] = "creative" };
        var hashes = FileHashStore.Load(Store.FolderOf(source), a);
        hashes.RecordDefault("server.properties", "AB");
        hashes.Save();

        var b = Server("B");
        var copy = Store.Duplicate(settings, source, b, "Copy of it");

        Assert.Equal(source, settings.CurrentInstance); // the copy isn't opened
        settings = Store.Load();
        Assert.Equal(2, settings.Instances!.Count);
        Assert.Contains(b, settings.PreviewServers);
        Assert.NotEqual(source.BackupFolder, copy.BackupFolder);
        Assert.Contains("AB", Assert.Single(FileHashStore.Load(Store.FolderOf(copy), b).Defaults).Value);
        Store.Open(settings, b);
        Assert.Equal("Copy of it", settings.CurrentInstance!.Name);
        Assert.Equal(7, settings.BackupsToKeep);
        Assert.Equal(Path.Combine(b, "worlds", "World"), Assert.Single(settings.WorldSettings).Key);
        Assert.Null(settings.LastBackup);
        Assert.Null(settings.BackupLocation);
        Assert.True(string.IsNullOrEmpty(settings.Discord.Public.ProtectedAddress));
        Store.Open(settings, a);
        Assert.Equal("secret", settings.Discord.Public.ProtectedAddress);
        Assert.Equal(Path.Combine(a, "worlds", "World"), Assert.Single(settings.WorldSettings).Key);
    }

    [Fact]
    public void Everything_of_the_server_is_copied_and_the_program_last()
    {
        var a = Server("A");
        var plan = InstanceCopy.PlanFor(a, [a]);
        Assert.Equal("bedrock_server.exe", plan.Files[^1].Path);
        Assert.Equal("program".Length + "level-name=World".Length + "blocks".Length, plan.Size);
        var b = Path.Combine(_root, "B");
        InstanceCopy.Copy(plan, b, null, CancellationToken.None);
        Assert.Equal("blocks", File.ReadAllText(Path.Combine(b, "worlds", "World", "db", "1.ldb")));
        Assert.True(Directory.Exists(Path.Combine(b, "empty")));
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5), File.GetLastWriteTimeUtc(Path.Combine(b, "server.properties")));

        // Nothing is ever replaced.
        Assert.Throws<IOException>(() => InstanceCopy.Copy(plan, b, null, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(b, "bedrock_server.exe")));
    }

    [Fact]
    public void Only_what_belongs_to_the_server_is_copied()
    {
        var a = Server("A");
        Directory.CreateDirectory(Path.Combine(a, "world_backups", "A"));
        File.WriteAllText(Path.Combine(a, "world_backups", "A", "big.zip"), "x");
        var plan = InstanceCopy.PlanFor(a, Instances.ToDelete(a, [Path.Combine(a, "world_backups")])!);
        Assert.DoesNotContain(plan.Files, f => f.Path.Contains("world_backups"));
        Assert.Equal(3, plan.Files.Count);
    }

    private sealed class Reports(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => report(value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cancelling_leaves_nothing_behind(bool folderWasThere)
    {
        var a = Server("A");
        var b = Path.Combine(_root, "B");
        if (folderWasThere) Directory.CreateDirectory(b);
        using var cancel = new CancellationTokenSource();
        var reports = new Reports(p => { if (p.Done > 0) cancel.Cancel(); });
        Assert.ThrowsAny<OperationCanceledException>(() => InstanceCopy.Copy(InstanceCopy.PlanFor(a, [a]), b, reports, cancel.Token));
        Assert.Equal(folderWasThere, Directory.Exists(b));
        if (folderWasThere) Assert.Empty(Directory.GetFileSystemEntries(b));
    }

    [Fact]
    public void A_file_in_use_stops_the_copy_and_leaves_nothing_behind()
    {
        var a = Server("A");
        using (new FileStream(Path.Combine(a, "worlds", "World", "db", "1.ldb"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => InstanceCopy.Copy(InstanceCopy.PlanFor(a, [a]), Path.Combine(_root, "B"), null, CancellationToken.None));
        Assert.False(Directory.Exists(Path.Combine(_root, "B")));
    }

    [Fact]
    public void Copies_get_a_free_name()
    {
        List<Instance> all = [];
        Instances.Add(all, Server("A"));
        Assert.Equal("A - Copy", Instances.SuggestCopyName(all, "A", _root));
        Instances.Add(all, Server("A - Copy"));
        Assert.Equal("A - Copy (2)", Instances.SuggestCopyName(all, "A", _root));
    }

    // ───────────────────────────── The windows ─────────────────────────────

    private static IEnumerable<Control> All(Control of) => of.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_windows_show_the_size_and_only_Manage_renames_and_duplicates(bool manage) => OreTests.OnUiThread(() =>
    {
        var row = new InstanceRow("A", Server("A"), false, "1.0", DateTime.Now);
        var sizes = new Dictionary<string, long> { [row.Folder] = 3L << 30 };
        using var window = new InstancesDialog([row], manage, _root, SystemIcons.Application, null, sizes);
        var list = All(window).OfType<ListView>().Single();
        var column = list.Columns.Cast<ColumnHeader>().Single(c => c.Text == "Size");
        Assert.Equal(SystemSummary.FormatBytes(3L << 30), list.Items[0].SubItems[column.Index].Text);
        Assert.Equal(manage, All(window).Any(c => c.Text == "Rename…"));
        Assert.Equal(manage, All(window).Any(c => c.Text == "Duplicate…"));
        var menu = list.ContextMenuStrip!.Items.Cast<ToolStripItem>().Select(i => i.Text).ToList();
        Assert.Contains("Rename…", menu);
        Assert.Equal(["New Instance…", "Open Instance…"], menu.TakeLast(2)); // the two for the empty area
    });

    [Fact]
    public void The_duplicate_window_asks_for_a_name_and_a_place_but_not_for_a_version() => OreTests.OnUiThread(() =>
    {
        List<Instance> all = [];
        Instances.Add(all, Server("A"));
        using var window = new NewInstanceDialog(all, _root, SystemIcons.Application, null, copy: new CopySource("A", true, _ => 5));
        Assert.Equal("A - Copy", window.InstanceName);
        Assert.Equal(Path.Combine(_root, "A - Copy"), window.Folder);
        Assert.Empty(All(window).OfType<OreRadioButton>());
        Assert.Contains(All(window), c => c.Text.Contains("\"A\" is running"));
    });

    [Fact]
    public void The_arrows_move_the_selected_instance_and_dim_at_the_ends() => OreTests.OnUiThread(() =>
    {
        var rows = new[] { "A", "B", "C" }.Select(n => new InstanceRow(n, Server(n), false, "1.0", DateTime.Now)).ToList();
        using var window = new InstancesDialog(rows, true, _root, SystemIcons.Application, rows[0].Folder, new Dictionary<string, long>())
        {
            Refreshed = () => [.. rows],
            MoveRow = (row, by) => { var at = rows.IndexOf(row); rows.RemoveAt(at); rows.Insert(at + by, row); },
        };
        window.Opacity = 0;
        window.Show();
        var list = All(window).OfType<ListView>().Single();
        var sort = All(window).OfType<SortButtons>().Single();
        Assert.Equal("A", list.SelectedItems[0].Text);
        Assert.Equal((false, true), (sort.CanUp, sort.CanDown));

        sort.Press(-1); // dimmed: nothing
        Assert.Equal(["A", "B", "C"], rows.Select(r => r.Name));
        sort.Press(1);
        sort.Press(1);
        Assert.Equal(["B", "C", "A"], rows.Select(r => r.Name));
        Assert.Equal(["B", "C", "A"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
        Assert.Equal("A", list.SelectedItems[0].Text); // still selected, to go on moving it
        Assert.Equal((true, false), (sort.CanUp, sort.CanDown));
    });

    [Fact]
    public void A_long_folder_is_cut_off_with_a_tip_and_makes_no_scroll_bar() => OreTests.OnUiThread(() =>
    {
        using var window = new Form { Opacity = 0, ClientSize = new Size(600, 300) };
        var list = new OreListView { ShortenLast = true, Dock = DockStyle.Fill };
        list.Columns.Add("Name", 100);
        list.Columns.Add("Process Location", 100);
        var folder = @"C:\" + string.Join(@"\", Enumerable.Repeat("a long folder name", 12));
        list.Items.Add(new ListViewItem(["A", folder]));
        window.Controls.Add(list);
        window.Show();
        list.FitColumns();

        Assert.Equal(list.ClientSize.Width, list.Columns.Cast<ColumnHeader>().Sum(c => c.Width)); // exactly as wide as the list
        Assert.Equal(folder, list.CutOffText(list.Items[0], 1)); // the tip has all of it
        Assert.Equal("", list.CutOffText(list.Items[0], 0));     // nothing for a text that fits

        // Under the mouse: the tip for the cut-off folder, none for the name that fits.
        var row = list.Items[0].Bounds;
        Assert.Equal(folder, list.TipAt(new Point(list.ClientSize.Width - 30, row.Top + row.Height / 2)));
        Assert.Equal("", list.TipAt(new Point(list.Columns[0].Width / 2, row.Top + row.Height / 2)));
        Assert.Equal("", list.TipAt(new Point(list.ClientSize.Width - 30, row.Bottom + 40))); // below the rows

        window.ClientSize = new Size(400, 300); // narrower: the folder gives way again
        Assert.Equal(list.ClientSize.Width, list.Columns.Cast<ColumnHeader>().Sum(c => c.Width));
    });

    [Fact]
    public void A_right_click_on_the_empty_area_only_offers_to_get_another_instance() => OreTests.OnUiThread(() =>
    {
        using var window = new InstancesDialog([], true, _root, SystemIcons.Application, null, new Dictionary<string, long>());
        var list = All(window).OfType<ListView>().Single();
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(Control).GetMethod("OnMouseDown", hidden)!.Invoke(list, [new MouseEventArgs(MouseButtons.Right, 1, 5, 5, 0)]);
        typeof(ToolStripDropDown).GetMethod("OnOpening", hidden)!.Invoke(list.ContextMenuStrip, [new System.ComponentModel.CancelEventArgs()]);
        Assert.Equal(["New Instance…", "Open Instance…"], list.ContextMenuStrip!.Items.Cast<ToolStripItem>().Where(i => i.Available).Select(i => i.Text));
    });

    [Fact]
    public void The_new_instance_window_has_Create_on_the_left_and_nothing_to_open_another() => OreTests.OnUiThread(() =>
    {
        using var window = new NewInstanceDialog([], _root, SystemIcons.Application, null);
        var buttons = All(window).OfType<OreButton>().Where(b => b.Text is "Create Instance" or "Cancel").ToDictionary(b => b.Text);
        Assert.Equal(2, buttons.Count);
        Assert.True(buttons["Create Instance"].Left < buttons["Cancel"].Left);
        Assert.DoesNotContain(All(window), c => c.Text.StartsWith("Open"));
    });

    // ───────────────────────────── Kicking ─────────────────────────────

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, null, true)]
    [InlineData(true, false, false)] // the allowlist is off
    [InlineData(false, true, false)]
    public void The_allowlist_switch_shows_only_where_it_does_something(bool onAllowlist, bool? allowlistOn, bool shown) => OreTests.OnUiThread(() =>
    {
        using var window = new KickDialog("Steve", onAllowlist, disallow: false, allowlistOn, offerRemoval: false, icon: null);
        Assert.Equal(shown, All(window).Any(c => c.Text == "Also remove them from the allowlist"));
    });
}
