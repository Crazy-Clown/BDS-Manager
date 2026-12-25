using System.Net;
using System.Security.Cryptography;
using BdsManager;
using Xunit;

namespace BdsManager.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("app-update-").FullName;
    private string Exe => Path.Combine(_dir, "BDS-Manager.exe");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Json(string tag = "v2.4", string name = "BDS-Manager.exe", string? digest = null,
        string url = "https://github.com/Crazy-Clown/BDS-Manager/releases/download/v2.4/BDS-Manager.exe", long size = 5) =>
        "{\"tag_name\":\"" + tag + "\",\"html_url\":\"https://github.com/Crazy-Clown/BDS-Manager/releases/tag/" + tag + "\"," +
        "\"assets\":[{\"name\":\"notes.txt\"},{\"name\":\"" + name + "\",\"size\":" + size + ",\"digest\":\"" +
        (digest ?? "sha256:" + new string('A', 64)) + "\",\"browser_download_url\":\"" + url + "\"}]}";

    [Theory]
    [InlineData("v2.4", "2.4.0")]
    [InlineData("2.4.0+abc123", "2.4.0")]
    [InlineData("V2.2.1", "2.2.1")]
    [InlineData("beta", null)]
    [InlineData(null, null)]
    public void Versions_written_differently_compare_equal(string? text, string? expected) =>
        Assert.Equal(expected, AppUpdate.ParseVersion(text)?.ToString());

    [Fact]
    public void Reads_the_release_and_its_checksum()
    {
        var release = AppUpdate.Parse(Json());
        Assert.Equal(new Version(2, 4, 0), release.Version);
        Assert.Equal("2.4", release.Text);
        Assert.Equal(5, release.Size);
        Assert.Equal(new string('a', 64), release.Sha256);
    }

    [Fact]
    public void Refuses_releases_that_cannot_be_trusted_or_checked()
    {
        foreach (var json in new[]
                 {
                     "not json", "{}", "[]", Json(tag: "latest"), Json(name: "Other.exe"), Json(digest: "md5:123"), Json(digest: ""),
                     Json(url: "https://example.com/Crazy-Clown/BDS-Manager/releases/BDS-Manager.exe"),
                     Json(url: "http://github.com/Crazy-Clown/BDS-Manager/releases/download/v2.4/BDS-Manager.exe"),
                     Json(url: "https://github.com/Someone-Else/BDS-Manager/releases/download/v2.4/BDS-Manager.exe"),
                 })
            Assert.Throws<InvalidDataException>(() => AppUpdate.Parse(json));
    }

    private sealed class Answer(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
    }

    private static AppRelease ReleaseOf(byte[] content) =>
        AppUpdate.Parse(Json(size: content.Length, digest: "sha256:" + Convert.ToHexString(SHA256.HashData(content))));

    [Fact]
    public async Task A_download_that_matches_is_kept_beside_the_exe()
    {
        byte[] content = [1, 2, 3, 4, 5];
        using var http = new HttpClient(new Answer(content));
        var path = await AppUpdate.DownloadAsync(http, ReleaseOf(content), Exe);
        Assert.Equal(Path.Combine(_dir, "BDS-Manager.update.exe"), path);
        Assert.Equal(content, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4, 9 })]    // changed
    [InlineData(new byte[] { 1, 2, 3 })]          // cut short
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6 })] // longer
    public async Task A_download_that_does_not_match_is_refused_and_removed(byte[] received)
    {
        using var http = new HttpClient(new Answer(received));
        await Assert.ThrowsAsync<InvalidDataException>(() => AppUpdate.DownloadAsync(http, ReleaseOf([1, 2, 3, 4, 5]), Exe));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Replaces_the_exe_and_cleans_up_afterwards()
    {
        File.WriteAllText(Exe, "old");
        File.WriteAllText(AppUpdate.WaitingPath(Exe), "new");
        AppUpdate.Replace(Exe, AppUpdate.WaitingPath(Exe));
        Assert.Equal("new", File.ReadAllText(Exe));
        Assert.Equal("old", File.ReadAllText(AppUpdate.PreviousPath(Exe)));

        await AppUpdate.CleanUpAsync(Exe);
        Assert.Equal([Exe], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Puts_the_old_exe_back_if_the_new_one_cannot_be_copied()
    {
        File.WriteAllText(Exe, "old");
        Assert.ThrowsAny<IOException>(() => AppUpdate.Replace(Exe, Path.Combine(_dir, "missing.exe")));
        Assert.Equal("old", File.ReadAllText(Exe));
    }

    [Fact]
    public void Automatic_installs_are_off_and_wait_120_minutes_for_all_instances_alike()
    {
        var settings = new AppSettings();
        Assert.False(settings.AutoInstallAppUpdates);
        Assert.Equal(new DurationSetting(120, DurationUnit.Minutes), settings.AppUpdateQuietTime);
        (settings.AutoInstallAppUpdates, settings.AppUpdateQuietTime) = (true, new(3, DurationUnit.Days));
        var read = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Assert.True(read.AutoInstallAppUpdates);
        Assert.Equal(new DurationSetting(3, DurationUnit.Days), read.AppUpdateQuietTime);
        Assert.Equal(new DurationSetting(90, DurationUnit.Minutes), read.AutoInstallQuietTime); // that of the Bedrock server is its own
        foreach (var name in new[] { nameof(AppSettings.AutoInstallAppUpdates), nameof(AppSettings.AppUpdateQuietTime), nameof(AppSettings.AppUpdateTried) })
            Assert.True(typeof(AppSettings).GetProperty(name)!.IsDefined(typeof(AppWideAttribute), false));
    }

    [Fact]
    public void The_quiet_time_is_that_of_the_server_with_the_latest_player()
    {
        var start = new DateTime(2026, 12, 23, 8, 0, 0);
        var (empty, played) = (new PlayerActivity(start), new PlayerActivity(start));
        Assert.Equal(TimeSpan.FromMinutes(30), MainForm.QuietEverywhere(start, [], start.AddMinutes(30)));
        Assert.Equal(TimeSpan.FromMinutes(30), MainForm.QuietEverywhere(start, [empty, played], start.AddMinutes(30)));
        played.OnLine("Player connected: Alex, xuid: 2535400000000001", start.AddMinutes(40));
        Assert.Equal(TimeSpan.Zero, MainForm.QuietEverywhere(start, [empty, played], start.AddMinutes(300)));
        played.OnLine("Player disconnected: Alex, xuid: 2535400000000001", start.AddMinutes(300));
        Assert.Equal(TimeSpan.FromMinutes(20), MainForm.QuietEverywhere(start, [empty, played], start.AddMinutes(320)));
    }

    private AppUpdateFiles Files => new(Path.Combine(_dir, "updates"));

    private static AppRelease Version(string version, byte[] content) =>
        AppUpdate.Parse(Json(tag: "v" + version, size: content.Length, digest: "sha256:" + Convert.ToHexString(SHA256.HashData(content))));

    private sealed class NoInternet : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new HttpRequestException("no internet");
    }

    [Fact]
    public async Task The_three_newest_versions_are_kept_and_10_is_newer_than_9()
    {
        var files = Files;
        foreach (var version in new[] { "4.10.10", "4.10.8", "4.10.9", "4.11.0" })
        {
            byte[] content = [.. System.Text.Encoding.ASCII.GetBytes(version)];
            using var http = new HttpClient(new Answer(content));
            await files.GetAsync(http, Version(version, content));
        }
        Assert.Equal(["BDS-Manager-4.10.10.exe", "BDS-Manager-4.10.9.exe", "BDS-Manager-4.11.0.exe"],
            Directory.GetFiles(files.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_version_downloaded_ahead_of_time_is_installed_without_the_internet()
    {
        byte[] content = [1, 2, 3, 4, 5];
        using (var http = new HttpClient(new Answer(content))) await Files.GetAsync(http, ReleaseOf(content));
        using var none = new HttpClient(new NoInternet());
        await AppUpdate.PrepareAsync(none, ReleaseOf(content), Exe, Files);
        Assert.Equal(content, File.ReadAllBytes(AppUpdate.WaitingPath(Exe)));
    }

    [Fact]
    public async Task A_kept_version_that_was_changed_is_downloaded_again()
    {
        byte[] content = [1, 2, 3, 4, 5];
        var (files, release) = (Files, ReleaseOf(content));
        Directory.CreateDirectory(files.Folder);
        File.WriteAllBytes(files.PathOf(release), [1, 2, 3, 4, 9]);
        Assert.False(files.Has(release));
        using var http = new HttpClient(new Answer(content));
        await AppUpdate.PrepareAsync(http, release, Exe, files);
        Assert.Equal(content, File.ReadAllBytes(AppUpdate.WaitingPath(Exe)));
        Assert.True(files.Has(release));
    }

    [Fact]
    public async Task Without_a_folder_for_the_kept_versions_the_update_is_downloaded_all_the_same()
    {
        byte[] content = [1, 2, 3, 4, 5];
        File.WriteAllText(Path.Combine(_dir, "updates"), "a file, so there can't be a folder of this name");
        using var http = new HttpClient(new Answer(content));
        await AppUpdate.PrepareAsync(http, ReleaseOf(content), Exe, Files);
        Assert.Equal(content, File.ReadAllBytes(AppUpdate.WaitingPath(Exe)));
    }

    /// <summary>A program that does nothing for a minute, under another name.</summary>
    private static System.Diagnostics.Process Sleeper(string path)
    {
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), path);
        return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
    }

    [Fact]
    public void An_old_version_that_hangs_while_closing_is_ended()
    {
        using var old = Sleeper(Exe);
        var log = new List<string>();
        Assert.True(AppUpdate.WaitUntilClosed(old.Id, Exe, TimeSpan.FromMilliseconds(300), log.Add));
        Assert.True(old.HasExited);
        Assert.Single(log);
        Assert.True(AppUpdate.WaitUntilClosed(old.Id, Exe, TimeSpan.Zero, log.Add)); // closed already
    }

    [Fact]
    public void Another_program_that_got_its_number_is_never_ended()
    {
        using var other = Sleeper(Path.Combine(_dir, "other.exe"));
        try
        {
            Assert.False(AppUpdate.WaitUntilClosed(other.Id, Exe, TimeSpan.FromMilliseconds(300), _ => { }));
            Assert.False(other.HasExited);
        }
        finally
        {
            other.Kill();
            other.WaitForExit();
        }
    }

    [Fact]
    public async Task An_updater_left_running_by_a_stuck_update_does_not_stop_the_next_one()
    {
        using var stuck = Sleeper(AppUpdate.WaitingPath(Exe));
        byte[] content = [1, 2, 3, 4, 5];
        using var http = new HttpClient(new Answer(content));
        await AppUpdate.PrepareAsync(http, ReleaseOf(content), Exe, Files);
        Assert.True(stuck.HasExited);
        Assert.Equal(content, File.ReadAllBytes(AppUpdate.WaitingPath(Exe)));
    }

    [Fact]
    public void The_previous_version_can_be_put_back()
    {
        File.WriteAllText(Exe, "old");
        File.WriteAllText(AppUpdate.WaitingPath(Exe), "new");
        AppUpdate.Replace(Exe, AppUpdate.WaitingPath(Exe));
        AppUpdate.PutBack(Exe);
        Assert.Equal("old", File.ReadAllText(Exe));
    }

    [Fact]
    public void Closing_never_fails_because_of_an_unusable_webhook()
    {
        using var sender = new DiscordSender(_ => { });
        sender.Post("not an address", "hello");
        Assert.True(sender.Finish(TimeSpan.FromSeconds(5)));
    }

    /// <summary>A hung old version has a window of the same name; waiting for its answer kept the updater running for ever.</summary>
    [Fact]
    public void The_window_told_about_the_colours_is_never_that_of_a_program_that_hangs()
    {
        Assert.True(ColourMode.OwnFirst("no window has this name")); // nothing to wait for
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += Nothing;
        try { Assert.True(ColourMode.OwnFirst($".NET-BroadcastEventWindow.{AppDomain.CurrentDomain.GetHashCode():x}.0")); }
        finally { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= Nothing; }
        static void Nothing(object? sender, EventArgs e) { }
    }

    [Fact]
    public void Automatic_updates_are_on_unless_turned_off() => Assert.True(new AppSettings().CheckForAppUpdates);
}
