using Microsoft.VisualBasic.FileIO;

namespace BdsManager;

/// <summary>Deletes by moving to the Windows Recycle Bin, so a mistaken delete can still be undone.</summary>
internal static class RecycleBin
{
    /// <param name="forGood">Deletes at once, without the Recycle Bin.</param>
    public static void Delete(string path, bool isFolder, bool forGood = false)
    {
        if (forGood)
        {
            if (!isFolder) File.Delete(path);
            else
            {
                // A read-only file would stop the whole folder from being deleted.
                foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
                    if (file.IsReadOnly) file.IsReadOnly = false;
                Directory.Delete(path, recursive: true);
            }
            return;
        }
        if (isFolder)
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }
}
