using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace BdsManager;

/// <summary>A bedrock_server.exe process that BDS Manager did not start itself.</summary>
public sealed record ExternalServer(Process Process, bool LocationKnown);

/// <summary>
/// Runs bedrock_server.exe with its console redirected, so it can be stopped cleanly with "stop". When BDS Manager runs as a
/// Windows service, the service runs the server, and this follows it over the connection to the service.
/// </summary>
public sealed class ServerController : IServerConsole, IDisposable
{
    private Process? _process;
    private readonly ServiceLink? _link;
    private Hosted? _hosted;

    public ServerController() : this(ServiceLink.Current) { }

    internal ServerController(ServiceLink? link) => _link = link;

    /// <summary>One run of the server in the service.</summary>
    private sealed class Hosted(ServerController of, string folder) : ServiceLink.IServer
    {
        public string Folder => folder;
        public int ProcessId;
        public DateTime StartedAt;
        public volatile bool Running = true;
        public readonly TaskCompletionSource Ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnLine(ServiceLine line) { if (of._hosted == this) of.OnLine(line.Text, line.Number); }

        public void OnExited(int code, bool stopping)
        {
            if (!Running) return;
            if (stopping) of._run.Stopping = true;
            Running = false;
            if (!of._run.Stopping) of.Crashed?.Invoke(code);
            of.Exited?.Invoke(code);
            Ended.TrySetResult();
        }
    }

    /// <summary>Raised on a background thread for every line the server prints.</summary>
    public event Action<string>? OutputReceived;

    /// <summary>The same with the number of the line: 1 is the first since the server was started. 0 when BDS Manager runs it itself.</summary>
    internal event Action<string, long>? NumberedOutput;

    /// <summary>Raised on a background thread, before <see cref="Exited"/>, when the server exits without having been told to stop.</summary>
    public event Action<int>? Crashed;

    /// <summary>Raised on a background thread when the server exits.</summary>
    public event Action<int>? Exited;

    public bool IsRunning => _hosted is { } hosted ? hosted.Running : _process is { HasExited: false };

    public int? ProcessId => !IsRunning ? null : _hosted?.ProcessId ?? _process!.Id;

    /// <summary>The folder by which the service knows the server; null when it doesn't run it.</summary>
    internal string? HostedFolder => _hosted?.Folder;

    /// <summary>The number of the last line BDS Manager has dealt with, and whether it has dealt with the end of the server too.</summary>
    internal long Handled { get; set; }
    internal bool EndDealtWith { get; set; }

    /// <summary>The service doesn't have to keep the ended server any more.</summary>
    internal void ForgetHosted()
    {
        if (_hosted is not { Running: false } hosted) return;
        _link!.Forget(hosted.Folder);
        _hosted = null;
    }

    /// <summary>True once the running server has printed "Server started"; false while it is still starting up.</summary>
    public bool HasStarted { get; private set; }

    /// <summary>True once the server has printed "Quit correctly": the last thing it says after saving and closing its world. False again when it is started.</summary>
    public bool QuitCorrectly { get; private set; }

    /// <summary>True after "stop" was sent (also when typed in the console) or the server was force-closed, until it is started again.</summary>
    public bool IsStopping => _run.Stopping;

    /// <summary>One run of the server: the exit of an earlier run may only be reported once the next one has started.</summary>
    private sealed class Run { public volatile bool Stopping; }

    private Run _run = new();

    /// <summary>When the running server was started, or null if it isn't running.</summary>
    public DateTime? StartedAt
    {
        get
        {
            if (_hosted is { } hosted) return hosted.Running ? hosted.StartedAt : null;
            try { return IsRunning ? _process!.StartTime : null; }
            catch (InvalidOperationException) { return null; } // exited meanwhile
        }
    }

