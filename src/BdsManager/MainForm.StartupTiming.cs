using System.Diagnostics;
using System.Globalization;

namespace BdsManager;

// How long BDS Manager takes to start, in the app log ("Startup: ..."), for when it opens slowly: when the process began,
// when the window is made and on screen, each check at start-up that takes a second or more, and any moment in the first
// minute and a half that the window doesn't answer (something holding it up).
public sealed partial class MainForm
{
    private static readonly DateTime ProcessStarted = StartOfThisProcess();
    private bool _startupWatched;
    private DateTime _lastStartupStep = DateTime.Now;

    private static DateTime StartOfThisProcess()
    {
        try { using var process = Process.GetCurrentProcess(); return process.StartTime; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return DateTime.Now; }
    }

    private static string Seconds(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    /// <summary>"Startup: what at 2.3 s", counted from the start of the process.</summary>
    private void NoteStartup(string what)
    {
        _appLog.Info($"Startup: {what} at {Seconds((DateTime.Now - ProcessStarted).TotalSeconds)}");
        _lastStartupStep = DateTime.Now;
    }

    /// <summary>
    /// A part of making the window is done: logged if it took a quarter of a second or more since the last one, so a slow
    /// part stands out without a line for every part.
    /// </summary>
    private void StartupStepDone(string what)
    {
        var now = DateTime.Now;
        var took = (now - _lastStartupStep).TotalSeconds;
        _lastStartupStep = now;
        if (took >= 0.25) _appLog.Info($"Startup: {what} took {Seconds(took)}");
    }

    /// <summary>
    /// Work on the window's thread at start-up, logged if it held the window a quarter of a second or more (the window can't
    /// answer meanwhile). For a step that goes on in the background, the part before it lets go.
    /// </summary>
    private T HeldAtStartup<T>(string what, Func<T> work)
    {
        var watch = Stopwatch.StartNew();
        try { return work(); }
        finally { if (watch.Elapsed.TotalSeconds >= 0.25) _appLog.Info($"Startup: {what} held the window for {Seconds(watch.Elapsed.TotalSeconds)}"); }
    }

    private void HeldAtStartup(string what, Action work) => HeldAtStartup(what, () => { work(); return 0; });

    /// <summary>A step at start-up, logged if it takes a second or more, and if its first part held the window.</summary>
    private async Task TimeStartupAsync(string what, Func<Task> step)
    {
        var watch = Stopwatch.StartNew();
        try { await HeldAtStartup(what, step); }
        finally { if (watch.Elapsed.TotalSeconds >= 1) _appLog.Info($"Startup: {what} took {Seconds(watch.Elapsed.TotalSeconds)}"); }
    }

    /// <summary>
    /// Asks the window four times a second, for the first minute and a half, whether it answers: a wait of a second or more
    /// is logged, with when it began. Once only; the window's handle must exist.
    /// </summary>
    private void WatchStartup()
    {
        if (_startupWatched || !IsHandleCreated) return;
        _startupWatched = true;
        var until = ProcessStarted + TimeSpan.FromSeconds(90);
        _ = Task.Run(async () =>
        {
            while (DateTime.Now < until && !_exiting && !IsDisposed)
            {
                var asked = DateTime.Now;
                var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try { BeginInvoke(() => answered.TrySetResult()); }
                catch (InvalidOperationException) { return; } // closing
                await Task.WhenAny(answered.Task, Task.Delay(TimeSpan.FromMinutes(2)));
                var waited = (DateTime.Now - asked).TotalSeconds;
                if (waited >= 1)
                    _appLog.Info($"Startup: the window didn't answer for {Seconds(waited)}, from {Seconds((asked - ProcessStarted).TotalSeconds)}");
                await Task.Delay(250);
            }
        });
    }
}
