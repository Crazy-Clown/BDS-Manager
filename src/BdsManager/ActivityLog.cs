using System.Globalization;
using System.Text;

namespace BdsManager;

/// <summary>
/// Writes the activity and server console to the disk as it appears on screen: one file per day in the logs folder
/// (for example logs\2026-12-13.log), keeping the last <see cref="DaysToKeep"/> days.
/// </summary>
public sealed class ActivityLog : IDisposable
{
    public const int DaysToKeep = 30;
    private const string Extension = ".log";

    private readonly Func<DateTime> _clock;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private DateTime _writerDate;
    private bool _failed;

    public string Directory { get; }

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
    /// written, logging to disk stops quietly (the on-screen log is unaffected).
    /// </summary>
    public void Write(string line)
    {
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

    /// <summary>Deletes daily log files older than <see cref="DaysToKeep"/> days. Other files are left alone.</summary>
    public void Prune()
    {
        var oldest = _clock().Date.AddDays(-(DaysToKeep - 1));
        if (!System.IO.Directory.Exists(Directory)) return;
        foreach (var file in System.IO.Directory.GetFiles(Directory, "*" + Extension))
        {
            if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day) || day >= oldest)
                continue;
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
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
