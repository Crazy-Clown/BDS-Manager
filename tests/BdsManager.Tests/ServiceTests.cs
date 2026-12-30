extern alias service;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Forms;
using HostOptions = service::BdsManager.Service.HostOptions;
using ServiceHost = service::BdsManager.Service.ServiceHost;

namespace BdsManager.Tests;

/// <summary>
/// The service and BDS Manager's connection to it. In place of bedrock_server.exe there is a copy of cmd.exe, which also
/// reads its input line by line: "stop" and "list" are batch files beside it.
/// </summary>
public sealed class ServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"bdsm-service-{Guid.NewGuid():N}");
    private readonly string _pipe = $"bdsm-test-{Guid.NewGuid():N}";
    private readonly ConcurrentQueue<string> _log = [];
    private readonly List<ServiceHost> _hosts = [];
    private readonly List<ServiceLink> _links = [];

    public ServiceTests()
    {
        Environment.SetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath", null); // where it is set, cmd.exe wouldn't find stop.bat beside it
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        foreach (var link in _links) link.Dispose(); // as a BDS Manager that has left
        foreach (var host in _hosts)
        {
            Task.Run(() => host.StopAsync()).Wait(TimeSpan.FromSeconds(40)); // not on the thread of the test
            host.Dispose();
        }
        for (var i = 0; i < 20; i++)
        {
            try { Directory.Delete(_root, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    private ServiceHost StartHost(TimeSpan? leave = null, TimeSpan? stop = null)
    {
        using var self = WindowsIdentity.GetCurrent();
        var host = new ServiceHost(new HostOptions(Path.Combine(_root, "BDS-Manager.exe"), _pipe, _root, [self.User!], StartHeadless: false)
        {
            LeaveLimit = leave ?? TimeSpan.FromSeconds(20), StopLimit = stop ?? TimeSpan.FromSeconds(20),
        }, _log.Enqueue);
        host.Start();
        _hosts.Add(host);
        return host;
    }

    private string Server(string name = "server", string stop = "@echo Quit correctly\r\n@exit 0")
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(folder, ServerInstaller.ServerExe));
        File.WriteAllText(Path.Combine(folder, "stop.bat"), stop);
        File.WriteAllText(Path.Combine(folder, "list.bat"), "@echo There are 0/10 players online:");
        return folder;
    }

    private async Task<ServiceLink> Connect(bool headless = false, bool takeOver = false)
    {
        var answer = await ServiceLink.ConnectAsync(_pipe, headless, takeOver);
        Assert.NotNull(answer.Link);
        _links.Add(answer.Link);
        return answer.Link;
    }

    private static async Task Until(Func<bool> done, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), what);
            await Task.Delay(20);
        }
    }

    private static ConcurrentQueue<(string Text, long Number)> Listen(ServerController controller)
    {
        var lines = new ConcurrentQueue<(string, long)>();
        controller.NumberedOutput += (text, number) => lines.Enqueue((text, number));
        return lines;
    }

    [Fact]
    public async Task ServerRunsInTheServiceAndStopsSafely()
    {
        StartHost();
        var link = await Connect();
        Assert.True(link.First);
        Assert.Empty(link.Servers);
        using var controller = new ServerController(link);
        var lines = Listen(controller);
        int? exit = null;
        var crashed = false;
        controller.Exited += code => exit = code;
        controller.Crashed += _ => crashed = true;

        var folder = Server();
        controller.Start(folder);
        Assert.True(controller.IsRunning);
        Assert.NotNull(controller.StartedAt);
        Assert.True(link.Runs(controller.ProcessId!.Value));
        Assert.Throws<InvalidOperationException>(() => controller.Start(folder));
        Assert.True(controller.SendCommand("list"));
        await Until(() => lines.Any(l => l.Text.StartsWith("There are 0/10")), "no answer to list");
        controller.SendCommand("echo Server started.");
        await Until(() => controller.HasStarted, "not started");

        Assert.True(await controller.StopAsync(TimeSpan.FromSeconds(15)));
        Assert.True(controller.QuitCorrectly);
        Assert.False(controller.IsRunning);
        Assert.Equal(0, exit);
        Assert.False(crashed);
        Assert.Equal(Enumerable.Range(1, lines.Count).Select(n => (long)n), lines.Select(l => l.Number)); // every line, once, in order
    }

    [Fact]
    public async Task NextBdsManagerGoesOnWhereTheLastOneLeft()
    {
        StartHost();
        var first = await Connect(headless: true);
        var before = new ServerController(first);
        var seen = Listen(before);
        var folder = Server();
        before.Start(folder);
        var process = before.ProcessId;
        before.SendCommand("echo first");
        await Until(() => seen.Any(l => l.Text == "first"), "first");
        var handled = seen.Last().Number;
        first.Note(folder, handled, "what it knew");

        // Opening BDS Manager asks the one without a window to leave, and gets the servers once it has.
        var asked = new TaskCompletionSource<string>();
        first.LeaveAsked += why => asked.TrySetResult(why);
        var opening = Connect();
        Assert.Equal(ServiceMessage.LeaveTakeover, await asked.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        before.SendCommand("echo second"); // comes while neither is quite there
        await Until(() => seen.Any(l => l.Text == "second"), "second");
        Assert.False(opening.IsCompleted);
        first.Bye(ServiceMessage.ByeClosing);
        first.Dispose();

        var next = await opening;
        var server = Assert.Single(next.Servers);
        Assert.Equal((process, "what it knew", handled), (server.ProcessId, server.State, server.Handled));
        var after = new ServerController(next);
        var news = Listen(after);
        List<string> known = [];
        after.Adopt(server, false, known.Add);
        Assert.Contains("first", known);
        Assert.DoesNotContain("second", known);
        Assert.Contains(news, l => l.Text == "second");
        Assert.True(after.IsRunning);
        Assert.Equal(process, after.ProcessId);
        after.SendCommand("echo third");
        await Until(() => news.Any(l => l.Text == "third"), "third");
        Assert.True(await after.StopAsync(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task CrashWithoutAnyBdsManagerIsToldToTheNext()
    {
        StartHost();
        var first = await Connect();
        var before = new ServerController(first);
        var folder = Server();
        before.Start(folder);
        first.Ready();
        first.Dispose(); // gone without a word
        using (var process = Process.GetProcessById(before.ProcessId!.Value)) process.Kill();

        await Until(() => _log.Any(l => l.StartsWith("Server ended")), "the service didn't notice");
        var next = await Connect();
        Assert.False(next.First);
        var server = Assert.Single(next.Servers);
        Assert.NotNull(server.ExitCode);
        Assert.False(server.Stopping);
        var after = new ServerController(next);
        var crashes = 0;
        after.Crashed += _ => crashes++;
        after.Adopt(server, false, _ => { });
        Assert.Equal(1, crashes);
        Assert.False(after.IsRunning);
        after.ForgetHosted();
        await Task.Delay(200);
        next.Dispose();
        Assert.Empty((await Connect()).Servers);
    }

    [Fact]
    public async Task OnlyOneLooksAfterTheServers()
    {
        StartHost(leave: TimeSpan.FromSeconds(1));
        var first = await Connect();
        Assert.Equal(ServiceMessage.RefusedInUse, (await ServiceLink.ConnectAsync(_pipe, headless: true)).Refused);
        var second = await ServiceLink.ConnectAsync(_pipe, headless: false);
        Assert.Equal((ServiceMessage.RefusedInUse, Environment.UserName), (second.Refused, second.User));
        // One that doesn't answer keeps the servers.
        Assert.Equal(ServiceMessage.RefusedNoAnswer, (await ServiceLink.ConnectAsync(_pipe, headless: false, takeOver: true)).Refused);
        Assert.True(first.Connected);
        first.LeaveAsked += _ => first.Dispose();
        await Connect(takeOver: true);
    }

    /// <summary>BDS Manager opened again right after closing it: the one in the background is still starting, and listens later.</summary>
    [Fact]
    public async Task AskedToLeaveBeforeItListens()
    {
        StartHost(leave: TimeSpan.FromSeconds(8));
        var starting = await Connect(headless: true);
        var opening = Connect();
        await Task.Delay(500);
        Assert.False(opening.IsCompleted);
        starting.LeaveAsked += _ => starting.Dispose();
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.DoesNotContain(_log, l => l.Contains("didn't leave in time"));
    }

    [Fact]
    public async Task StoppingTheServiceStopsTheServersFirst()
    {
        var host = StartHost();
        var link = await Connect();
        var controller = new ServerController(link);
        controller.Start(Server());
        var order = new ConcurrentQueue<string>();
        link.Stopping += why => order.Enqueue("stopping " + why);
        controller.Crashed += _ => order.Enqueue("crashed");
        controller.Exited += _ => order.Enqueue("exited");
        link.LeaveAsked += why => { order.Enqueue("leave " + why); link.Dispose(); };
        await host.StopAsync(shutdown: true);
        Assert.Equal(["stopping shutdown", "exited", "leave shutdown"], order);
        Assert.True(controller.QuitCorrectly);
        Assert.False(ServiceLink.IsThere(_pipe));
    }

    [Fact]
    public async Task ServerThatDoesntStopIsEnded()
    {
        var host = StartHost(stop: TimeSpan.FromSeconds(1));
        var link = await Connect();
        link.LeaveAsked += _ => link.Dispose();
        var controller = new ServerController(link);
        controller.Start(Server(stop: "@echo I stay"));
        var process = controller.ProcessId!.Value;
        await host.StopAsync();
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(process));
    }

    [Fact]
    public async Task LeftoversOfAServiceThatWasEndedAreEnded()
    {
        var folder = Server();
        using var left = Process.Start(new ProcessStartInfo(Path.Combine(folder, ServerInstaller.ServerExe), "/k") { RedirectStandardInput = true, CreateNoWindow = true })!;
        var started = System.Text.Json.JsonSerializer.Serialize(left.StartTime);
        File.WriteAllText(Path.Combine(_root, "running.json"), $"[{{\"ProcessId\":{left.Id},\"StartedAt\":{started}}},{{\"ProcessId\":{Environment.ProcessId},\"StartedAt\":{started}}}]");
        StartHost();
        Assert.True(left.WaitForExit(5000));
        await Connect();
    }

    [Fact]
    public async Task ServerThatCantStartSaysWhy()
    {
        StartHost();
        using var controller = new ServerController(await Connect());
        Assert.Throws<InvalidOperationException>(() => controller.Start(Path.Combine(_root, "nothing here")));
        Assert.False(controller.IsRunning);
    }

    [Fact]
    public void MessagesKeepTheirLineBreaksInside()
    {
        var message = new ServiceMessage(ServiceMessage.Line) { Folder = @"C:\BDS\Welt ü", Number = 7, Text = "a\nb \"c\" §a" };
        var line = message.Encode();
        Assert.DoesNotContain('\n', line);
        Assert.Equal(message, ServiceMessage.Decode(line));
        Assert.Null(ServiceMessage.Decode("nonsense"));
        Assert.Null(ServiceMessage.Decode("{}"));
    }

    [Fact]
    public void ServiceKnowsItsOwnArguments()
    {
        using var self = WindowsIdentity.GetCurrent();
        var command = ServiceSetup.CommandFor(@"C:\My BDS\Data\service\BDS-Manager-Service.exe", @"C:\My BDS\BDS-Manager.exe", self.User!);
        var installed = ServiceSetup.Parse("BDSManager-x", command, @"c:\my bds\data\service\bds-manager-service.exe");
        Assert.Equal(self.User, Assert.Single(installed!.Users));
        Assert.Null(ServiceSetup.Parse("BDSManager-x", command, @"D:\elsewhere\BDS-Manager-Service.exe"));
        var options = HostOptions.TryParse(["--app", @"C:\My BDS\BDS-Manager.exe", "--user", self.User!.Value], _root);
        Assert.Equal(ServiceNames.For(@"C:\my bds\"), options!.PipeName);
        Assert.Null(HostOptions.TryParse(["--user", "S-1-1-0"], _root));
    }

    [Fact]
    public void AccountIsTheOneWindowsMakes()
    {
        // As in "sc showsid TrustedInstaller".
        Assert.Equal("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", ServiceNames.Sid("TrustedInstaller").Value);
    }

    [Fact]
    public void FoldersAreOpenedForTheAccountAndClosedAgain()
    {
        var account = ServiceNames.Sid("BDSManager-test");
        var folder = Path.Combine(_root, "data");
        Directory.CreateDirectory(Path.Combine(folder, "inside"));
        Assert.Equal([folder], ServiceSetup.NotAllowed([folder], account));
        ServiceSetup.LetUse([folder], account);
        Assert.Empty(ServiceSetup.NotAllowed([folder, Path.Combine(folder, "inside")], account));
        ServiceSetup.LetUse([folder], account, allow: false);
        Assert.Equal(2, ServiceSetup.NotAllowed([folder, Path.Combine(folder, "inside")], account).Count);
        Assert.Equal([@"C:\BDS", @"D:\Data"], ServiceSetup.Outermost([@"C:\BDS\Data", @"C:\BDS\", @"c:\bds\Instances\a", @"D:\Data", "", @"C:\BDS"]).Order());
        Assert.Equal([@"E:\", @"E:\Data"], ServiceSetup.Outermost([@"E:\Data", @"E:\"]).Order()); // of a drive only the top level is opened
        Assert.True(ServiceSetup.OnNetwork(@"\\nas\backups"));
    }

    [Fact]
    public void StateOfAServerIsHandedOver()
    {
        using var run = new InstanceRun(new Instance { Name = "a", Folder = _root });
        var now = new DateTime(2026, 5, 1, 12, 0, 0);
        run.Players.OnLine("[INFO] Player connected: Steve, xuid: 2535400000000001", now);
        run.LoadedWorld = "My World";
        run.DiscordOnline = "My World";
        run.NextBackup = now.AddHours(1);
        run.CrashRestarts.Next(now);
        run.CrashRestartAt = now.AddSeconds(10);
        using var next = new InstanceRun(new Instance { Name = "a", Folder = _root });
        ServerState.Decode(ServerState.Of(run).Encode())!.Restore(next);
        Assert.Equal(["Steve"], next.Players.OnlineNames);
        Assert.Null(next.Players.NoPlayersSince);
        Assert.Equal(("My World", "My World", now.AddHours(1), now.AddSeconds(10), 1),
            (next.LoadedWorld, next.DiscordOnline, next.NextBackup, next.CrashRestartAt, next.CrashRestarts.Times.Count));
        Assert.Null(ServerState.Decode("{broken"));
    }

    [Fact]
    public void VisitGoesOnWhenAnotherBdsManagerTakesOver()
    {
        var joined = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var before = new PlayerHistory(_root, joined, 0);
        before.Joined("1", "Steve", "My World", joined);
        before.Joined("2", "Alex", "My World", joined);
        before.StillOnline(joined.AddMinutes(10));
        var after = new PlayerHistory(_root, joined.AddMinutes(11), 0);
        after.Continue(["1"], joined.AddMinutes(11));
        after.Left("1", joined.AddMinutes(30));
        var visits = new PlayerHistory(_root, joined.AddMinutes(31), 0).Visits;
        Assert.Equal(TimeSpan.FromMinutes(30), Assert.Single(visits, v => v.Name == "Steve").Length(joined));
        Assert.Equal(TimeSpan.FromMinutes(10), Assert.Single(visits, v => v.Name == "Alex").Length(joined)); // left in between
    }
}

/// <summary>What changes something for the whole program: not at the same time as other tests.</summary>
[CollectionDefinition(nameof(ServiceAloneTests), DisableParallelization = true)]
[Collection(nameof(ServiceAloneTests))]
public sealed class ServiceAloneTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bdsm-service-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void SecretsCanBeReadBeforeAndAfterTheSwitch()
    {
        var path = KeptSecret.KeyPath;
        KeptSecret.KeyPath = Path.Combine(_root, "secrets.key");
        try
        {
            var kept = WebUiSecret.Protect("pässword");
            var empty = "";
            Assert.False(kept.StartsWith("m:"));
            foreach (var set in KeptSecret.Again([(kept, WebUiSecret.Purpose, v => kept = v), (empty, WebUiSecret.Purpose, v => empty = v)], KeptSecret.MakeKey)) set();
            Assert.StartsWith("m:", kept);
            Assert.Equal("", empty);
            Assert.Equal("pässword", WebUiSecret.Unprotect(kept));
            Assert.Null(KeptSecret.Unprotect(kept, DiscordWebhook.Purpose)); // for another purpose
            var forService = kept;
            foreach (var set in KeptSecret.Again([(kept, WebUiSecret.Purpose, v => kept = v)], KeptSecret.DeleteKey)) set();
            Assert.Equal("pässword", WebUiSecret.Unprotect(kept));
            Assert.Null(WebUiSecret.Unprotect(forService)); // the key is gone
        }
        finally { KeptSecret.KeyPath = path; }
    }

    [Fact]
    public void OthersMayOnlyReadTheFolderOfTheService()
    {
        var folder = Path.Combine(_root, "BDS");
        var inside = Path.Combine(folder, "Data");
        Directory.CreateDirectory(inside);
        File.WriteAllText(Path.Combine(folder, "BDS-Manager.exe"), "");
        using var self = WindowsIdentity.GetCurrent();
        SecurityIdentifier signedIn = new(WellKnownSidType.AuthenticatedUserSid, null), someone = new("S-1-5-21-1-2-3-1234");
        var before = Path.Combine(_root, "folder.sddl");
        ServiceSetup.LetUse([folder], signedIn); // as on a drive such as D:
        ServiceSetup.LetUse([folder], someone);  // given access by name
        var was = Rights(folder);

        Assert.True(FolderLock.Lock(folder, self.User!, before));
        foreach (var path in new[] { folder, inside, Path.Combine(folder, "BDS-Manager.exe") })
        {
            var now = Rights(path);
            Assert.True(now[signedIn].HasFlag(FileSystemRights.ReadAndExecute));
            Assert.Equal((FileSystemRights)0, now[signedIn] & (FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership));
            Assert.True(now[someone].HasFlag(FileSystemRights.Modify));
            Assert.Equal(FileSystemRights.FullControl, now[self.User!]);
        }
        FolderLock.Lock(folder, self.User!, before); // a repair: what is kept is still how it was at first
        File.WriteAllText(Path.Combine(folder, "new.txt"), "");

        FolderLock.Unlock(folder, before);
        Assert.Equal(was.OrderBy(r => r.Key.Value), Rights(folder).OrderBy(r => r.Key.Value));
        Assert.True(Rights(inside)[signedIn].HasFlag(FileSystemRights.Modify));
        Assert.False(File.Exists(before));

        Assert.False(FolderLock.CanLock(@"D:\"));
        Assert.False(FolderLock.CanLock(Environment.GetFolderPath(Environment.SpecialFolder.Desktop)));

        static Dictionary<SecurityIdentifier, FileSystemRights> Rights(string path) =>
            (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access) : new FileInfo(path).GetAccessControl(AccessControlSections.Access))
            .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => r.AccessControlType == AccessControlType.Allow)
            .GroupBy(r => (SecurityIdentifier)r.IdentityReference).ToDictionary(g => g.Key, g => g.Aggregate((FileSystemRights)0, (all, r) => all | r.FileSystemRights));
    }

    [Fact]
    public void FirewallRulesReachTheRepairAsTheyWere()
    {
        var rules = new ServiceFirewall { Servers = [new("My \"World\"", @"D:\BDS\bedrock_server.exe", 19132, new UdpPortRange(19300, 19400), "Ethernet"), new("b", "b.exe", 19133, null)], Gone = [@"C:\old.exe"], WebProgram = "web.exe", WebPort = 8080 };
        var read = System.Text.Json.JsonSerializer.Deserialize<ServiceFirewall>(System.Text.Json.JsonSerializer.Serialize(rules))!;
        Assert.Equal(rules.Servers, read.Servers);
        Assert.Equal((rules.Gone[0], rules.WebProgram, rules.WebPort), (read.Gone[0], read.WebProgram, read.WebPort));
        Assert.Null(new ServiceFirewall().Apply());
    }

    [Fact]
    public void TheFolderOfAnotherServiceIsReadFromItsCommand()
    {
        using var self = WindowsIdentity.GetCurrent();
        Assert.Equal(@"E:\My BDS", ServiceSetup.AppFolderIn(ServiceSetup.CommandFor(@"E:\My BDS\Data\service\" + ServiceNames.ExeName, @"E:\My BDS\BDS-Manager.exe", self.User!)));
        Assert.Null(ServiceSetup.AppFolderIn("\"C:\\other.exe\" --app \"C:\\x\\BDS-Manager.exe\""));
        Assert.Null(ServiceSetup.AppFolderIn(@"C:\Windows\svchost.exe -k x"));
        Assert.DoesNotContain(ServiceSetup.Others(), o => o.Name == ServiceSetup.Name);
    }

    [Fact]
    public void TheStepsOfTheAdministratorPartReachTheWindow()
    {
        var answer = Path.Combine(_root, "answer.txt");
        Assert.Null(ServiceSetup.StepIn(answer));
        ServiceSetup.NoteStep(answer, ServiceStep.Folders);
        ServiceSetup.NoteStep(answer, ServiceStep.Firewall);
        Assert.Equal(ServiceStep.Firewall, ServiceSetup.StepIn(answer));
        File.WriteAllText(answer + ".step", "");
        Assert.Null(ServiceSetup.StepIn(answer));
    }

    [Fact]
    public void TheAutoStartSwitchesSayWhenTheServersStart()
    {
        Assert.All(new[] { MainForm.LaunchStartText(true), MainForm.CrashRestartText(true) }, t => Assert.Contains("service starts", t, StringComparison.OrdinalIgnoreCase));
        Assert.All(new[] { MainForm.LaunchStartText(false), MainForm.CrashRestartText(false) }, t => Assert.DoesNotContain("service", t, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OnlyTheStepsThatAreDoneAreShown()
    {
        Assert.Equal([ServiceStep.Stop, ServiceStep.Folders, ServiceStep.SetUp, ServiceStep.Start, ServiceStep.Open],
            ServiceSwitch.StepsOn(servers: false, administrator: true, running: true, firewall: false));
        Assert.Equal(8, ServiceSwitch.StepsOn(servers: true, administrator: false, running: true, firewall: true).Count);
        Assert.Equal([ServiceStep.Servers, ServiceStep.Permission, ServiceStep.Stop, ServiceStep.Remove, ServiceStep.Folders, ServiceStep.Open],
            ServiceSwitch.StepsOff(servers: true, administrator: false, running: true));
        Assert.Equal(Enum.GetValues<ServiceStep>().Length, Enum.GetValues<ServiceStep>().Select(ServiceSwitch.TextOf).Distinct().Count());
    }

    [Fact]
    public void WithoutAWindowNothingWaitsForAnAnswer()
    {
        var answers = new List<object?>();
        var thread = new Thread(() =>
        {
            ServiceLink.Headless = true;
            try
            {
                var yes = new TaskDialogButton("Delete");
                answers.Add(Prompt.Show(null, new TaskDialogPage { Text = "Delete?", Buttons = { yes, TaskDialogButton.Cancel }, DefaultButton = yes }) == TaskDialogButton.Cancel);
                answers.Add(Prompt.YesNo(null, "Sure?"));
                using var window = new OreForm();
                answers.Add(window.ShowDialog());
            }
            finally { ServiceLink.Headless = false; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal([true, false, DialogResult.Cancel], answers);
    }
}
