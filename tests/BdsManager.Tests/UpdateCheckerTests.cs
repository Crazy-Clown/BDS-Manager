using BdsManager;

namespace BdsManager.Tests;

public sealed class UpdateCheckerTests
{
    // Shape of the response from minecraft.net's download-links endpoint (captured December 2026).
    private const string SampleJson = """
        {"result":{"links":[
          {"downloadType":"serverBedrockWindows","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-win/bedrock-server-1.26.70.3.zip"},
          {"downloadType":"serverBedrockLinux","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-linux/bedrock-server-1.26.70.3.zip"},
          {"downloadType":"serverBedrockPreviewWindows","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-win-preview/bedrock-server-1.27.0.22.zip"}
        ]}}
        """;

    [Fact]
    public void Picks_the_windows_release_not_preview_or_linux()
    {
        var release = UpdateChecker.ParseLinksJson(SampleJson);

        Assert.NotNull(release);
        Assert.Equal(new Version(1, 26, 70, 3), release.Version);
        Assert.Equal("bedrock-server-1.26.70.3.zip", release.FileName);
        Assert.Contains("/bin-win/", release.DownloadUrl.AbsoluteUri);
    }

    [Fact]
    public void A_preview_server_gets_the_preview_version_with_a_name_of_its_own()
    {
        var release = UpdateChecker.ParseLinksJson(SampleJson, preview: true);
        Assert.NotNull(release);
        Assert.True(release.Preview);
        Assert.Equal("1.27.0.22", release.VersionText);
        Assert.Contains("/bin-win-preview/bedrock-server-1.27.0.22.zip", release.DownloadUrl.AbsoluteUri);
        Assert.Equal("bedrock-server-preview-1.27.0.22.zip", release.FileName);

        Assert.Equal(release, UpdateChecker.FromFileName(release.FileName, preview: true));
        Assert.Null(UpdateChecker.FromFileName(release.FileName, preview: false)); // never offered to a full release
        Assert.Null(UpdateChecker.FromFileName("bedrock-server-1.26.70.3.zip", preview: true));
        Assert.Equal("1.26.70.3", UpdateChecker.FromFileName("bedrock-server-1.26.70.3.zip", preview: false)?.VersionText);
    }

    [Fact]
    public void Preview_servers_are_known_by_their_folder()
    {
        Assert.True(PreviewServers.Contains([@"C:\Server"], @"c:\SERVER\"));
        Assert.False(PreviewServers.Contains([@"C:\Server"], null));
        Assert.Equal([@"C:\Other"], PreviewServers.With([@"C:\Server", @"C:\Other"], @"c:\server", preview: false));
    }

    [Fact]
    public void Returns_null_when_windows_link_missing() =>
        Assert.Null(UpdateChecker.ParseLinksJson("""{"result":{"links":[]}}"""));

    [Theory]
    [InlineData("https://www.minecraft.net/bedrockdedicatedserver/bin-linux/bedrock-server-1.26.70.3.zip")]
    [InlineData("https://www.minecraft.net/bedrockdedicatedserver/bin-win-preview/bedrock-server-1.27.0.22.zip")]
    [InlineData("https://example.com/bedrock-server-1.26.70.3.zip")]
    public void Rejects_other_urls(string url) => Assert.Null(UpdateChecker.FromUrl(url));
}
