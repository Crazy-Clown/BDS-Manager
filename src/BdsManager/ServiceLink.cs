using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace BdsManager;

/// <summary>What came of asking the service for the servers.</summary>
/// <param name="Link">The connection, once this BDS Manager looks after the servers; null if it doesn't.</param>
/// <param name="Refused">Why not: one of ServiceMessage.Refused…, or null if there was no answer at all.</param>
/// <param name="User">The Windows user whose BDS Manager does.</param>
internal sealed record ServiceAnswer(ServiceLink? Link, string? Refused = null, string? User = null);

/// <summary>
/// The connection to the BDS Manager service, for as long as this BDS Manager looks after the servers it runs. Without it
/// (<see cref="Current"/> is null) BDS Manager runs the servers itself.
/// </summary>
internal sealed class ServiceLink : IDisposable
{
    /// <summary>Set before the window is made; null when BDS Manager doesn't run as a service.</summary>
    public static ServiceLink? Current { get; set; }

    /// <summary>This BDS Manager has no window: the service started it, and nobody can see a question or answer it.</summary>
    public static bool Headless { get; set; }

    /// <summary>One server, as its <see cref="ServerController"/> follows it. Called on the thread that reads the connection, in order.</summary>
    internal interface IServer
    {
        void OnLine(ServiceLine line);
        void OnExited(int code, bool stopping);
    }

    private static readonly TimeSpan ReplyLimit = TimeSpan.FromSeconds(30);

    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly object _write = new(), _servers = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<ServiceMessage>> _replies = [];
    private readonly Dictionary<string, IServer> _known = [];
    private readonly Dictionary<string, List<ServiceMessage>> _early = []; // about servers that aren't followed yet
    private readonly ConcurrentDictionary<string, int> _processes = [];
    private readonly Kept _leaveAsked = new(), _stopping = new();
    private int _lastId;
    private volatile bool _lost;

    /// <summary>The servers that ran when this BDS Manager took over.</summary>
    public IReadOnlyList<ServiceServer> Servers { get; private set; } = [];

    /// <summary>No BDS Manager has looked after the servers since the service started: the ones with Auto start are to be started.</summary>
    public bool First { get; private set; }

    public string ServiceVersion { get; private set; } = "";
    public bool Connected => !_lost;

    /// <summary>Another BDS Manager is to take over, or the service has stopped: ServiceMessage.Leave….</summary>
    public event Action<string>? LeaveAsked { add => _leaveAsked.Add(value); remove => _leaveAsked.Remove(value); }

    /// <summary>The service is stopping and stops the servers: ServiceMessage.LeaveStopped or LeaveShutdown.</summary>
    public event Action<string>? Stopping { add => _stopping.Add(value); remove => _stopping.Remove(value); }

    /// <summary>The service is gone without a word.</summary>
    public event Action? Lost;

