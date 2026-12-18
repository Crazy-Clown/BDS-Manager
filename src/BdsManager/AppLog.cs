using System.Globalization;
using System.Text;

namespace BdsManager;

public enum AppLogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// The log of BDS Manager itself, in logs\BDS-Manager logs\: one file per day with a line for each start and stop of the
/// program and for each process it runs (starting a server, updating BDS, a backup …), such as
/// "2026-12-17 08:00:05 | INFO    | Process started: Update BDS". It holds no names of instances or worlds and no
/// lines of the servers. A session file says the program is running and which processes haven't finished, so the next
/// start can tell when BDS Manager was cut off.
/// </summary>
public sealed class AppLog : IDisposable
{
    public const string FolderName = "BDS-Manager logs";
    public const string SessionFileName = "session.txt";

    private readonly ActivityLog _files;
    private readonly Func<DateTime> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<int, string> _running = [];
    private int _next;
    private bool _started;

    public string Directory => _files.Directory;

    /// <summary>How many days files are kept, today included; 0 for no limit.</summary>
    public int DaysToKeep { get => _files.DaysToKeep; set => _files.DaysToKeep = value; }

    private string SessionPath => Path.Combine(Directory, SessionFileName);

    /// <param name="logsFolder">The logs folder: the files go in its <see cref="FolderName"/> folder.</param>
    public AppLog(string logsFolder, Func<DateTime>? clock = null)
    {
        _clock = clock ?? (() => DateTime.Now);
        _files = new ActivityLog(Path.Combine(logsFolder, FolderName), _clock);
    }

    public static string Line(DateTime at, AppLogLevel level, string message) =>
        $"{at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} | {level.ToString().ToUpperInvariant(),-7} | {message}";

    public void Write(AppLogLevel level, string message)
    {
        lock (_lock)
        {
            _files.Write(Line(_clock(), level, message));
            if (_started) SaveSession();
        }
    }

    public void Info(string message) => Write(AppLogLevel.Info, message);
    public void Warning(string message) => Write(AppLogLevel.Warning, message);
    public void Error(string message) => Write(AppLogLevel.Error, message);

    /// <summary>
    /// "Program started", or, if the last run didn't end with <see cref="Stop"/>, that it was cut off, "Program restarted",
    /// and the processes that didn't finish.
    /// </summary>
    public void Start()
    {
        lock (_lock)
        {
            string[]? before = null;
            DateTime last = default;
            try
            {
                if (File.Exists(SessionPath))
                {
                    before = File.ReadAllLines(SessionPath);
                    last = File.GetLastWriteTime(SessionPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

            if (before == null) Info("Program started");
            else
            {
                Error($"Unexpected shutdown detected: BDS Manager did not shut down normally (last entry {last.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)})");
                Info("Program restarted");
                foreach (var process in before.Skip(1).Where(p => p.Length > 0)) Warning($"Previous process did not finish: {process}");
            }
            _started = true;
            SaveSession();
        }
    }

    /// <summary>Writes "Process started: …". The number is for <see cref="End"/>.</summary>
    public int Begin(string process)
    {
        lock (_lock)
        {
            var id = ++_next;
            _running[id] = process;
            Info($"Process started: {process}");
            return id;
        }
    }

    /// <summary>Writes "Process completed: …", or that it failed. Nothing if it has ended already.</summary>
    public void End(int id, bool completed = true)
    {
        lock (_lock)
        {
            if (!_running.Remove(id, out var process)) return;
            if (completed) Info($"Process completed: {process}");
            else Error($"Process failed: {process}");
        }
    }

    /// <summary>The processes that have begun and not ended, oldest first.</summary>
    public IReadOnlyList<string> Running
    {
        get { lock (_lock) return [.. _running.OrderBy(p => p.Key).Select(p => p.Value)]; }
    }

    /// <summary>"Program shut down normally": the next start doesn't report anything.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            foreach (var process in Running) Warning($"Process did not finish: {process}");
            _running.Clear();
            _started = false;
            Info("Program shut down normally");
            try { File.Delete(SessionPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Prune() => _files.Prune();

    /// <summary>"running", then the processes that haven't finished; its time is that of the last line.</summary>
    private void SaveSession()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllLines(SessionPath, ["running", .. _running.OrderBy(p => p.Key).Select(p => p.Value)], new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => _files.Dispose();
}
