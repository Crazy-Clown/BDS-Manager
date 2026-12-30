using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace BdsManager;

/// <summary>The BDS Manager service as Windows has it.</summary>
/// <param name="Users">The Windows users whose BDS Manager may connect to it.</param>
internal sealed record InstalledService(string Name, IReadOnlyList<SecurityIdentifier> Users);

/// <summary>The service of another copy of BDS Manager on this PC.</summary>
internal sealed record OtherService(string Name, string AppFolder);

/// <summary>Windows Firewall rules that are made anew when the service is repaired: they name programs, which a move puts elsewhere.</summary>
internal sealed class ServiceFirewall
{
    public List<FirewallEntry> Servers { get; set; } = [];

    /// <summary>The programs in the old folder, whose rules go.</summary>
    public List<string> Gone { get; set; } = [];

    public string? WebProgram { get; set; }
    public int WebPort { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => Servers.Count > 0 || WebProgram != null;

    /// <summary>Makes them, as administrator. What went wrong, or null.</summary>
    public string? Apply()
    {
        List<string> problems = [];
        void Do(Func<Task<FirewallResult>> make)
        {
            if (Task.Run(make).GetAwaiter().GetResult() is { Outcome: not FirewallOutcome.Updated } result) problems.Add(result.Error ?? result.Outcome.ToString());
        }
        if (Servers.Count > 0) Do(() => FirewallRules.ApplyAsync(Servers, Gone));
        if (WebProgram is { } web) Do(() => FirewallRules.ApplyWebUiAsync(web, WebPort));
        return problems.Count == 0 ? null : string.Join("\n", problems);
    }
}

/// <summary>What is done to turn the service on or off or to repair it, for the window that shows how far it is.</summary>
internal enum ServiceStep { Servers, Permission, Stop, Folders, SetUp, Remove, Firewall, Start, Open }

internal enum ServiceState { Gone, Stopped, Starting, Running, Stopping }

/// <summary>
/// "Run as a Windows service": puts the service of this copy of BDS Manager in place and takes it away again. Changing that
/// needs an administrator, so it is done by a BDS Manager without a window that Windows asks permission for
/// (<see cref="Argument"/>). The service has a Windows account of its own that can use BDS Manager's folders and little else.
/// </summary>
internal static class ServiceSetup
{
    public const string Argument = "--service";
    private const string On = "on", Off = "off", StartIt = "start", Allow = "allow", RemoveOther = "remove-other";
    private const int DoneWithoutFirewall = 3;
    private const string FilePrefix = "BdsManager.service.";

    public static string Folder => Path.Combine(AppSettings.AppDataDirectory, "service");
    public static string ExePath => Path.Combine(Folder, ServiceNames.ExeName);
    public static string AppFolder => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    public static string Name { get; } = ServiceNames.For(AppContext.BaseDirectory);

    // ───────────────────────────── What Windows has ─────────────────────────────

    /// <summary>The service of this copy of BDS Manager, or null if it isn't set up. Any user can read this.</summary>
    public static InstalledService? Installed() => Installed(Name, ExePath);

