using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BdsManager;

/// <summary>What was known about one installed file the last time BDS Manager wrote or checked it.</summary>
public sealed record FileHashEntry(string Sha256, long Size, DateTime LastWriteUtc);

/// <summary>
/// Remembers the SHA-256 of every server file BDS Manager installed, with the size and modified time the file had
/// then. If a file's size and time still match, its contents are taken as unchanged without reading it again.
/// One store per server folder, kept in the app's data folder (not in the server folder).
/// </summary>
public sealed class FileHashStore
{
    private const string FolderName = "file-hashes";

    private sealed record Stored(string ServerDirectory, Dictionary<string, FileHashEntry> Files,
        Dictionary<string, List<string>>? Defaults = null);

    private readonly string _path;
    private readonly string _serverDirectory;

    public Dictionary<string, FileHashEntry> Files { get; }

    /// <summary>SHA-256 of some configuration files as shipped with each version installed, to tell whether the user changed theirs.</summary>
    public Dictionary<string, List<string>> Defaults { get; } = new(StringComparer.OrdinalIgnoreCase);

    private FileHashStore(string path, string serverDirectory, Dictionary<string, FileHashEntry> files)
    {
        _path = path;
        _serverDirectory = serverDirectory;
        Files = files;
    }

    public static string PathFor(string workRoot, string serverDirectory)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverDirectory)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        return Path.Combine(workRoot, FolderName, id + ".json");
    }

    /// <summary>Loads the store for a server folder. A missing or unreadable store starts empty.</summary>
    public static FileHashStore Load(string workRoot, string serverDirectory)
    {
        var path = PathFor(workRoot, serverDirectory);
        var files = new Dictionary<string, FileHashEntry>(StringComparer.OrdinalIgnoreCase);
        var store = new FileHashStore(path, serverDirectory, files);
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Stored>(File.ReadAllText(path)) is { Files: not null } stored)
            {
                foreach (var (relative, entry) in stored.Files)
                    files[Normalize(relative)] = entry;
                foreach (var (relative, shipped) in stored.Defaults ?? [])
                    store.Defaults[Normalize(relative)] = shipped;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return store;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        var stored = new Stored(_serverDirectory, new Dictionary<string, FileHashEntry>(Files, StringComparer.OrdinalIgnoreCase), Defaults);
        File.WriteAllText(temp, JsonSerializer.Serialize(stored, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>
    /// True if the file on disk has exactly the given SHA-256. Uses the stored entry when the file's size and
    /// modified time haven't changed since; otherwise reads the file (only if the size matches).
    /// </summary>
    public bool Matches(string fullPath, string relative, string sha256, long size)
    {
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length != size) return false;

        if (Files.TryGetValue(Normalize(relative), out var known)
            && known.Size == info.Length && known.LastWriteUtc == info.LastWriteTimeUtc)
            return string.Equals(known.Sha256, sha256, StringComparison.OrdinalIgnoreCase);

        var actual = HashFile(fullPath);
        Record(relative, actual, info);
        return string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase);
    }

    public void Record(string relative, string sha256, FileInfo info)
    {
        info.Refresh();
        Files[Normalize(relative)] = new FileHashEntry(sha256, info.Length, info.LastWriteTimeUtc);
    }

    public void RecordDefault(string relative, string sha256)
    {
        var key = Normalize(relative);
        if (!Defaults.TryGetValue(key, out var shipped)) Defaults[key] = shipped = [];
        if (!shipped.Contains(sha256, StringComparer.OrdinalIgnoreCase)) shipped.Add(sha256);
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return HashStream(stream);
    }

    public static string HashStream(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

    public static string Normalize(string relative) => relative.Replace('/', '\\').TrimStart('\\');
}
