using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BdsManager;

/// <summary>
/// Finds a folder again after it was moved or renamed. Windows gives every folder a number that stays the same as long as it
/// is on the same drive, wherever it goes there; also when the drive gets another letter. On another drive it is a new folder.
/// </summary>
public static class FolderTracker
{
    /// <summary>The drive's serial number and the folder's number on it. Null if the folder isn't there or has none, as on some network drives.</summary>
    public static string? IdOf(string folder)
    {
        using var handle = Open(folder);
        return handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) || (info.IndexHigh | info.IndexLow) == 0 ? null
            : string.Create(CultureInfo.InvariantCulture, $"{info.VolumeSerial:X8}-{(ulong)info.IndexHigh << 32 | info.IndexLow:X16}");
    }

    /// <summary>Where the folder with this number is now. Null if it is gone, in the Recycle Bin, or its drive isn't connected.</summary>
    public static string? Find(string? id)
    {
        if (id?.Split('-') is not [var serial, var number] ||
            !uint.TryParse(serial, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var volume) ||
            !ulong.TryParse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var index)) return null;
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            using var root = Open(drive.Name);
            if (root.IsInvalid || !GetFileInformationByHandle(root, out var info) || info.VolumeSerial != volume) continue;
            var wanted = new FileIdDescriptor { Size = Marshal.SizeOf<FileIdDescriptor>(), FileId = index };
            using var found = OpenFileById(root, ref wanted, 0, FileShare.ReadWrite | FileShare.Delete, 0, BackupSemantics);
            if (found.IsInvalid) continue;
            var path = new StringBuilder(1024);
            if (GetFinalPathNameByHandle(found, path, path.Capacity, 0) is 0 or >= 1024) continue;
            var folder = path.ToString();
            if (folder.StartsWith(@"\\?\", StringComparison.Ordinal)) folder = folder[4..];
            if (!folder.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder)) return folder;
        }
        return null;
    }

    private const uint BackupSemantics = 0x02000000; // needed to open a folder

    private static SafeFileHandle Open(string folder) =>
        CreateFile(folder, 0, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, BackupSemantics, 0);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdDescriptor
    {
        public int Size;
        public int Type; // 0: FileId is the number
        public ulong FileId;
        private readonly ulong _unused; // room for the longer kinds of numbers
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle drive, ref FileIdDescriptor id, uint access, FileShare share, nint security, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int length, uint flags);
}