    internal static InstalledService? Installed(string name, string exe)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command || key.GetValue("DeleteFlag") != null) return null;
            return Parse(name, command, exe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    internal static InstalledService? Parse(string name, string command, string exe)
    {
        if (command.Split('"') is not [_, var program, ..] parts || !string.Equals(program, exe, StringComparison.OrdinalIgnoreCase)) return null;
        List<SecurityIdentifier> users = [];
        var words = parts[^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < words.Length; i++)
            if (words[i] == "--user") try { users.Add(new SecurityIdentifier(words[i + 1])); } catch (ArgumentException) { }
        return new InstalledService(name, users);
    }

    /// <summary>
    /// The services of other folders, such as of the one BDS Manager was copied from. Not the one it was moved from as a
    /// whole: that one has no program any more, and goes by itself with the next repair.
    /// </summary>
    public static List<OtherService> Others()
    {
        List<OtherService> others = [];
        try
        {
            using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            foreach (var name in services?.GetSubKeyNames() ?? [])
                if (!name.Equals(Name, StringComparison.OrdinalIgnoreCase) && Other(name) is { } other && (name != KnownName() || HasProgram(name))) others.Add(other);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return others;
    }

    private static OtherService? Other(string name)
    {
        if (!name.StartsWith("BDSManager-", StringComparison.OrdinalIgnoreCase)) return null;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        return key?.GetValue("DeleteFlag") == null && key?.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string command
            && AppFolderIn(command) is { } folder ? new OtherService(name, folder) : null;
    }

    /// <summary>The folder of BDS Manager in the command of a service. Null if it isn't one of BDS Manager.</summary>
    internal static string? AppFolderIn(string command) =>
        command.Split('"') is [_, var program, " --app ", var app, ..] && Path.GetFileName(program).Equals(ServiceNames.ExeName, StringComparison.OrdinalIgnoreCase)
            && Path.IsPathFullyQualified(app) ? Path.GetDirectoryName(app) : null;

    internal static string CommandFor(string exe, string app, SecurityIdentifier user) => $"\"{exe}\" --app \"{app}\" --user {user.Value}";

    /// <summary>Whether it runs, and its process.</summary>
    public static (ServiceState State, int ProcessId) Status() => Status(Name);

    private static (ServiceState State, int ProcessId) Status(string name)
    {
        using var manager = OpenSCManager(null, null, ScConnect);
        if (manager.IsInvalid) return (ServiceState.Gone, 0);
        using var service = OpenService(manager, name, QueryStatus);
        if (service.IsInvalid || !QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ProcessStatus>(), out _)) return (ServiceState.Gone, 0);
        return (status.State switch { 1 => ServiceState.Stopped, 2 or 5 => ServiceState.Starting, 3 => ServiceState.Stopping, _ => ServiceState.Running }, status.ProcessId);
    }

    /// <summary>Who has to be able to use the folders of BDS Manager that are closed to others: this user, and with the service on, its users and its account.</summary>
    public static IReadOnlyList<SecurityIdentifier> OwnUsers()
    {
        using var self = WindowsIdentity.GetCurrent();
        return Installed() is { } service ? [.. service.Users.Append(ServiceNames.Sid(service.Name)).Append(self.User!).Distinct()] : [self.User!];
    }

    // ───────────────────────────── Starting and stopping ─────────────────────────────

    /// <summary>
    /// Starts the service, which its users may do. It is told that a BDS Manager with a window is about to connect, so it
    /// doesn't start one without. What went wrong, or null.
    /// </summary>
    public static string? Start()
    {
        using var manager = OpenSCManager(null, null, ScConnect);
        using var service = OpenService(manager, Name, StartService_ | QueryStatus);
        if (service.IsInvalid || !StartService(service, 1, [ServiceNames.HoldArgument]))
        {
            var error = Marshal.GetLastWin32Error();
            return error == AlreadyRunning ? null : new Win32Exception(error).Message;
        }
        return null;
    }

    /// <summary>Stops the service, and with it the servers safely. What went wrong, or null.</summary>
    public static string? Stop(TimeSpan limit) => Stop(Name, limit);

    private static string? Stop(string name, TimeSpan limit)
    {
        using var manager = OpenSCManager(null, null, ScConnect);
        using var service = OpenService(manager, name, StopService | QueryStatus);
        if (service.IsInvalid) return new Win32Exception(Marshal.GetLastWin32Error()).Message;
        if (!ControlService(service, 1, out _) && Marshal.GetLastWin32Error() is var error and not (NotActive or CantAcceptNow)) return new Win32Exception(error).Message;
        return WaitFor(name, ServiceState.Stopped, limit) ? null : T("The service didn't stop in time.");
    }

    public static bool WaitFor(ServiceState wanted, TimeSpan limit) => WaitFor(Name, wanted, limit);

    private static bool WaitFor(string name, ServiceState wanted, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var state = Status(name).State;
            if (state == wanted || (wanted == ServiceState.Stopped && state == ServiceState.Gone)) return true;
            if (clock.Elapsed > limit) return false;
            Thread.Sleep(200);
        }
    }

