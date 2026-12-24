using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Certes;
using Certes.Acme;
using Certes.Acme.Resource;

namespace BdsManager;

/// <summary>
/// The Web Management UI's certificate from Let's Encrypt, for a name such as bds.example.com on a domain on Cloudflare.
/// Null in the settings: the self-signed certificate is used. The Cloudflare token and the Let's Encrypt account key are
/// kept encrypted for this Windows user (<see cref="WebUiSecret"/>).
/// </summary>
public sealed class WebHttps
{
    /// <summary>The full name: bds.example.com.</summary>
    public string Name { get; set; } = "";
    public string ZoneId { get; set; } = "";
    public string ZoneName { get; set; } = "";

    /// <summary>The A record that BDS Manager made or was given: the only record it changes afterwards.</summary>
    public string RecordId { get; set; } = "";

    /// <summary>The address the A record points at: this PC on the local network.</summary>
    public string Address { get; set; } = "";

    public string ProtectedToken { get; set; } = "";
    public string ProtectedAccountKey { get; set; } = "";

    /// <summary>Let's Encrypt's test server: for trying things out; browsers don't trust what it issues.</summary>
    public bool Staging { get; set; }

    public string Thumbprint { get; set; } = "";
    public DateTime? IssuedUtc { get; set; }
    public DateTime? ExpiresUtc { get; set; }

    /// <summary>The last renewal or address update that failed, and when; cleared by one that works.</summary>
    public string? Problem { get; set; }
    public DateTime? ProblemUtc { get; set; }

    /// <summary><see cref="Problem"/> is about the A record, so a check that finds it right clears it.</summary>
    public bool ProblemIsAddress { get; set; }

    /// <summary>Discord was told about <see cref="Problem"/>: once until it works again.</summary>
    public bool ProblemPosted { get; set; }

    /// <summary>When the certificate is renewed: a third of its life before it ends, and 30 days at most (Let's Encrypt's advice).</summary>
    public static DateTime RenewFrom(DateTime issuedUtc, DateTime expiresUtc)
    {
        var before = TimeSpan.FromTicks(Math.Min(TimeSpan.FromDays(30).Ticks, (expiresUtc - issuedUtc).Ticks / 3));
        return expiresUtc - before;
    }

    /// <summary>When it is renewed; null if there is no certificate yet.</summary>
    public DateTime? RenewFromUtc => IssuedUtc is { } issued && ExpiresUtc is { } expires ? RenewFrom(issued, expires) : null;

    /// <summary>
    /// Whether a new certificate is wanted: there is none, it is due, or the one in use is another (the file was lost and a
    /// self-signed one took its place). After a failure it is tried again every 6 hours, not every hour.
    /// </summary>
    public bool RenewalDue(DateTime nowUtc, string? thumbprintInUse)
    {
        var due = RenewFromUtc is not { } from || nowUtc >= from || !string.Equals(thumbprintInUse, Thumbprint, StringComparison.OrdinalIgnoreCase);
        return due && !(ProblemUtc is { } failed && nowUtc - failed < TimeSpan.FromHours(6));
    }

    /// <summary>When the Cloudflare token expires, as Cloudflare said at the last check; null if it doesn't.</summary>
    public DateTime? TokenExpiresUtc { get; set; }

    /// <summary>When Cloudflare was last asked about the token: once a day.</summary>
    public DateTime? TokenCheckedUtc { get; set; }

    /// <summary>Discord was told that the token expires soon: once for each expiry date.</summary>
    public DateTime? TokenWarnedFor { get; set; }

    /// <summary>The token expires within 30 days (or has): it has to be replaced, or renewals stop.</summary>
    public bool TokenExpiresSoon(DateTime nowUtc) => TokenExpiresUtc is { } expires && expires - nowUtc <= TimeSpan.FromDays(30);

    /// <summary>Cloudflare is asked about the token again: once a day.</summary>
    public bool TokenCheckDue(DateTime nowUtc) => TokenCheckedUtc is not { } last || nowUtc - last >= TimeSpan.FromDays(1);

