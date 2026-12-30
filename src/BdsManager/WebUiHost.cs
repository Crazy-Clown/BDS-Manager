using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;

namespace BdsManager;

/// <summary>One line the web server wrote to its log.</summary>
public sealed record WebUiLogLine(AppLogLevel Level, string Message);

/// <summary>
/// The web server of the Web Management UI: Data\webui\BDS-Manager-Web.exe, a process of its own on the shared ASP.NET Core
/// Runtime. This starts and stops it and reads its log. It never outlives BDS Manager: it stops when its input ends.
/// </summary>
public sealed class WebUiHost : IDisposable
{
    public const string ExeName = "BDS-Manager-Web.exe";
    public const string CertificateName = "certificate.pfx";
    public const int DefaultPort = 8080;

    // The web server's exit codes (BdsManager.Web.WebOptions).
    public const int ExitBadArguments = 2, ExitNoCertificate = 3, ExitPortInUse = 4;

    public static string Folder => Path.Combine(AppSettings.AppDataDirectory, "webui");
    public static string ExePath => Path.Combine(Folder, ExeName);
    public static string CertificatePath => Path.Combine(Folder, CertificateName);

    /// <summary>
    /// Lets only this Windows user, administrators and Windows itself into the folder: it holds the password hashes, the
    /// certificate and the program that runs as the web server. (Data next to the exe would otherwise let every user of the
    /// PC read it and add files.) Returns whether anything had to change.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This user may not change who gets in.</exception>
    public static bool ProtectFolder() => ProtectFolder(Folder);

