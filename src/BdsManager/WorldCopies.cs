using System.Text;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>Copy World: the name of a copy, and copying a world's folder into a new one.</summary>
internal static class WorldCopies
{
    /// <summary>"World (Copy)", or "World (Copy) (1)", "World (Copy) (2)"… if that is taken. A copy of a copy counts on from the original.</summary>
    public static string FreeName(string source, Func<string, bool> taken)
    {
        const string word = "Copy"; // as asked, in every language: a world name, not a button
        var original = Regex.Replace(source, $@" \({Regex.Escape(word)}\)( \(\d+\))?$", "");
        var first = $"{original} ({word})";
        if (first.Length > 90) first = $"{original[..Math.Max(1, 90 - word.Length - 3)].TrimEnd(' ', '.')} ({word})"; // room for " (12)"
        for (var n = 0; ; n++)
            if ((n == 0 ? first : $"{first} ({n})") is var candidate && !taken(candidate)) return candidate;
    }

    /// <summary>
    /// Copies the world's folder to a new folder of the same worlds folder, named <paramref name="name"/>, and gives it
    /// that name. Returns the new folder.
    /// </summary>
    /// <remarks>
    /// The files go into a hidden staging folder first (".name.copying") that is moved into place when it's complete, so
    /// a failure leaves nothing behind. An existing world is never replaced.
    /// </remarks>
    public static string Copy(string source, string name, IProgress<BackupProgress>? progress = null)
    {
        if (WorldNames.Validate(name) is { } problem) throw new InvalidDataException(problem);
        var worlds = Path.GetDirectoryName(Path.GetFullPath(source))!;
        var target = Path.Combine(worlds, name);
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException(T($"There is already a world named \"{name}\"."));

        var files = new DirectoryInfo(source).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .ToList();
        var total = Math.Max(1, files.Sum(f => f.Length));
        if (new DriveInfo(worlds) is { IsReady: true } drive && drive.AvailableFreeSpace < total)
            throw new IOException(T("There isn't enough free space on the server's drive for this world."));

        var step = T($"Copying \"{Path.GetFileName(source)}\"");
        var staging = Path.Combine(worlds, $".{name}.copying");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        try
        {
            Directory.CreateDirectory(staging);
            long done = 0;
            foreach (var file in files)
            {
                var relative = Path.GetRelativePath(source, file.FullName);
                progress?.Report(new BackupProgress(step, done, total, relative));
                var to = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                file.CopyTo(to);
                done += file.Length;
            }
            File.WriteAllText(Path.Combine(staging, WorldImport.LevelNameFile), name, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            progress?.Report(new BackupProgress(step, total, total, null));
            Directory.Move(staging, target);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // a file still open; removed by the next copy
            throw;
        }
        try { Directory.SetCreationTime(target, DateTime.Now); } // the list shows when it was made
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return target;
    }
}
