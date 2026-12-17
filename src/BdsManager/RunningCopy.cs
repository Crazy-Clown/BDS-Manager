using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>Only one BDS Manager runs at a time: starting it again brings up the window of the one that's running.</summary>
internal static class RunningCopy
{
    private const string ShowEvent = @"Local\BDS-Manager-SingleInstance-Show";
    private const int AnyProcess = -1;

    /// <summary>Asks the running BDS Manager to show its window. False when it doesn't listen: a version before 4.0.</summary>
    public static bool Show(string name = ShowEvent)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var show)) return false;
        using (show)
        {
            AllowSetForegroundWindow(AnyProcess); // Windows lets only the program just started bring a window to the front
            return show.Set();
        }
    }

    /// <summary>Calls <paramref name="show"/>, on another thread, whenever BDS Manager is started again.</summary>
    public static IDisposable Listen(Action show, string name = ShowEvent) => new Listener(show, name);

    private sealed class Listener : IDisposable
    {
        private readonly EventWaitHandle _event;
        private readonly RegisteredWaitHandle _wait;

        public Listener(Action show, string name)
        {
            _event = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
        }

        public void Dispose()
        {
            _wait.Unregister(null);
            _event.Dispose();
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
