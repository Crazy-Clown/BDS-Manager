using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using BdsManager;

namespace BdsManager.Tests;

public sealed class WebHttpsTests
{
    private static readonly DateTime Issued = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_90_day_certificate_renews_30_days_before_it_ends()
    {
        var expires = Issued.AddDays(90);
        Assert.Equal(expires.AddDays(-30), WebHttps.RenewFrom(Issued, expires));
    }

    [Fact]
    public void A_short_certificate_renews_with_a_third_of_its_life_left() =>
        Assert.Equal(Issued.AddDays(4), WebHttps.RenewFrom(Issued, Issued.AddDays(6)));

    [Fact]
    public void Renewal_is_due_when_it_is_time_or_another_certificate_is_in_use()
    {
        var https = new WebHttps { Thumbprint = "AB", IssuedUtc = Issued, ExpiresUtc = Issued.AddDays(90) };
        Assert.False(https.RenewalDue(Issued.AddDays(10), "ab"));
        Assert.True(https.RenewalDue(Issued.AddDays(61), "AB"));
        Assert.True(https.RenewalDue(Issued.AddDays(10), "CD")); // a self-signed one took its place
        Assert.True(https.RenewalDue(Issued.AddDays(10), null));
        Assert.True(new WebHttps().RenewalDue(Issued, null)); // never issued
    }

    [Fact]
    public void After_a_failure_renewal_waits_6_hours()
    {
        var now = Issued.AddDays(70);
        var https = new WebHttps { Thumbprint = "AB", IssuedUtc = Issued, ExpiresUtc = Issued.AddDays(90), ProblemUtc = now.AddHours(-1) };
        Assert.False(https.RenewalDue(now, "AB"));
        Assert.True(https.RenewalDue(now.AddHours(6), "AB"));
    }

    [Theory]
    [InlineData("bds", null)]
    [InlineData("web-ui2", null)]
    [InlineData("", null)] // the domain itself
    [InlineData("-bds", "characters")]
    [InlineData("bds-", "characters")]
    [InlineData("b.ds", "characters")]
    [InlineData("bds ui", "characters")]
    public void The_first_part_of_the_name_is_checked(string label, string? problem) => Assert.Equal(problem, WebHttps.LabelProblem(label));

    [Fact]
    public void A_name_longer_than_63_characters_is_refused() => Assert.Equal("too long", WebHttps.LabelProblem(new string('a', 64)));

    [Fact]
    public void The_full_name_is_in_lower_case() => Assert.Equal("bds.example.com", WebHttps.FullName(" BDS ", "Example.com"));

    [Theory]
    [InlineData("bds.example.com", null)]
    [InlineData("example.com", null)]
    [InlineData("web.bds.example.com.", null)] // a dot at the end is allowed
    [InlineData("", "empty")]
    [InlineData("bds..example.com", "characters")]
    [InlineData("-bds.example.com", "characters")]
    [InlineData("bds_ui.example.com", "characters")]
    public void A_full_name_is_checked(string name, string? problem) => Assert.Equal(problem, WebHttps.FullNameProblem(name));

    [Fact]
    public void A_full_name_with_a_part_over_63_characters_is_refused() =>
        Assert.Equal("too long", WebHttps.FullNameProblem(new string('a', 64) + ".example.com"));

    [Fact]
    public void A_full_name_is_matched_to_the_token_s_domain()
    {
        CloudflareZone example = new("1", "example.com"), sub = new("2", "lab.example.com"), other = new("3", "example.org");
        CloudflareZone[] zones = [example, sub, other];
        Assert.Equal(example, WebHttps.ZoneOf("bds.example.com", zones));
        Assert.Equal(example, WebHttps.ZoneOf("Example.COM", zones)); // the domain itself, in any case
        Assert.Equal(sub, WebHttps.ZoneOf("bds.lab.example.com", zones)); // the longest one it is in
        Assert.Null(WebHttps.ZoneOf("bds.example.co", zones));
        Assert.Null(WebHttps.ZoneOf("notexample.com", zones)); // not a part of example.com
    }

    [Fact]
    public void An_empty_first_part_is_the_domain_itself() => Assert.Equal("example.com", WebHttps.FullName("  ", "Example.com"));

