using System.Diagnostics;

namespace BdsManager;

/// <summary>
/// Before the window is made: when BDS Manager runs as a Windows service, this BDS Manager asks the service for the servers.
/// It never runs beside another one that looks after the same servers.
/// </summary>
internal static class ServiceStart
{
    public const string HeadlessArgument = "--headless"; // started by the service: without a window or an icon
    public const string RestartArgument = "--restart-service"; // the service is stopped and started first
    public const string WaitArgument = "--wait-service"; // the service ended by an error: Windows starts it again
    public const string StoppedArgument = "--service-stopped"; // someone stopped the service: it is not started without being asked
    public const string OpeningArgument = "--opening"; // the service was set up: the window with its steps goes on, at this place
    public const string AfterArgument = "--after"; // the BDS Manager with this process id closes first

    /// <summary>Exit code of a BDS Manager without a window that can't use the folders.</summary>
    private const int NoAccess = 5;

    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);

    public static bool Has(this string[] args, string argument) => args.Contains(argument, StringComparer.OrdinalIgnoreCase);

    /// <summary>Waits for the BDS Manager that starts this one to close.</summary>
    public static void WaitForPrevious(string[] args)
    {
        var at = Array.IndexOf(args, AfterArgument);
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out var id)) return;
        try
        {
            using var process = Process.GetProcessById(id);
            process.WaitForExit(TimeSpan.FromSeconds(40));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Starts BDS Manager again once this one has closed.</summary>
    public static void StartAgain(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var argument in arguments.Append(AfterArgument).Append(Environment.ProcessId.ToString())) start.ArgumentList.Add(argument);
        Process.Start(start)?.Dispose();
    }

    /// <summary>Connects to the service, if there is one. False if this BDS Manager is to close again.</summary>
    public static bool Connect(string[] args)
    {
        if (ServiceLink.Headless) return ConnectHeadless();
        var installed = ServiceSetup.Installed() != null;
        if (!installed && !ServiceLink.IsThere(ServiceSetup.Name)) return true; // no service: BDS Manager runs the servers itself

        string? problem = null;
        if (installed && args.Has(RestartArgument))
            Working(T("Restarting the Service"), T("The BDS Manager service stops the servers safely and starts again."), () => problem = ServiceSetup.Stop(TimeSpan.FromMinutes(4)));
        // It may come back by itself, such as after an update of the service, or when Windows starts it again after an error.
        else if (installed && args.Has(WaitArgument)) // Windows waits up to 45 seconds
            Working(T("Waiting for the Service"), T("The BDS Manager service has stopped. BDS Manager looks whether it starts again."), () => ServiceSetup.WaitFor(ServiceState.Running, TimeSpan.FromSeconds(60)));
        else if (installed && (args.Has(StoppedArgument) || ServiceSetup.Status().State == ServiceState.Stopped))
        {
            // Restarting it in Windows' list of services stops it first, too. And someone who signs in may be faster than the service.
            var wait = args.Has(StoppedArgument) ? 10 : args.Has("--minimized") ? 30 : 0;
            var runs = false;
            if (wait > 0) Working(T("Waiting for the Service"), T("The BDS Manager service has stopped. BDS Manager looks whether it starts again."), () => runs = ServiceSetup.WaitFor(ServiceState.Running, TimeSpan.FromSeconds(wait)));
            while (!runs)
            {
                var answer = AskToStart();
                if (answer == StoppedAnswer.Close) return false;
                if (answer == StoppedAnswer.Again) break; // started below
                if (TurnOff()) return true;
            }
        }

        var takeOver = false;
        while (true)
        {
            if (installed && problem == null) problem = StartIfStopped();
            if (problem != null)
            {
                StoppingWindow.EndOpening(); // not beside a question
                switch (AskAboutStopped(problem))
                {
                    case StoppedAnswer.Again: problem = StartWithPermission(); continue;
                    case StoppedAnswer.Off when TurnOff(): return true;
                    case StoppedAnswer.Off: continue;
                    default: return false;
                }
            }
            ServiceAnswer? answer = null;
            Working(T("Opening BDS Manager"), T("The BDS Manager in the background finishes what it is doing. The servers go on running."),
                () => answer = ServiceLink.ConnectAsync(ServiceSetup.Name, headless: false, takeOver, installed ? ServiceSetup.Status().ProcessId : null).GetAwaiter().GetResult());
            takeOver = false;
            if (answer?.Link == null) StoppingWindow.EndOpening();
            switch (answer)
            {
                case { Link: { } link }:
                    ServiceLink.Current = link;
                    return true;
                case { Refused: ServiceMessage.RefusedInUse }:
                    if (!Prompt.YesNo(null, answer.User is { Length: > 0 } user
                            ? T($"BDS Manager is open in the Windows session of {user}. Open it here instead?\n\nIt closes there. The servers go on running.")
                            : T("BDS Manager is being opened somewhere else. Open it here instead?"), TaskDialogIcon.Information, T("BDS Manager is already open"))) return false;
                    takeOver = true;
                    break;
                case { Refused: ServiceMessage.RefusedNoAnswer }:
                    Prompt.Message(null, T("The BDS Manager that is open in the other Windows session didn't close. Close it there first, or end it in Task Manager."), TaskDialogIcon.Warning);
                    return false;
                case { Refused: ServiceMessage.RefusedProtocol }:
                    if (!Prompt.YesNo(null, T("The service of an earlier version of BDS Manager is still running. It has to be restarted to work with this version: the servers are stopped safely and started again.\n\nRestart it now?"),
                            TaskDialogIcon.Information, T("The service has to be restarted"))) return false;
                    Unpack();
                    Working(T("Restarting the Service"), T("The BDS Manager service stops the servers safely and starts again."), () => problem = ServiceSetup.Stop(TimeSpan.FromMinutes(4)));
                    break;
                case { Refused: ServiceMessage.RefusedStopping }:
                    Working(T("Waiting for the Service"), T("The BDS Manager service is stopping."), () => ServiceSetup.WaitFor(ServiceState.Stopped, TimeSpan.FromMinutes(4)));
                    break;
                default:
                    problem = installed ? T("BDS Manager got no answer from the service. It may have been set up by another Windows user of this PC.")
                        : T("BDS Manager got no answer from the service.");
                    if (!installed) { Prompt.Message(null, problem, TaskDialogIcon.Error); return false; }
                    break;
            }
        }
    }

    private static bool ConnectHeadless()
    {
        if (!AppSettings.DataBesideExe) { Environment.ExitCode = NoAccess; return false; } // it would begin with settings of its own
        var answer = ServiceLink.ConnectAsync(ServiceSetup.Name, headless: true).GetAwaiter().GetResult();
        ServiceLink.Current = answer.Link;
        return answer.Link != null; // refused: someone opened BDS Manager meanwhile
    }

    private static string? StartIfStopped()
    {
        if (ServiceSetup.Status().State is ServiceState.Running && ServiceLink.IsThere(ServiceSetup.Name)) return null;
        string? problem = null;
        Working(T("Starting the Service"), T("The BDS Manager service is starting."), () =>
        {
            if (ServiceSetup.Status().State == ServiceState.Stopping) ServiceSetup.WaitFor(ServiceState.Stopped, TimeSpan.FromMinutes(4));
            if (ServiceSetup.Status().State == ServiceState.Stopped) problem = ServiceSetup.Start();
            if (problem != null) return;
            var clock = Stopwatch.StartNew();
            while (!ServiceLink.IsThere(ServiceSetup.Name))
            {
                if (clock.Elapsed > StartLimit || ServiceSetup.Status().State == ServiceState.Stopped)
                {
                    problem = T($"The service didn't start. {Path.Combine(ServiceSetup.Folder, "service.log")} says why.");
                    return;
                }
                Thread.Sleep(200);
            }
        });
        return problem;
    }

    private static string? StartWithPermission()
    {
        string? problem = null;
        Working(T("Starting the Service"), T("The BDS Manager service is starting."), () => problem = ServiceSetup.StartElevatedAsync().GetAwaiter().GetResult());
        return problem == "" ? T("Windows didn't get permission to start the service.") : problem;
    }

    private enum StoppedAnswer { Again, Off, Close }

    private static StoppedAnswer AskAboutStopped(string problem)
    {
        var again = new TaskDialogButton(T("Try Again"));
        var off = new TaskDialogButton(T("Turn the Service Off")) { Tag = ButtonKind.Caution };
        var close = new TaskDialogButton(T("Close"));
        var answer = Prompt.Show(null, new TaskDialogPage
        {
            Heading = T("The BDS Manager service isn't available"),
            Text = T($"BDS Manager is set to run as a Windows service, and it can't reach it.\n\n{problem}\n\nWith the service off, BDS Manager runs the servers itself, as long as it is open."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { again, off, close },
            DefaultButton = again,
            AllowCancel = true,
        }, general: true);
        return answer == again ? StoppedAnswer.Again : answer == off ? StoppedAnswer.Off : StoppedAnswer.Close;
    }

    /// <summary>The service was stopped by someone: it is only started if the user wants that.</summary>
    private static StoppedAnswer AskToStart()
    {
        var start = new TaskDialogButton(T("Start the Service"));
        var off = new TaskDialogButton(T("Turn the Service Off")) { Tag = ButtonKind.Caution };
        var close = new TaskDialogButton(T("Close"));
        var answer = Prompt.Show(null, new TaskDialogPage
        {
            Heading = T("Start the BDS Manager service?"),
            Text = T("The service was stopped, so the Minecraft servers don't run. It also starts by itself the next time Windows starts.\n\nWith the service off, BDS Manager runs the servers itself, as long as it is open."),
            Icon = TaskDialogIcon.Information,
            Buttons = { start, off, close },
            DefaultButton = start,
            AllowCancel = true,
        }, general: true);
        return answer == start ? StoppedAnswer.Again : answer == off ? StoppedAnswer.Off : StoppedAnswer.Close;
    }

    private static bool TurnOff()
    {
        var settings = AppSettings.Load();
        string? problem = null;
        Working(T("Turning the Service Off"), T("The servers are stopped safely first."), () => problem = ServiceSetup.TurnOffAsync(ServiceSwitch.FoldersOf(settings)).GetAwaiter().GetResult());
        if (problem == null)
        {
            ServiceSwitch.EncryptAgain(settings, forService: false);
            return true;
        }
        if (problem != "") Prompt.Message(null, T($"The service could not be turned off.\n\n{problem}"), TaskDialogIcon.Error);
        return false;
    }

    /// <summary>The files of the service of this version, for its next start. What went wrong doesn't matter: the ones there go on working.</summary>
    public static int Unpack()
    {
        try { return ServiceSetup.Installed() == null ? 0 : ServiceSetup.UnpackFiles(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>To the log of the service, from the BDS Manager without a window.</summary>
    public static void NoteError(Exception error)
    {
        try { File.AppendAllText(Path.Combine(ServiceSetup.Folder, "service.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  Error in BDS Manager: {error}{Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Working(string title, string text, Action work) => UpdateWindow.While(_ => work(), title, text);
}