    public void Start(string serverDirectory)
    {
        if (IsRunning) throw new InvalidOperationException(T("The server is already running."));
        if (_link is { } link)
        {
            StartHosted(link, serverDirectory);
            return;
        }

        var psi = new ProcessStartInfo(Path.Combine(serverDirectory, ServerInstaller.ServerExe))
        {
            WorkingDirectory = serverDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = InputEncoding, // accents and colour codes in messages to the players
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
        var run = new Run();
        process.Exited += (_, _) =>
        {
            var code = SafeExitCode(process);
            if (!run.Stopping) Crashed?.Invoke(code);
            Exited?.Invoke(code);
        };

        HasStarted = false;
        QuitCorrectly = false;
        _run = run;
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process?.Dispose();
        _process = process;
    }

    private void StartHosted(ServiceLink link, string serverDirectory)
    {
        var hosted = new Hosted(this, serverDirectory);
        var (process, started) = link.Start(serverDirectory, hosted);
        (hosted.ProcessId, hosted.StartedAt) = (process, started);
        HasStarted = false;
        QuitCorrectly = false;
        _run = new Run();
        Handled = 0;
        EndDealtWith = false;
        _hosted = hosted;
        link.Follow(serverDirectory, hosted);
    }

    /// <summary>
    /// Follows a server the service runs already. What it printed comes first: the lines another BDS Manager has dealt with go
    /// to <paramref name="before"/>, the others are raised as if they were printed now. So is its end, if it has ended.
    /// </summary>
    internal void Adopt(ServiceServer server, bool endDealtWith, Action<string> before)
    {
        if (_link is not { } link) throw new InvalidOperationException("There is no service.");
        var hosted = new Hosted(this, server.Folder) { ProcessId = server.ProcessId, StartedAt = server.StartedAt, Running = server.ExitCode == null || !endDealtWith };
        _run = new Run { Stopping = server.Stopping };
        _hosted = hosted;
        (HasStarted, QuitCorrectly) = (server.HasStarted, server.QuitCorrectly);
        (Handled, EndDealtWith) = (server.Handled, endDealtWith);
        foreach (var line in server.Lines)
        {
            if (line.Number <= server.Handled) before(line.Text);
            else OnLine(line.Text, line.Number);
        }
        if (server.ExitCode is not { } code) link.Follow(server.Folder, hosted);
        else if (!endDealtWith) hosted.OnExited(code, server.Stopping);
    }

    private void OnLine(string line, long number = 0)
    {
        if (!HasStarted && line.Contains("Server started", StringComparison.OrdinalIgnoreCase)) HasStarted = true;
        if (line.Contains("Quit correctly", StringComparison.OrdinalIgnoreCase)) QuitCorrectly = true;
        OutputReceived?.Invoke(line);
        NumberedOutput?.Invoke(line, number);
    }

    /// <summary>
    /// How the server reads what is typed to it: in the code page of Windows, not in UTF-8. In UTF-8 the sign of a colour code
    /// arrived as two characters, and the game showed the first one in front of the message.
    /// </summary>
    private static readonly Encoding InputEncoding = WindowsEncoding();

    private static Encoding WindowsEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(0) is UTF8Encoding ? new UTF8Encoding(false) : Encoding.GetEncoding(0); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.Latin1; }
    }

    public bool SendCommand(string command)
    {
        if (!IsRunning) return false;
        if (command.Trim().TrimStart('/').Equals("stop", StringComparison.OrdinalIgnoreCase)) _run.Stopping = true;
        if (_hosted is { } hosted) return _link!.Send(hosted.Folder, command);
        _process!.StandardInput.WriteLine(command);
        _process.StandardInput.Flush();
        return true;
    }

    /// <summary>Sends "stop", which saves the world and shuts down, then waits for the process to exit.</summary>
    public async Task<bool> StopAsync(TimeSpan timeout)
    {
        if (!IsRunning) return true;
        SendCommand("stop");
        if (_hosted is { } hosted) return await Task.WhenAny(hosted.Ended.Task, Task.Delay(timeout)).ConfigureAwait(false) == hosted.Ended.Task;
        return await WaitForExitAsync(_process!, timeout).ConfigureAwait(false);
    }

    public void Kill()
    {
        if (!IsRunning) return;
        _run.Stopping = true;
        if (_hosted is { } hosted)
        {
            _link!.Kill(hosted.Folder);
            hosted.Ended.Task.Wait(TimeSpan.FromSeconds(5)); // so it isn't running any more for whoever asked
            return;
        }
        _process!.Kill(entireProcessTree: true);
    }

    public static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return process.HasExited;
        }
    }

    /// <summary>
    /// Finds bedrock_server.exe processes running from <paramref name="serverDirectory"/> that this controller did not start.
    /// Processes whose location cannot be read (for example, running as administrator) are included as well,
    /// because they might be using the folder.
    /// </summary>
    public IReadOnlyList<ExternalServer> FindExternalServers(string serverDirectory)
    {
        var expected = Path.GetFullPath(Path.Combine(serverDirectory, ServerInstaller.ServerExe));
        var found = new List<ExternalServer>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ServerInstaller.ServerExe)))
        {
            if (p.Id == ProcessId || _link?.Runs(p.Id) == true) { p.Dispose(); continue; }
            string? path;
            try { path = p.MainModule?.FileName; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { path = null; }

            if (path == null)
                found.Add(new ExternalServer(p, LocationKnown: false));
            else if (string.Equals(Path.GetFullPath(path), expected, StringComparison.OrdinalIgnoreCase))
                found.Add(new ExternalServer(p, LocationKnown: true));
            else
                p.Dispose();
        }
        return found;
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; } catch (InvalidOperationException) { return -1; }
    }

    public void Dispose() => _process?.Dispose();
}
