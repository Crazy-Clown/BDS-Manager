using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace BdsManager.Service;

/// <summary>What the service is told when Windows starts it (HostOptions.TryParse).</summary>
/// <param name="App">BDS-Manager.exe.</param>
/// <param name="Users">The Windows users whose BDS Manager may connect.</param>
/// <param name="StartHeadless">Whether a BDS Manager without a window is kept beside it while nobody has one open.</param>
internal sealed record HostOptions(string App, string PipeName, string Folder, IReadOnlyList<SecurityIdentifier> Users, bool StartHeadless = true)
{
    public string ServerExe { get; init; } = "bedrock_server.exe";
    public TimeSpan StopLimit { get; init; } = TimeSpan.FromSeconds(120);
    public TimeSpan LeaveLimit { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan UpdateHold { get; init; } = TimeSpan.FromMinutes(3);

    public static HostOptions? TryParse(IReadOnlyList<string> args, string folder)
    {
        string? app = null;
        List<SecurityIdentifier> users = [];
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "--app") app = args[++i];
            else if (args[i] == "--user")
            {
                try { users.Add(new SecurityIdentifier(args[++i])); }
                catch (ArgumentException) { return null; }
            }
        }
        if (app == null || !Path.IsPathFullyQualified(app)) return null;
        return new HostOptions(app, ServiceNames.For(Path.GetDirectoryName(app)!), folder, users);
    }
}

/// <summary>
/// The service itself. It runs the servers and lets one BDS Manager at a time look after them: the one a user has open, or
/// else one without a window that it starts itself. The servers go on running while one hands over to the other.
/// </summary>
internal sealed class ServiceHost : IDisposable
{
    private readonly HostOptions _options;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, HostedServer> _servers = [];
    private readonly CancellationTokenSource _closing = new();
    private Client? _active;
    private Client? _waiting;
    private DateTime _leaveBy;
    private bool _first = true;
    private bool _stopping;
    private Process? _headless;
    private DateTime _headlessNotBefore;
    private DateTime _headlessStarted;
    private int _headlessFailures;
    private Task _accepting = Task.CompletedTask, _watching = Task.CompletedTask;

    public ServiceHost(HostOptions options, Action<string> log)
    {
        _options = options;
        _log = log;
    }

    /// <param name="hold">A BDS Manager with a window connects in a moment: none without is started before a minute has passed.</param>
    public void Start(bool hold = false)
    {
        if (hold) _headlessNotBefore = DateTime.Now.AddMinutes(1);
        EndLeftovers();
        _accepting = Task.Run(AcceptAsync);
        _watching = Task.Run(WatchAsync);
        _log($"The service is running (version {Version}) for {_options.App}.");
    }

    public static string Version { get; } = typeof(ServiceHost).Assembly.GetName().Version!.ToString(3);

    // ───────────────────────────── The pipe ─────────────────────────────