    /// <summary>What is wrong with the first part of the name (bds in bds.example.com); null if nothing. Empty is the domain itself.</summary>
    public static string? LabelProblem(string label)
    {
        if (label.Length == 0) return null;
        if (label.Length > 63) return "too long";
        if (!label.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-') || label.StartsWith('-') || label.EndsWith('-')) return "characters";
        return null;
    }

    /// <summary>
    /// What is wrong with a full name typed in one box (bds.example.com); null if nothing. "empty", "too long" (a part over 63
    /// characters, or the whole over 253) or "characters".
    /// </summary>
    public static string? FullNameProblem(string fullName)
    {
        var name = fullName.Trim().TrimEnd('.');
        if (name.Length == 0) return "empty";
        if (name.Length > 253) return "too long";
        foreach (var part in name.Split('.'))
        {
            if (part.Length == 0) return "characters"; // two dots in a row
            if (LabelProblem(part) is { } problem) return problem;
        }
        return null;
    }

    /// <summary>The zone a full name is in: the longest zone name it is, or ends with. Null if it is in none of them.</summary>
    public static CloudflareZone? ZoneOf(string fullName, IEnumerable<CloudflareZone> zones)
    {
        var name = fullName.Trim().TrimEnd('.');
        return zones.Where(z => string.Equals(name, z.Name, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("." + z.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(z => z.Name.Length).FirstOrDefault();
    }

    /// <summary>bds + example.com → bds.example.com, in lower case; nothing + example.com → example.com.</summary>
    public static string FullName(string label, string zone) =>
        (label.Trim().Length == 0 ? zone.Trim() : $"{label.Trim()}.{zone.Trim()}").ToLowerInvariant();
}

/// <summary>Adds and removes the TXT record that shows Let's Encrypt the name is ours.</summary>
public interface IDnsChallenge
{
    /// <returns>Something to remove it with.</returns>
    Task<string> AddTxtAsync(string name, string value, CancellationToken ct);
    Task RemoveTxtAsync(string id, CancellationToken ct);
}

/// <summary>The challenge's TXT record in a Cloudflare zone.</summary>
public sealed class CloudflareChallenge(CloudflareApi api, string zoneId) : IDnsChallenge
{
    public async Task<string> AddTxtAsync(string name, string value, CancellationToken ct) => (await api.CreateAsync(zoneId, "TXT", name, value, ct)).Id;
    public Task RemoveTxtAsync(string id, CancellationToken ct) => api.DeleteAsync(zoneId, id, ct);
}

/// <summary>A certificate Let's Encrypt issued, as a .pfx with its key and the chain, and the password of the file.</summary>
public sealed record IssuedCertificate(byte[] Pfx, string Password, string Thumbprint, DateTime IssuedUtc, DateTime ExpiresUtc);

/// <summary>Let's Encrypt went wrong. The message says why, in English, for the log.</summary>
public sealed class CertificateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Gets a certificate from Let's Encrypt with a DNS-01 challenge: a TXT record proves the name is ours, so no port has to
/// be open to the internet. The certificate's key is made here and never leaves this PC.
/// </summary>
public static class LetsEncrypt
{
    public const string AgreementPage = "https://letsencrypt.org/repository/";

    /// <summary>A new key for the Let's Encrypt account, as PEM text.</summary>
    public static string NewAccountKey() => KeyFactory.NewKey(KeyAlgorithm.ES256).ToPem();

    /// <param name="status">What it is doing, in English words for the log; the caller shows its own.</param>
    public static async Task<IssuedCertificate> IssueAsync(string name, string accountKeyPem, bool staging, IDnsChallenge dns,
        Action<CertificateStep> status, CancellationToken ct = default)
    {
        try
        {
            var acme = new AcmeContext(staging ? WellKnownServers.LetsEncryptStagingV2 : WellKnownServers.LetsEncryptV2, KeyFactory.FromPem(accountKeyPem));
            status(CertificateStep.Account);
            // First whether HTTPS to Let's Encrypt works from here at all, so a blocked or inspected connection is named as such.
            if (await CheckConnectionAsync(staging, ct) is { } blocked) throw new CertificateException(blocked);
            await acme.NewAccount([], termsOfServiceAgreed: true); // the same account again for a key Let's Encrypt knows
            status(CertificateStep.Order);
            var order = await acme.NewOrder([name]);
            var authorization = (await order.Authorizations()).First();
            var challenge = await authorization.Dns();
            var value = acme.AccountKey.DnsTxt(challenge.Token);
            var record = "_acme-challenge." + name;
            status(CertificateStep.Record);
            var id = await dns.AddTxtAsync(record, value, ct);
            try
            {
                status(CertificateStep.Waiting);
                await WaitForTxtAsync(record, value, ct);
                status(CertificateStep.Checking);
                await challenge.Validate();
                await WaitForAsync(async () =>
                {
                    var now = await authorization.Resource();
                    if (now.Status == AuthorizationStatus.Valid) return true;
                    if (now.Status is AuthorizationStatus.Invalid or AuthorizationStatus.Revoked or AuthorizationStatus.Expired or AuthorizationStatus.Deactivated)
                    {
                        var why = now.Challenges?.FirstOrDefault(c => c.Type == ChallengeTypes.Dns01)?.Error?.Detail;
                        throw new CertificateException($"Let's Encrypt could not confirm the name {name}{(why != null ? $": {why}" : ".")}");
                    }
                    return false;
                }, TimeSpan.FromMinutes(2), "Let's Encrypt did not confirm the name in time.", ct);
            }
            finally
            {
                try { await dns.RemoveTxtAsync(id, CancellationToken.None); }
                catch (CloudflareException) { } // left behind: harmless, and the next renewal adds its own
            }

            status(CertificateStep.Issuing);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest(new X500DistinguishedName($"CN={name}"), key, HashAlgorithmName.SHA256);
            var alternative = new SubjectAlternativeNameBuilder();
            alternative.AddDnsName(name);
            request.CertificateExtensions.Add(alternative.Build());
            await order.Finalize(request.CreateSigningRequest());
            await WaitForAsync(async () =>
            {
                var now = await order.Resource();
                if (now.Status == OrderStatus.Valid) return true;
                if (now.Status == OrderStatus.Invalid) throw new CertificateException($"Let's Encrypt did not issue the certificate: {now.Error?.ToString() ?? "no reason given"}.");
                return false;
            }, TimeSpan.FromMinutes(2), "Let's Encrypt did not issue the certificate in time.", ct);
            var chain = await order.Download();
            return Package(chain.Certificate.ToPem(), chain.Issuers.Select(i => i.ToPem()), key);
        }
        catch (AcmeRequestException ex) { throw new CertificateException($"Let's Encrypt refused it: {ex.Error?.Detail ?? ex.Message}", ex); }
        catch (AcmeException ex) { throw new CertificateException(Explain(ex.Message), ex); }
        catch (HttpRequestException ex) { throw new CertificateException($"Let's Encrypt could not be reached: {ex.Message}", ex); }
    }

    /// <summary>
    /// Certes's words, with the likely cause where it is known. "Fail to fetch new nonce": Let's Encrypt answered without its
    /// Replay-Nonce header, which something that inspects HTTPS on the way removes.
    /// </summary>
    internal static string Explain(string acmeMessage) =>
        acmeMessage.Contains("nonce", StringComparison.OrdinalIgnoreCase)
            ? $"Let's Encrypt: {acmeMessage} Its answer came without the header every request needs. " + Inspected
            : $"Let's Encrypt: {acmeMessage}";

    private const string Inspected = "A firewall, proxy or antivirus that inspects HTTPS traffic changes it on the way: " +
        "add *.letsencrypt.org to its inspection exceptions, then try again.";

    private static string Host(bool staging) => (staging ? WellKnownServers.LetsEncryptStagingV2 : WellKnownServers.LetsEncryptV2).Host;

    /// <summary>
    /// Before asking for a certificate: whether this PC can talk to Let's Encrypt over HTTPS as it is, whatever is on the way.
    /// Null if it can; otherwise why not, in English for the log: no connection at all, a certificate that isn't Let's
    /// Encrypt's own (the traffic is decrypted and inspected on the way, by any firewall, proxy or antivirus), or an answer
    /// without the Replay-Nonce header that every request needs.
    /// </summary>
    public static async Task<string?> CheckConnectionAsync(bool staging, CancellationToken ct = default)
    {
        var host = Host(staging);
        string? issuer;
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(15));
            await tcp.ConnectAsync(host, 443, wait.Token);
            X509Certificate2? seen = null;
            using var tls = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
            {
                if (certificate != null) seen = new X509Certificate2(certificate);
                return true; // only looked at here; the real requests check it as usual
            });
            await tls.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions { TargetHost = host }, wait.Token);
            using (seen) issuer = seen == null ? null : InterceptedBy(seen);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException or System.Security.Authentication.AuthenticationException
            or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return $"This PC can't open an HTTPS connection to {host}: {(ex is OperationCanceledException ? "no answer within 15 seconds" : ex.Message)}. " +
                $"A firewall, proxy or antivirus may block it: allow HTTPS (port 443) from this PC to {host}.";
        }
        if (issuer != null)
            return $"The HTTPS connection to {host} is intercepted: it comes with a certificate from \"{issuer}\" instead of Let's Encrypt's own. " + Inspected;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            using var request = new HttpRequestMessage(HttpMethod.Head, $"https://{host}/acme/new-nonce");
            using var response = await http.SendAsync(request, ct);
            if (!response.Headers.Contains("Replay-Nonce"))
                return $"Let's Encrypt's answer from {host} came without the header every request needs. " + Inspected;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return $"This PC can't reach Let's Encrypt at {host}: {ex.Message}. A firewall, proxy or antivirus may block it: allow HTTPS (port 443) from this PC to {host}.";
        }
        return null;
    }

    /// <summary>Who issued the certificate, if it isn't Let's Encrypt: its servers always use their own certificates.</summary>
    internal static string? InterceptedBy(X509Certificate2 certificate)
    {
        const string Organization = "2.5.4.10", CommonName = "2.5.4.3";
        var organization = Part(certificate.IssuerName, Organization);
        if (organization is "Let's Encrypt" or "Internet Security Research Group") return null;
        return organization ?? Part(certificate.IssuerName, CommonName) ?? certificate.Issuer;

        static string? Part(X500DistinguishedName name, string oid) =>
            name.EnumerateRelativeDistinguishedNames().Where(r => !r.HasMultipleElements && r.GetSingleElementType().Value == oid)
                .Select(r => r.GetSingleElementValue()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    }

    /// <summary>The certificate with its key and the certificates above it, in a .pfx with a new random password.</summary>
    internal static IssuedCertificate Package(string certificatePem, IEnumerable<string> issuerPems, ECDsa key)
    {
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        using var withKey = certificate.CopyWithPrivateKey(key);
        var all = new X509Certificate2Collection { withKey };
        foreach (var pem in issuerPems) all.Add(X509Certificate2.CreateFromPem(pem));
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var pfx = all.Export(X509ContentType.Pfx, password)!;
        foreach (var issuer in all.Skip(1)) issuer.Dispose();
        return new IssuedCertificate(pfx, password, certificate.Thumbprint, certificate.NotBefore.ToUniversalTime(), certificate.NotAfter.ToUniversalTime());
    }

    private static async Task WaitForAsync(Func<Task<bool>> done, TimeSpan most, string late, CancellationToken ct)
    {
        var until = DateTime.UtcNow + most;
        while (!await done())
        {
            if (DateTime.UtcNow > until) throw new CertificateException(late);
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }

    /// <summary>
    /// Waits until public DNS gives the TXT record (Cloudflare's own resolver, which hears of a change in its zones within
    /// seconds), so Let's Encrypt doesn't look too early: a check that fails can't be tried again.
    /// </summary>
    private static async Task WaitForTxtAsync(string name, string value, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
        var until = DateTime.UtcNow + TimeSpan.FromMinutes(3);
        while (DateTime.UtcNow < until)
        {
            try
            {
                var json = JsonNode.Parse(await http.GetStringAsync($"https://cloudflare-dns.com/dns-query?name={Uri.EscapeDataString(name)}&type=TXT", ct));
                if (TxtValues(json).Contains(value))
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct); // and a moment for the other servers of the zone
                    return;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested) { }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
        // Not seen: Let's Encrypt is asked all the same; it asks Cloudflare's servers directly.
    }

    /// <summary>The TXT values of a DNS-over-HTTPS JSON answer, without their quotes.</summary>
    internal static IReadOnlyList<string> TxtValues(JsonNode? answer) =>
        [.. (answer?["Answer"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(a => a["type"]?.GetValue<int>() == 16)
            .Select(a => (a["data"]?.GetValue<string>() ?? "").Trim('"'))];
}

/// <summary>Where getting a certificate is, for the progress shown.</summary>
public enum CertificateStep { Account, Order, Record, Waiting, Checking, Issuing }

/// <summary>Why this PC doesn't find the name: public DNS doesn't have it (yet), the network blocks it, this PC gets another address, or public DNS could not be asked.</summary>
public enum NameProblem { Unknown, NotPublicYet, Blocked, OtherAddress }

/// <summary>Finds whether a name resolves on this PC, and to what: the test at the end of the setup.</summary>
public static class WebHttpsTest
{
    /// <summary>
    /// Why this PC doesn't find the name at its address. Public DNS is asked over HTTPS, which a router or DNS filter that
    /// takes addresses of the own network out of the answers can't change.
    /// </summary>
    public static async Task<NameProblem> WhyNotFoundAsync(string name, string address, IReadOnlyList<IPAddress> found, CancellationToken ct = default) =>
        WhyNotFound(await PublicAddressesAsync(name, ct), address, found);

    /// <param name="known">What public DNS gives; null if it could not be asked.</param>
    internal static NameProblem WhyNotFound(IReadOnlyList<string>? known, string address, IReadOnlyList<IPAddress> found) =>
        known == null ? NameProblem.Unknown
        : !known.Contains(address) ? NameProblem.NotPublicYet
        : found.Count > 0 ? NameProblem.OtherAddress
        : NameProblem.Blocked;

    /// <summary>The IPv4 addresses public DNS gives for the name (Cloudflare's resolver, or Google's); null if neither could be asked.</summary>
    internal static async Task<IReadOnlyList<string>?> PublicAddressesAsync(string name, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
        foreach (var server in (string[])["https://cloudflare-dns.com/dns-query", "https://dns.google/resolve"])
            try
            {
                if (Addresses(JsonNode.Parse(await http.GetStringAsync($"{server}?name={Uri.EscapeDataString(name)}&type=A", ct))) is { } known) return known;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested) { }
        return null;
    }

    /// <summary>The addresses in a DNS-over-HTTPS JSON answer: none if there is no such name (status 3), null if the server could not say.</summary>
    internal static IReadOnlyList<string>? Addresses(JsonNode? answer) =>
        answer?["Status"]?.GetValue<int>() is not (0 or 3) ? null
        : [.. (answer["Answer"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(a => a["type"]?.GetValue<int>() == 1)
            .Select(a => a["data"]?.GetValue<string>() ?? "")];

    public static async Task<IReadOnlyList<IPAddress>> ResolveAsync(string name, CancellationToken ct = default)
    {
        try { return [.. (await Dns.GetHostAddressesAsync(name, ct)).Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)]; }
        catch (System.Net.Sockets.SocketException) { return []; }
    }

    /// <summary>Opens https://name:port/health as a browser would, trusting the certificate only if Windows does (except a test one).</summary>
    public static async Task<string?> OpenAsync(string name, int port, bool staging, CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler();
        if (staging) handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            using var response = await http.GetAsync($"https://{name}:{port.ToString(CultureInfo.InvariantCulture)}/health", ct);
            return response.StatusCode == HttpStatusCode.OK ? null : $"answered {(int)response.StatusCode}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return ex.InnerException?.Message ?? ex.Message; }
    }
}
