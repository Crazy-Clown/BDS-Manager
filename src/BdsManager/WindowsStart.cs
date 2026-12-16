using Microsoft.Win32;

namespace BdsManager;

/// <summary>
/// "Start with Windows": an entry in the current user's Run list in the registry, which starts BDS Manager in the
/// notification area at sign-in, with the server. Windows is the only place where this is kept, so the switch always
/// shows what will really happen, also after a change in Task Manager.
/// </summary>
public sealed class WindowsStart(string exe, string root = WindowsStart.CurrentVersion)
{
    private const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Name = "BDS Manager";
    private readonly string _runKey = root + @"\Run";
    private readonly string _approvedKey = root + @"\Explorer\StartupApproved\Run"; // where Task Manager turns entries off

    private string Command => $"\"{exe}\" --minimized {AppUpdate.StartServerArgument}";

    /// <summary>True if this BDS Manager starts at sign-in.</summary>
    public bool IsOn
    {
        get
        {
            if (!string.Equals(ExeOf(Read()), exe, StringComparison.OrdinalIgnoreCase)) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey);
            return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
    }

    public void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(_runKey);
        if (on) run.SetValue(Name, Command);
        else run.DeleteValue(Name, throwOnMissingValue: false);
        // Turned off in Task Manager before: the choice made now counts.
        using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey, writable: true);
        approved?.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>BDS Manager was moved to another folder since it was turned on: points Windows to where it is now. True if so.</summary>
    public bool FollowMove()
    {
        if (ExeOf(Read()) is not { } old || string.Equals(old, exe, StringComparison.OrdinalIgnoreCase) || File.Exists(old)) return false;
        using var run = Registry.CurrentUser.CreateSubKey(_runKey);
        run.SetValue(Name, Command);
        return true;
    }

    private string? Read()
    {
        using var run = Registry.CurrentUser.OpenSubKey(_runKey);
        return run?.GetValue(Name) as string;
    }

    /// <summary>The program in a command such as "C:\BDS\BDS-Manager.exe" --minimized.</summary>
    private static string? ExeOf(string? command) => command?.Split('"') is [_, var path, ..] ? path : null;
}
