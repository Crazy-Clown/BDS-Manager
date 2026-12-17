namespace BdsManager;

/// <summary>The backups folders of the instances: world_backups\&lt;instance&gt;\&lt;world&gt;.</summary>
public static class InstanceBackups
{
    public static string RootOf(string location, Instance instance) => Path.Combine(location, WorldBackup.FolderName, instance.BackupFolder);

    /// <summary>
    /// After an instance was renamed: its backups folder gets the new name too, with a number if another folder has it. It
    /// keeps the old name if it can't be renamed, because a program has a file in it open.
    /// </summary>
    public static void FollowName(string location, Instance instance, IEnumerable<Instance> all)
    {
        var old = instance.BackupFolder;
        if (old == instance.Name) return;
        var onlyCapitals = old.Equals(instance.Name, StringComparison.OrdinalIgnoreCase);
        var name = onlyCapitals ? instance.Name : WorldImport.FreeName(instance.Name, n => all.Any(i => i != instance && i.BackupFolder.Equals(n, StringComparison.OrdinalIgnoreCase)) || Directory.Exists(Path.Combine(location, WorldBackup.FolderName, n)));
        var from = RootOf(location, instance);
        if (old.Length > 0 && Directory.Exists(from)) Directory.Move(from, Path.Combine(location, WorldBackup.FolderName, name));
        instance.BackupFolder = name;
    }

    /// <summary>The folder to keep backups in, from the one chosen: picking "world_backups" itself, or an instance's folder in it, doesn't put another one inside.</summary>
    public static string LocationFrom(string chosen)
    {
        var folder = Path.TrimEndingDirectorySeparator(chosen);
        for (var depth = 0; depth < 2 && Path.GetDirectoryName(folder) is { } parent; depth++, folder = parent)
            if (BackupTransfer.IsBackupsFolder(Path.GetFileName(folder))) return parent;
        return chosen;
    }
}