    [Fact]
    public void The_token_is_checked_once_a_day_and_warned_about_30_days_before_it_expires()
    {
        var now = Issued;
        var https = new WebHttps { TokenCheckedUtc = now.AddHours(-23), TokenExpiresUtc = now.AddDays(31) };
        Assert.False(https.TokenCheckDue(now));
        Assert.True(https.TokenCheckDue(now.AddHours(1)));
        Assert.True(new WebHttps().TokenCheckDue(now));
        Assert.False(https.TokenExpiresSoon(now));
        Assert.True(https.TokenExpiresSoon(now.AddDays(1)));
        Assert.False(new WebHttps().TokenExpiresSoon(now)); // no expiry date
    }

    [Fact]
    public async Task The_expiry_of_the_token_is_read()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"t","status":"active","expires_on":"2027-03-01T00:00:00Z"}""")));
        using var api = new CloudflareApi("t", fake);
        Assert.Equal(new CloudflareToken(true, new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc)), await api.VerifyAsync());
    }

    [Fact]
    public void The_settings_keep_the_https_setup()
    {
        var settings = new AppSettings { WebUiHttps = new WebHttps { Name = "bds.example.com", RecordId = "r1", Staging = true } };
        var json = System.Text.Json.JsonSerializer.Serialize(settings.WebUiHttps);
        var back = System.Text.Json.JsonSerializer.Deserialize<WebHttps>(json)!;
        Assert.Equal(("bds.example.com", "r1", true), (back.Name, back.RecordId, back.Staging));
    }

    [Fact]
    public void Only_what_changed_is_done_again()
    {
        Assert.Empty(WebHttpsChanges.Stages(WebHttpsChange.None));
        Assert.Empty(WebHttpsChanges.Stages(WebHttpsChange.Token)); // only saved
        Assert.Equal([WebHttpsStage.Record, WebHttpsStage.Test], WebHttpsChanges.Stages(WebHttpsChange.Address));
        Assert.Equal([WebHttpsStage.Certificate, WebHttpsStage.Install, WebHttpsStage.Test], WebHttpsChanges.Stages(WebHttpsChange.Staging));
        Assert.Equal([WebHttpsStage.Record, WebHttpsStage.Certificate, WebHttpsStage.Install, WebHttpsStage.Test], WebHttpsChanges.Stages(WebHttpsChange.Name));
        Assert.Equal([WebHttpsStage.Record, WebHttpsStage.Certificate, WebHttpsStage.Install, WebHttpsStage.Test], WebHttpsChanges.Stages(WebHttpsChange.All));
    }

    [Fact]
    public void A_missing_nonce_points_at_whatever_inspects_https()
    {
        Assert.Contains("inspection exceptions", LetsEncrypt.Explain("Fail to fetch new nonce."));
        Assert.Equal("Let's Encrypt: Order expired.", LetsEncrypt.Explain("Order expired."));
    }

    private static X509Certificate2 IssuedBy(string issuer)
    {
        using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var caRequest = new CertificateRequest(issuer, caKey, HashAlgorithmName.SHA256);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = caRequest.CreateSelfSigned(Issued, Issued.AddYears(1));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new CertificateRequest("CN=acme-v02.api.letsencrypt.org", key, HashAlgorithmName.SHA256).Create(ca, Issued, Issued.AddDays(90), [1, 2, 3]);
    }

    [Fact]
    public void Let_s_Encrypt_s_own_certificate_is_not_an_interception()
    {
        using var own = IssuedBy("CN=YE1, O=Let's Encrypt, C=US");
        Assert.Null(LetsEncrypt.InterceptedBy(own));
    }

    [Theory]
    [InlineData("CN=Some HTTPS Proxy CA, OU=Inspection, O=Example Firewall Co", "Example Firewall Co")]
    [InlineData("CN=Antivirus Web Shield Root", "Antivirus Web Shield Root")] // no organization: its name
    public void Any_other_issuer_is_named_as_an_interception(string issuer, string named)
    {
        using var other = IssuedBy(issuer);
        Assert.Equal(named, LetsEncrypt.InterceptedBy(other));
    }

    [Fact]
    public void Txt_values_are_read_from_a_dns_answer()
    {
        var answer = JsonNode.Parse("""{"Status":0,"Answer":[{"name":"_acme-challenge.bds.example.com","type":16,"data":"\"abc\""},{"type":5,"data":"x"}]}""");
        Assert.Equal(["abc"], LetsEncrypt.TxtValues(answer));
        Assert.Empty(LetsEncrypt.TxtValues(JsonNode.Parse("""{"Status":3}""")));
    }

    [Fact]
    public void The_addresses_are_read_from_a_DNS_answer()
    {
        // An alias (type 5) comes before the address it leads to.
        Assert.Equal(["10.0.0.5"], WebHttpsTest.Addresses(JsonNode.Parse(
            """{"Status":0,"Answer":[{"type":5,"data":"pc.example.com."},{"type":1,"data":"10.0.0.5"}]}""")));
        Assert.Empty(WebHttpsTest.Addresses(JsonNode.Parse("""{"Status":0}"""))!);
        Assert.Empty(WebHttpsTest.Addresses(JsonNode.Parse("""{"Status":3}"""))!); // no such name
        Assert.Null(WebHttpsTest.Addresses(JsonNode.Parse("""{"Status":2}"""))); // the server failed: it says nothing about the name
        Assert.Null(WebHttpsTest.Addresses(null));
    }

    [Fact]
    public void A_name_that_is_not_found_is_missing_blocked_or_somewhere_else()
    {
        IPAddress[] none = [], other = [IPAddress.Parse("10.0.0.9")];
        Assert.Equal(NameProblem.Unknown, WebHttpsTest.WhyNotFound(null, "10.0.0.5", none));
        Assert.Equal(NameProblem.NotPublicYet, WebHttpsTest.WhyNotFound([], "10.0.0.5", none));
        Assert.Equal(NameProblem.NotPublicYet, WebHttpsTest.WhyNotFound(["10.0.0.9"], "10.0.0.5", other)); // the old address is still known
        Assert.Equal(NameProblem.Blocked, WebHttpsTest.WhyNotFound(["10.0.0.5"], "10.0.0.5", none));
        Assert.Equal(NameProblem.OtherAddress, WebHttpsTest.WhyNotFound(["10.0.0.5"], "10.0.0.5", other));
    }

    [Fact]
    public void The_certificate_goes_in_a_pfx_with_its_key_and_its_issuer()
    {
        using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var caRequest = new CertificateRequest("CN=Test CA", caKey, HashAlgorithmName.SHA256);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = caRequest.CreateSelfSigned(Issued, Issued.AddYears(1));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var leaf = new CertificateRequest("CN=bds.example.com", key, HashAlgorithmName.SHA256)
            .Create(ca, Issued, Issued.AddDays(90), [1, 2, 3, 4]);

        var issued = LetsEncrypt.Package(leaf.ExportCertificatePem(), [ca.ExportCertificatePem()], key);

        Assert.Equal(leaf.Thumbprint, issued.Thumbprint);
        Assert.Equal(Issued.AddDays(90), issued.ExpiresUtc);
        var all = X509CertificateLoader.LoadPkcs12Collection(issued.Pfx, issued.Password);
        Assert.Equal(2, all.Count);
        Assert.True(all.Single(c => c.Thumbprint == leaf.Thumbprint).HasPrivateKey);
        Assert.Contains(all, c => c.Thumbprint == ca.Thumbprint);
    }

    // ───────────────────────────── Cloudflare ─────────────────────────────

    private sealed class FakeCloudflare(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Body, string? Auth)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body, request.Headers.Authorization?.ToString()));
            var (status, json) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static string Ok(string result) => $$"""{"success":true,"errors":[],"result":{{result}}}""";

    [Fact]
    public async Task The_token_is_sent_and_checked()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"t","status":"active"}""")));
        using var api = new CloudflareApi(" secret ", fake);
        Assert.Equal(new CloudflareToken(true, null), await api.VerifyAsync());
        Assert.Equal("/client/v4/user/tokens/verify", fake.Calls[0].Path);
        Assert.Equal("Bearer secret", fake.Calls[0].Auth);
    }

    [Fact]
    public async Task A_refused_token_is_not_valid()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.Unauthorized, """{"success":false,"errors":[{"code":1000,"message":"Invalid API Token"}]}"""));
        using var api = new CloudflareApi("bad", fake);
        Assert.False((await api.VerifyAsync()).Active);
    }

    [Fact]
    public async Task A_token_in_the_wrong_format_is_not_valid()
    {
        // What Cloudflare really answers for a made-up token (seen on screen in the test copy).
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.BadRequest, """{"success":false,"errors":[{"code":6003,"message":"Invalid request headers","error_chain":[{"code":6111,"message":"Invalid format for Authorization header"}]}]}"""));
        using var api = new CloudflareApi("not-a-real-token", fake);
        Assert.False((await api.VerifyAsync()).Active);
    }

    [Fact]
    public async Task Zones_are_listed_by_name()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""[{"id":"2","name":"zeta.org"},{"id":"1","name":"example.com"}]""")));
        using var api = new CloudflareApi("t", fake);
        Assert.Equal([new CloudflareZone("1", "example.com"), new CloudflareZone("2", "zeta.org")], await api.ZonesAsync());
    }

    [Fact]
    public async Task An_A_record_is_made_dns_only()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"r1","type":"A","name":"bds.example.com","content":"192.168.1.5"}""")));
        using var api = new CloudflareApi("t", fake);
        var record = await api.CreateAsync("z1", "A", "bds.example.com", "192.168.1.5");
        Assert.Equal(new CloudflareRecord("r1", "A", "bds.example.com", "192.168.1.5"), record);
        var (method, path, body, _) = fake.Calls.Single();
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("/client/v4/zones/z1/dns_records", path);
        var sent = JsonNode.Parse(body!)!;
        Assert.False(sent["proxied"]!.GetValue<bool>());
        Assert.Equal("192.168.1.5", sent["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_txt_record_has_no_proxied_setting()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"x","type":"TXT","name":"_acme-challenge.bds.example.com","content":"v"}""")));
        using var api = new CloudflareApi("t", fake);
        await api.CreateAsync("z1", "TXT", "_acme-challenge.bds.example.com", "v");
        Assert.Null(JsonNode.Parse(fake.Calls.Single().Body!)!["proxied"]);
    }

    [Fact]
    public async Task Only_the_given_record_is_changed()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"r1","type":"A","name":"bds.example.com","content":"192.168.1.9"}""")));
        using var api = new CloudflareApi("t", fake);
        await api.UpdateAddressAsync("z1", "r1", "192.168.1.9");
        var (method, path, _, _) = fake.Calls.Single();
        Assert.Equal(HttpMethod.Patch, method);
        Assert.Equal("/client/v4/zones/z1/dns_records/r1", path);
    }

    [Fact]
    public async Task A_record_is_read_by_its_id()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.OK, Ok("""{"id":"r1","type":"A","name":"bds.example.com","content":"192.168.1.5"}""")));
        using var api = new CloudflareApi("t", fake);
        Assert.Equal("192.168.1.5", (await api.RecordAsync("z1", "r1"))!.Content);
        Assert.Equal((HttpMethod.Get, "/client/v4/zones/z1/dns_records/r1"), (fake.Calls.Single().Method, fake.Calls.Single().Path));
    }

    [Fact]
    public async Task A_record_deleted_in_Cloudflare_is_null()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.NotFound, """{"success":false,"errors":[{"code":81044,"message":"Record does not exist."}]}"""));
        using var api = new CloudflareApi("t", fake);
        Assert.Null(await api.RecordAsync("z1", "gone"));
    }

    [Fact]
    public async Task Cloudflare_errors_are_told()
    {
        using var fake = new FakeCloudflare(_ => (HttpStatusCode.BadRequest, """{"success":false,"errors":[{"code":81057,"message":"Record already exists."}]}"""));
        using var api = new CloudflareApi("t", fake);
        var ex = await Assert.ThrowsAsync<CloudflareException>(() => api.CreateAsync("z1", "A", "bds.example.com", "1.2.3.4"));
        Assert.Contains("Record already exists.", ex.Message);
        Assert.False(ex.TokenRefused);
    }
}
