using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace BdsManager;

public enum FirewallOutcome { Updated, Cancelled, Failed }

public sealed record FirewallResult(FirewallOutcome Outcome, string? Error = null);

/// <summary>One Windows Firewall rule, as read back from Windows.</summary>
public sealed record FirewallRuleInfo(string Name, string? Group, bool Enabled, bool Inbound, bool Allow, string Protocol,
    string LocalPort, string? Program, string? Interface = null, string? RemoteAddress = null)
{
    /// <summary>True if the rule counts on every adapter. Otherwise <see cref="Interface"/> has the names of those it is for, with | between them.</summary>
    public bool EveryAdapter => string.IsNullOrEmpty(Interface) || Interface.Equals("Any", StringComparison.OrdinalIgnoreCase);

    public bool IsFor(string adapter) => !EveryAdapter && Interface!.Split('|').Contains(adapter, StringComparer.OrdinalIgnoreCase);
}

/// <summary>The rules one server needs: they are named after its instance.</summary>
/// <param name="Adapter">The name of the only adapter players may come in through; null for every adapter.</param>
public sealed record FirewallEntry(string Instance, string Program, int Tcp, UdpPortRange? Udp, string? Adapter = null);

/// <summary>The rules BDS Manager made for an instance, and when.</summary>
public sealed class FirewallSet
{
    public string Name { get; set; } = "";
    public int Tcp { get; set; }
    public string? Udp { get; set; }
    public string Program { get; set; } = "";
    /// <summary>The adapter they are for (its GUID); null for all.</summary>
    public string? Adapter { get; set; }
    public DateTime Updated { get; set; }
}

/// <summary>
/// OldName: players can connect, but the rules are named after another instance, or none. WrongAdapter: the rules let
/// players in through other adapters than the one chosen for the instance, or not through that one.
/// </summary>
public enum FirewallState { NotFound, Allowed, OldName, Incomplete, Blocked, WrongAdapter }

public sealed record FirewallCheck(FirewallState State, string Summary);

/// <summary>
/// Windows Firewall rules for the servers. BDS Manager keeps its rules in one rule group, named after the instance they
/// are for, and replaces those of an instance on every update so they always match its ports. Changing firewall rules needs
/// administrator rights, so the update runs in an elevated PowerShell (Windows shows its permission prompt).
/// </summary>
public static class FirewallRules
{
    public const string GroupName = "BDS Manager";

    public static string TcpRuleName(string instance) => $"Bedrock Dedicated Server ({instance}) TCP";
    public static string UdpRuleName(string instance) => $"Bedrock Dedicated Server ({instance}) UDP";

