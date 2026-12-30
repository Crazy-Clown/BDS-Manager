using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography.X509Certificates;
using BdsManager;
using BdsManager.Web;

// BDS Manager starts this process with: --port <port> --certificate <file.pfx> [--local]
// and writes the certificate's password as the first line of standard input. "certificate <password>" later on means the
// file holds a new certificate (a renewal), which is used from then on without a restart. Lines "bdsm {json}" both ways are
// the messages of WebBridge (instances, console, requests and replies). When BDS Manager closes, standard input
// ends, and so does this process: it never outlives the program that started it.
// Log lines go to standard output, one per line ("info: …", "warn: …", "fail: …"): BDS Manager puts them in its own log.

if (!WebOptions.TryParse(args, out var options, out var problem))
{
    Console.Error.WriteLine(problem);
    return WebOptions.BadArguments;
}

var password = Console.In.ReadLine();
if (password == null) return 0; // BDS Manager was gone already

var certificate = new ServerCertificate(options.Certificate);
try { certificate.Load(password); }
catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"The certificate could not be read: {ex.Message}");
    return WebOptions.NoCertificate;
}

// Data\webui: the accounts (users.json, logons.json) and the keys of the sessions. Normally the folder this program is in.
var folder = options.Folder ?? AppContext.BaseDirectory;

var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.ColorBehavior = Microsoft.Extensions.Logging.Console.LoggerColorBehavior.Disabled;
    o.IncludeScopes = false;
});
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // not a line for every request
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning); // its start-up lines are for a console; one of our own says the same
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // --local: this PC only, while the firewall rule is missing (so Windows asks nothing either).
    // The certificate is picked for each connection, so a renewed one is used without a restart.
    void Https(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions listen) =>
        listen.UseHttps((_, _, _, _) => certificate.OptionsAsync(), state: null!);
    if (options.LocalOnly) kestrel.ListenLocalhost(options.Port, Https);
    else kestrel.ListenAnyIP(options.Port, Https);
});

// The keys that sign the session cookies are kept, so "Remember this device" outlasts a restart. On Windows they are
// encrypted for this Windows user, or for this PC when BDS Manager runs as a service: then it is another user by turns, and
// the folder is closed to everyone else.
var keys = builder.Services.AddDataProtection().SetApplicationName("BDS Manager Web UI")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(folder, "keys")));
if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi(protectToLocalMachine: options.MachineKeys);
SignIn.AddServices(builder.Services, folder);
// The channel to BDS Manager: requests go out on standard output, as "bdsm …" lines between the log lines.
builder.Services.AddSingleton(services => new Bridge(Console.Out, services.GetRequiredService<ILogger<Bridge>>()));
// The texts of the pages: the language files of BDS Manager, in Data\languages beside this server's folder.
builder.Services.AddSingleton(new WebText(WebText.FolderBeside(folder)));

var app = builder.Build();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Strict-Transport-Security"] = "max-age=31536000";
    headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self' 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    // The same values the antiforgery code sets on pages with a form, so it has nothing to override (and to warn about).
    headers["Cache-Control"] = "no-cache, no-store";
    headers["Pragma"] = "no-cache";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
SignIn.Map(app);
Pages.Map(app);
Api.Map(app);
Assets.Map(app);
app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("Listening on port {Port} ({Reach}), version {Version}.",
    options.Port, options.LocalOnly ? "this PC only" : "the local network", Pages.Version));

var lifetime = app.Lifetime;
var bridge = app.Services.GetRequiredService<Bridge>();
_ = Task.Run(() =>
{
    // "certificate <password>": a new certificate is in the file. The end of the input: BDS Manager closed.
    while (Console.In.ReadLine() is { } line)
    {
        if (WebBridge.Decode(line) is { } message) { bridge.Receive(message); continue; }
        if (ServerCertificate.NewPassword(line) is not { } newPassword) continue;
        try
        {
            certificate.Load(newPassword);
            app.Logger.LogInformation("Now using the new certificate ({Thumbprint}).", certificate.Thumbprint);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            app.Logger.LogError("The new certificate could not be read, so the one before stays in use: {Message}", ex.Message);
        }
    }
    app.Logger.LogInformation("BDS Manager closed: the web server stops.");
    lifetime.StopApplication();
});

try
{
    await app.RunAsync();
    return 0;
}
catch (IOException ex) // the port is taken
{
    Console.Error.WriteLine($"The web server could not start on port {options.Port}: {ex.Message}");
    return WebOptions.PortInUse;
}
