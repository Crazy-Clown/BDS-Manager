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
        if (took >= 0.1) _appLog.Info($"Startup: {what} took {Seconds(took)}");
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
    /// For the first minute and a half: each piece of work that comes back to the window after a wait (the rest of an async
    /// method, mostly) is timed, and named in the log if it holds the window a quarter of a second or more.
    /// </summary>
    private void TimeWindowWorkAtStartup()
    {
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext window) return;
        SynchronizationContext.SetSynchronizationContext(new TimedWindowContext(window, _appLog, ProcessStarted + TimeSpan.FromSeconds(90)));
    }

    /// <summary>The window's own context, with the work posted to it timed until the given time.</summary>
    private sealed class TimedWindowContext(SynchronizationContext window, AppLog log, DateTime until) : SynchronizationContext
    {
        public override void Send(SendOrPostCallback d, object? state) => window.Send(d, state);

        public override void Post(SendOrPostCallback d, object? state)
        {
            if (DateTime.Now >= until) { window.Post(d, state); return; }
            window.Post(s =>
            {
                var watch = Stopwatch.StartNew();
                try { d(s); }
                finally
                {
                    if (watch.Elapsed.TotalSeconds >= 0.25)
                        log.Info($"Startup: {NameOf(d, s)} held the window for {Seconds(watch.Elapsed.TotalSeconds)}, from {Seconds((DateTime.Now - watch.Elapsed - ProcessStarted).TotalSeconds)}");
                }
            }, state);
        }

        public override SynchronizationContext CreateCopy() => this;

        /// <summary>The method the work belongs to: for the rest of an async method, the method itself.</summary>
        private static string NameOf(SendOrPostCallback d, object? state)
        {
            var target = state is Delegate { Target: { } t } ? t : d.Target;
            var type = target?.GetType();
            var machine = type?.GetGenericArguments().LastOrDefault(a => a.Name.StartsWith("<", StringComparison.Ordinal)) ?? type;
            if (machine == null) return d.Method.Name;
            var name = machine.Name;
            var method = name.StartsWith("<", StringComparison.Ordinal) && name.IndexOf(">", StringComparison.Ordinal) is > 1 and var end ? name[1..end] : name;
            return $"{machine.DeclaringType?.Name ?? ""}.{method}";
        }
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
        // Threads of their own, not the thread pool: a busy pool would make the window look held up when it isn't.
        new Thread(() =>
        {
            while (DateTime.Now < until && !_exiting && !IsDisposed)
            {
                var asked = DateTime.Now;
                using var answered = new ManualResetEventSlim();
                try { BeginInvoke(answered.Set); }
                catch (InvalidOperationException) { return; } // closing
                var samples = new List<string>();
                // Held up for more than half a second: what the window is doing, looked at twice a second until it answers.
                while (!answered.Wait(500) && samples.Count < 10 && !_exiting)
                    if (WindowStack() is { } stack && (samples.Count == 0 || samples[^1] != stack)) samples.Add(stack);
                answered.Wait(TimeSpan.FromMinutes(2));
                var waited = (DateTime.Now - asked).TotalSeconds;
                if (waited >= 1)
                    _appLog.Info($"Startup: the window didn't answer for {Seconds(waited)}, from {Seconds((asked - ProcessStarted).TotalSeconds)}" +
                        string.Concat(samples.Select((stack, i) => $"\n  What it was doing ({i + 1}):\n{stack}")));
                Thread.Sleep(250);
            }
        }) { IsBackground = true, Name = "Startup watch: window" }.Start();
        // The thread pool, where the work in the background runs: a wait of a second or more for it to take on new work.
        new Thread(() =>
        {
            while (DateTime.Now < until && !_exiting && !IsDisposed)
            {
                var asked = DateTime.Now;
                using var started = new ManualResetEventSlim();
                ThreadPool.UnsafeQueueUserWorkItem(_ => started.Set(), null);
                started.Wait(TimeSpan.FromMinutes(2));
                var waited = (DateTime.Now - asked).TotalSeconds;
                if (waited >= 1)
                    _appLog.Info($"Startup: the thread pool took on no new work for {Seconds(waited)}, from {Seconds((asked - ProcessStarted).TotalSeconds)} " +
                                 $"({ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} waiting)");
                Thread.Sleep(250);
            }
        }) { IsBackground = true, Name = "Startup watch: thread pool" }.Start();
    }

    /// <summary>The thread of the window, whose stack is looked at while the window doesn't answer.</summary>
    private readonly int _windowThread = Environment.CurrentManagedThreadId;

    /// <summary>
    /// The managed methods the window's thread is in right now, innermost first (from a snapshot of this process), or a
    /// note on why they can't be read.
    /// </summary>
    private string? WindowStack()
    {
        try
        {
            using var target = Microsoft.Diagnostics.Runtime.DataTarget.CreateSnapshotAndAttach(Environment.ProcessId);
            using var runtime = target.ClrVersions[0].CreateRuntime();
            var thread = runtime.Threads.FirstOrDefault(t => t.ManagedThreadId == _windowThread);
            if (thread == null) return null;
            var frames = thread.EnumerateStackTrace().Select(f => f.ToString()).Where(f => !string.IsNullOrWhiteSpace(f)).Take(40);
            return string.Join("\n", frames.Select(f => "    " + f));
        }
        catch (Exception ex) { return "    (the stack could not be read: " + ex.Message + ")"; }
    }
}
