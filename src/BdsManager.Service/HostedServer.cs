using System.Diagnostics;
using System.Text;

namespace BdsManager.Service;

/// <summary>A bedrock_server.exe the service runs: its process, and the lines of its console with their numbers.</summary>
internal sealed class HostedServer
{
    /// <summary>The lines kept for the console of a BDS Manager that is opened later. Lines nobody dealt with yet are kept up to the higher number.</summary>
    internal const int MaxLines = 4000, MaxUnhandled = 40_000;

    private readonly object _gate;
    private readonly Process _process;
    private readonly List<ServiceLine> _lines = [];
    private long _last;

    public string Folder { get; }
    public int ProcessId { get; }
    public DateTime StartedAt { get; }
    public int? ExitCode { get; private set; }
    public bool HasStarted { get; private set; }
    public bool QuitCorrectly { get; private set; }
    public bool Stopping { get; private set; }
    public long Handled { get; private set; }
    public string? State { get; private set; }
    public bool IsRunning => ExitCode == null;
    public Task Ended => _ended.Task;
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="gate">Held while anything here changes and while the events are raised, so they arrive in order.</param>
    public HostedServer(string folder, string exe, object gate, Action<HostedServer, ServiceLine> line, Action<HostedServer> exited)
    {
        Folder = folder;
        _gate = gate;
        _process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(folder, exe))
            {
                WorkingDirectory = folder,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardInputEncoding = InputEncoding,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
            EnableRaisingEvents = true,
        };
        void OnLine(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            lock (_gate) line(this, Add(e.Data));
        }
        _process.OutputDataReceived += OnLine;
        _process.ErrorDataReceived += OnLine;
        _process.Exited += (_, _) =>
        {
            // The last lines may still be on their way: they are read first, unless something else holds the output open.
            try { Task.Run(_process.WaitForExit).Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
            lock (_gate)
            {
                try { ExitCode = _process.ExitCode; }
                catch (InvalidOperationException) { ExitCode = -1; }
                exited(this);
            }
            _ended.TrySetResult();
        };
        _process.Start();
        ProcessId = _process.Id;
        try { StartedAt = _process.StartTime; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { StartedAt = DateTime.Now; }
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>The server reads its console in the code page of Windows, not in UTF-8 (as in BDS Manager's ServerController).</summary>
    private static readonly Encoding InputEncoding = WindowsEncoding();

    private static Encoding WindowsEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(0) is UTF8Encoding ? new UTF8Encoding(false) : Encoding.GetEncoding(0); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.Latin1; }
    }

    private ServiceLine Add(string text)
    {
        if (text.Contains("Server started", StringComparison.OrdinalIgnoreCase)) HasStarted = true;
        if (text.Contains("Quit correctly", StringComparison.OrdinalIgnoreCase)) QuitCorrectly = true;
        var line = new ServiceLine(++_last, text);
        _lines.Add(line);
        if (_lines.Count >= MaxLines + 500)
        {
            var most = Math.Max(0, _lines.Count - MaxLines);
            var unhandled = _last - Handled;
            if (unhandled > MaxLines) most = Math.Max(0, _lines.Count - (int)Math.Min(unhandled, MaxUnhandled));
            if (most > 0) _lines.RemoveRange(0, most);
        }
        return line;
    }

    public void Note(long handled, string? state)
    {
        Handled = Math.Clamp(handled, Handled, _last);
        State = state ?? State;
    }

    /// <summary>Types a line to the server. False if it doesn't run any more.</summary>
    public bool Send(string text)
    {
        if (!IsRunning) return false;
        if (text.Trim().TrimStart('/').Equals("stop", StringComparison.OrdinalIgnoreCase)) Stopping = true;
        try
        {
            _process.StandardInput.WriteLine(text);
            _process.StandardInput.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; } // it ended just then
    }

    public void Kill()
    {
        if (!IsRunning) return;
        Stopping = true;
        try { _process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
    }

    /// <summary>Lets BDS Manager, which runs as another Windows user, read how much of the processor and memory the server uses.</summary>
    public void LetRead(IEnumerable<System.Security.Principal.SecurityIdentifier> users) => ProcessRights.LetRead(_process, users);

    public ServiceServer Snapshot() => new(Folder, ProcessId, StartedAt, ExitCode, HasStarted, QuitCorrectly, Stopping, Handled, State, [.. _lines]);
}
