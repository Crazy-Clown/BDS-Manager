using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>What the server and this PC were doing at one moment. Null: not known, such as while the server is stopped.</summary>
/// <param name="ServerCpu">Share of the whole PC's processors, 0 to 100, as Task Manager shows it.</param>
/// <param name="ServerMemory">Bytes.</param>
public sealed record MetricSample(DateTime At, double? ServerCpu, double? ServerMemory, double? Players, double? PcCpu);

/// <summary>The samples of the last minutes.</summary>
public sealed class MetricHistory
{
    public static readonly TimeSpan Span = TimeSpan.FromMinutes(10);

    private readonly List<MetricSample> _samples = [];

    public IReadOnlyList<MetricSample> Samples => _samples;
    public MetricSample? Latest => _samples.Count == 0 ? null : _samples[^1];

    public void Add(MetricSample sample)
    {
        if (_samples.Count > 0 && sample.At < _samples[^1].At) _samples.Clear(); // the clock was set back
        _samples.Add(sample);
        _samples.RemoveAll(s => sample.At - s.At > Span);
    }

    public void Clear() => _samples.Clear();

    public MetricHistory Copy()
    {
        var copy = new MetricHistory();
        copy._samples.AddRange(_samples);
        return copy;
    }

    /// <summary>
    /// The highest value in each of <paramref name="columns"/> equal parts of the last minutes, oldest first; null where
    /// nothing is known. Parts between two samples take the one before, so there are no holes in a wide graph.
    /// </summary>
    public double?[] Columns(int columns, DateTime now, Func<MetricSample, double?> value, TimeSpan between)
    {
        var result = new double?[Math.Max(0, columns)];
        if (columns <= 0) return result;
        var part = Span / columns;
        foreach (var sample in _samples)
        {
            if (value(sample) is not { } v) continue;
            var first = (int)Math.Floor((sample.At - (now - Span)) / part);
            var last = (int)Math.Floor((sample.At + between - (now - Span)) / part);
            for (var i = Math.Max(0, first); i <= Math.Min(Math.Max(first, last), columns - 1); i++)
                if (i == first || result[i] == null) result[i] = result[i] is { } old ? Math.Max(old, v) : v;
        }
        return result;
    }

    /// <summary>A round number at or above the highest value, for the top of a graph.</summary>
    public static double NiceTop(double highest, double least)
    {
        if (highest <= least) return least;
        var power = Math.Pow(10, Math.Floor(Math.Log10(highest)));
        foreach (var step in (double[])[1, 2, 2.5, 5, 10])
            if (highest <= step * power) return step * power;
        return 10 * power;
    }
}

/// <summary>Reads how busy the server's process and this PC are. Each reading covers the time since the one before.</summary>
public sealed class MetricReader
{
    private (int Id, TimeSpan Used, long At)? _process;
    private (ulong Idle, ulong Total)? _pc;

    public (double? Cpu, double? Memory) Server(int? processId)
    {
        if (processId is not { } id)
        {
            _process = null;
            return default;
        }
        try
        {
            using var process = Process.GetProcessById(id);
            var now = (Id: id, Used: process.TotalProcessorTime, At: Stopwatch.GetTimestamp());
            double? cpu = _process is { } before && before.Id == id
                ? Share(now.Used - before.Used, Stopwatch.GetElapsedTime(before.At, now.At), Environment.ProcessorCount) : null;
            _process = now;
            return (cpu, process.WorkingSet64);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) // just stopped, or runs as administrator
        {
            _process = null;
            return default;
        }
    }

    public double? Pc()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var now = (Idle: idle, Total: kernel + user); // the kernel time has the idle time in it
        double? cpu = _pc is { } before && now.Total > before.Total
            ? Math.Clamp(100 * (1 - (double)(now.Idle - before.Idle) / (now.Total - before.Total)), 0, 100) : null;
        _pc = now;
        return cpu;
    }

    public static double Share(TimeSpan used, TimeSpan elapsed, int processors) =>
        elapsed <= TimeSpan.Zero ? 0 : Math.Clamp(100 * (used / elapsed) / Math.Max(1, processors), 0, 100);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}

/// <summary>What an instance takes up on the disk, and the drive its server is on.</summary>
public sealed record StorageUse(long Worlds, long Backups, long Server, long DriveFree, long DriveSize, string Drive)
{
    public long Total => Worlds + Backups + Server;

    /// <summary>Reads every file's size, which can take a moment.</summary>
    public static StorageUse? Read(string serverFolder, string? backups)
    {
        try
        {
            var worldsFolder = Path.Combine(serverFolder, "worlds");
            var worlds = SizeOf(worldsFolder);
            var kept = backups == null ? 0 : SizeOf(backups);
            var all = SizeOf(serverFolder);
            var backupsInside = backups != null && Path.GetFullPath(backups).StartsWith(Path.GetFullPath(serverFolder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(serverFolder))!);
            return new(worlds, kept, Math.Max(0, all - worlds - (backupsInside ? kept : 0)), drive.AvailableFreeSpace, drive.TotalSize, drive.Name.TrimEnd('\\'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static long SizeOf(string folder) => Directory.Exists(folder) ? SystemSummary.FolderSize(folder) : 0;
}
