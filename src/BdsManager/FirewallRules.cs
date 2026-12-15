using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace BdsManager;

public enum FirewallOutcome { Updated, Cancelled, Failed }

public sealed record FirewallResult(FirewallOutcome Outcome, string? Error = null);

/// <summary>One Windows Firewall rule, as read back from Windows.</summary>
public sealed record FirewallRuleInfo(string Name, string? Group, bool Enabled, bool Inbound, bool Allow, string Protocol,
    string LocalPort, string? Program);

public enum FirewallState { NotFound, Allowed, Incomplete, Blocked }

public sealed record FirewallCheck(FirewallState State, string Summary);

/// <summary>
/// Windows Firewall rules for bedrock_server.exe. BDS Manager keeps its rules in one rule group, and replaces the
/// whole group on every update so the rules always match the current ports. Changing firewall rules needs
/// administrator rights, so the update runs in an elevated PowerShell (Windows shows its permission prompt).
/// </summary>
public static class FirewallRules
{
    public const string GroupName = "BDS Manager";
    /// <summary>The group BDS-Updater (this app's name before 2.0) used: its rules are found and replaced too.</summary>
    public const string LegacyGroupName = "BDS-Updater";
    public const string TcpRuleName = "Bedrock Dedicated Server TCP";
    public const string UdpRuleName = "Bedrock Dedicated Server UDP";
    private const string AllProfiles = "Domain,Private,Public";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>The PowerShell script that replaces the rules. <paramref name="udpPorts"/> null means no UDP rule.</summary>
    public static string BuildScript(string programPath, int tcpPort, UdpPortRange? udpPorts, string errorFile)
    {
        var program = Quote(programPath);
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine("try {");
        // Replace earlier rules: BDS Manager's group, plus any rule already using one of the two names.
        script.AppendLine($"  Get-NetFirewallRule -Group {Quote(GroupName)},{Quote(LegacyGroupName)} -ErrorAction SilentlyContinue | Remove-NetFirewallRule");
        script.AppendLine($"  Get-NetFirewallRule -DisplayName {Quote(TcpRuleName)},{Quote(UdpRuleName)} -ErrorAction SilentlyContinue | Remove-NetFirewallRule");
        script.AppendLine($"  New-NetFirewallRule -DisplayName {Quote(TcpRuleName)} -Group {Quote(GroupName)} " +
                          $"-Direction Inbound -Action Allow -Protocol TCP -LocalPort {tcpPort} -Program {program} -Profile {AllProfiles} | Out-Null");
        if (udpPorts is { } udp)
            script.AppendLine($"  New-NetFirewallRule -DisplayName {Quote(UdpRuleName)} -Group {Quote(GroupName)} " +
                              $"-Direction Inbound -Action Allow -Protocol UDP -LocalPort {Quote(udp.ToString())} -Program {program} -Profile {AllProfiles} | Out-Null");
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

    public static async Task<FirewallResult> ApplyAsync(string programPath, int tcpPort, UdpPortRange? udpPorts)
    {
        var errorFile = Path.Combine(Path.GetTempPath(), $"bds-manager-firewall-{Guid.NewGuid():N}.txt");
        var script = BuildScript(programPath, tcpPort, udpPorts, errorFile);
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
        script.AppendLine($"$rules += Get-NetFirewallRule -Group {Quote(GroupName)},{Quote(LegacyGroupName)}");
        script.AppendLine($"$rules += Get-NetFirewallRule -DisplayName {Quote(TcpRuleName)},{Quote(UdpRuleName)}");
        if (!string.IsNullOrEmpty(programPath))
            script.AppendLine($"$rules += Get-NetFirewallApplicationFilter -Program {Quote(programPath)} | Get-NetFirewallRule");
        script.AppendLine("$out = @($rules | Where-Object { $_ } | Sort-Object Name -Unique | ForEach-Object {");
        script.AppendLine("  $pf = $_ | Get-NetFirewallPortFilter; $af = $_ | Get-NetFirewallApplicationFilter");
        script.AppendLine("  [pscustomobject]@{ Name = [string]$_.DisplayName; Group = [string]$_.Group;");
        script.AppendLine("    Enabled = ([string]$_.Enabled -eq 'True'); Inbound = ([string]$_.Direction -eq 'Inbound');");
        script.AppendLine("    Allow = ([string]$_.Action -eq 'Allow'); Protocol = [string]$pf.Protocol;");
        script.AppendLine("    LocalPort = (@($pf.LocalPort) -join ','); Program = [string]$af.Program }");
        script.AppendLine("})");
        script.AppendLine("ConvertTo-Json -InputObject $out -Compress");
        return script.ToString();
    }

    /// <summary>The rules for the server, read from Windows. Null if they couldn't be read.</summary>
    public static async Task<IReadOnlyList<FirewallRuleInfo>?> QueryAsync(string? programPath, CancellationToken ct = default)
    {
        var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " +
                        Convert.ToBase64String(Encoding.Unicode.GetBytes(BuildQueryScript(programPath)));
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
            return process.ExitCode == 0 ? ParseQuery(await output) : null;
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
    public static FirewallCheck Check(IReadOnlyList<FirewallRuleInfo> rules, string programPath, int tcpPort, UdpPortRange? udpPorts)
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

        var blocked = wanted.Where(w => active.Any(r => !r.Allow && Is(r, w.Protocol) && Covers(r.LocalPort, w.Port))).ToList();
        if (blocked.Count > 0)
        {
            var names = string.Join(", ", active.Where(r => !r.Allow).Select(r => $"\"{r.Name}\"").Distinct());
            return new FirewallCheck(FirewallState.Blocked, T($"Blocked by {names}: players can't connect. Remove or turn off that rule in Windows Defender Firewall."));
        }

        var missing = wanted.Where(w => !active.Any(r => r.Allow && Is(r, w.Protocol) && Covers(r.LocalPort, w.Port))).ToList();
        var portsText = T($"TCP {tcpPort}") + (udpPorts is { } u2 ? T($" and UDP {u2}") : "");
        if (missing.Count == 0)
            return new FirewallCheck(FirewallState.Allowed, T($"Allowed: {portsText}."));

        if (active.Count == 0)
            return new FirewallCheck(FirewallState.Incomplete,
                rules.Any(r => !r.Enabled) ? T("Rules found, but they are turned off.") : T("Rules found, but none are for this server."));
        var missingText = string.Join(", ", missing.GroupBy(m => m.Protocol).Select(g =>
            g.Key + " " + (g.Count() == 1 ? $"{g.First().Port}" : T($"{g.Min(m => m.Port)}-{g.Max(m => m.Port)} (some ports)"))));
        return new FirewallCheck(FirewallState.Incomplete, T($"Not allowed: {missingText}. Use Update Firewall Rules on the Public Access page."));
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>A PowerShell single-quoted string literal.</summary>
    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
}
