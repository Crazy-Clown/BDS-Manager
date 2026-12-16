using System.IO.Compression;
using System.Text;

namespace BdsManager;

/// <summary>Puts chosen settings files back to the ones a server package ships, when the user asks for it.</summary>
public static class SettingsReset
{
    /// <summary>
    /// Settings that stay when server.properties is reset: which world is loaded, and how players reach the server
    /// (that has its own page, and changing it would lock players out).
    /// </summary>
    public static readonly IReadOnlyList<string> KeptProperties =
    [
        ServerProperties.LevelName,
        ServerProperties.LevelSeed,
        ServerProperties.ServerPort,
        "server-portv6",
        ServerProperties.ServerPublicIp,
        ServerProperties.ServerUdpPorts,
    ];

    /// <summary>
    /// Replaces <paramref name="files"/> in the server folder with the package's. The current ones are copied to
    /// <paramref name="backupDirectory"/> first; if anything fails, all of them are put back.
    /// </summary>
    public static void Reset(string zipPath, string serverDirectory, IReadOnlyCollection<string> files, string workRoot, string backupDirectory)
    {
        // Everything is read before anything is written.
        var contents = new Dictionary<string, byte[]>();
        using (var zip = ZipFile.OpenRead(zipPath))
            foreach (var name in files)
            {
                if (!ProtectedFiles.IsProtected(name)) throw new ArgumentException(name, nameof(files));
                var entry = zip.Entries.FirstOrDefault(e => FileHashStore.Normalize(e.FullName).Equals(name, StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException(T($"The package does not contain {name}. Nothing was changed."));
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                contents[name] = memory.ToArray();
            }

        var properties = contents.Keys.FirstOrDefault(n => n.Equals(ServerProperties.FileName, StringComparison.OrdinalIgnoreCase));
        if (properties != null && File.Exists(Path.Combine(serverDirectory, properties)))
        {
            var mine = ServerProperties.Read(Path.Combine(serverDirectory, properties));
            var kept = KeptProperties.Where(mine.ContainsKey).ToDictionary(k => k, k => mine[k]);
            var shipped = new StreamReader(new MemoryStream(contents[properties])).ReadToEnd(); // without a byte order mark
            contents[properties] = new UTF8Encoding(false).GetBytes(ServerProperties.Apply(shipped, kept));
        }

        Replace(contents, serverDirectory, workRoot, backupDirectory);
    }

    /// <summary>Writes the files after copying the current ones to <paramref name="backupDirectory"/>: all of them, or none.</summary>
    public static void Replace(IReadOnlyDictionary<string, byte[]> contents, string serverDirectory, string workRoot, string backupDirectory, bool asShipped = true)
    {
        Directory.CreateDirectory(backupDirectory);
        var existing = contents.Keys.Where(n => File.Exists(Path.Combine(serverDirectory, n))).ToHashSet();
        foreach (var name in existing) File.Copy(Path.Combine(serverDirectory, name), Path.Combine(backupDirectory, name));

        var written = new List<string>();
        try
        {
            foreach (var (name, content) in contents)
            {
                var path = Path.Combine(serverDirectory, name);
                File.WriteAllBytes(path + ".tmp", content);
                File.Move(path + ".tmp", path, overwrite: true);
                written.Add(name);
            }
        }
        catch
        {
            foreach (var name in contents.Keys) TryDo(() => File.Delete(Path.Combine(serverDirectory, name + ".tmp")));
            foreach (var name in written)
                TryDo(() =>
                {
                    if (existing.Contains(name)) File.Copy(Path.Combine(backupDirectory, name), Path.Combine(serverDirectory, name), overwrite: true);
                    else File.Delete(Path.Combine(serverDirectory, name));
                });
            throw;
        }

        // So the next update knows these are as shipped, and may bring them up to date.
        if (!asShipped) return;
        var hashes = FileHashStore.Load(workRoot, serverDirectory);
        foreach (var name in written.Where(ProtectedFiles.UpdatesWhenUnchanged))
            hashes.RecordDefault(name, FileHashStore.HashStream(new MemoryStream(contents[name])));
        TryDo(hashes.Save);
    }

    private static void TryDo(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
