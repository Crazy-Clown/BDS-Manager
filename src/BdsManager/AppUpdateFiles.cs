using System.Security.Cryptography;

namespace BdsManager;

/// <summary>
/// New versions of BDS Manager, downloaded ahead of time to Data\updates, so an update doesn't have to wait for GitHub. The
/// newest <see cref="Keep"/> are kept. Each is checked against GitHub's checksum again before it is used. "update.log" there
/// tells how the last updates went, also the part when BDS Manager itself is closed.
/// </summary>
public sealed class AppUpdateFiles(string? folder = null)
{
    public const string FolderName = "updates";
    public const int Keep = 3;
    private const string Prefix = "BDS-Manager-";

    private readonly SemaphoreSlim _one = new(1, 1); // the download ahead of time and that of an install, one after the other

    public string Folder { get; } = folder ?? Path.Combine(AppSettings.AppDataDirectory, FolderName);

    public string PathOf(AppRelease release) => Path.Combine(Folder, $"{Prefix}{release.Version}.exe");

    /// <summary>The release is here, whole and unchanged.</summary>
    public bool Has(AppRelease release)
    {
        try
        {
            using var file = File.OpenRead(PathOf(release));
            return file.Length == release.Size && Convert.ToHexStringLower(SHA256.HashData(file)) == release.Sha256;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The file of a release, downloaded if it isn't here yet.</summary>
    public async Task<string> GetAsync(HttpClient http, AppRelease release, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            var path = PathOf(release);
            if (await Task.Run(() => Has(release), ct)) return path;
            Directory.CreateDirectory(Folder);
            var part = await AppUpdate.FetchAsync(http, release, path + ".part", progress, ct);
            File.Move(part, path, overwrite: true);
            Prune();
            return path;
        }
        finally { _one.Release(); }
    }

    /// <summary>Deletes all but the newest versions.</summary>
    internal void Prune()
    {
        try
        {
            var versions = Directory.GetFiles(Folder, Prefix + "*.exe")
                .Select(f => (File: f, Version: AppUpdate.ParseVersion(Path.GetFileNameWithoutExtension(f)[Prefix.Length..])))
                .Where(f => f.Version != null).OrderByDescending(f => f.Version);
            foreach (var (file, _) in versions.Skip(Keep)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the next time
    }

    /// <summary>Adds a line to update.log. Never fails.</summary>
    public void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, "update.log");
            if (File.Exists(path) && new FileInfo(path).Length > 100_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {line}\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
