using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BdsManager;

/// <summary>A zone (a domain) that the Cloudflare API token can edit.</summary>
public sealed record CloudflareZone(string Id, string Name);

/// <summary>What Cloudflare says of a token: whether it works, and when it expires (null: it doesn't).</summary>
public sealed record CloudflareToken(bool Active, DateTime? ExpiresUtc);

/// <summary>One DNS record of a zone.</summary>
public sealed record CloudflareRecord(string Id, string Type, string Name, string Content);

/// <summary>Cloudflare said no, or could not be reached. The message says why, in English, for the log.</summary>
public sealed class CloudflareException(string message, bool tokenRefused = false, HttpStatusCode? status = null) : Exception(message)
{
    /// <summary>The token is wrong, expired, or may not do this.</summary>
    public bool TokenRefused { get; } = tokenRefused;

    /// <summary>What Cloudflare answered; null if it could not be reached.</summary>
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// The few calls of Cloudflare's API that the Web Management UI's certificate needs: check the token, list its zones, and
/// find, add, change and delete DNS records. BDS Manager only ever changes the A record it made or was given in the
/// setup, and the TXT records it adds for Let's Encrypt (deleted again right after). The token is never logged.
/// </summary>
public sealed class CloudflareApi : IDisposable
{
    public static readonly Uri Base = new("https://api.cloudflare.com/client/v4/");

    /// <summary>Where a token is made: My Profile → API Tokens.</summary>
    public const string TokensPage = "https://dash.cloudflare.com/profile/api-tokens";

    /// <summary>Cloudflare's errors for a token that is wrong: invalid headers, invalid format, invalid token, authentication error.</summary>
    private static readonly HashSet<int> TokenErrorCodes = [6003, 6111, 9109, 1000, 10000];

    private readonly HttpClient _http;

    public CloudflareApi(string token, HttpMessageHandler? handler = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = Base;
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BDS-Manager");
    }

    /// <summary>Whether the token is valid and active, and when it expires (null: never).</summary>
    public async Task<CloudflareToken> VerifyAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await SendAsync(HttpMethod.Get, "user/tokens/verify", null, ct);
            DateTime? expires = DateTime.TryParse(result?["expires_on"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;
            return new CloudflareToken(result?["status"]?.GetValue<string>() == "active", expires);
        }
        catch (CloudflareException ex) when (ex.TokenRefused) { return new CloudflareToken(false, null); }
    }

    /// <summary>The zones the token can see, by name.</summary>
    public async Task<IReadOnlyList<CloudflareZone>> ZonesAsync(CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Get, "zones?per_page=50&status=active", null, ct);
        return [.. (result as JsonArray ?? []).OfType<JsonObject>()
            .Select(z => new CloudflareZone(z["id"]?.GetValue<string>() ?? "", z["name"]?.GetValue<string>() ?? ""))
            .Where(z => z.Id.Length > 0 && z.Name.Length > 0)
            .OrderBy(z => z.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The records of one type and full name, such as the A records of bds.example.com.</summary>
    public async Task<IReadOnlyList<CloudflareRecord>> RecordsAsync(string zoneId, string type, string name, CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Get, $"zones/{Uri.EscapeDataString(zoneId)}/dns_records?type={Uri.EscapeDataString(type)}&name={Uri.EscapeDataString(name)}", null, ct);
        return [.. (result as JsonArray ?? []).OfType<JsonObject>().Select(Record)];
    }

    /// <summary>Adds a record. An A record is "DNS only" (grey cloud): it points at this PC on the local network.</summary>
    public async Task<CloudflareRecord> CreateAsync(string zoneId, string type, string name, string content, CancellationToken ct = default)
    {
        var body = new JsonObject { ["type"] = type, ["name"] = name, ["content"] = content, ["ttl"] = type == "TXT" ? 60 : 1 };
        if (type is "A" or "AAAA") body["proxied"] = false;
        return Record(await SendAsync(HttpMethod.Post, $"zones/{Uri.EscapeDataString(zoneId)}/dns_records", body, ct) as JsonObject ?? []);
    }

    /// <summary>Points an A record somewhere else, kept "DNS only".</summary>
    public async Task<CloudflareRecord> UpdateAddressAsync(string zoneId, string recordId, string address, CancellationToken ct = default)
    {
        var body = new JsonObject { ["content"] = address, ["proxied"] = false };
        return Record(await SendAsync(HttpMethod.Patch, $"zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}", body, ct) as JsonObject ?? []);
    }

    /// <summary>One record by its id; null if it no longer exists (deleted in Cloudflare).</summary>
    public async Task<CloudflareRecord?> RecordAsync(string zoneId, string recordId, CancellationToken ct = default)
    {
        try { return Record(await SendAsync(HttpMethod.Get, $"zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}", null, ct) as JsonObject ?? []); }
        catch (CloudflareException ex) when (ex.Status == HttpStatusCode.NotFound) { return null; }
    }

    public async Task DeleteAsync(string zoneId, string recordId, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Delete, $"zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}", null, ct);

    private static CloudflareRecord Record(JsonObject r) => new(
        r["id"]?.GetValue<string>() ?? "", r["type"]?.GetValue<string>() ?? "", r["name"]?.GetValue<string>() ?? "", r["content"]?.GetValue<string>() ?? "");

    /// <summary>One call: its "result" when Cloudflare says success, otherwise a <see cref="CloudflareException"/> with Cloudflare's errors.</summary>
    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CloudflareException($"Cloudflare could not be reached: {ex.Message} A firewall, proxy or antivirus may block HTTPS (port 443) from this PC to {Base.Host}.");
        }
        using (response)
        {
            JsonNode? json = null;
            try { json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)); }
            catch (JsonException) { }
            if (json?["success"]?.GetValue<bool>() == true) return json["result"];
            var errors = (json?["errors"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(e => $"{e["message"]?.GetValue<string>()} ({e["code"]?.ToJsonString()})").ToList();
            // A token in the wrong format comes back as 400 with 6003/6111 (bad Authorization header), not 401.
            var codes = (json?["errors"] as JsonArray ?? []).OfType<JsonObject>().Select(e => e["code"]?.GetValue<int>() ?? 0).ToList();
            var refused = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || codes.Any(TokenErrorCodes.Contains);
            throw new CloudflareException(errors.Count > 0
                ? $"Cloudflare refused it: {string.Join("; ", errors)}"
                : $"Cloudflare answered {(int)response.StatusCode} {response.ReasonPhrase}.", refused, response.StatusCode);
        }
    }

    public void Dispose() => _http.Dispose();
}
