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
    public void Old_packages_are_removed_but_never_the_newest_of_a_kind()
    {
        var folder = Directory.CreateTempSubdirectory("bds-packages-").FullName;
        try
        {
            void Package(string name, int daysOld)
            {
                var path = Path.Combine(folder, name);
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("bedrock_server.exe");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
            }
            Assert.Null(Downloader.Stored(folder, preview: false));
            Package("bedrock-server-preview-1.0.0.1.zip", 50);
            Package("bedrock-server-preview-1.0.0.2.zip", 40);
            for (var i = 1; i <= 5; i++) Package($"bedrock-server-2.0.{8 + i}.1.zip", 10 - i);

            Downloader.PruneOldDownloads(folder);

            Assert.Equal(["bedrock-server-2.0.11.1.zip", "bedrock-server-2.0.12.1.zip", "bedrock-server-2.0.13.1.zip", "bedrock-server-preview-1.0.0.2.zip"],
                Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal("2.0.13.1", Downloader.Stored(folder, preview: false)!.VersionText);
            Assert.Equal((true, "1.0.0.2"), (Downloader.Stored(folder, preview: true)!.Preview, Downloader.Stored(folder, preview: true)!.VersionText));
            File.WriteAllText(Path.Combine(folder, "bedrock-server-2.0.13.1.zip"), "damaged");
            Assert.Equal("2.0.12.1", Downloader.Stored(folder, preview: false)!.VersionText);
        }
        finally { Directory.Delete(folder, recursive: true); }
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