    private NamedPipeServerStream NewPipe(bool first)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        // Only from this PC: a named pipe can otherwise be reached over the network as well.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        using var self = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(self.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        foreach (var user in _options.Users) security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(_options.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0), 0, 0, security); // the first: nobody else may listen under this name
    }

    private async Task AcceptAsync()
    {
        var first = true;
        while (!_closing.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = NewPipe(first);
                first = false;
                await pipe.WaitForConnectionAsync(_closing.Token);
                var client = new Client(pipe);
                pipe = null;
                _ = Task.Run(() => ReadAsync(client));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log($"The connection for BDS Manager couldn't be opened: {ex.Message}");
                try { await Task.Delay(2000, _closing.Token); }
                catch (OperationCanceledException) { return; }
            }
            finally { pipe?.Dispose(); }
        }
    }

    private sealed class Client(NamedPipeServerStream pipe)
    {
        private readonly Channel<ServiceMessage> _out = Channel.CreateUnbounded<ServiceMessage>();
        public NamedPipeServerStream Pipe => pipe;
        public bool Headless { get; set; }
        public string User { get; set; } = "";
        public int ProcessId { get; } = GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) ? id : 0;
        public bool ToldToLeave { get; set; }
        public string? Farewell { get; set; }

        /// <summary>It said goodbye or its connection has ended: it is only its program that still has to close.</summary>
        public bool Leaving => Farewell != null || Disconnected;
        public bool Disconnected { get; set; }

        /// <summary>Queued, so a BDS Manager that is slow to read never holds up a server.</summary>
        public void Send(ServiceMessage message) => _out.Writer.TryWrite(message);

        /// <summary>What was queued is still sent, then the connection ends.</summary>
        public void Finish() => _out.Writer.TryComplete();

        public async Task WriteAsync()
        {
            try
            {
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1 << 16, leaveOpen: true);
                await foreach (var message in _out.Reader.ReadAllAsync())
                {
                    await writer.WriteLineAsync(message.Encode());
                    if (_out.Reader.Count == 0) await writer.FlushAsync();
                }
                await writer.FlushAsync();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { } // it is gone
        }
    }

    private async Task ReadAsync(Client client)
    {
        var writing = client.WriteAsync();
        try
        {
            using var reader = new StreamReader(client.Pipe, new UTF8Encoding(false), false, 1 << 16, leaveOpen: true);
            while (await reader.ReadLineAsync(_closing.Token) is { } line)
                if (ServiceMessage.Decode(line) is { } message) Handle(client, message);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        lock (_gate) client.Disconnected = true;
        client.Finish();
        await Task.WhenAny(writing, Task.Delay(2000));
        // Its program has to have ended before the next one begins: both use the same files.
        await WaitForEndAsync(client.ProcessId, client.Farewell == null ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(30));
        client.Pipe.Dispose();
        Gone(client);
    }

    private static async Task WaitForEndAsync(int processId, TimeSpan limit)
    {
        if (processId == 0 || processId == Environment.ProcessId) return; // the second: tests
        try
        {
            using var process = Process.GetProcessById(processId);
            using var cancel = new CancellationTokenSource(limit);
            await process.WaitForExitAsync(cancel.Token);
        }
        // Closed already, or a program of a user whose processes the service may not look at: give it a moment.
        catch (ArgumentException) { }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { await Task.Delay(1500); }
    }

    // ───────────────────────────── Who looks after the servers ─────────────────────────────

    private void Handle(Client client, ServiceMessage message)
    {
        lock (_gate)
        {
            if (message.Kind == ServiceMessage.Hello) { Welcome(client, message); return; }
            if (message.Kind == ServiceMessage.Bye)
            {
                client.Farewell = message.Text ?? ServiceMessage.ByeClosing;
                if (client == _active && client.Farewell == ServiceMessage.ByeUpdating) _headlessNotBefore = DateTime.Now + _options.UpdateHold;
                return;
            }
            if (client != _active) return; // only the one in charge
            switch (message.Kind)
            {
                case ServiceMessage.Start: StartServer(client, message); break;
                case ServiceMessage.Send when Known(message) is { } server && message.Text is { } text: server.Send(text); break;
                case ServiceMessage.Kill: Known(message)?.Kill(); break;
                case ServiceMessage.State: Known(message)?.Note(message.Number ?? 0, message.Text); break;
                case ServiceMessage.Forget when Known(message) is { IsRunning: false } ended: _servers.Remove(ServiceNames.Key(ended.Folder)); break;
                case ServiceMessage.Ready: _first = false; break;
                case ServiceMessage.Busy when client.ToldToLeave:
                    _leaveBy = DateTime.Now + _options.LeaveLimit;
                    _waiting?.Send(new ServiceMessage(ServiceMessage.Wait) { Text = message.Text });
                    break;
            }
        }
    }

    private HostedServer? Known(ServiceMessage message) =>
        message.Folder is { } folder && _servers.TryGetValue(ServiceNames.Key(folder), out var server) ? server : null;

    private void Welcome(Client client, ServiceMessage hello)
    {
        client.Headless = hello.Headless;
        client.User = hello.Text ?? "";
        string? refused =
            _stopping ? ServiceMessage.RefusedStopping :
            hello.Number != ServiceMessage.Protocol ? ServiceMessage.RefusedProtocol :
            _waiting is { Disconnected: false } || (client.Headless && _active != null) ? ServiceMessage.RefusedInUse :
            _active is { Headless: false, Leaving: false } && !hello.TakeOver ? ServiceMessage.RefusedInUse : null;
        if (refused != null)
        {
            Refuse(client, refused);
            return;
        }
        if (_active == null)
        {
            Grant(client);
            return;
        }
        _waiting = client;
        client.Send(new ServiceMessage(ServiceMessage.Wait));
        TellToLeave(_active, ServiceMessage.LeaveTakeover);
    }

    private void Refuse(Client client, string why)
    {
        client.Send(new ServiceMessage(ServiceMessage.Refused) { Text = why, User = _active?.User });
        client.Finish();
    }

    private void TellToLeave(Client client, string why)
    {
        if (client.ToldToLeave) return;
        client.ToldToLeave = true;
        _leaveBy = DateTime.Now + _options.LeaveLimit;
        client.Send(new ServiceMessage(ServiceMessage.Leave) { Text = why });
    }

    /// <summary>From here on this BDS Manager gets every line, after those it hasn't seen yet.</summary>
    private void Grant(Client client)
    {
        _active = client;
        if (client.Headless) _log("The BDS Manager without a window looks after the servers.");
        else _log($"The BDS Manager of {client.User} looks after the servers.");
        client.Send(new ServiceMessage(ServiceMessage.Granted) { First = _first, Text = Version, Servers = [.. _servers.Values.Select(s => s.Snapshot())] });
    }

    private void Gone(Client client)
    {
        lock (_gate)
        {
            if (client == _waiting) _waiting = null;
            if (client != _active) return;
            _active = null;
            var updating = client.Farewell == ServiceMessage.ByeUpdating;
            _log(updating ? "BDS Manager is restarting." : client.Farewell != null ? "BDS Manager has left." : "BDS Manager ended without saying so.");
            if (_stopping) return;
            if (_waiting is { } next)
            {
                _waiting = null;
                Grant(next);
            }
            else if (!updating) _headlessNotBefore = DateTime.Now.AddSeconds(client.Farewell != null ? 0 : 2);
        }
    }

    /// <summary>Starts a BDS Manager without a window when there is none, and sees to one that doesn't leave.</summary>
    private async Task WatchAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            try { await Task.Delay(300, _closing.Token); }
            catch (OperationCanceledException) { return; }
            lock (_gate)
            {
                if (_stopping) return;
                if (_active is { ToldToLeave: true } && _waiting != null && DateTime.Now > _leaveBy)
                {
                    if (_active.Headless)
                    {
                        _log("The BDS Manager without a window didn't leave in time, so it is ended.");
                        EndHeadless();
                        _leaveBy = DateTime.Now + _options.LeaveLimit;
                    }
                    else
                    {
                        Refuse(_waiting, ServiceMessage.RefusedNoAnswer);
                        _waiting = null;
                        _active.ToldToLeave = false; // it may be asked again
                    }
                }
                KeepHeadless();
            }
        }
    }

    private void KeepHeadless()
    {
        if (_headless is { } running)
        {
            if (!running.HasExited)
            {
                if (_headlessFailures > 0 && DateTime.Now - _headlessStarted > TimeSpan.FromMinutes(5)) _headlessFailures = 0;
                return;
            }
            var lasted = DateTime.Now - _headlessStarted;
            if (_active == null && running.ExitCode != 0)
            {
                // One that can't run isn't started over and over: 5 seconds, 10, 20 … up to 5 minutes.
                _headlessFailures = lasted > TimeSpan.FromMinutes(5) ? 1 : _headlessFailures + 1;
                var wait = TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, _headlessFailures - 1)));
                _log($"The BDS Manager without a window ended with error {running.ExitCode}. It is started again in {wait.TotalSeconds:N0} seconds.");
                _headlessNotBefore = DateTime.Now + wait;
            }
            running.Dispose();
            _headless = null;
        }
        if (!_options.StartHeadless || _active != null || _waiting != null || DateTime.Now < _headlessNotBefore) return;
        try
        {
            var start = new ProcessStartInfo(_options.App) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(_options.App)! };
            start.ArgumentList.Add("--headless");
            _headless = Process.Start(start);
            _headlessStarted = DateTime.Now;
            _headlessNotBefore = DateTime.Now.AddSeconds(5);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            _headlessFailures++;
            _headlessNotBefore = DateTime.Now.AddSeconds(Math.Min(300, 5 * Math.Pow(2, _headlessFailures - 1)));
            _log($"BDS Manager couldn't be started: {ex.Message}");
        }
    }

    private void EndHeadless()
    {
        // The one in charge, which after an update of BDS Manager wasn't started by the service itself.
        try
        {
            if (_active is { Headless: true } active && active.ProcessId != Environment.ProcessId)
            {
                using var process = Process.GetProcessById(active.ProcessId);
                process.Kill(entireProcessTree: true);
            }
            else if (_headless is { HasExited: false }) _headless.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
    }

    // ───────────────────────────── The servers ─────────────────────────────

    private void StartServer(Client client, ServiceMessage message)
    {
        var answer = new ServiceMessage(ServiceMessage.Reply) { Id = message.Id };
        try
        {
            if (_stopping) throw new InvalidOperationException("The BDS Manager service is stopping.");
            if (message.Folder is not { } folder || !Path.IsPathFullyQualified(folder)) throw new InvalidOperationException("No server folder was given.");
            var key = ServiceNames.Key(folder);
            if (_servers.TryGetValue(key, out var there) && there.IsRunning) throw new InvalidOperationException("The server is already running.");
            var server = new HostedServer(folder, _options.ServerExe, _gate, LineCame, ServerEnded);
            _servers[key] = server;
            server.LetRead([.. _options.Users, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)]);
            NoteRunning();
            _log($"Server started: {folder} (process {server.ProcessId}).");
            answer = answer with { ProcessId = server.ProcessId, StartedAt = server.StartedAt };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
        {
            answer = answer with { Text = ex.Message };
        }
        client.Send(answer);
    }

    private void LineCame(HostedServer server, ServiceLine line) =>
        _active?.Send(new ServiceMessage(ServiceMessage.Line) { Folder = server.Folder, Number = line.Number, Text = line.Text });

    private void ServerEnded(HostedServer server)
    {
        _log($"Server ended: {server.Folder} (exit code {server.ExitCode}{(server.Stopping ? "" : ", without being stopped")}).");
        _active?.Send(new ServiceMessage(ServiceMessage.Exited) { Folder = server.Folder, ProcessId = server.ProcessId, Code = server.ExitCode, Stopping = server.Stopping });
        NoteRunning();
    }

    private sealed record Leftover(int ProcessId, DateTime StartedAt);

    private string RunningFile => Path.Combine(_options.Folder, "running.json");

    /// <summary>Which processes are servers of the service, for the case that the service itself is ended.</summary>
    private void NoteRunning()
    {
        try { File.WriteAllText(RunningFile, JsonSerializer.Serialize(_servers.Values.Where(s => s.IsRunning).Select(s => new Leftover(s.ProcessId, s.StartedAt)))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Servers that still run although the service that ran them was ended: nobody can stop them safely or read their console
    /// any more, and they would keep their worlds and ports in use.
    /// </summary>
    private void EndLeftovers()
    {
        List<Leftover> left;
        try { left = File.Exists(RunningFile) ? JsonSerializer.Deserialize<List<Leftover>>(File.ReadAllText(RunningFile)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return; }
        foreach (var one in left)
        {
            try
            {
                using var process = Process.GetProcessById(one.ProcessId);
                if (process.ProcessName != Path.GetFileNameWithoutExtension(_options.ServerExe) || (process.StartTime - one.StartedAt).Duration() > TimeSpan.FromSeconds(2)) continue;
                _log($"A server was still running after the service had ended unexpectedly (process {one.ProcessId}). It is ended, so it can be started again.");
                process.Kill();
                process.WaitForExit(10_000);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        NoteRunning();
    }

    // ───────────────────────────── The end ─────────────────────────────

    /// <summary>Stops every server safely, then the BDS Manager without a window. An open one closes too, or waits for the service to come back.</summary>
    /// <param name="shutdown">Windows is going down.</param>
    /// <param name="progress">Called now and then while it takes: Windows wants to hear that it goes on.</param>
    public async Task StopAsync(bool shutdown = false, Action? progress = null)
    {
        List<HostedServer> running;
        lock (_gate)
        {
            if (_stopping) return;
            _stopping = true;
            _log(shutdown ? "Windows is shutting down: the service stops." : "The service stops.");
            if (_waiting != null) Refuse(_waiting, ServiceMessage.RefusedStopping);
            _active?.Send(new ServiceMessage(ServiceMessage.StoppingNow) { Text = shutdown ? ServiceMessage.LeaveShutdown : ServiceMessage.LeaveStopped });
            running = [.. _servers.Values.Where(s => s.IsRunning)];
            foreach (var server in running) server.Send("stop");
        }
        var ended = Task.WhenAll(running.Select(s => s.Ended));
        await WaitAsync(ended, _options.StopLimit, progress);
        foreach (var server in running.Where(s => s.IsRunning))
        {
            _log($"The server in {server.Folder} didn't stop within {_options.StopLimit.TotalSeconds:N0} seconds, so it is ended.");
            server.Kill();
        }
        await WaitAsync(ended, TimeSpan.FromSeconds(5), progress);

        lock (_gate)
        {
            if (_active != null) TellToLeave(_active, shutdown ? ServiceMessage.LeaveShutdown : ServiceMessage.LeaveStopped);
        }
        var until = DateTime.Now.AddSeconds(10);
        while (DateTime.Now < until && (_active != null || _headless is { HasExited: false }))
        {
            progress?.Invoke();
            await Task.Delay(100);
        }
        EndHeadless();
        _closing.Cancel();
        await Task.WhenAny(Task.WhenAll(_accepting, _watching), Task.Delay(2000));
        _log("The service has stopped.");
    }

    private static async Task WaitAsync(Task task, TimeSpan limit, Action? progress)
    {
        var until = DateTime.Now + limit;
        while (!task.IsCompleted && DateTime.Now < until)
        {
            progress?.Invoke();
            await Task.WhenAny(task, Task.Delay(1000));
        }
    }

    internal int? HeadlessProcess => _headless is { HasExited: false } running ? running.Id : null;

    public void Dispose()
    {
        _closing.Cancel();
        _headless?.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out int processId);
}
