using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace BdsManager;

/// <summary>The mail server the email notifications are sent through, as typed in the SMTP Setup window.</summary>
public sealed partial class SmtpSettings
{
    public const int DefaultPort = 587;

    public string Server { get; set; } = "";
    public int Port { get; set; } = DefaultPort;
    /// <summary>Whether the certificate of the mail server must be valid. Off, any is accepted, such as a self-signed one.</summary>
    public bool VerifyCertificate { get; set; }
    public bool Authenticate { get; set; } = true;
    public string Username { get; set; } = "";
    /// <summary>The password, encrypted for this Windows user (see <see cref="WebUiSecret"/>).</summary>
    public string ProtectedPassword { get; set; } = "";
    /// <summary>Whether the connection must be encrypted. If the mail server can't, nothing is sent.</summary>
    public bool Secure { get; set; } = true;
    public string SenderName { get; set; } = "BDS Manager";
    public string SenderEmail { get; set; } = "";

    /// <summary>Whether there is enough to send an email with.</summary>
    [JsonIgnore]
    public bool Ready => Server.Length > 0 && IsAddress(SenderEmail) && (!Authenticate || Username.Length > 0);

    /// <summary>Whether this is one plain email address, with a name, an @ and a domain with a dot in it: "name@example.com".</summary>
    public static bool IsAddress(string text) =>
        MailboxAddress.TryParse(text, out var address) && address.Address == text && Shape().IsMatch(text);

    [GeneratedRegex(@"^[^\s@]+@[^\s@.]+(\.[^\s@.]+)+$")]
    private static partial Regex Shape();
}

/// <summary>Sends the email notifications: one email to all recipients, or to the sender's own address if there are none.</summary>
public static class EmailSender
{
    public const string DefaultSubjectPrefix = "[BDS-Manager]";

    /// <summary>The addresses typed, separated by commas, semicolons or lines, each once; and what isn't an address.</summary>
    public static (List<string> Good, List<string> Bad) ReadRecipients(string text)
    {
        var typed = text.Split([',', ';', '\r', '\n', '，', '；', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return ([.. typed.Where(SmtpSettings.IsAddress)], [.. typed.Where(t => !SmtpSettings.IsAddress(t))]);
    }

    /// <summary>The recipients with the email addresses of web UI accounts added: each address once, those without one left out.</summary>
    public static List<string> WithUsers(IEnumerable<string> recipients, IEnumerable<WebUser> users) =>
        [.. recipients.Concat(users.Select(u => u.Email?.Trim() ?? "").Where(SmtpSettings.IsAddress)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Who gets an email: those chosen, or the sender's own address.</summary>
    public static IReadOnlyList<string> To(SmtpSettings settings, IReadOnlyList<string> recipients) => recipients.Count > 0 ? recipients : [settings.SenderEmail];

    /// <summary>The subject: the user's prefix, then the event.</summary>
    public static string Subject(string prefix, string happened) => $"{prefix.Trim()} {happened}".Trim();

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private const int ImplicitTlsPort = 465; // encrypted from the first byte; on any other port encryption starts with STARTTLS

    /// <summary>
    /// Sends an email and writes in the log of BDS Manager that it is being sent, through what, and how that ended. Never
    /// the username or password.
    /// </summary>
    /// <param name="what">The email, for the log: "the test email".</param>
    public static async Task SendAsync(string what, SmtpSettings settings, IReadOnlyList<string> recipients, string subject, string body, AppLog log, CancellationToken cancel = default)
    {
        var security = !settings.Secure ? "not encrypted"
            : (settings.Port == ImplicitTlsPort ? "SSL/TLS" : "STARTTLS") + (settings.VerifyCertificate ? ", certificate verified" : ", certificate not verified");
        log.Info($"SMTP: sending {what} to {To(settings, recipients).Count} recipient(s) through {settings.Server}:{settings.Port} ({security}, {(settings.Authenticate ? "with" : "without")} authentication)");
        var watch = Stopwatch.StartNew();
        try
        {
            await SendAsync(settings, recipients, subject, body, cancel);
            log.Info(FormattableString.Invariant($"SMTP: {what} was sent in {watch.Elapsed.TotalSeconds:0.0} s"));
        }
        catch (OperationCanceledException)
        {
            log.Warning($"SMTP: sending {what} was cancelled");
            throw;
        }
        catch (Exception ex)
        {
            log.Error($"SMTP: {what} could not be sent: {Describe(ex)}");
            throw;
        }
    }

    /// <summary>The error and what caused it, on one line.</summary>
    private static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e != null; e = e.InnerException) parts.Add($"{e.GetType().Name}: {string.Join(' ', e.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
        return string.Join(" <- ", parts);
    }

    public static async Task SendAsync(SmtpSettings settings, IReadOnlyList<string> recipients, string subject, string body, CancellationToken cancel = default)
    {
        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.SenderName, settings.SenderEmail));
        foreach (var address in To(settings, recipients)) message.To.Add(new MailboxAddress("", address));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Limit);
        using var client = new SmtpClient { Timeout = (int)Limit.TotalMilliseconds, CheckCertificateRevocation = false };
        if (!settings.VerifyCertificate) client.ServerCertificateValidationCallback = (_, _, _, _) => true;
        var security = !settings.Secure ? SecureSocketOptions.None
            : settings.Port == ImplicitTlsPort ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        try
        {
            await client.ConnectAsync(settings.Server, settings.Port, security, limit.Token);
            if (settings.Authenticate)
                await client.AuthenticateAsync(settings.Username, WebUiSecret.Unprotect(settings.ProtectedPassword) ?? "", limit.Token);
            await client.SendAsync(message, limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new TimeoutException($"No answer within {Limit.TotalSeconds:0} seconds."); }
        // The mail server has taken the message, so whatever happens from here on is no failure.
        try { await client.DisconnectAsync(true, limit.Token); }
        catch (Exception ex) when (IsFailure(ex) || ex is OperationCanceledException) { }
    }

    /// <summary>Whether this is one of the ways sending can fail, not a mistake in the program.</summary>
    public static bool IsFailure(Exception ex) =>
        ex is IOException or SocketException or TimeoutException or CommandException or ProtocolException or AuthenticationException
            or SslHandshakeException or NotSupportedException or ServiceNotConnectedException or ServiceNotAuthenticatedException
            or ArgumentException; // a server name that can't be one

    /// <summary>What went wrong, for the user.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        SslHandshakeException => T("No secure connection could be made. Check the port, or the certificate of the mail server."),
        AuthenticationException => T("The mail server didn't accept the username and password."),
        TimeoutException => T("The mail server didn't answer in time. Check the server name and port."),
        SocketException or ArgumentException => T("The mail server can't be reached. Check the server name and port."),
        NotSupportedException => T("The mail server doesn't offer what is set here: a secure connection or signing in."),
        _ => T($"The mail server refused: {ex.Message}"),
    };
}
