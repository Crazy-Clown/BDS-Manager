using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace BdsManager;

/// <summary>
/// A change of the IP settings of a network adapter that can still be undone. Windows asks for permission once: the PowerShell
/// it then starts as administrator makes the change and waits until BDS Manager says whether the connection works. If not, or
/// if nothing is heard, such as when the change cut off the remote connection of the user, it puts the earlier settings back.
/// </summary>
public sealed class IpChange : IDisposable
{
    /// <summary>How long the change waits to be kept. The tests and the time to decide have to fit in.</summary>
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(4);

    private readonly Process _process;
    private readonly string _file;

    private IpChange(Process process, string file) => (_process, _file) = (process, file);

    /// <summary>Makes the change. Null if Windows was not given permission; an IOException if it didn't work, with nothing changed.</summary>
    public static async Task<IpChange?> StartAsync(NetworkAdapter adapter, IpSettings to)
    {
        if (ServiceLink.Headless && !FirewallRules.IsAdministrator()) return null; // nobody is there to give permission
        var file = Path.Combine(Path.GetTempPath(), $"bds-manager-ip-{Guid.NewGuid():N}");
        var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
                        Convert.ToBase64String(Encoding.Unicode.GetBytes(BuildScript(adapter.Id, adapter.Configured, to, file)));
        var start = new ProcessStartInfo("powershell.exe", arguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (!FirewallRules.IsAdministrator()) start.Verb = "runas"; // Windows asks for permission, or for the password of an administrator
        Process? process;
        try { process = await Task.Run(() => Process.Start(start)); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; } // declined
        catch (Win32Exception ex) { throw new IOException(ex.Message, ex); }
        if (process == null) throw new IOException(T("PowerShell could not be started."));

        var change = new IpChange(process, file);
        var clock = Stopwatch.StartNew();
        while (!File.Exists(file + ".applied"))
        {
            if (process.HasExited)
            {
                var error = change.Error() ?? T($"PowerShell exited with code {process.ExitCode}.");
                change.Dispose();
                throw new IOException(error);
            }
            if (clock.Elapsed > TimeSpan.FromMinutes(1))
            {
                await File.WriteAllTextAsync(file + ".undo", ""); // whenever it gets there
                change.Dispose();
                throw new IOException(T("Windows took too long to change the settings."));
            }
            await Task.Delay(100);
        }
        return change;
    }

    /// <summary>Keeps the new settings, or puts the earlier ones back. Throws an IOException if that failed.</summary>
    public async Task FinishAsync(bool keep)
    {
        await File.WriteAllTextAsync(_file + (keep ? ".keep" : ".undo"), "");
        if (!await ServerController.WaitForExitAsync(_process, TimeSpan.FromMinutes(1))) throw new IOException(T("Windows took too long to change the settings."));
        if (_process.ExitCode != (keep ? 0 : 2)) throw new IOException(Error() ?? T("The earlier settings are back, because the new ones weren't kept in time."));
    }

    private string? Error()
    {
        try { return File.Exists(_file + ".error") && File.ReadAllText(_file + ".error").Trim() is { Length: > 0 } text ? text : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        if (_process.HasExited)
            foreach (var end in new[] { ".applied", ".keep", ".undo", ".error" })
                try { File.Delete(_file + end); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _process.Dispose();
    }

    /// <summary>Exit codes: 0 kept, 1 the change failed, 2 the earlier settings are back, 3 they couldn't be put back.</summary>
    public static string BuildScript(string adapterId, IpSettings from, IpSettings to, string file)
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine($"$file = {Quote(file)}; $id = {Quote(adapterId)}");
        script.AppendLine("function Net { $said = & \"$env:SystemRoot\\System32\\netsh.exe\" interface ipv4 @args; if ($LASTEXITCODE -ne 0) { throw ($said -join ' ').Trim() } }");
        script.AppendLine("function Report($text) { $text | Set-Content -LiteralPath \"$file.error\" -Encoding UTF8 }");
        script.AppendLine("function Set-New {");
        Append(script, to);
        script.AppendLine("}");
        script.AppendLine("function Set-Old {");
        Append(script, from);
        script.AppendLine("}");
        script.AppendLine("try {");
        script.AppendLine("  $card = [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.Id -eq $id } | Select-Object -First 1");
        script.AppendLine("  if (-not $card) { throw 'The network adapter was not found.' }");
        script.AppendLine("  $i = $card.GetIPProperties().GetIPv4Properties().Index");
        script.AppendLine("  Set-New");
        script.AppendLine("} catch {");
        script.AppendLine("  Report $_.Exception.Message");
        script.AppendLine("  if ($i) { try { Set-Old } catch { } }");
        script.AppendLine("  exit 1");
        script.AppendLine("}");
        script.AppendLine("'' | Set-Content -LiteralPath \"$file.applied\"");
        script.AppendLine("$clock = [Diagnostics.Stopwatch]::StartNew()");
        script.AppendLine($"while ($clock.Elapsed.TotalSeconds -lt {Wait.TotalSeconds:0} -and -not (Test-Path -LiteralPath \"$file.undo\")) {{");
        script.AppendLine("  if (Test-Path -LiteralPath \"$file.keep\") { exit 0 }");
        script.AppendLine("  Start-Sleep -Milliseconds 250");
        script.AppendLine("}");
        script.AppendLine("try { Set-Old } catch { Report $_.Exception.Message; exit 3 }");
        script.AppendLine("exit 2");
        return script.ToString();
    }

    private static void Append(StringBuilder script, IpSettings settings)
    {
        if (settings.Dhcp || settings.Addresses.Count == 0)
            // netsh calls it an error to turn on what is on already.
            script.AppendLine($"  if ((Get-ItemProperty -LiteralPath \"HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\$id\").EnableDHCP -ne 1) {{ Net set address \"name=$i\" source=dhcp }}");
        else
        {
            script.AppendLine($"  Net set address \"name=$i\" source=static {Quote("address=" + settings.Addresses[0].Ip)} {Quote("mask=" + settings.Addresses[0].Mask)} {Quote("gateway=" + (settings.Gateway ?? "none"))}");
            foreach (var more in settings.Addresses.Skip(1))
                script.AppendLine($"  Net add address \"name=$i\" {Quote("address=" + more.Ip)} {Quote("mask=" + more.Mask)}");
        }
        if (settings.Dns.Count == 0) script.AppendLine(settings.Dhcp ? "  Net set dnsservers \"name=$i\" source=dhcp" : "  Net set dnsservers \"name=$i\" source=static address=none");
        for (var n = 0; n < settings.Dns.Count; n++)
            script.AppendLine(n == 0 ? $"  Net set dnsservers \"name=$i\" source=static {Quote("address=" + settings.Dns[n])} register=primary validate=no"
                : $"  Net add dnsservers \"name=$i\" {Quote("address=" + settings.Dns[n])} index={n + 1} validate=no");
    }

    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
}
