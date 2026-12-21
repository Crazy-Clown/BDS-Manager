using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BdsManager;

namespace BdsManager.Tests;

/// <summary>
/// Runs only when BDSMANAGER_TEST_CLOUDFLARE_TOKEN_FILE names a file with a Cloudflare API token (DNS Edit on one zone).
/// Use a short-lived dev token, never the one BDS Manager uses. The token is read from the file and never written out.
/// </summary>
public sealed class LiveCloudflareFactAttribute : FactAttribute
{
    public const string Variable = "BDSMANAGER_TEST_CLOUDFLARE_TOKEN_FILE";

    public LiveCloudflareFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } file || !File.Exists(file))
            Skip = $"Set {Variable} to a file with a Cloudflare dev token to run this.";
    }
}

/// <summary>
/// Against the real Cloudflare API, on the first zone the token can see. Only records named _bds-manager-test /
/// bds-manager-test are made, and each is deleted again; certificates come from Let's Encrypt's staging server only.
/// </summary>
public sealed class CloudflareLiveTests
{
    private static string Token() => File.ReadAllText(Environment.GetEnvironmentVariable(LiveCloudflareFactAttribute.Variable)!).Trim();

    private static async Task<(CloudflareApi Api, CloudflareZone Zone)> ConnectAsync()
    {
        var api = new CloudflareApi(Token());
        var zones = await api.ZonesAsync();
        Assert.NotEmpty(zones);
        return (api, zones[0]);
    }

    [LiveCloudflareFact]
    public async Task The_token_works()
    {
        using var api = new CloudflareApi(Token());
        Assert.True((await api.VerifyAsync()).Active);
    }

    [LiveCloudflareFact]
    public async Task A_txt_record_is_made_read_and_deleted()
    {
        var (api, zone) = await ConnectAsync();
        using (api)
        {
            var name = $"_bds-manager-test.{zone.Name}";
            var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            var made = await api.CreateAsync(zone.Id, "TXT", name, value);
            try
            {
                var read = await api.RecordAsync(zone.Id, made.Id);
                Assert.NotNull(read);
                Assert.Contains(value, read!.Content);
                Assert.Contains(await api.RecordsAsync(zone.Id, "TXT", name), r => r.Id == made.Id);
            }
            finally { await api.DeleteAsync(zone.Id, made.Id); }
            Assert.Null(await api.RecordAsync(zone.Id, made.Id));
        }
    }

    [LiveCloudflareFact]
    public async Task An_A_record_is_made_moved_and_deleted()
    {
        var (api, zone) = await ConnectAsync();
        using (api)
        {
            var name = $"bds-manager-test.{zone.Name}";
            var made = await api.CreateAsync(zone.Id, "A", name, "192.0.2.10"); // TEST-NET-1: an address that is never used
            try
            {
                await api.UpdateAddressAsync(zone.Id, made.Id, "192.0.2.11");
                Assert.Equal("192.0.2.11", (await api.RecordAsync(zone.Id, made.Id))!.Content);
            }
            finally { await api.DeleteAsync(zone.Id, made.Id); }
        }
    }

    [LiveCloudflareFact]
    public async Task HTTPS_to_Let_s_Encrypt_works_from_here()
    {
        Assert.Null(await LetsEncrypt.CheckConnectionAsync(staging: true));
        Assert.Null(await LetsEncrypt.CheckConnectionAsync(staging: false));
    }

    /// <summary>The whole DNS-01 challenge, with a staging certificate for a name that has no A record.</summary>
    [LiveCloudflareFact]
    public async Task Lets_Encrypt_staging_issues_a_certificate_through_a_dns_challenge()
    {
        var (api, zone) = await ConnectAsync();
        using (api)
        {
            var name = $"bds-manager-test.{zone.Name}";
            var steps = new List<CertificateStep>();
            var issued = await LetsEncrypt.IssueAsync(name, LetsEncrypt.NewAccountKey(), staging: true, new CloudflareChallenge(api, zone.Id), steps.Add);

            Assert.Equal(Enum.GetValues<CertificateStep>(), steps);
            var all = X509CertificateLoader.LoadPkcs12Collection(issued.Pfx, issued.Password);
            var leaf = all.Single(c => c.HasPrivateKey);
            Assert.Equal(issued.Thumbprint, leaf.Thumbprint);
            Assert.Contains(name, leaf.GetNameInfo(X509NameType.DnsName, false));
            Assert.True(all.Count >= 2, "the chain above the certificate is in the file");
            Assert.True(issued.ExpiresUtc > DateTime.UtcNow.AddDays(5));
            // The challenge's TXT record is gone again.
            Assert.Empty(await api.RecordsAsync(zone.Id, "TXT", "_acme-challenge." + name));
        }
    }
}
