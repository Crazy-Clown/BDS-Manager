using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BdsManager;

/// <summary>
/// Runs world backups in a separate process ("BDS-Manager.exe --backup-worker"), so hashing and compressing a large
/// world never slows down BDS Manager's window. The job arrives as JSON on standard input; progress and the result go
/// back as lines on standard output:
/// <code>
/// PROGRESS &lt;done&gt; &lt;total&gt; &lt;step&gt;|&lt;file&gt;
/// COPIED                       the world files have been read (a running server's saving can resume)
/// RESULT &lt;json&gt;                the finished backup
/// ERROR &lt;type&gt;|&lt;message&gt;
/// </code>
/// The process copies the world files at normal priority (keeping a live server's pause short), then drops to below
/// normal priority for the rest.
/// </summary>
public static class BackupWorker
{
    public const string Argument = "--backup-worker";

    // ───────────────────────────── The backup process ─────────────────────────────

    /// <summary>The backup process itself: reads one job, runs it, reports. Returns the exit code.</summary>
    public static int Run(TextReader input, TextWriter output)
    {
        void Send(string line)
        {
            lock (output) { output.WriteLine(line); output.Flush(); }
        }

        try
        {
            Lang.Use(AppSettings.Load().Language); // its steps and errors are shown in BDS Manager's window
            var job = JsonSerializer.Deserialize<BackupJob>(input.ReadToEnd()) ?? throw new InvalidDataException("No backup job was received.");
            var progress = new LineProgress(Send);
            var result = WorldBackup.CreateBackup(job, progress, onFilesCopied: () =>
            {
                Send("COPIED");
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            });
            progress.Flush();
            Send("RESULT " + JsonSerializer.Serialize(result));
            return 0;
        }
        catch (Exception ex)
        {
            Send($"ERROR {ex.GetType().Name}|{ex.Message.ReplaceLineEndings(" ")}");
            return 1;
        }
    }

    /// <summary>Sends progress at most every 100 ms (and whenever the step changes), so reporting never slows the backup.</summary>
    private sealed class LineProgress(Action<string> send) : IProgress<BackupProgress>
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private BackupProgress? _pending;
        private string? _lastStep;
        private long _lastSent = -1000;

        public void Report(BackupProgress value)
        {
            _pending = value;
            if (value.Step != _lastStep || _clock.ElapsedMilliseconds - _lastSent >= 100) Flush();
        }

        public void Flush()
        {
            if (_pending is not { } p) return;
            _pending = null;
            _lastStep = p.Step;
            _lastSent = _clock.ElapsedMilliseconds;
            send(string.Create(CultureInfo.InvariantCulture, $"PROGRESS {p.Done} {p.Total} {p.Step}|{p.File}"));
        }
    }

    // ───────────────────────────── BDS Manager's side ─────────────────────────────

    /// <summary>
    /// Runs <paramref name="job"/> in a new backup process and waits for it. <paramref name="onFilesCopied"/> is called as
    /// soon as the world files have been read. Cancelling stops the process and removes what it left behind.
    /// </summary>
    /// <param name="exePath">The program to run; BDS Manager itself unless a test says otherwise.</param>
    public static async Task<BackupResult> RunAsync(BackupJob job, IProgress<BackupProgress>? progress = null,
        Action? onFilesCopied = null, CancellationToken ct = default, string? exePath = null)
    {
        ct.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(exePath ?? Environment.ProcessPath ?? throw new InvalidOperationException("BDS Manager's location is unknown."), Argument)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(psi) ?? throw new IOException(T("The backup process could not be started."));
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using (ct.Register(() => { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }))
        {
            try
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(job));
                process.StandardInput.Close();
            }
            catch (IOException) when (ct.IsCancellationRequested)
            {
                // Cancelled as it started: the process was stopped before it read the job.
            }

            BackupResult? result = null;
            string? error = null;
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
            {
                if (line.StartsWith("PROGRESS ", StringComparison.Ordinal)) progress?.Report(ParseProgress(line));
                else if (line == "COPIED") onFilesCopied?.Invoke();
                else if (line.StartsWith("RESULT ", StringComparison.Ordinal)) result = JsonSerializer.Deserialize<BackupResult>(line[7..]);
                else if (line.StartsWith("ERROR ", StringComparison.Ordinal)) error = line[6..];
            }
            await process.WaitForExitAsync(CancellationToken.None);

            if (ct.IsCancellationRequested)
            {
                WorldBackup.CleanUpLeftovers(job);
                throw new OperationCanceledException(ct);
            }
            if (error != null) throw ToException(error);
            return result ?? throw new IOException(
                T($"The backup process ended unexpectedly (exit code {process.ExitCode}).") + " " + (await errors).Trim());
        }
    }

    public static BackupProgress ParseProgress(string line)
    {
        var parts = line.Split(' ', 4);
        var text = parts.Length > 3 ? parts[3] : "";
        var bar = text.IndexOf('|');
        return new BackupProgress(bar < 0 ? text : text[..bar],
            long.Parse(parts[1], CultureInfo.InvariantCulture), long.Parse(parts[2], CultureInfo.InvariantCulture),
            bar < 0 || bar == text.Length - 1 ? null : text[(bar + 1)..]);
    }

    /// <summary>Turns "ERROR type|message" back into an exception of a kind BDS Manager already handles.</summary>
    private static Exception ToException(string error)
    {
        var bar = error.IndexOf('|');
        var type = bar < 0 ? "" : error[..bar];
        var message = bar < 0 ? error : error[(bar + 1)..];
        return type switch
        {
            nameof(InvalidDataException) => new InvalidDataException(message),
            nameof(TimeoutException) => new TimeoutException(message),
            nameof(UnauthorizedAccessException) => new UnauthorizedAccessException(message),
            _ => new IOException(message),
        };
    }
}
