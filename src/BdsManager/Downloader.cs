using System.IO.Compression;

namespace BdsManager;

public readonly record struct DownloadProgress(long BytesRead, long? TotalBytes);

public static class Downloader
{
    private const int KeepDownloads = 3;
    private static readonly SemaphoreSlim OneAtATime = new(1);

    /// <summary>
    /// Downloads the release zip into <paramref name="directory"/>, reusing a complete earlier download. If another instance
    /// is downloading, this waits for it: usually both want the same file.
    /// </summary>
    public static async Task<string> DownloadAsync(HttpClient http, ServerRelease release, string directory,
        IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        await OneAtATime.WaitAsync(ct);
        try { return await DownloadNowAsync(http, release, directory, progress, ct); }
        finally { OneAtATime.Release(); }
    }

    private static async Task<string> DownloadNowAsync(HttpClient http, ServerRelease release, string directory,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, release.FileName);
        if (File.Exists(destination) && IsServerPackage(destination))
            return destination;

        var partial = destination + ".part";
        try
        {
            using (var response = await http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);

                var buffer = new byte[1 << 16];
                long read = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    progress?.Report(new DownloadProgress(read, total));
                }
                if (total.HasValue && read != total.Value)
                    throw new IOException(T($"Download ended early ({read:N0} of {total.Value:N0} bytes)."));
            }

            if (!IsServerPackage(partial))
                throw new InvalidDataException(T("The downloaded file is not a Bedrock Dedicated Server package."));

            File.Move(partial, destination, overwrite: true);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }

        PruneOldDownloads(directory);
        return destination;
    }

    /// <summary>True if the file is a readable zip with bedrock_server.exe at its root.</summary>
    public static bool IsServerPackage(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.Entries.Any(e => e.FullName.Equals(ServerInstaller.ServerExe, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True if the package of this release is in the folder, so it doesn't have to be downloaded.</summary>
    public static bool Has(string directory, ServerRelease release) => IsServerPackage(Path.Combine(directory, release.FileName));

    /// <summary>The newest official or Preview server in the folder of downloads, or null if there is none.</summary>
    public static ServerRelease? Stored(string directory, bool preview) =>
        !Directory.Exists(directory) ? null : Newest(directory, preview).FirstOrDefault(r => Has(directory, r));

    private static IEnumerable<ServerRelease> Newest(string directory, bool preview) =>
        Directory.GetFiles(directory, "bedrock-server-*.zip").Select(path => UpdateChecker.FromFileName(Path.GetFileName(path), preview))
            .OfType<ServerRelease>().OrderByDescending(r => r.Version);

    /// <summary>Keeps the last downloads, and always the newest of each kind: new instances are made from those.</summary>
    internal static void PruneOldDownloads(string directory)
    {
        var newest = new[] { false, true }.Select(preview => Newest(directory, preview).FirstOrDefault()?.FileName).ToList();
        foreach (var old in new DirectoryInfo(directory).GetFiles("bedrock-server-*.zip").OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepDownloads))
            if (!newest.Contains(old.Name, StringComparer.OrdinalIgnoreCase)) TryDelete(old.FullName);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
