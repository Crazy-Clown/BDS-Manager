using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BdsManager.Service;

/// <summary>
/// The part of a Windows service that talks to Windows. Done directly, because .NET's own ServiceBase doesn't offer the
/// "preshutdown" notice: with that, Windows waits minutes for the worlds to be saved instead of seconds.
/// </summary>
internal static class WindowsService
{
    private const uint OwnProcess = 0x10;
    private const uint AcceptStop = 1, AcceptPreshutdown = 0x100;
    private const uint ControlStop = 1, ControlInterrogate = 4, ControlPreshutdown = 0xF;
    private const uint StateStopped = 1, StateStartPending = 2, StateStopPending = 3, StateRunning = 4;
    private const uint NoError = 0, ErrorCallNotImplemented = 120, ErrorServiceSpecific = 1066;

    private static HostOptions _options = null!;
    private static HostLog _log = null!;
    private static ServiceHost? _host;
    private static IntPtr _status;
    private static uint _state = StateStartPending, _checkpoint;
    private static readonly object Gate = new();
    private static bool _shutdown;
    private static readonly ManualResetEventSlim StopAsked = new();

    // Kept here: Windows calls them for as long as the process runs.
    private static readonly ServiceMainFunction MainFunction = ServiceMain;
    private static readonly HandlerFunction Handler = Control;

    public static int Run(HostOptions options, HostLog log)
    {
        (_options, _log) = (options, log);
        var table = new[] { new TableEntry { Name = "", Main = Marshal.GetFunctionPointerForDelegate(MainFunction) }, default };
        if (StartServiceCtrlDispatcher(table)) return 0;
        log.Write($"This program is started by Windows as a service: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        return 1;
    }

    private static void ServiceMain(uint count, IntPtr arguments)
    {
        _status = RegisterServiceCtrlHandlerEx("", Handler, IntPtr.Zero);
        if (_status == IntPtr.Zero) return;
        Report(StateStartPending);
        try
        {
            // The first of the arguments is the name of the service.
            var hold = Enumerable.Range(0, (int)count).Any(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(arguments, i * IntPtr.Size)) == ServiceNames.HoldArgument);
            _host = new ServiceHost(_options, _log.Write);
            _host.Start(hold);
        }
        catch (Exception ex)
        {
            _log.Write($"The service couldn't start: {ex}");
            Report(StateStopped, error: 1);
            return;
        }
        Report(StateRunning);
        StopAsked.Wait();
        try { _host.StopAsync(_shutdown, () => Report(StateStopPending)).GetAwaiter().GetResult(); }
        catch (Exception ex) { _log.Write($"Stopping failed: {ex}"); }
        Report(StateStopped);
    }

    private static uint Control(uint control, uint type, IntPtr data, IntPtr context)
    {
        switch (control)
        {
            case ControlStop or ControlPreshutdown:
                _shutdown = control == ControlPreshutdown;
                Report(StateStopPending);
                StopAsked.Set();
                return NoError;
            case ControlInterrogate:
                return NoError;
            default:
                return ErrorCallNotImplemented;
        }
    }

    private static void Report(uint state, uint error = 0)
    {
        lock (Gate)
        {
            if (_state == StateStopped) return;
            _state = state;
            var pending = state is StateStartPending or StateStopPending;
            var status = new ServiceStatus
            {
                Type = OwnProcess,
                State = state,
                Accepted = state == StateRunning ? AcceptStop | AcceptPreshutdown : 0,
                Win32ExitCode = error == 0 ? NoError : ErrorServiceSpecific,
                ServiceExitCode = error,
                Checkpoint = pending ? ++_checkpoint : 0,
                WaitHint = pending ? 20_000u : 0,
            };
            SetServiceStatus(_status, ref status);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TableEntry
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Name;
        public IntPtr Main;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Type, State, Accepted, Win32ExitCode, ServiceExitCode, Checkpoint, WaitHint;
    }

    private delegate void ServiceMainFunction(uint count, IntPtr arguments);
    private delegate uint HandlerFunction(uint control, uint type, IntPtr data, IntPtr context);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartServiceCtrlDispatcherW")]
    private static extern bool StartServiceCtrlDispatcher([In] TableEntry[] table);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegisterServiceCtrlHandlerExW")]
    private static extern IntPtr RegisterServiceCtrlHandlerEx(string name, HandlerFunction handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceStatus(IntPtr handle, ref ServiceStatus status);
}
