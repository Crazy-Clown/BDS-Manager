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
    public void Returns_null_when_windows_link_missing() =>
        Assert.Null(UpdateChecker.ParseLinksJson("""{"result":{"links":[]}}"""));

    [Theory]
    [InlineData("https://www.minecraft.net/bedrockdedicatedserver/bin-linux/bedrock-server-1.26.70.3.zip")]
    [InlineData("https://www.minecraft.net/bedrockdedicatedserver/bin-win-preview/bedrock-server-1.27.0.22.zip")]
    [InlineData("https://example.com/bedrock-server-1.26.70.3.zip")]
    public void Rejects_other_urls(string url) => Assert.Null(UpdateChecker.FromUrl(url));
}
