using System.IO.Compression;
using BdsManager;

namespace BdsManager.Tests;

public sealed class SettingsResetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bds-reset-").FullName;
    private string Server => Path.Combine(_root, "server");
    private string Work => Path.Combine(_root, "work");
    private string Backup => Path.Combine(Work, "backups", "x-reset-settings");

    public SettingsResetTests()
    {
        Directory.CreateDirectory(Server);
        Write("server.properties", "gamemode=creative\nlevel-name=Island\nlevel-seed=42\nserver-port=19140\nserver-public-ip=203.0.113.10\nmax-players=99\n");
        Write("permissions.json", "my permissions");
        Write("allowlist.json", "my allowlist");
        Write("packetlimitconfig.json", "my limits");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(Server, name), text);
    private string Read(string name) => File.ReadAllText(Path.Combine(Server, name));

    private string Package(string limits = "limits v1", bool withPermissions = true)
    {
        var path = Path.Combine(_root, $"{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        Add("bedrock_server.exe", "exe");
        Add("server.properties", "# Mode\ngamemode=survival\nlevel-name=Bedrock level\nlevel-seed=\nserver-port=19132\n# server-public-ip=\nmax-players=10\n");
        if (withPermissions) Add("permissions.json", "[]");
        Add("allowlist.json", "[]");
        Add("packetlimitconfig.json", limits);
        return path;
    }

    [Fact]
    public void Server_settings_go_back_but_the_world_and_the_address_stay()
    {
        SettingsReset.Reset(Package(), Server, ["server.properties"], Work, Backup);

        Assert.Equal("# Mode\ngamemode=survival\nlevel-name=Island\nlevel-seed=42\nserver-port=19140\nserver-public-ip=203.0.113.10\nmax-players=10\n",
            Read("server.properties"));
        Assert.Contains("max-players=99", File.ReadAllText(Path.Combine(Backup, "server.properties")));
        Assert.Equal("my permissions", Read("permissions.json")); // not chosen
    }

    [Fact]
    public void Only_the_chosen_files_are_replaced_after_a_copy_is_made()
    {
        SettingsReset.Reset(Package(), Server, ["allowlist.json"], Work, Backup);

        Assert.Equal("[]", Read("allowlist.json"));
        Assert.Equal("my allowlist", File.ReadAllText(Path.Combine(Backup, "allowlist.json")));
        Assert.Equal("my limits", Read("packetlimitconfig.json"));
        Assert.Single(Directory.GetFiles(Backup));
    }

    [Fact]
    public void If_one_file_cant_be_written_all_are_put_back()
    {
        using (new FileStream(Path.Combine(Server, "permissions.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => SettingsReset.Reset(Package(), Server, ["server.properties", "allowlist.json", "permissions.json"], Work, Backup));
            Assert.True(error is IOException or UnauthorizedAccessException, $"{error}");
        }
        Assert.Contains("max-players=99", Read("server.properties"));
        Assert.Equal("my allowlist", Read("allowlist.json"));
        Assert.Equal("my permissions", Read("permissions.json"));
        Assert.Empty(Directory.GetFiles(Server, "*.tmp"));
    }

    [Fact]
    public void A_package_without_the_file_changes_nothing()
    {
        Assert.Throws<InvalidDataException>(() =>
            SettingsReset.Reset(Package(withPermissions: false), Server, ["allowlist.json", "permissions.json"], Work, Backup));
        Assert.Equal("my allowlist", Read("allowlist.json"));
        Assert.Throws<ArgumentException>(() => SettingsReset.Reset(Package(), Server, ["bedrock_server.exe"], Work, Backup));
    }

    [Fact]
    public void A_list_that_was_reset_follows_later_updates_again()
    {
        SettingsReset.Reset(Package("limits v1"), Server, ["packetlimitconfig.json"], Work, Backup);
        ServerInstaller.Install(Package("limits v2"), Server, Work);
        Assert.Equal("limits v2", Read("packetlimitconfig.json"));
        Assert.Equal("my allowlist", Read("allowlist.json"));
    }

    [Fact]
    public void Nothing_is_ticked_when_the_window_opens() => OreTests.OnUiThread(() =>
    {
        using var dialog = new ResetSettingsDialog(System.Drawing.SystemIcons.Application);
        Assert.Empty(dialog.Files);
    });
}
