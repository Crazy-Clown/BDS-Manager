namespace BdsManager;

/// <summary>Backups of a world from before each instance had its own backups folder.</summary>
/// <param name="Location">The folder that holds "world_backups".</param>
public sealed record UnsortedBackups(string Location, string Folder, bool Preview)
{
    public string World => Path.GetFileName(Folder);
}

/// <summary>Sorts backups into the folders of the instances: world_backups\&lt;instance&gt;\&lt;world&gt;.</summary>
public static class InstanceBackups
{
    private static string RootName(bool preview) => preview ? WorldBackup.PreviewFolderName : WorldBackup.FolderName;

    public static string RootOf(string location, Instance instance, bool preview) => Path.Combine(location, RootName(preview), instance.BackupFolder);

    /// <summary>The folder to keep backups in, from the one chosen: picking "world_backups" itself, or an instance's folder in it, doesn't put another one inside.</summary>
    public static string LocationFrom(string chosen)
    {
        var folder = Path.TrimEndingDirectorySeparator(chosen);
        for (var depth = 0; depth < 2 && Path.GetDirectoryName(folder) is { } parent; depth++, folder = parent)
            if (BackupTransfer.IsBackupsFolder(Path.GetFileName(folder))) return parent;
        return chosen;
    }

    /// <summary>The worlds' folders directly in "world_backups" that have backups in them. (An instance's folder has only worlds' folders.)</summary>
    public static IReadOnlyList<UnsortedBackups> Find(string location)
    {
        var found = new List<UnsortedBackups>();
        foreach (var preview in new[] { false, true })
        {
            var root = Path.Combine(location, RootName(preview));
            if (!Directory.Exists(root)) continue;
            foreach (var folder in Directory.GetDirectories(root))
                if (!Path.GetFileName(folder).StartsWith('.') && WorldBackup.ListBackups(folder, "").Count > 0) found.Add(new UnsortedBackups(location, folder, preview));
        }
        return found;
    }

    public static bool HasWorld(Instance instance, string world) => Directory.Exists(Path.Combine(instance.Folder, "worlds", world));

    /// <summary>The instance they belong to, if that is clear: the only one there is, the only one with the world, or the one whose own folder they are in.</summary>
    /// <param name="sameKind">The instances of the same release (official or Preview) that keep their backups there.</param>
    public static Instance? OwnerOf(UnsortedBackups backups, IReadOnlyList<Instance> sameKind)
    {
        if (sameKind is [var one]) return one;
        if (sameKind.Where(i => HasWorld(i, backups.World)).ToList() is [var only]) return only;
        return sameKind.FirstOrDefault(i => Instances.Same(i.Folder, backups.Location));
    }

    /// <summary>Moves them into the instance's folder. If it has backups of a world with that name, they go next to them under another name. Returns the new folder.</summary>
    public static string Move(UnsortedBackups backups, Instance instance)
    {
        var root = RootOf(backups.Location, instance, backups.Preview);
        var from = backups.Folder;
        if (Instances.Same(root, from)) // a world with the same name as the instance
        {
            var aside = Path.Combine(Path.GetDirectoryName(from)!, $".moving-{Guid.NewGuid():N}");
            Directory.Move(from, aside);
            from = aside;
        }
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, WorldImport.FreeName(backups.World, n => Directory.Exists(Path.Combine(root, n))));
        Directory.Move(from, target);
        return target;
    }
}
