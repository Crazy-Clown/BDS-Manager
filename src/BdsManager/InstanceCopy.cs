namespace BdsManager;

/// <summary>Copies the files of a server to a new folder, for Duplicate Instance.</summary>
public static class InstanceCopy
{
    private const int BufferSize = 1 << 20;

    /// <summary>The folders and files to copy, relative to the server folder, and their size.</summary>
    public sealed record Plan(string Source, IReadOnlyList<string> Folders, IReadOnlyList<(string Path, long Size)> Files)
    {
        public long Size => Files.Sum(f => f.Size);
    }

    /// <param name="parts">What belongs to the server: its folder, or the files and folders in it. See <see cref="Instances.ToDelete"/>.</param>
    public static Plan PlanFor(string source, IReadOnlyList<string> parts, CancellationToken cancel = default)
    {
        source = Instances.Full(source);
        var folders = new List<string>();
        var files = new List<(string Path, long Size)>();
        void Add(FileSystemInfo item)
        {
            cancel.ThrowIfCancellationRequested();
            var path = Path.GetRelativePath(source, item.FullName);
            if (item is FileInfo file) files.Add((path, file.Length));
            else if (item is DirectoryInfo folder && folder.LinkTarget == null) // links aren't followed: they can lead anywhere
            {
                if (path != ".") folders.Add(path);
                foreach (var inside in folder.EnumerateFileSystemInfos()) Add(inside);
            }
        }
        foreach (var part in parts) Add(Directory.Exists(part) ? new DirectoryInfo(part) : new FileInfo(part));
        // The program last: without it, a copy that isn't complete is never taken for a server.
        return new Plan(source, folders, [.. files.OrderBy(f => f.Path.Equals(ServerInstaller.ServerExe, StringComparison.OrdinalIgnoreCase))]);
    }

    /// <summary>Copies everything to <paramref name="target"/>, which must be new or empty. If it fails or is cancelled, nothing is left there.</summary>
    public static void Copy(Plan plan, string target, IProgress<BackupProgress>? progress, CancellationToken cancel)
    {
        var existed = Directory.Exists(target);
        if (existed && Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException(T($"This folder isn't empty:\n{target}"));
        try
        {
            Directory.CreateDirectory(target);
            foreach (var folder in plan.Folders) Directory.CreateDirectory(Path.Combine(target, folder));
            var (step, total, done) = (T("Copying the server's files"), plan.Size, 0L);
            var buffer = new byte[BufferSize];
            foreach (var (path, _) in plan.Files)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(new BackupProgress(step, done, total, path));
                var (from, to) = (Path.Combine(plan.Source, path), Path.Combine(target, path));
                using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    for (int read; (read = input.Read(buffer)) > 0;)
                    {
                        cancel.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        progress?.Report(new BackupProgress(step, done += read, total, path));
                    }
                File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from)); // updates see by it which files are unchanged
            }
            cancel.ThrowIfCancellationRequested();
        }
        catch
        {
            try
            {
                Directory.Delete(target, recursive: true);
                if (existed) Directory.CreateDirectory(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the first problem is the one to show
            throw;
        }
    }
}
