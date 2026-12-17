using System.IO.Compression;
using System.Net;

namespace BdsManager.Tests;

public sealed class DownloaderTests
{
    private sealed class Slow(byte[] zip) : HttpMessageHandler
    {
        public int Asked;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Asked);
            await Task.Delay(100, ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) };
        }
    }

    [Fact]
    public async Task Two_instances_that_update_at_once_share_one_download()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true)) zip.CreateEntry("bedrock_server.exe");
        var server = new Slow(memory.ToArray());
        using var http = new HttpClient(server);
        var folder = Path.Combine(Path.GetTempPath(), $"bds-download-{Guid.NewGuid():N}");
        try
        {
            var release = UpdateChecker.FromVersion("1.2.3.4", preview: false)!;
            var paths = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Downloader.DownloadAsync(http, release, folder)));
            Assert.Equal(1, server.Asked);
            Assert.True(Downloader.IsServerPackage(Assert.Single(paths.Distinct())));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