    private const string AllProfiles = "Domain,Private,Public";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>The PowerShell script that replaces the rules of some instances, and takes away those for <paramref name="remove"/>, the programs of deleted ones.</summary>
    public static string BuildScript(IReadOnlyCollection<FirewallEntry> entries, IReadOnlyCollection<string> remove, string errorFile)
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine("try {");
        // Replace earlier rules of these instances: BDS Manager's own for their programs, whatever they were called, and any
        // with their names. Those of other instances stay.
        var programs = string.Join(",", entries.Select(e => e.Program).Concat(remove).Select(Quote));
        var names = string.Join(",", entries.SelectMany(e => new[] { TcpRuleName(e.Instance), UdpRuleName(e.Instance) }).Append("").Select(Quote));
        script.AppendLine($"  $programs = @({programs}); $names = @({names})");
        script.AppendLine($"  $own = @(Get-NetFirewallRule -Group {Quote(GroupName)} -ErrorAction SilentlyContinue)");
        script.AppendLine("  $old = @($own | Where-Object { $_ } | Sort-Object Name -Unique | Where-Object { $names -contains $_.DisplayName -or $programs -contains ($_ | Get-NetFirewallApplicationFilter).Program })");
        foreach (var (instance, path, tcp, udpPorts, adapter) in entries)
        {
            var program = Quote(path);
            // Windows notes which adapter it is, not its name or address, so the rules stay right when those change.
            var only = adapter == null ? "" : $" -InterfaceAlias ([Management.Automation.WildcardPattern]::Escape({Quote(adapter)}))";
            script.AppendLine($"  New-NetFirewallRule -DisplayName {Quote(TcpRuleName(instance))} -Group {Quote(GroupName)} " +
                              $"-Direction Inbound -Action Allow -Protocol TCP -LocalPort {tcp} -Program {program} -Profile {AllProfiles}{only} | Out-Null");
            if (udpPorts is { } udp)
                script.AppendLine($"  New-NetFirewallRule -DisplayName {Quote(UdpRuleName(instance))} -Group {Quote(GroupName)} " +
                                  $"-Direction Inbound -Action Allow -Protocol UDP -LocalPort {Quote(udp.ToString())} -Program {program} -Profile {AllProfiles}{only} | Out-Null");
        }
        script.AppendLine("  if ($old.Count -gt 0) { $old | Remove-NetFirewallRule }"); // last, so they are still there if the new ones can't be made
        // Windows makes rules of its own when somebody answers its prompt for the server. Those let players in on every adapter.
        foreach (var entry in entries.Where(e => e.Adapter != null))
            script.AppendLine($"  Get-NetFirewallApplicationFilter -Program {Quote(entry.Program)} -ErrorAction SilentlyContinue | Get-NetFirewallRule | " +
                              $"Where-Object {{ $_.Group -ne {Quote(GroupName)} -and [string]$_.Enabled -eq 'True' -and [string]$_.Direction -eq 'Inbound' -and [string]$_.Action -eq 'Allow' }} | Disable-NetFirewallRule");
        script.AppendLine("  exit 0");
        script.AppendLine("} catch {");
        script.AppendLine($"  $_.Exception.Message | Set-Content -LiteralPath {Quote(errorFile)} -Encoding UTF8");
        script.AppendLine("  exit 1");
        script.AppendLine("}");
        return script.ToString();
    }

    /// <summary>True if BDS Manager itself is running as administrator, so no UAC prompt is needed.</summary>
    public static bool IsAdministrator()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public static Task<FirewallResult> ApplyAsync(IReadOnlyCollection<FirewallEntry> entries, IReadOnlyCollection<string>? remove = null) =>
        RunElevatedAsync(errorFile => BuildScript(entries, remove ?? [], errorFile));

    // ───────────────────────────── The Web Management UI ─────────────────────────────

    /// <summary>The rule that lets phones and browsers on the local network reach the web server.</summary>
    public const string WebUiRuleName = "BDS Manager Web UI (TCP)";

    /// <summary>
    /// The script that makes the web UI's rule, or changes the one there is (its port, program and reach) in place:
    /// it is never taken away and made again. Only TCP and only for the web server's program, from any address (the web
    /// server asks for a password; a router decides whether the internet reaches it).
    /// </summary>
    public static string BuildWebUiScript(string program, int port, string errorFile)
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine("try {");
        script.AppendLine($"  $rule = @(Get-NetFirewallRule -Group {Quote(GroupName)} -ErrorAction SilentlyContinue | Where-Object {{ $_.DisplayName -eq {Quote(WebUiRuleName)} }}) | Select-Object -First 1");
        script.AppendLine("  if ($rule) {");
        script.AppendLine($"    $rule | Get-NetFirewallPortFilter | Set-NetFirewallPortFilter -Protocol TCP -LocalPort {port}");
        script.AppendLine($"    $rule | Get-NetFirewallApplicationFilter | Set-NetFirewallApplicationFilter -Program {Quote(program)}");
        script.AppendLine("    $rule | Get-NetFirewallAddressFilter | Set-NetFirewallAddressFilter -RemoteAddress Any");
        script.AppendLine("    $rule | Set-NetFirewallRule -Enabled True -Direction Inbound -Action Allow");
        script.AppendLine("  } else {");
        script.AppendLine($"    New-NetFirewallRule -DisplayName {Quote(WebUiRuleName)} -Group {Quote(GroupName)} -Direction Inbound -Action Allow " +
                          $"-Protocol TCP -LocalPort {port} -Program {Quote(program)} -RemoteAddress Any -Profile {AllProfiles} | Out-Null");
        script.AppendLine("  }");
        script.AppendLine("  exit 0");
        script.AppendLine("} catch {");
        script.AppendLine($"  $_.Exception.Message | Set-Content -LiteralPath {Quote(errorFile)} -Encoding UTF8");
        script.AppendLine("  exit 1");
        script.AppendLine("}");
        return script.ToString();
    }

    /// <summary>Makes or updates the web UI's rule: one UAC prompt.</summary>
    public static Task<FirewallResult> ApplyWebUiAsync(string program, int port) =>
        RunElevatedAsync(errorFile => BuildWebUiScript(program, port, errorFile));

    /// <summary>Runs a script that changes the firewall, with the UAC prompt unless BDS Manager runs as administrator.</summary>
    private static async Task<FirewallResult> RunElevatedAsync(Func<string, string> buildScript)
    {
        if (ServiceLink.Headless && !IsAdministrator()) return new FirewallResult(FirewallOutcome.Cancelled); // nobody is there to give permission
        var errorFile = Path.Combine(Path.GetTempPath(), $"bds-manager-firewall-{Guid.NewGuid():N}.txt");
        var script = buildScript(errorFile);
        var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
                        Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = IsAdministrator()
            ? new ProcessStartInfo("powershell.exe", arguments) { UseShellExecute = false, CreateNoWindow = true }
            : new ProcessStartInfo("powershell.exe", arguments)
            {
                UseShellExecute = true,   // required for "runas"
                Verb = "runas",           // Windows shows the UAC prompt
                WindowStyle = ProcessWindowStyle.Hidden,
            };

        try
        {
            using var process = Process.Start(psi);
            if (process == null) return new FirewallResult(FirewallOutcome.Failed, T("PowerShell could not be started."));
            if (!await ServerController.WaitForExitAsync(process, Timeout))
                return new FirewallResult(FirewallOutcome.Failed, T("Updating the firewall rules took too long."));
            if (process.ExitCode == 0) return new FirewallResult(FirewallOutcome.Updated);

            var error = File.Exists(errorFile) ? (await File.ReadAllTextAsync(errorFile)).Trim() : null;
            return new FirewallResult(FirewallOutcome.Failed,
                string.IsNullOrEmpty(error) ? T($"PowerShell exited with code {process.ExitCode}.") : error);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: the permission prompt was declined
        {
            return new FirewallResult(FirewallOutcome.Cancelled);
        }
        catch (Win32Exception ex)
        {
            return new FirewallResult(FirewallOutcome.Failed, ex.Message);
        }
        finally
        {
            try { File.Delete(errorFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ───────────────────────────── Reading the rules (no administrator rights needed) ─────────────────────────────

    /// <summary>
    /// The PowerShell script that lists, as JSON, BDS Manager's rules (by group and name) and every rule Windows has for
    /// <paramref name="programPath"/>, such as the ones it makes when you answer its firewall prompt.
    /// </summary>
    public static string BuildQueryScript(string? programPath)
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        script.AppendLine("[Console]::OutputEncoding = [Text.Encoding]::UTF8");
        script.AppendLine("$rules = @()");
        script.AppendLine($"$rules += Get-NetFirewallRule -Group {Quote(GroupName)}");
        if (!string.IsNullOrEmpty(programPath))
            script.AppendLine($"$rules += Get-NetFirewallApplicationFilter -Program {Quote(programPath)} | Get-NetFirewallRule");
        script.AppendLine("$out = @($rules | Where-Object { $_ } | Sort-Object Name -Unique | ForEach-Object {");
        script.AppendLine("  $pf = $_ | Get-NetFirewallPortFilter; $af = $_ | Get-NetFirewallApplicationFilter; $if = $_ | Get-NetFirewallInterfaceFilter; $ad = $_ | Get-NetFirewallAddressFilter");
        script.AppendLine("  [pscustomobject]@{ Name = [string]$_.DisplayName; Group = [string]$_.Group;");
        script.AppendLine("    Enabled = ([string]$_.Enabled -eq 'True'); Inbound = ([string]$_.Direction -eq 'Inbound');");
        script.AppendLine("    Allow = ([string]$_.Action -eq 'Allow'); Protocol = [string]$pf.Protocol;");
        script.AppendLine("    LocalPort = (@($pf.LocalPort) -join ','); Program = [string]$af.Program;");
        script.AppendLine("    Interface = (@($if.InterfaceAlias) -join '|'); RemoteAddress = (@($ad.RemoteAddress) -join ',') }");
        script.AppendLine("})");
        script.AppendLine("ConvertTo-Json -InputObject $out -Compress");
        return script.ToString();
    }

    /// <summary>The rules for the server, read from Windows. Null if they couldn't be read.</summary>
    public static async Task<IReadOnlyList<FirewallRuleInfo>?> QueryAsync(string? programPath, CancellationToken ct = default) =>
        await RunQueryAsync(BuildQueryScript(programPath), ct) is { } output ? ParseQuery(output) : null;

    /// <summary>Runs a PowerShell script that only reads, and returns what it writes. Null if that failed.</summary>
    internal static async Task<string?> RunQueryAsync(string script, CancellationToken ct = default)
    {
        var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " +
                        Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo("powershell.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        try
        {
            using var process = Process.Start(psi);
            if (process == null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            _ = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                if (ct.IsCancellationRequested) throw;
                return null;
            }
            return process.ExitCode == 0 ? await output : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    public static IReadOnlyList<FirewallRuleInfo>? ParseQuery(string json)
    {
        json = json.Trim();
        if (json.Length == 0) return [];
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<FirewallRuleInfo>>(json,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>True if a rule's local port text ("Any", "19132", "19135-19160", or a comma-separated list) includes <paramref name="port"/>.</summary>
    public static bool Covers(string? localPort, int port)
    {
        foreach (var raw in (localPort ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Equals("Any", StringComparison.OrdinalIgnoreCase)) return true;
            var dash = raw.IndexOf('-');
            if (dash > 0 && int.TryParse(raw[..dash], out var from) && int.TryParse(raw[(dash + 1)..], out var to))
            {
                if (port >= from && port <= to) return true;
            }
            else if (int.TryParse(raw, out var single) && single == port)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Whether the rules let players reach the server: the TCP server port and every port of the UDP range, for
    /// <paramref name="programPath"/>. A matching block rule wins over allow rules, as it does in Windows.
    /// </summary>
    /// <param name="instance">The name that BDS Manager's own rules should have; null if it doesn't matter.</param>
    /// <param name="adapter">The name of the only adapter players may come in through; null if every adapter should let them in.</param>
    public static FirewallCheck Check(IReadOnlyList<FirewallRuleInfo> rules, string programPath, int tcpPort, UdpPortRange? udpPorts, string? instance = null, string? adapter = null)
    {
        if (rules.Count == 0)
            return new FirewallCheck(FirewallState.NotFound, T("No firewall rules found for the server."));

        bool ForThisServer(FirewallRuleInfo r) =>
            string.IsNullOrEmpty(r.Program) || r.Program.Equals("Any", StringComparison.OrdinalIgnoreCase) ||
            SamePath(Environment.ExpandEnvironmentVariables(r.Program), programPath);
        static bool Is(FirewallRuleInfo r, string protocol) =>
            r.Protocol.Equals(protocol, StringComparison.OrdinalIgnoreCase) || r.Protocol.Equals("Any", StringComparison.OrdinalIgnoreCase);

        var active = rules.Where(r => r.Enabled && r.Inbound && ForThisServer(r)).ToList();
        var wanted = new List<(string Protocol, int Port)> { ("TCP", tcpPort) };
        if (udpPorts is { } udp)
            for (var p = udp.Start; p <= udp.End; p++) wanted.Add(("UDP", p));

        var blocked = wanted.Where(w => active.Any(r => !r.Allow && (r.EveryAdapter || adapter == null || r.IsFor(adapter)) && Is(r, w.Protocol) && Covers(r.LocalPort, w.Port))).ToList();
        if (blocked.Count > 0)
        {
            var names = string.Join(", ", active.Where(r => !r.Allow).Select(r => $"\"{r.Name}\"").Distinct());
            return new FirewallCheck(FirewallState.Blocked, T($"Blocked by {names}: players can't connect. Remove or turn off that rule in Windows Defender Firewall."));
        }

        bool Lets(FirewallRuleInfo r, (string Protocol, int Port) w) => r.Allow && Is(r, w.Protocol) && Covers(r.LocalPort, w.Port);
        var portsText = T($"TCP {tcpPort}") + (udpPorts is { } u2 ? T($" and UDP {u2}") : "");
        if (adapter != null && active.Where(r => wanted.Any(w => Lets(r, w))).FirstOrDefault(r => r.EveryAdapter || !r.Interface!.Equals(adapter, StringComparison.OrdinalIgnoreCase)) is { } wide)
            return new FirewallCheck(FirewallState.WrongAdapter, wide.EveryAdapter
                ? T($"The rule \"{wide.Name}\" lets players in through every network adapter, not only through {adapter}.")
                : T($"The rule \"{wide.Name}\" lets players in through {wide.Interface!.Replace("|", ", ")} instead of {adapter}."));
        if (adapter == null && active.FirstOrDefault(r => !r.EveryAdapter && wanted.Any(w => Lets(r, w))) is { } narrow && wanted.Any(w => !active.Any(r => r.EveryAdapter && Lets(r, w))))
            return new FirewallCheck(FirewallState.WrongAdapter, T($"The rule \"{narrow.Name}\" only lets players in through {narrow.Interface!.Replace("|", ", ")}."));
        var missing = wanted.Where(w => !active.Any(r => Lets(r, w))).ToList();
        if (missing.Count == 0)
        {
            // Rules for this very program that BDS Manager made under another name: before the instance was renamed, or by an older version.
            var old = instance == null ? null : active.FirstOrDefault(r => r.Group == GroupName && r.Name != TcpRuleName(instance) && r.Name != UdpRuleName(instance));
            return old == null ? new FirewallCheck(FirewallState.Allowed, T($"Allowed: {portsText}."))
                : new FirewallCheck(FirewallState.OldName, T($"Allowed: {portsText}. The rules still have another name: \"{old.Name}\"."));
        }

        if (active.Count == 0)
            return new FirewallCheck(FirewallState.Incomplete,
                rules.Any(r => !r.Enabled) ? T("Rules found, but they are turned off.") : T("Rules found, but none are for this server."));
        var missingText = string.Join(", ", missing.GroupBy(m => m.Protocol).Select(g =>
            g.Key + " " + (g.Count() == 1 ? $"{g.First().Port}" : T($"{g.Min(m => m.Port)}-{g.Max(m => m.Port)} (some ports)"))));
        return new FirewallCheck(FirewallState.Incomplete, T($"Not allowed: {missingText}. Use Update Firewall Rules on the Network Settings page."));
    }

    /// <summary>The inbound rules of an instance for TCP or UDP: the one BDS Manager made for it first, then others for its program.</summary>
    public static IReadOnlyList<FirewallRuleInfo> Of(IEnumerable<FirewallRuleInfo> rules, string instance, string programPath, string protocol)
    {
        var own = protocol == "TCP" ? TcpRuleName(instance) : UdpRuleName(instance);
        return [.. rules.Where(r => r.Inbound && (r.Protocol.Equals(protocol, StringComparison.OrdinalIgnoreCase) || r.Protocol.Equals("Any", StringComparison.OrdinalIgnoreCase)) &&
                                    (r.Name == own || !string.IsNullOrEmpty(r.Program) && SamePath(Environment.ExpandEnvironmentVariables(r.Program), programPath)))
            .OrderByDescending(r => r.Name == own)];
    }

    /// <summary>BDS Manager's own rules for an instance that is deleted: by its name, or for its program. Those for the programs of other instances stay.</summary>
    internal static FirewallRemoval ToRemove(IEnumerable<FirewallRuleInfo> rules, string instance, string programPath, IReadOnlyCollection<string> others)
    {
        var found = rules.Where(r => r.Program is { Length: > 0 } program && !others.Any(o => SamePath(o, program)) &&
                r.Group == GroupName &&
                (SamePath(program, programPath) || r.Name == TcpRuleName(instance) || r.Name == UdpRuleName(instance))).ToList();
        return new FirewallRemoval([.. found.Select(r => r.Name)], [.. found.Select(r => r.Program!).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>A PowerShell single-quoted string literal.</summary>
    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
}
