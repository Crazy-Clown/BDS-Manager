using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BdsManager;

/// <summary>
/// Switches Windows Forms to its dark or light colours without waiting for another program.
/// <para>
/// Application.SetColorMode tells a hidden window about the new colours, and waits for its answer without any limit. It looks
/// for that window by a name that is the same in every .NET program that starts alike, so it can find the one of another
/// BDS Manager. When that was an old version that hung while closing, the updater waited for it for ever: both stayed in the
/// Task Manager, with nothing on the screen. So this program's own window is made first, and put in front of the others.
/// </para>
/// </summary>
internal static class ColourMode
{
    public static void Set(SystemColorMode mode)
    {
        SystemEvents.DisplaySettingsChanged += Nothing; // makes the hidden window of this program
        try
        {
            var name = $".NET-BroadcastEventWindow.{AppDomain.CurrentDomain.GetHashCode():x}.0"; // as in SetColorMode
            if (OwnFirst(name)) Application.SetColorMode(mode);
        }
        finally { SystemEvents.DisplaySettingsChanged -= Nothing; }
    }

    private static void Nothing(object? sender, EventArgs e) { }

    /// <summary>
    /// Sees to it that a search for the name finds this program's window, or none. False if it finds that of a program that
    /// doesn't answer: rather a few parts of the windows in the wrong colours than no windows at all.
    /// </summary>
    internal static bool OwnFirst(string name)
    {
        for (var window = FindWindowEx(0, 0, name, name); window != 0; window = FindWindowEx(0, window, name, name))
        {
            if (!IsOwn(window)) continue;
            SetWindowPos(window, 0, 0, 0, 0, 0, NoSize | NoMove | NoActivate); // 0: in front
            break;
        }
        var found = FindWindow(name, name);
        return found == 0 || IsOwn(found) || SendMessageTimeout(found, 0, 0, 0, AbortIfHung, 500, out _) != 0;
    }

    private static bool IsOwn(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    private const uint NoSize = 1, NoMove = 2, NoActivate = 16, AbortIfHung = 2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint result);
}