    internal static bool ProtectFolder(string folder, IReadOnlyList<SecurityIdentifier>? users = null)
    {
        var directory = Directory.CreateDirectory(folder);
        SecurityIdentifier[] allowed =
        [
            .. users ?? ServiceSetup.OwnUsers(), // with the service on, its account too
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
        ];
        var now = directory.GetAccessControl(AccessControlSections.Access);
        var inIt = now.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => (SecurityIdentifier)r.IdentityReference).ToHashSet();
        if (now.AreAccessRulesProtected && inIt.SetEquals(allowed)) return false;
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in allowed)
            rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(rules);
        return true;
    }

    /// <summary>The web server's files inside a published BDS-Manager.exe: "BdsManager.webui.{file name}".</summary>
    private const string FilePrefix = "BdsManager.webui.";

    /// <summary>
    /// A published BDS-Manager.exe carries the web server's files, so the exe alone (as BDS Manager updates itself) is
    /// all there is to download. They are written to Data\webui when they are missing or differ from those carried; the
    /// certificate and anything else there stay. A build without them (a dev build) leaves the folder as it is. Returns
    /// how many files were written. Not while the web server runs: its files are in use.
    /// </summary>
    public static int UnpackFiles() => UnpackFiles(typeof(WebUiHost).Assembly, Folder);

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
            if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, bytes);
            written++;
        }
        return written;
    }

    private Process? _process;
    private bool _stopping;
    private readonly object _input = new(); // one line at a time on the web server's input, from any thread

    /// <summary>Sends a message to the running web server. False if it isn't running.</summary>
    public bool Send(WebMessage message)
    {
        if (_process is not { HasExited: false } process) return false;
        try
        {
            lock (_input)
            {
                process.StandardInput.WriteLine(WebBridge.Encode(message));
                process.StandardInput.Flush();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { return false; }
    }

    /// <summary>A line of the web server's log. On a thread of its own.</summary>
    public event Action<WebUiLogLine>? Logged;

    /// <summary>A message from the web server (a request of a signed-in account). On a thread of its own.</summary>
    public event Action<WebMessage>? MessageReceived;

    /// <summary>The web server stopped without being asked to: its exit code. On a thread of its own.</summary>
    public event Action<int>? Crashed;

    public bool Running => _process is { HasExited: false };

    // ───────────────────────────── What it needs ─────────────────────────────

    /// <summary>Whether the ASP.NET Core Runtime this version needs is installed (it comes with Microsoft's .NET installers).</summary>
    public static bool AspNetCoreInstalled()
    {
        var major = Environment.Version.Major;
        foreach (var root in DotnetRoots())
        {
            var shared = Path.Combine(root, "shared", "Microsoft.AspNetCore.App");
            if (Directory.Exists(shared) && Directory.EnumerateDirectories(shared, $"{major}.*").Any()) return true;
        }
        return false;
    }

    private static IEnumerable<string> DotnetRoots()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root) yield return root;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
    }

    // ───────────────────────────── The certificate ─────────────────────────────

    /// <summary>
    /// A self-signed certificate for the web server, for this PC's names and addresses, with a new random password.
    /// Browsers warn about it once; Let's Encrypt replaces it when that is set up.
    /// </summary>
    public static string MakeSelfSignedCertificate(string path, IEnumerable<string> names, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=BDS Manager Web UI", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var alternative = new SubjectAlternativeNameBuilder();
        foreach (var name in names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)) alternative.AddDnsName(name);
        foreach (var address in addresses.Distinct()) alternative.AddIpAddress(address);
        request.CertificateExtensions.Add(alternative.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // server authentication
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(2));
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".new";
        File.WriteAllBytes(temp, certificate.Export(X509ContentType.Pfx, password));
        File.Move(temp, path, overwrite: true);
        return password;
    }

    /// <summary>This PC's own names and IPv4 addresses, for the certificate.</summary>
    public static (IReadOnlyList<string> Names, IReadOnlyList<IPAddress> Addresses) ThisPc()
    {
        List<IPAddress> addresses = [IPAddress.Loopback];
        try
        {
            addresses.AddRange(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork));
        }
        catch (NetworkInformationException) { }
        return (["localhost", Environment.MachineName], addresses);
    }

    /// <summary>The certificate's thumbprint, or null if it can't be read with this password.</summary>
    public static string? Thumbprint(string path, string password)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password);
            return certificate.Thumbprint;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    // ───────────────────────────── Running it ─────────────────────────────

    /// <summary>Starts the web server. Its log and a crash come as events.</summary>
    public void Start(int port, string certificatePassword, bool localOnly = false)
    {
        if (Running) return;
        _stopping = false;
        var psi = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Folder,
        };
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--certificate");
        psi.ArgumentList.Add(CertificatePath);
        if (localOnly) psi.ArgumentList.Add("--local"); // this PC only
        if (ServiceLink.Current != null) psi.ArgumentList.Add("--machine-keys"); // it runs under two accounts by turns
        psi.ArgumentList.Add("--folder");
        psi.ArgumentList.Add(Folder); // the accounts and the keys of the sessions
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (WebBridge.Decode(e.Data) is { } message) MessageReceived?.Invoke(message); // "bdsm …": a message, not a log line
            else if (ParseLogLine(e.Data) is { } line) Logged?.Invoke(line);
        };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Logged?.Invoke(new WebUiLogLine(AppLogLevel.Error, e.Data.Trim())); };
        process.Exited += (_, _) =>
        {
            var code = SafeExitCode(process);
            if (!_stopping) Crashed?.Invoke(code);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.StandardInput.WriteLine(certificatePassword); // the password never goes on the command line
        process.StandardInput.Flush();
        _process = process;
    }

    /// <summary>
    /// Tells the running web server that <see cref="CertificatePath"/> holds a new certificate, with this password. It uses it
    /// for the next connections, without a restart. False if it isn't running.
    /// </summary>
    public bool ReloadCertificate(string password)
    {
        if (_process is not { HasExited: false } process) return false;
        try
        {
            lock (_input) process.StandardInput.WriteLine("certificate " + password);
            process.StandardInput.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; }
    }

    /// <summary>Writes a certificate file in place of the one there, all at once.</summary>
    public static void WriteCertificate(byte[] pfx)
    {
        Directory.CreateDirectory(Folder);
        var temp = CertificatePath + ".new";
        File.WriteAllBytes(temp, pfx);
        File.Move(temp, CertificatePath, overwrite: true);
    }

    /// <summary>Stops the web server: its input ends, so it closes by itself; if it hasn't after a few seconds, it is ended.</summary>
    public async Task StopAsync()
    {
        if (_process is not { } process) return;
        _process = null;
        _stopping = true;
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.Close();
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await process.WaitForExitAsync(wait.Token); }
                catch (OperationCanceledException) { process.Kill(entireProcessTree: true); }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or AggregateException) { } // the last: Kill, about its children
        finally { process.Dispose(); }
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.ExitCode; }
        catch (InvalidOperationException) { return -1; }
    }

    /// <summary>"info: Category[0] text" (ASP.NET Core's one-line console log) as a line for BDS Manager's log; null for nothing.</summary>
    public static WebUiLogLine? ParseLogLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        var level = colon < 0 ? null : text[..colon] switch
        {
            "trce" or "dbug" or "info" => AppLogLevel.Info,
            "warn" => AppLogLevel.Warning,
            "fail" or "crit" => AppLogLevel.Error,
            _ => (AppLogLevel?)null,
        };
        if (level == null) return new WebUiLogLine(AppLogLevel.Info, text);
        var message = text[(colon + 2)..];
        // "Microsoft.Hosting.Lifetime[14] Now listening on: …": the category and event number are left out.
        var bracket = message.IndexOf("] ", StringComparison.Ordinal);
        if (bracket > 0 && !message[..bracket].Contains(' ')) message = message[(bracket + 2)..];
        return new WebUiLogLine(level.Value, message);
    }

    /// <summary>Opens /health on this PC, trusting only this certificate: whether the web server answers.</summary>
    public static async Task<bool> AnswersAsync(int port, string thumbprint, CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                certificate != null && string.Equals(certificate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await http.GetAsync($"https://127.0.0.1:{port}/health", ct);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return false; }
    }

    /// <summary>Whether something on this PC already listens on this TCP port.</summary>
    public static bool PortTaken(int port)
    {
        try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == port); }
        catch (NetworkInformationException) { return false; }
    }

    public void Dispose()
    {
        _stopping = true;
        try { if (_process is { HasExited: false } p) { p.StandardInput.Close(); if (!p.WaitForExit(3000)) p.Kill(true); } }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or AggregateException) { } // the last: Kill, about its children
        _process?.Dispose();
    }
}