    // ───────────────────────────── The files ─────────────────────────────

    /// <summary>
    /// The service's files, which a published BDS-Manager.exe carries as it does those of the web server. Files in use are
    /// moved aside, so a new version of the service is there when it starts the next time. Returns how many were written.
    /// </summary>
    public static int UnpackFiles() => UnpackFiles(typeof(ServiceSetup).Assembly, Folder);

    internal static int UnpackFiles(System.Reflection.Assembly from, string folder)
    {
        var written = 0;
        foreach (var resource in from.GetManifestResourceNames().Where(r => r.StartsWith(FilePrefix, StringComparison.Ordinal)))
        {
            using var stream = from.GetManifestResourceStream(resource)!;
            using var carried = new MemoryStream();
            stream.CopyTo(carried);
            var bytes = carried.ToArray();
            var path = Path.Combine(folder, resource[FilePrefix.Length..]);
            var aside = path + ".old";
            try { File.Delete(aside); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { aside = path + $".{Guid.NewGuid():N}.old"; } // still in use
            if (File.Exists(path))
            {
                if (File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
                File.Move(path, aside);
            }
            File.WriteAllBytes(path, bytes);
            written++;
        }
        return written;
    }

    /// <summary>This BDS Manager can put the service in place: a build for development can't, unless its files are there.</summary>
    public static bool HasFiles => typeof(ServiceSetup).Assembly.GetManifestResourceNames().Any(r => r.StartsWith(FilePrefix, StringComparison.Ordinal)) || File.Exists(ExePath);

    // ───────────────────────────── With permission from Windows ─────────────────────────────

    /// <summary>Puts the service in place, lets its account use the folders, and starts it.</summary>
    /// <returns>What went wrong, "" if permission was refused, or null.</returns>
    /// <param name="firewall">The rules to make anew at the same time, for a repair.</param>
    /// <param name="remove">Services of other folders that go with it.</param>
    /// <param name="step">Told each step as it begins.</param>
    public static Task<string?> TurnOnAsync(IReadOnlyList<string> folders, ServiceFirewall? firewall = null, IReadOnlyList<string>? remove = null, Action<ServiceStep>? step = null)
    {
        using var self = WindowsIdentity.GetCurrent();
        return RunElevatedAsync([On, self.User!.Value, JsonSerializer.Serialize(firewall ?? new ServiceFirewall()), string.Join(' ', remove ?? []), .. folders], step);
    }

    /// <summary>After <see cref="TurnOnAsync"/>: why the firewall rules could not be made, while the rest was done. Null if they were.</summary>
    public static string? FirewallProblem { get; private set; }

    public static Task<string?> TurnOffAsync(IReadOnlyList<string> folders, Action<ServiceStep>? step = null) => RunElevatedAsync([Off, .. folders], step);

    /// <summary>Stops the service of another folder and removes it. The files there stay.</summary>
    public static Task<string?> RemoveOtherAsync(string name) => RunElevatedAsync([RemoveOther, name]);

    public static Task<string?> StartElevatedAsync() => RunElevatedAsync([StartIt]);

    /// <summary>Lets the account of the service use more folders.</summary>
    public static Task<string?> AllowAsync(IReadOnlyList<string> folders) => RunElevatedAsync([Allow, .. folders]);

    private static async Task<string?> RunElevatedAsync(IReadOnlyList<string> arguments, Action<ServiceStep>? step = null)
    {
        FirewallProblem = null;
        if (ServiceLink.Headless) return "";
        var answer = Path.Combine(Folder, $"answer-{Guid.NewGuid():N}.txt"); // in the folder that is closed to others
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (!FirewallRules.IsAdministrator()) start.Verb = "runas"; // Windows asks for permission
        foreach (var argument in arguments.Prepend(answer).Prepend(Argument)) start.ArgumentList.Add(argument);
        try
        {
            step?.Invoke(ServiceStep.Permission);
            using var process = await Task.Run(() => Process.Start(start));
            if (process == null) return T("The change could not be started.");
            var ended = process.WaitForExitAsync();
            ServiceStep? shown = null;
            while (step != null && await Task.WhenAny(ended, Task.Delay(150)) != ended)
                if (StepIn(answer) is { } now && now != shown) step((shown = now).Value);
            await ended;
            if (process.ExitCode == 0) return null;
            if (process.ExitCode == DoneWithoutFirewall)
            {
                FirewallProblem = File.Exists(answer) ? (await File.ReadAllTextAsync(answer)).Trim() : "";
                return null;
            }
            return File.Exists(answer) ? (await File.ReadAllTextAsync(answer)).Trim() : T($"It ended with error {process.ExitCode}.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return ""; } // declined
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException) { return ex.Message; }
        finally
        {
            foreach (var file in new[] { answer, StepFile(answer) })
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string StepFile(string answer) => answer + ".step";

    /// <summary>The part that runs as administrator says what it does now. That may fail: it is only for showing.</summary>
    internal static void NoteStep(string answer, ServiceStep step)
    {
        try { File.WriteAllText(StepFile(answer), step.ToString()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static ServiceStep? StepIn(string answer)
    {
        try
        {
            using var file = new FileStream(StepFile(answer), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); // it is written meanwhile
            using var reader = new StreamReader(file);
            return Enum.TryParse<ServiceStep>(reader.ReadToEnd(), out var step) && Enum.IsDefined(step) ? step : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The part that runs as administrator: args are <see cref="Argument"/>, the file for what goes wrong, what to do, and its values.</summary>
    public static int Run(string[] args)
    {
        try
        {
            if (args.Length < 3) return 2;
            var rest = args[3..];
            void Step(ServiceStep step) => NoteStep(args[1], step);
            switch (args[2])
            {
                case On when rest.Length > 2:
                    var (user, folders) = (new SecurityIdentifier(rest[0]), rest[3..]);
                    Step(ServiceStep.Stop);
                    if (Status().State is not (ServiceState.Gone or ServiceState.Stopped) && Stop(TimeSpan.FromMinutes(4)) is { } running) throw new InvalidOperationException(running); // a repair
                    // The folders first: a service that can't write to them would only fail.
                    foreach (var other in rest[2].Split(' ', StringSplitOptions.RemoveEmptyEntries)) RemoveServiceOf(other); // they may use the same servers
                    Step(ServiceStep.Folders);
                    FolderLock.Lock(AppFolder, user, LockFile);
                    LetUse(folders, ServiceNames.Sid(Name));
                    RemoveMoved(folders);
                    Step(ServiceStep.SetUp);
                    Install(user);
                    File.WriteAllText(NameFile, Name);
                    Step(ServiceStep.Firewall);
                    var firewall = JsonSerializer.Deserialize<ServiceFirewall>(rest[1])!.Apply();
                    Step(ServiceStep.Start);
                    if (Start() is { } problem) throw new InvalidOperationException(problem);
                    if (!WaitFor(ServiceState.Running, TimeSpan.FromSeconds(60))) throw new InvalidOperationException(T("The service didn't start in time."));
                    if (firewall == null) break;
                    File.WriteAllText(args[1], firewall);
                    return DoneWithoutFirewall;
                case Off:
                    Step(ServiceStep.Stop);
                    RemoveMoved(rest);
                    if (Status().State is not (ServiceState.Gone or ServiceState.Stopped) && Stop(TimeSpan.FromMinutes(4)) is { } busy) throw new InvalidOperationException(busy);
                    Step(ServiceStep.Remove);
                    Remove();
                    Step(ServiceStep.Folders);
                    LetUse(rest, ServiceNames.Sid(Name), allow: false);
                    FolderLock.Unlock(AppFolder, LockFile);
                    break;
                case StartIt:
                    if (Start() is { } failed) throw new InvalidOperationException(failed);
                    break;
                case RemoveOther when rest.Length == 1: RemoveServiceOf(rest[0]); break;
                case Allow: LetUse(rest, ServiceNames.Sid(Name)); break;
                default: return 2;
            }
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(args[1], ex.Message); }
            catch (Exception also) when (also is IOException or UnauthorizedAccessException) { }
            return 1;
        }
    }

    private static void Install(SecurityIdentifier user)
    {
        using var manager = OpenSCManager(null, null, ScConnect | ScCreate);
        if (manager.IsInvalid) throw new Win32Exception();
        var command = CommandFor(ExePath, Path.Combine(AppFolder, "BDS-Manager.exe"), user);
        var account = ServiceNames.Account(Name);
        const string dependsOn = "Tcpip\0\0";
        var service = CreateService(manager, Name, DisplayName, AllAccess, OwnProcess, AutoStart, ErrorNormal, command, null, IntPtr.Zero, dependsOn, account, null);
        if (service.IsInvalid && Marshal.GetLastWin32Error() == AlreadyExists)
        {
            service.Dispose();
            service = OpenService(manager, Name, AllAccess);
            if (service.IsInvalid || !ChangeServiceConfig(service, OwnProcess, AutoStart, ErrorNormal, command, null, IntPtr.Zero, dependsOn, account, null, DisplayName)) throw new Win32Exception();
        }
        using (service)
        {
            if (service.IsInvalid) throw new Win32Exception();
            var description = new Description { Text = "Runs the Minecraft Bedrock servers of BDS Manager, also when nobody is signed in to Windows." };
            Change(service, 1, description);
            Change(service, 7, new Preshutdown { Milliseconds = 180_000 }); // when Windows goes down: time to save the worlds
            // If it ever ends by itself, Windows starts it again.
            var actions = Marshal.AllocHGlobal(Marshal.SizeOf<FailureAction>() * 3);
            try
            {
                for (var i = 0; i < 3; i++) Marshal.StructureToPtr(new FailureAction { Type = 1, Delay = 5000u * (uint)(i * 4 + 1) }, actions + i * Marshal.SizeOf<FailureAction>(), false);
                Change(service, 2, new FailureActions { ResetPeriod = 24 * 60 * 60, Count = 3, Actions = actions });
            }
            finally { Marshal.FreeHGlobal(actions); }
            // Its user may start and stop it without being asked for permission each time.
            var size = 0;
            QueryServiceObjectSecurity(service, 4, null, 0, out size);
            var bytes = new byte[size];
            if (!QueryServiceObjectSecurity(service, 4, bytes, size, out _)) throw new Win32Exception();
            var security = new RawSecurityDescriptor(bytes, 0);
            var acl = security.DiscretionaryAcl!;
            for (var i = acl.Count - 1; i >= 0; i--) if (acl[i] is CommonAce ace && ace.SecurityIdentifier == user) acl.RemoveAce(i);
            acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, (int)(StartService_ | StopService | QueryStatus | QueryConfig), user, false, null));
            bytes = new byte[security.BinaryLength];
            security.GetBinaryForm(bytes, 0);
            if (!SetServiceObjectSecurity(service, 4, bytes)) throw new Win32Exception();
        }
    }

    /// <summary>The folder is part of the name, so two copies can be told apart in the list of services.</summary>
    private static string DisplayName => $"BDS Manager ({AppFolder})";

    private static string NameFile => Path.Combine(Folder, "service.name");

    /// <summary>How the folder of BDS Manager was before others were kept from changing it: see <see cref="FolderLock"/>.</summary>
    private static string LockFile => Path.Combine(Folder, "folder.sddl");

    /// <summary>The service this Data folder was used with, perhaps when BDS Manager was in another folder. Null if there was none.</summary>
    private static string? KnownName()
    {
        try { return File.Exists(NameFile) && File.ReadAllText(NameFile).Trim() is var name && name.StartsWith("BDSManager-", StringComparison.Ordinal) ? name : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// BDS Manager is set to run as a service, but there is none for this folder: it was moved, or the service was taken
    /// away by something else. A copy isn't meant: the service still has its program in the folder that was copied.
    /// </summary>
    public static bool NeedsRepair() => Installed() == null && KnownName() is { } known && (known == Name || !HasProgram(known));

    private static bool HasProgram(string service)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
            return key?.GetValue("ImagePath") is string command && command.Split('"') is [_, var program, ..] && File.Exists(program);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; } // leave it alone
    }

    /// <summary>BDS Manager was moved: the service of its old folder has no program any more, and goes, with what its account was allowed.</summary>
    private static void RemoveMoved(IEnumerable<string> folders)
    {
        if (KnownName() is not { } old || old == Name || HasProgram(old)) return;
        using var manager = OpenSCManager(null, null, ScConnect);
        using var service = OpenService(manager, old, Delete);
        if (!service.IsInvalid) DeleteService(service);
        LetUse(folders, ServiceNames.Sid(old), allow: false);
    }

    /// <summary>Takes away the service of another folder: its files stay, and others may change that folder again as before.</summary>
    private static void RemoveServiceOf(string name)
    {
        if (name.Equals(Name, StringComparison.OrdinalIgnoreCase) || Other(name) is not { } other) return;
        if (Status(name).State is not (ServiceState.Gone or ServiceState.Stopped) && Stop(name, TimeSpan.FromMinutes(4)) is { } problem) throw new InvalidOperationException(problem);
        using (var manager = OpenSCManager(null, null, ScConnect))
        using (var service = OpenService(manager, name, Delete))
            if (service.IsInvalid || !DeleteService(service)) throw new Win32Exception();
        try // it is gone: what is left in its folder doesn't matter as much
        {
            var data = Path.Combine(other.AppFolder, Path.GetFileName(AppSettings.AppDataDirectory), Path.GetFileName(Folder));
            File.Delete(Path.Combine(data, Path.GetFileName(NameFile))); // or a repair would be offered there
            FolderLock.Unlock(other.AppFolder, Path.Combine(data, Path.GetFileName(LockFile)));
            LetUse([other.AppFolder], ServiceNames.Sid(name), allow: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
    }

    private static void Remove()
    {
        File.Delete(NameFile);
        if (Status().State == ServiceState.Gone) return;
        if (Status().State != ServiceState.Stopped && Stop(TimeSpan.FromMinutes(4)) is { } problem) throw new InvalidOperationException(problem);
        using var manager = OpenSCManager(null, null, ScConnect);
        using var service = OpenService(manager, Name, Delete);
        if (service.IsInvalid || !DeleteService(service)) throw new Win32Exception();
    }

    private static void Change<T>(ServiceHandle service, uint what, T value) where T : struct
    {
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
        try
        {
            Marshal.StructureToPtr(value, memory, false);
            var done = ChangeServiceConfig2(service, what, memory);
            var error = Marshal.GetLastWin32Error();
            Marshal.DestroyStructure<T>(memory);
            if (!done) throw new Win32Exception(error);
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    // ───────────────────────────── The folders ─────────────────────────────

    /// <summary>
    /// Lets an account read and change what is in these folders, or takes that away again. Of a whole drive it gets only the
    /// top level: giving it everything below would take long, and is more than it needs.
    /// </summary>
    internal static void LetUse(IEnumerable<string> folders, SecurityIdentifier account, bool allow = true)
    {
        foreach (var path in folders.Where(Path.IsPathFullyQualified))
        {
            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                var rules = file.GetAccessControl(AccessControlSections.Access);
                rules.PurgeAccessRules(account);
                if (allow) rules.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.Modify, AccessControlType.Allow));
                file.SetAccessControl(rules);
                continue;
            }
            var folder = new DirectoryInfo(path);
            if (!folder.Exists) continue;
            var security = folder.GetAccessControl(AccessControlSections.Access);
            security.PurgeAccessRules(account);
            if (allow)
            {
                var below = folder.Parent == null ? InheritanceFlags.None : InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                security.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.Modify | FileSystemRights.DeleteSubdirectoriesAndFiles, below, PropagationFlags.None, AccessControlType.Allow));
            }
            folder.SetAccessControl(security);
        }
    }

    /// <summary>The folders the account of the service may not change, of those that exist and can be looked at.</summary>
    internal static List<string> NotAllowed(IEnumerable<string> folders, SecurityIdentifier account)
    {
        var everyone = new HashSet<SecurityIdentifier>
        {
            account, new(WellKnownSidType.WorldSid, null), new(WellKnownSidType.AuthenticatedUserSid, null), new(WellKnownSidType.BuiltinUsersSid, null),
            new(WellKnownSidType.ServiceSid, null),
        };
        return [.. folders.Where(path =>
        {
            try
            {
                if (!Directory.Exists(path)) return false;
                var rules = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, true, typeof(SecurityIdentifier));
                return !rules.Cast<FileSystemAccessRule>().Any(r => r.AccessControlType == AccessControlType.Allow
                    && everyone.Contains((SecurityIdentifier)r.IdentityReference) && r.FileSystemRights.HasFlag(FileSystemRights.Modify));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
        })];
    }

    /// <summary>The folders without those inside another one: rights go down to everything inside.</summary>
    internal static List<string> Outermost(IEnumerable<string> folders)
    {
        List<string> kept = [];
        foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f) && Path.IsPathFullyQualified(f)).Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)))
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f.Length))
            if (!kept.Any(k => Path.GetPathRoot(k) != k && folder.StartsWith(k + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) kept.Add(folder);
        return kept;
    }

    /// <summary>Whether a folder is on another PC: the account of the service is only known on this one.</summary>
    public static bool OnNetwork(string folder)
    {
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        try { return Path.GetPathRoot(folder) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network; }
        catch (ArgumentException) { return false; }
    }

    // ───────────────────────────── Windows ─────────────────────────────

    private const uint ScConnect = 1, ScCreate = 2;
    private const uint QueryConfig = 1, QueryStatus = 4, StartService_ = 0x10, StopService = 0x20, Delete = 0x10000, AllAccess = 0xF01FF;
    private const uint OwnProcess = 0x10, AutoStart = 2, ErrorNormal = 1;
    private const int AlreadyExists = 1073, AlreadyRunning = 1056, NotActive = 1062, CantAcceptNow = 1061;

    private sealed class ServiceHandle() : SafeHandle(IntPtr.Zero, true)
    {
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessStatus { public int Type, State, Accepted, ExitCode, ServiceExitCode, Checkpoint, WaitHint, ProcessId, Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PlainStatus { public int Type, State, Accepted, ExitCode, ServiceExitCode, Checkpoint, WaitHint; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Description { [MarshalAs(UnmanagedType.LPWStr)] public string Text; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Preshutdown { public uint Milliseconds; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FailureAction { public int Type; public uint Delay; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FailureActions { public uint ResetPeriod; public IntPtr RebootMessage, Command; public uint Count; public IntPtr Actions; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenSCManagerW")]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenServiceW")]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateServiceW")]
    private static extern ServiceHandle CreateService(ServiceHandle manager, string name, string display, uint access, uint type, uint start, uint error, string command,
        string? group, IntPtr tag, string? dependencies, string? account, string? password);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ChangeServiceConfigW")]
    private static extern bool ChangeServiceConfig(ServiceHandle service, uint type, uint start, uint error, string command, string? group, IntPtr tag, string? dependencies,
        string? account, string? password, string display);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ChangeServiceConfig2W")]
    private static extern bool ChangeServiceConfig2(ServiceHandle service, uint what, IntPtr value);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DeleteService(ServiceHandle service);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "StartServiceW")]
    private static extern bool StartService(ServiceHandle service, int count, [In] string[] arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(ServiceHandle service, uint control, out PlainStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(ServiceHandle service, int level, out ProcessStatus status, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceObjectSecurity(ServiceHandle service, uint information, byte[]? descriptor, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceObjectSecurity(ServiceHandle service, uint information, byte[] descriptor);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