    private ServiceLink(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1 << 16);
        _writer = new StreamWriter(pipe, new UTF8Encoding(false), 1 << 16);
    }

    /// <summary>Whether a service listens for the BDS Manager in this folder.</summary>
    public static bool IsThere(string pipeName) => WaitNamedPipe(@"\\.\pipe\" + pipeName, 1) || Marshal.GetLastWin32Error() is not 2; // 2: there is none; else it is busy

    /// <summary>
    /// Asks the service to let this BDS Manager look after the servers, and waits for the one that does so now to finish.
    /// </summary>
    /// <param name="takeOver">Also from a BDS Manager that is open in the Windows session of another user.</param>
    /// <param name="expected">The process the pipe has to belong to, when it is known.</param>
    /// <param name="waiting">Told that it has to wait, and for what if that is known.</param>
    public static async Task<ServiceAnswer> ConnectAsync(string pipeName, bool headless, bool takeOver = false, int? expected = null,
        Action<string?>? waiting = null, CancellationToken cancel = default)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous); // the service may not act as this user
        ServiceLink? link = null;
        try
        {
            await pipe.ConnectAsync(5000, cancel);
            if (expected != null && (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var owner) || owner != expected))
                throw new IOException("The connection belongs to another program."); // which can't be trusted with anything
            link = new ServiceLink(pipe);
            link.Write(new ServiceMessage(ServiceMessage.Hello) { Number = ServiceMessage.Protocol, Headless = headless, TakeOver = takeOver, Text = Environment.UserName });
            while (await link._reader.ReadLineAsync(cancel) is { } line)
            {
                if (ServiceMessage.Decode(line) is not { } message) continue;
                switch (message.Kind)
                {
                    case ServiceMessage.Wait: waiting?.Invoke(message.Text); break;
                    case ServiceMessage.Refused:
                        link.Dispose();
                        return new ServiceAnswer(null, message.Text, message.User);
                    case ServiceMessage.Granted:
                        link.Servers = message.Servers ?? [];
                        link.First = message.First;
                        link.ServiceVersion = message.Text ?? "";
                        foreach (var server in link.Servers.Where(s => s.ExitCode == null)) link._processes[ServiceNames.Key(server.Folder)] = server.ProcessId;
                        _ = Task.Run(link.ReadAsync, CancellationToken.None);
                        return new ServiceAnswer(link);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException or ObjectDisposedException) { }
        if (link != null) link.Dispose();
        else await pipe.DisposeAsync();
        return new ServiceAnswer(null);
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _reader.ReadLineAsync() is { } line)
                if (ServiceMessage.Decode(line) is { } message) Handle(message);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        var known = _lost;
        _lost = true;
        foreach (var reply in _replies.Values) reply.TrySetResult(new ServiceMessage(ServiceMessage.Reply) { Text = NotConnected });
        if (!known) Lost?.Invoke();
    }

    private void Handle(ServiceMessage message)
    {
        switch (message.Kind)
        {
            case ServiceMessage.Reply when message.Id is { } id && _replies.TryRemove(id, out var reply): reply.TrySetResult(message); break;
            case ServiceMessage.Line or ServiceMessage.Exited when message.Folder is { } folder:
                lock (_servers)
                {
                    var key = ServiceNames.Key(folder);
                    if (message.Kind == ServiceMessage.Exited) _processes.TryRemove(key, out _);
                    if (_known.TryGetValue(key, out var server)) Tell(server, message);
                    else (_early.TryGetValue(key, out var early) ? early : _early[key] = []).Add(message);
                }
                break;
            case ServiceMessage.Leave: _leaveAsked.Tell(message.Text ?? ""); break;
            case ServiceMessage.StoppingNow: _stopping.Tell(message.Text ?? ""); break;
        }
    }

    /// <summary>
    /// What the service says before anyone listens is kept for the first who does. A BDS Manager that is still starting takes
    /// seconds to get there, and would otherwise never hear that another one is waiting for it to leave.
    /// </summary>
    private sealed class Kept
    {
        private readonly Lock _lock = new();
        private Action<string>? _listeners;
        private string? _early;

        public void Add(Action<string>? listener)
        {
            lock (_lock)
            {
                _listeners += listener;
                if (_early is not { } early || listener == null) return;
                _early = null;
                Task.Run(() => listener(early)); // as always, not on the thread that listens
            }
        }

        public void Remove(Action<string>? listener) { lock (_lock) _listeners -= listener; }

        public void Tell(string what)
        {
            Action<string>? listeners;
            lock (_lock)
            {
                listeners = _listeners;
                if (listeners == null) _early = what;
            }
            listeners?.Invoke(what);
        }
    }

    private static void Tell(IServer server, ServiceMessage message)
    {
        if (message.Kind == ServiceMessage.Line) server.OnLine(new ServiceLine(message.Number ?? 0, message.Text ?? ""));
        else server.OnExited(message.Code ?? -1, message.Stopping);
    }

    private bool Write(ServiceMessage message)
    {
        if (_lost) return false;
        try
        {
            lock (_write)
            {
                _writer.WriteLine(message.Encode());
                _writer.Flush();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { return false; }
    }

    private static string NotConnected => T("The BDS Manager service isn't running.");

    // ───────────────────────────── The servers ─────────────────────────────

    /// <summary>Starts the server in this folder, which <paramref name="server"/> then follows.</summary>
    /// <exception cref="InvalidOperationException">It couldn't be started.</exception>
    public (int ProcessId, DateTime StartedAt) Start(string folder, IServer server)
    {
        var id = Interlocked.Increment(ref _lastId);
        var reply = _replies[id] = new TaskCompletionSource<ServiceMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_servers)
        {
            _early.Remove(ServiceNames.Key(folder));
            _known.Remove(ServiceNames.Key(folder)); // its lines are kept until the process is known
        }
        if (!Write(new ServiceMessage(ServiceMessage.Start) { Id = id, Folder = folder }) || !reply.Task.Wait(ReplyLimit))
        {
            _replies.TryRemove(id, out _);
            throw new InvalidOperationException(NotConnected);
        }
        var answer = reply.Task.Result;
        if (answer.Text is { } problem) throw new InvalidOperationException(problem);
        _processes[ServiceNames.Key(folder)] = answer.ProcessId ?? 0;
        return (answer.ProcessId ?? 0, answer.StartedAt ?? DateTime.Now);
    }

    /// <summary>From here on <paramref name="server"/> hears about the server in this folder, first what came meanwhile.</summary>
    public void Follow(string folder, IServer server)
    {
        lock (_servers)
        {
            var key = ServiceNames.Key(folder);
            _known[key] = server;
            if (!_early.Remove(key, out var early)) return;
            foreach (var message in early) Tell(server, message);
        }
    }

    public bool Send(string folder, string text) => Write(new ServiceMessage(ServiceMessage.Send) { Folder = folder, Text = text });
    public void Kill(string folder) => Write(new ServiceMessage(ServiceMessage.Kill) { Folder = folder });

    /// <summary>What the next BDS Manager has to know about a server, and the last line this one dealt with.</summary>
    public void Note(string folder, long handled, string state) => Write(new ServiceMessage(ServiceMessage.State) { Folder = folder, Number = handled, Text = state });

    /// <summary>The end of this server has been dealt with.</summary>
    public void Forget(string folder) => Write(new ServiceMessage(ServiceMessage.Forget) { Folder = folder });

    public void Ready() => Write(new ServiceMessage(ServiceMessage.Ready));
    public void Busy(string what) => Write(new ServiceMessage(ServiceMessage.Busy) { Text = what });

    /// <summary>This BDS Manager closes: ServiceMessage.Bye…. The servers go on running.</summary>
    public void Bye(string why) => Write(new ServiceMessage(ServiceMessage.Bye) { Text = why });

    /// <summary>Whether this process is a server the service runs.</summary>
    public bool Runs(int processId) => _processes.Values.Contains(processId);

    public void Dispose()
    {
        _lost = true;
        _pipe.Dispose();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "WaitNamedPipeW")]
    private static extern bool WaitNamedPipe(string name, uint timeout);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out int processId);
}
