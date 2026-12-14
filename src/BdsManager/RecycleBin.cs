using Microsoft.VisualBasic.FileIO;

namespace BdsManager;

/// <summary>Deletes by moving to the Windows Recycle Bin, so a mistaken delete can still be undone.</summary>
internal static class RecycleBin
{
    public static void Delete(string path, bool isFolder)
    {
        if (isFolder)
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }
}
