using BdsManager.Service;

// Windows starts this as a service, with: --app <BDS-Manager.exe> --user <the Windows user whose BDS Manager may connect>.
// With --console first it runs without being installed, until Enter is pressed or its input ends: for testing.

var console = args.Length > 0 && args[0] == "--console";
var folder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
var log = new HostLog(folder);
if (HostOptions.TryParse(console ? args[1..] : args, folder) is not { } options)
{
    log.Write("Started without the arguments it needs: --app <BDS-Manager.exe> [--user <SID>]");
    return 2;
}
AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write($"The service ended with an error: {e.ExceptionObject}");
Environment.CurrentDirectory = Path.GetDirectoryName(options.App)!;

if (!console) return WindowsService.Run(options, log);

using var host = new ServiceHost(options, log.Write);
host.Start();
Console.In.ReadLine();
await host.StopAsync();
return 0;
