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

    [Fact]
    public void Automatic_updates_are_on_unless_turned_off() => Assert.True(new AppSettings().CheckForAppUpdates);
}
