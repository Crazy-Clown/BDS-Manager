using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BdsManager;

/// <summary>
/// Opens a text file in the user's editor: the program chosen for its extension if there is one (such as Notepad++ for
/// .properties files), otherwise whatever opens .txt files, otherwise Notepad.
/// </summary>
public static class TextEditor
{
    public static void Open(string path, IntPtr owner = default)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length > 0 && HasOpenCommand(extension) && Execute(path, owner, null)) return;

        // Opening the file "as a .txt file" uses the .txt program, though server.properties has another extension.
        if (Execute(path, owner, ".txt")) return;

        // No program for .txt files either: Notepad is part of Windows. (Throws Win32Exception if it can't start.)
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    /// <summary>True if Windows has a program to open files with this extension (asked without showing any "pick an app" window).</summary>
    public static bool HasOpenCommand(string extension)
    {
        uint length = 1024;
        var command = new System.Text.StringBuilder((int)length);
        // IgnoreUnknown: otherwise an extension with no program "has" the Open With picker as its program.
        return AssocQueryString(AssocfInitIgnoreUnknown, AssocStrCommand, extension, "open", command, ref length) == 0 && command.Length > 0;
    }

    private static bool Execute(string path, IntPtr owner, string? openAs)
    {
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = (openAs != null ? SeeMaskClassName : 0) | SeeMaskNoAsync | SeeMaskFlagNoUi,
            hwnd = owner,
            lpVerb = "open",
            lpFile = path,
            lpClass = openAs,
            nShow = 1, // SW_SHOWNORMAL
        };
        return ShellExecuteEx(ref info);
    }

    private const int AssocfInitIgnoreUnknown = 0x400;
    private const int AssocStrCommand = 1;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, System.Text.StringBuilder? result, ref uint length);

    private const uint SeeMaskClassName = 0x00000001;
    private const uint SeeMaskNoAsync = 0x00000100;
    private const uint SeeMaskFlagNoUi = 0x00000400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
}

/// <summary>Facts about this PC for the About page.</summary>
public static class SystemSummary
{
    /// <summary>e.g. "Windows 11 Pro 25H2 (build 26300.1234)".</summary>
    public static string WindowsVersion()
    {
        var build = Environment.OSVersion.Version.Build;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var name = key?.GetValue("ProductName") as string ?? T("Windows");
            // Windows 11 still reports "Windows 10" in ProductName; build 22000 and later is Windows 11.
            if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            var release = key?.GetValue("DisplayVersion") as string;
            var revision = key?.GetValue("UBR") is int ubr ? $".{ubr}" : "";
            return T($"{name}{(string.IsNullOrEmpty(release) ? "" : " " + release)} (build {build}{revision})");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return T($"Windows (build {build})");
        }
    }

    public static string Processor()
    {
        string? name = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            name = (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        return T($"{name ?? T("Unknown processor")} ({Environment.ProcessorCount} logical processors)");
    }

    /// <summary>Total and available physical memory in bytes, or null if Windows doesn't say.</summary>
    public static (long Total, long Available)? Memory()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? ((long)status.ullTotalPhys, (long)status.ullAvailPhys) : null;
    }

    /// <summary>The total size of the files in a folder and its subfolders; files that can't be read are skipped.</summary>
    public static long FolderSize(string folder, CancellationToken cancel = default)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        return new DirectoryInfo(folder).EnumerateFiles("*", options).Sum(f =>
        {
            cancel.ThrowIfCancellationRequested();
            return f.Length;
        });
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => T($"{bytes} bytes"),
        < 1024 * 1024 => T($"{bytes / 1024.0:N0} KB"),
        < 1024L * 1024 * 1024 => T($"{bytes / (1024.0 * 1024):N1} MB"),
        _ => T($"{bytes / (1024.0 * 1024 * 1024):N1} GB"),
    };

    /// <summary>"45 s", "12 min", "3 h 5 min", "2 days 4 h".</summary>
    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalMinutes < 1) return $"{(int)span.TotalSeconds} s";
        if (span.TotalHours < 1) return T($"{(int)span.TotalMinutes} min");
        if (span.TotalDays < 1) return T($"{(int)span.TotalHours} h {span.Minutes} min");
        var days = (int)span.TotalDays;
        return days == 1 ? T($"1 day {span.Hours} h") : T($"{days} days {span.Hours} h");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
}
