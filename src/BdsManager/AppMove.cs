namespace BdsManager;

/// <summary>A server that is still used in the folder BDS Manager was copied from, although it came along.</summary>
/// <param name="Here">Its folder beside this BDS Manager.</param>
/// <param name="Before">When its worlds and settings last changed in the old folder.</param>
/// <param name="Now">The same for the folder here.</param>
internal sealed record CopiedServer(Instance Instance, string Here, DateTime Before, DateTime Now)
{
    /// <summary>It ran in the old folder after the copy was made: what is here is out of date.</summary>
    public bool OldIsNewer => Before > Now.AddSeconds(2); // some drives keep times to two seconds
}

/// <summary>
/// Moving a folder to another drive copies it, and the old one often stays. The settings then still name the servers in the
/// old folder, so this BDS Manager would go on using them there: see MainForm.Moved.cs.
/// </summary>
internal static class AppMove
{
    /// <summary>The folder BDS Manager was copied from, and the servers it still uses there. Null if there is none.</summary>
    /// <param name="declined">Folders the user wants to go on using the servers of.</param>
    public static (string Old, List<CopiedServer> Servers)? Find(IReadOnlyCollection<Instance> all, string appFolder, IReadOnlyCollection<string> declined)
    {
        try
        {
            foreach (var group in all.Where(i => i.Folder.Length > 0).GroupBy(i => AppFolderOf(i.Folder) ?? "", StringComparer.OrdinalIgnoreCase))
            {
                if (group.Key.Length == 0 || Instances.Same(group.Key, appFolder) || declined.Any(d => Instances.Same(d, group.Key))) continue;
                List<CopiedServer> servers = [];
                foreach (var instance in group)
                {
                    var here = Path.Combine(appFolder, Instances.FolderName, Path.GetFileName(Instances.Full(instance.Folder)));
                    if (!Instances.HasServer(instance.Folder) || !Instances.HasServer(here)) continue;
                    // Found there and never used: the copy. One that was used is a server of its own.
                    if (Instances.Find(all, here) is { LastOpened: not null }) continue;
                    servers.Add(new CopiedServer(instance, here, LastChange(instance.Folder), LastChange(here)));
                }
                if (servers.Count > 0) return (group.Key, servers);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The folder of the BDS Manager a server belongs to: the one with its Instances folder. Null if it is somewhere else.</summary>
    private static string? AppFolderOf(string server)
    {
        var instances = Path.GetDirectoryName(Instances.Full(server));
        return Instances.FolderName.Equals(Path.GetFileName(instances), StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(instances) is { } app && File.Exists(Path.Combine(app, "BDS-Manager.exe")) ? app : null;
    }

    /// <summary>When the worlds of a server, its settings or its player lists last changed.</summary>
    internal static DateTime LastChange(string server)
    {
        var worlds = new DirectoryInfo(Path.Combine(server, "worlds"));
        var files = worlds.Exists ? worlds.EnumerateFiles("*", SearchOption.AllDirectories) : [];
        return files.Concat(new[] { "server.properties", "allowlist.json", "permissions.json" }.Select(n => new FileInfo(Path.Combine(server, n))).Where(f => f.Exists))
            .Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
    }

    /// <summary>
    /// Copies the server from the old folder, in place of the one here, which is kept in <paramref name="aside"/>. The old
    /// folder stays as it is. If it fails or is cancelled, the one here is as before. Returns where that is now.
    /// </summary>
    public static string BringOver(CopiedServer server, string aside, IProgress<BackupProgress>? progress, CancellationToken cancel)
    {
        var from = server.Instance.Folder;
        var parts = Instances.ToDelete(from, []) ?? throw new IOException(T($"This folder isn't only a server folder:\n{from}"));
        var plan = InstanceCopy.PlanFor(from, parts, cancel);
        var coming = server.Here + " (copying)";
        if (Directory.Exists(coming) && !Instances.HasServer(coming)) Directory.Delete(coming, recursive: true); // left by one that was cut off: the program comes last
        BackupTransfer.CheckSpace(coming, plan.Size);
        InstanceCopy.Copy(plan, coming, progress, cancel);
        Directory.CreateDirectory(aside);
        var name = $"{Path.GetFileName(server.Here)} {DateTime.Now:yyyy-MM-dd HH.mm}";
        var kept = Path.Combine(aside, WorldImport.FreeName(name, n => Directory.Exists(Path.Combine(aside, n))));
        Directory.Move(server.Here, kept);
        try { Directory.Move(coming, server.Here); }
        catch
        {
            Directory.Move(kept, server.Here);
            throw;
        }
        return kept;
    }
}
