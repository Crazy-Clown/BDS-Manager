using System.Globalization;
using System.Text;

namespace BdsManager;

/// <summary>
/// Writes the activity and server console to the disk as it appears on screen: one file per day in the logs folder
/// (for example logs\content\2026-12-13.log), keeping those of the last <see cref="DaysToKeep"/> days.
/// </summary>
public sealed class ActivityLog : IDisposable
{
    private const string Extension = ".log";

    private readonly Func<DateTime> _clock;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private DateTime _writerDate;
    private bool _failed;

    public string Directory { get; }

    /// <summary>How many days files are kept, today included; 0 for no limit.</summary>
    public int DaysToKeep { get; set; } = 30;

    /// <summary>The file lines are written to today.</summary>
    public string TodayPath => PathFor(_clock().Date);

    public ActivityLog(string directory, Func<DateTime>? clock = null)
    {
        Directory = directory;
        _clock = clock ?? (() => DateTime.Now);
    }

    public string PathFor(DateTime day) =>
        Path.Combine(Directory, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension);

    /// <summary>
    /// Appends a line to today's file, starting a new file when the date changes. Never throws: if the folder can't be
    /// written, logging to disk stops quietly (the on-screen log is unaffected). Minecraft's colour codes are left out.
    /// </summary>
    public void Write(string line)
    {
        line = ConsoleInput.Plain(line);
        lock (_lock)
        {
            if (_failed) return;
            try
            {
                var today = _clock().Date;
                if (_writer == null || today != _writerDate)
                {
                    _writer?.Dispose();
                    System.IO.Directory.CreateDirectory(Directory);
                    var stream = new FileStream(PathFor(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
                    _writerDate = today;
                    Prune();
                }
                _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _failed = true;
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    /// <summary>Does something with today's file while it isn't open. Lines written meanwhile wait, and are added to it afterwards.</summary>
    internal void WhileClosed(Action work)
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
            work();
        }
    }

    /// <summary>Deletes daily log files older than <see cref="DaysToKeep"/> days. Other files are left alone.</summary>
    public void Prune()
    {
        foreach (var file in OlderThan(DaysToKeep))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The daily files that are too old when they are kept for this many days.</summary>
    public IReadOnlyList<string> OlderThan(int days)
    {
        if (days <= 0 || !System.IO.Directory.Exists(Directory)) return [];
        var oldest = _clock().Date.AddDays(-(days - 1));
        return [.. System.IO.Directory.GetFiles(Directory, "*" + Extension).Where(file =>
            DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day < oldest)];
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
